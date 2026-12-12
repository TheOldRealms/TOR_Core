using System;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Lets the player "draw" an off-hand weapon into the main hand by
/// pressing the normal wield key on that slot, swapping the existing
/// main-hand item into the off-hand first.
///
/// Problem: vanilla <c>TryToWieldWeaponInSlot</c> always wields the
/// requested slot to the main hand, overwriting whatever the player
/// was holding. For a DualWield player with slot 0 (sword) +
/// slot 1 (dagger), pressing "wield slot 1" vanilla-side makes them
/// drop the sword to pick up the dagger. The dual-wielder wants the
/// dagger in the main hand AND the sword kept in the off-hand -- a
/// hand-swap, not a replace.
///
/// Why not non-patching: <c>TryToWieldWeaponInSlot</c> is a native
/// method with no wrapper event. The decision about which hand to
/// wield into is made inline and isn't exposed through any model.
///
/// Scope: prefix calls <see cref="DualWieldWieldingPatches.PrepareLeftAsMain"/>
/// to reshuffle wielded slots before vanilla runs. Only fires for
/// the player (<c>OwnsPlayerWield</c>) and not during spawn init
/// (<c>isWieldedOnSpawn</c>), so NPC wielding and the initial spawn
/// equip path are left alone. Try/catch keeps the vanilla call path
/// alive even if the reshuffle throws.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(Agent), "TryToWieldWeaponInSlot")]
public static class DualWieldDrawLeftAsMainPatch
{
	[HarmonyPrefix]
	public static void Prefix(Agent __instance, EquipmentIndex slotIndex, bool isWieldedOnSpawn)
	{
		try
		{
			if (!isWieldedOnSpawn && DualWieldWieldingPatches.OwnsPlayerWield(__instance, out var behavior))
			{
				DualWieldWieldingPatches.PrepareLeftAsMain(__instance, behavior, slotIndex);
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] draw left as main failed: " + ex.Message);
		}
	}
}
