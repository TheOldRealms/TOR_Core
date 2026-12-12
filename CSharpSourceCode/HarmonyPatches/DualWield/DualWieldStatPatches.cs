using System;
using System.Collections.Generic;
using System.Reflection;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Applies DualWield skill bonuses to the per-frame agent stats
/// (swing speed, handling, movement speed) and, for the player
/// specifically, boosts speed during the active left-strike window
/// so the off-hand swing commits visibly faster.
///
/// Problem: vanilla <c>UpdateAgentStats</c> fires every frame to
/// recompute <see cref="AgentDrivenProperties"/> from loadout and
/// skills, but has no notion of "paired weapons". DW's scaled bonuses
/// (DualWieldBonusModel) and transient per-strike speed boosts
/// have to feed into those properties to affect animation speed and
/// movement; no other hook writes into them.
///
/// Why not non-patching: <c>AgentDrivenProperties</c> is overwritten
/// each frame by the stat model. A side-channel wouldn't persist.
/// Writing in a postfix is the only way the engine reads our values
/// next tick.
///
/// Scope: targets every concrete <c>AgentStatCalculateModel</c>
/// subclass's <c>UpdateAgentStats</c> method (<see cref="StatModelTargets.Find"/>).
/// Depth counter prevents double-application when subclasses chain
/// base. Gated on <c>IsDualWielding</c> (equipment state), not
/// <c>IsPaired</c> (transient swing state) — bonuses apply continuously
/// while the loadout is active, matching vanilla OneHanded's effect
/// pattern. For the player, extra per-strike multipliers apply only
/// during the active left/main-left strike windows.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch]
public static class DualWieldStatPatches
{
	private static int _depth;

	public static IEnumerable<MethodBase> TargetMethods()
	{
		return StatModelTargets.Find("UpdateAgentStats");
	}

	[HarmonyPrefix]
	public static void Prefix()
	{
		_depth++;
	}

	[HarmonyFinalizer]
	public static Exception Finalizer(Exception __exception)
	{
		if (_depth > 0)
		{
			_depth--;
		}
		return __exception;
	}

	[HarmonyPostfix]
	public static void Postfix(Agent agent, AgentDrivenProperties agentDrivenProperties)
	{
		if (_depth != 1)
		{
			return;
		}
		long started = DualWieldPerf.Start();
		try
		{
			// Gate on IsDualWielding (equipment state) rather than IsPaired
			// (Yotthani's transient synchronous-swing substate) so the paired-
			// weapons stat bonus applies continuously while the loadout is
			// active, matching how vanilla OneHanded's level effects fire.
			if (!DualWieldMissionBehavior.IsActive || !DualWieldSettings.Get().EnableDualWield || !DualWieldStateManager.IsDualWielding(agent))
			{
				return;
			}
			if (agent.IsMainAgent)
			{
				if (DualWieldMissionBehavior.PlayerMainLeftStriking)
				{
					agentDrivenProperties.MaxSpeedMultiplier *= agentDrivenProperties.CombatMaxSpeedMultiplier;
				}
				if (DualWieldMissionBehavior.PlayerOffHandStriking)
				{
					float num = DualWieldMissionBehavior.LeftStrikeSpeed(agent);
					agentDrivenProperties.MaxSpeedMultiplier *= num;
					agentDrivenProperties.CombatMaxSpeedMultiplier *= num;
				}
			}
			float swingBonus = DualWieldBonusModel.SwingSpeedBonus(agent);
			float moveBonus = DualWieldBonusModel.MovementSpeedBonus(agent);
			if (swingBonus > 0f || moveBonus > 0f)
			{
				agentDrivenProperties.SwingSpeedMultiplier *= 1f + swingBonus;
				agentDrivenProperties.HandlingMultiplier *= 1f + swingBonus * 0.5f;
				agentDrivenProperties.MaxSpeedMultiplier *= 1f + moveBonus;
				agentDrivenProperties.CombatMaxSpeedMultiplier *= 1f + moveBonus;
				if (DualWieldSettings.Get().DebugMode)
				{
					DualWieldSettings.DebugLog($"Stats applied to {agent.Name}: SwingSpeed={agentDrivenProperties.SwingSpeedMultiplier:F2}, MaxSpeed={agentDrivenProperties.MaxSpeedMultiplier:F2}");
				}
			}
		}
		catch (Exception ex)
		{
			DualWieldSettings.DebugLog("UpdateAgentStats patch error: " + ex.Message);
		}
		finally
		{
			DualWieldPerf.Stop(6, started);
		}
	}
}
