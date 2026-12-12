using System;
using System.Collections.Generic;
using System.Reflection;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Boosts a dual-wielding agent's parry window by scaling the Handling
/// multiplier in the AgentDrivenProperties computed on stat
/// initialisation. A paired left-hand weapon makes you parry faster.
///
/// Problem: vanilla's <c>InitializeAgentStats</c> writes handling
/// based solely on weapon stats and hero skills. There's no hook
/// anywhere that says "this agent is dual-wielding -- scale the
/// parry window". Without this, a DW agent has the same parry speed
/// as a single-wielder despite the extra blade.
///
/// Why not non-patching: <c>AgentDrivenProperties</c> is a value-type
/// bag populated inline by the model; no stat event, no callback
/// after the properties are finalised. Only a postfix on the
/// stat-init call can tweak what the engine will read next frame.
///
/// Scope: targets every concrete <c>AgentStatCalculateModel</c>
/// subclass's <c>InitializeAgentStats</c> method (found via
/// <see cref="StatModelTargets.Find"/>). Prefix/Finalizer maintain
/// a depth counter so overridden methods that call the base
/// implementation don't double-scale -- only the outermost call
/// applies the bonus. Fires only when the agent is actually paired
/// (<see cref="DualWieldStateManager.IsPaired"/>); non-DW agents
/// get vanilla handling unchanged. The scale factor comes from
/// <c>ParryWindowReduction × BonusShare(agent)</c> so NPC agents
/// get a reduced multiplier compared to the player.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch]
public static class DualWieldBlockPatches
{
	private static int _depth;

	public static IEnumerable<MethodBase> TargetMethods()
	{
		return StatModelTargets.Find("InitializeAgentStats");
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
		try
		{
			if (DualWieldMissionBehavior.IsActive && DualWieldSettings.Get().EnableDualWield && DualWieldStateManager.IsPaired(agent))
			{
				DualWieldSettings dualWieldSettings = DualWieldSettings.Get();
				float num = 1f + dualWieldSettings.ParryWindowReduction * DualWieldSettings.BonusShare(agent);
				agentDrivenProperties.HandlingMultiplier *= num;
				if (DualWieldSettings.Get().DebugMode)
				{
					DualWieldSettings.DebugLog($"Initial parry boost for {agent.Name}: Handling x{num:F2}");
				}
			}
		}
		catch (Exception ex)
		{
			DualWieldSettings.DebugLog("BlockPatch error: " + ex.Message);
		}
	}
}
