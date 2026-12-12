using System;
using System.Reflection;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Scales melee blow magnitude at compute-time to apply (a) an off-hand
/// damage multiplier when the current strike is a left-hand swing, and
/// (b) a worn-armour penalty on dual-wielding victims.
///
/// Problem: vanilla's <c>ComputeBlowMagnitudeMelee</c> treats every
/// hit the same. There's no way to say "this specific hit was delivered
/// by the left blade" (off-hand strikes should hit for less than the
/// main-hand) or "this victim is dual-wielding" (they're trading armour
/// for aggression, so take extra damage). Both have to land inside the
/// magnitude pipeline.
///
/// Why not non-patching: <c>MissionCombatMechanicsHelper</c> is a
/// static helper with no model override point for this specific
/// method. <c>StrikeMagnitudeModel</c> exists but doesn't receive the
/// per-hit context we need (whether the hit is from the off-hand).
///
/// Scope: single postfix on <c>MissionCombatMechanicsHelper.ComputeBlowMagnitudeMelee</c>.
/// The off-hand multiplier gates on <see cref="DualWieldRules.OffHandHit"/>
/// so only left-blade strikes get scaled (not the player's manual
/// left-stance main hand). The victim armour penalty is suppressed
/// when Armory's <c>ArmoryStrikeMagnitudeModel</c> is active — Armory
/// does its own damage calc and would double-apply.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch]
public static class DualWieldCombatPatches
{
	private static bool _armoryLogged;

	private static MethodBase TargetMethod()
	{
		return AccessTools.Method(typeof(MissionCombatMechanicsHelper), "ComputeBlowMagnitudeMelee", (Type[])null, (Type[])null);
	}

	/// <summary>
	/// True if the active <see cref="StrikeMagnitudeModel"/> is
	/// TOR_Armory's "ArmoryStrikeMagnitudeModel". Used to suppress
	/// DW's own armour penalty so we don't double-apply damage when
	/// Armory is the one doing the final damage calc. Logs once on
	/// first detection so a playtester sees why the penalty is off.
	/// </summary>
	internal static bool ArmoryActive()
	{
		bool flag = false;
		try
		{
			MissionGameModels current = MissionGameModels.Current;
			flag = ((current == null) ? null : ((object)current.StrikeMagnitudeModel)?.GetType().Name) == "ArmoryStrikeMagnitudeModel";
		}
		catch
		{
		}
		if (flag && !_armoryLogged)
		{
			_armoryLogged = true;
			DualWieldLog.Log("[Combat] Armory computes the damage - our armor penalty on dual wielders is off");
		}
		return flag;
	}

	[HarmonyPostfix]
	public static void Postfix(AttackInformation attackInformation, ref float baseMagnitude, ref float specialMagnitude)
	{
		long started = DualWieldPerf.Start();
		try
		{
			if (!DualWieldMissionBehavior.IsActive || !DualWieldSettings.Get().EnableDualWield)
			{
				return;
			}
			DualWieldSettings dualWieldSettings = DualWieldSettings.Get();
			Agent attackerAgent = attackInformation.AttackerAgent;
			// Gate on IsDualWielding not IsPaired so the offhand-damage multiplier
			// fires for every offhand strike while the loadout is active, not only
			// during Yotthani's narrow synchronous-swing window.
			if (attackerAgent != null && (DualWieldStateManager.IsDualWielding(attackerAgent) || LeftBladeStrike.ApplyingLeftHit))
			{
				if (DualWieldRules.OffHandHit(LeftBladeStrike.ApplyingLeftHit, attackerAgent.IsMainAgent && DualWieldMissionBehavior.LeftHanded))
				{
					float offhandMult = DualWieldBonusModel.OffHandDamageMultiplier(attackerAgent);
					baseMagnitude *= offhandMult;
					specialMagnitude *= offhandMult;
					if (DualWieldSettings.Get().DebugMode)
					{
						DualWieldSettings.DebugLog($"[Combat] Off-hand strike: magnitude {baseMagnitude:F1}");
					}
					if (DualWieldLog.Unlimited)
					{
						DualWieldLog.Log($"[Combat] off-hand magnitude {baseMagnitude:F1} special {specialMagnitude:F1}");
					}
				}
				else
				{
					if (DualWieldSettings.Get().DebugMode)
					{
						DualWieldSettings.DebugLog($"[Combat] Main-hand strike: magnitude {baseMagnitude:F1}");
					}
					if (DualWieldLog.Unlimited)
					{
						DualWieldLog.Log($"[Combat] main-hand magnitude {baseMagnitude:F1} special {specialMagnitude:F1}");
					}
				}
			}
			Agent victimAgent = attackInformation.VictimAgent;
			if (victimAgent != null && DualWieldStateManager.IsDualWielding(victimAgent) && dualWieldSettings.ArmorPenalty > 0f && !ArmoryActive())
			{
				float num = 1f + dualWieldSettings.ArmorPenalty;
				baseMagnitude *= num;
				specialMagnitude *= num;
				if (DualWieldSettings.Get().DebugMode)
				{
					DualWieldSettings.DebugLog($"Victim armor penalty: magnitude increased to {baseMagnitude:F1}");
				}
			}
		}
		catch (Exception ex)
		{
			DualWieldSettings.DebugLog("CombatPatch error: " + ex.Message);
		}
		finally
		{
			DualWieldPerf.Stop(7, started);
		}
	}
}
