using System;
using TOR_Core.BattleMechanics.DualWield;
using TOR_Core.Extensions;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Yotthani's "banner-slot reshuffle": for NPC dual-wielders, moves
/// the slot-1 off-hand weapon into the banner slot (slot 4) and
/// blanks slot 1 before vanilla's spawn pipeline wields anything.
///
/// Problem: vanilla's NPC spawn code reads slot 0 and slot 1 as a
/// "main-hand + shield-or-weapon" pair and wields them together. If
/// slot 1 holds a one-handed weapon (dual-wield intent), the engine's
/// wield-rater keeps un-wielding it because it doesn't satisfy the
/// shield-or-off-hand-item criteria. The NPC ends up single-wielding
/// the slot-0 weapon and never pairs.
///
/// The trick: move the slot-1 weapon into slot 4 (the banner slot,
/// which the engine normally ignores for combat loadouts) so vanilla's
/// spawn sees a single-weapon loadout -- no un-wielding. Then
/// <see cref="DualWieldSpawnPatches"/> + <c>ForceOffHandPairing</c>
/// manually wield slot 4 into the off-hand via
/// <c>SetWieldedItemIndexAsClient</c>.
///
/// Why not non-patching: the spawn-equipment layout is set before any
/// agent event fires. By the time a MissionBehavior could react, the
/// engine has already wielded and un-wielded. Only a prefix on
/// <c>InitializeSpawnEquipment</c> runs early enough.
///
/// Scope: prefix on <c>Agent.InitializeSpawnEquipment</c>. Fires only
/// for NPC humans with DW enabled, skipping the player (whose
/// dual-wield goes through the on-demand draw path). Reshuffles only
/// when slot 4 is empty AND the loadout passes
/// <see cref="DualWieldDetector.IsDualWieldEquipped"/> with
/// <c>allowShield: false</c> (so sword+shield loadouts stay untouched).
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(Agent), "InitializeSpawnEquipment")]
public static class DualWieldNpcBannerSlotPatch
{
	private static int _logged;

	[HarmonyPrefix]
	public static void Prefix(Agent __instance, Equipment spawnEquipment)
	{
		try
		{
			if (spawnEquipment == null || __instance == null || !__instance.IsHuman || !DualWieldSettings.Get().EnableDualWield || (int)__instance.Controller == 2)
			{
				return;
			}
			BasicCharacterObject character = __instance.Character;
			if (character != null && Game.Current != null && character == Game.Current.PlayerTroop)
			{
				return;
			}
			// Note: earlier draft of this patch guarded natural-weapon
			// loadouts (claws) to skip the reshuffle, fearing their unusual
			// item_holsters would native-crash in the banner slot. Removing
			// the guard: observed behaviour showed the opposite problem --
			// without the reshuffle, the engine's NPC wield-rater kept
			// un-wielding the slaangor offhand (see commit log for this
			// change). The slayer-with-two-axes path works precisely because
			// vanilla sees only slot 0 populated after the reshuffle.
			EquipmentElement val = spawnEquipment[(EquipmentIndex)4];
			if (val.IsEmpty && DualWieldDetector.IsDualWieldEquipped(spawnEquipment, allowShield: false))
			{
				EquipmentElement val2 = (spawnEquipment[(EquipmentIndex)4] = spawnEquipment[(EquipmentIndex)1]);
				spawnEquipment[(EquipmentIndex)1] = EquipmentElement.Invalid;
				if (_logged++ < 12)
				{
					TextObject arg = ((character != null) ? character.Name : null);
					ItemObject item = val2.Item;
					string arg2 = ((item != null) ? ((MBObjectBase)item).StringId : null);
					val = spawnEquipment[(EquipmentIndex)0];
					ItemObject item2 = val.Item;
					DualWieldLog.Log($"[Spawn] {arg}: left weapon '{arg2}' -> slot 4 (banner slot), right '{((item2 != null) ? ((MBObjectBase)item2).StringId : null)}'");
				}
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Spawn] banner slot failed: " + ex.Message);
		}
	}
}
