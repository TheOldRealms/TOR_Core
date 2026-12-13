using System;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Makes the player's mousewheel weapon-cycle (ScrollUp/ScrollDown)
/// understand dual-wield pairs: scrolling cycles through DW-eligible
/// pair combinations rather than treating each slot in isolation.
///
/// Problem: vanilla <c>WieldNextWeapon</c> cycles linearly through
/// the four weapon slots and picks the next populated one. For a
/// dual-wielder this breaks the pair state -- scrolling off slot 0
/// moves the main hand to slot 2 but doesn't do anything coherent
/// with the off-hand (slot 1 still has the dagger, now unpaired to
/// the new main-hand weapon). The expected behaviour is to cycle
/// between coherent main+off pairs, not slot-by-slot.
///
/// Why not non-patching: scroll handling is wired into
/// <c>Agent.WieldNextWeapon</c> directly; no model, no event, no
/// InputManager seam that could rewrite the behaviour.
///
/// Scope: prefix returns false (skip vanilla) when
/// <see cref="DualWieldWieldingPatches.ScrollUp"/> /
/// <c>ScrollDown</c> successfully handles the cycle. Only fires
/// for the player; NPCs never scroll-cycle. Returns true (let
/// vanilla run) if the agent isn't actively holding anything.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(Agent), "WieldNextWeapon")]
public static class DualWieldScrollPatch
{
	[HarmonyPrefix]
	public static bool Prefix(Agent __instance, Agent.HandIndex weaponIndex)
	{
		try
		{
			if (!DualWieldWieldingPatches.OwnsPlayerWield(__instance, out var behavior))
			{
				return true;
			}
			EquipmentIndex primaryWieldedItemIndex = __instance.GetPrimaryWieldedItemIndex();
			if ((int)primaryWieldedItemIndex == -1)
			{
				return true;
			}
			return !(((int)weaponIndex == 0) ? DualWieldWieldingPatches.ScrollUp(__instance, behavior, primaryWieldedItemIndex) : DualWieldWieldingPatches.ScrollDown(__instance, behavior, primaryWieldedItemIndex));
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] scroll failed: " + ex.Message);
			return true;
		}
	}
}
