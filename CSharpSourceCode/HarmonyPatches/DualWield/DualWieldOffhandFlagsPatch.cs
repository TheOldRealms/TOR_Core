using System;
using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// At weapon-equip time, rewrites the off-hand weapon's in-memory
/// <c>WeaponStatsData</c> so the engine treats it correctly as a
/// dual-wield off-hand: usage index redirected to <c>tor_dw_offhand</c>,
/// grip rolled to a left-hand friendly angle, and item flags mutated
/// to match a left-attached weapon.
///
/// Problem: the engine computes a weapon's stats + grip from the
/// item's own XML on equip. For a dual-wielded one-hander in the
/// off-hand, vanilla's defaults are wrong on three fronts:
///   - usage set: points at the mainhand usage, so left-swing
///     animations don't resolve
///   - grip roll: the weapon mesh faces "main-hand forward" (0/180 deg
///     depending on the <c>HeldInOffHand</c> flag) instead of the
///     tilted-blade pose a dual-wielder expects
///   - flags: lacks the off-hand attach bits the engine needs to
///     anchor the entity to the left-hand bone correctly
/// Fixing these in XML would break the weapon's main-hand use; the
/// fix has to be conditional on "wielded as off-hand right now".
///
/// A secondary responsibility: for NPCs that are dual-wielding, apply
/// the <c>FreeReinHand</c> flag to the mainhand weapon so the free-
/// rein-on-mount idle fires (a two-handed idle prevents reining; the
/// mainhand needs to look "single-handed" to the mount AI).
///
/// Why not non-patching: <c>WeaponEquipped</c> is the one callback
/// that receives both the slot being equipped and a mutable
/// <c>WeaponStatsData[]</c>. No model, no event, no VM reach that
/// stats bag.
///
/// Scope: prefix on <c>Agent.WeaponEquipped</c>. For the player the
/// off-hand slot is whatever <c>TryGetPlayerLeft</c> returned; for
/// NPCs it's slot 1 (vanilla left) or slot 4 (Yotthani banner
/// reshuffle target). Mainhand-equip calls flow into
/// <c>FreeReinHand</c>; off-hand-equip calls flow into
/// <c>SetLeftUsage</c> + <c>RollLeft</c> + <c>SetLeftFlags</c>.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(Agent), "WeaponEquipped")]
public static class DualWieldOffhandFlagsPatch
{
	private const uint OffHandBits = 524544u;

	private const uint AttachMask = 768u;

	private static int _logged;

	private static int _loggedRein;

	private static int _dwOffhandUsage = -2;

	private const float EdgeLeadRoll = 50f;

	private const float EdgeLeadRollBackwards = -40f;

	[HarmonyPrefix]
	public static void Prefix(Agent __instance, EquipmentIndex equipmentSlot, WeaponStatsData[] weaponStatsData)
	{
		try
		{
			if (weaponStatsData == null || weaponStatsData.Length == 0)
			{
				return;
			}
			if (DualWieldWieldingPatches.TryGetPlayerLeft(__instance, out var left))
			{
				if (equipmentSlot != left)
				{
					if ((int)left != -1)
					{
						FreeReinHand(__instance, equipmentSlot, weaponStatsData);
					}
					return;
				}
				MissionWeapon val = __instance.Equipment[equipmentSlot];
				ItemObject item = val.Item;
				if (item != null)
				{
					SetLeftUsage(weaponStatsData);
					float num = RollLeft(weaponStatsData, item);
					SetLeftFlags(weaponStatsData);
					DualWieldLog.Log($"[OffhandFlags] player left hand: slot {equipmentSlot + 1} '{((MBObjectBase)item).StringId}' (flags, dw_offhand, roll {num:0} deg)");
				}
			}
			else
			{
				if ((int)equipmentSlot < 0 || (int)equipmentSlot > 4 || __instance == null || !__instance.IsHuman || !DualWieldSettings.Get().EnableDualWield)
				{
					return;
				}
				MissionEquipment equipment = __instance.Equipment;
				if (equipment == null || !DualWieldDetector.IsDualWieldEquipped(equipment, DualWieldDetector.IsPlayer(__instance)))
				{
					return;
				}
				if ((int)equipmentSlot != 0 && (int)equipmentSlot != 1 && (int)equipmentSlot != 4)
				{
					FreeReinHand(__instance, equipmentSlot, weaponStatsData);
					return;
				}
				MissionWeapon val2 = equipment[(EquipmentIndex)0];
				EquipmentIndex val3 = (EquipmentIndex)(DualWieldWieldingPatches.IsOneHandedMeleeWeapon(equipment[(EquipmentIndex)1]) ? 1 : 4);
				MissionWeapon val4 = equipment[val3];
				if (val4.IsEmpty || val4.Item == null)
				{
					return;
				}
				bool flag = !val2.IsEmpty && val2.Item != null && (val2.Item.ItemFlags & (ItemFlags)0x80000) > 0;
				bool flag2 = (val4.Item.ItemFlags & (ItemFlags)0x80000) > 0;
				EquipmentIndex val5 = (EquipmentIndex)((!flag) ? ((int)val3) : 0);
				if (equipmentSlot != val5)
				{
					FreeReinHand(__instance, equipmentSlot, weaponStatsData);
				}
				if (equipmentSlot == val5)
				{
					SetLeftUsage(weaponStatsData);
					ItemObject item2 = (((int)val5 == 0) ? val2.Item : val4.Item);
					float num2 = RollLeft(weaponStatsData, item2);
					if (_logged < 6)
					{
						_logged++;
						ItemObject val6 = (((int)val5 == 0) ? val2.Item : val4.Item);
						DualWieldLog.Log(string.Format("[OffhandFlags] left hand '{0}' (slot {1}) usage -> dw_offhand #{2}, roll {3:0} deg, frame u={4} s={5} o={6}", new object[7]
						{
							((MBObjectBase)val6).StringId,
							(int)val5,
							_dwOffhandUsage,
							num2,
							weaponStatsData[0].WeaponFrame.rotation.u,
							weaponStatsData[0].WeaponFrame.rotation.s,
							weaponStatsData[0].WeaponFrame.origin
						}));
					}
				}
				if (equipmentSlot == val3 && !(flag | flag2))
				{
					SetLeftFlags(weaponStatsData);
					if (DualWieldLog.Unlimited || __instance.IsMainAgent)
					{
						DualWieldLog.Log($"[OffhandFlags] {__instance.Name}: slot {(int)val3} '{((MBObjectBase)val4.Item).StringId}' equipped with off-hand flags (native copy only)");
					}
				}
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[OffhandFlags] failed: " + ex.Message);
		}
	}

	/// <summary>
	/// Sets the "free rein hand" flag (bit 0x200000) on a mainhand
	/// weapon's stats, which switches the mount-idle anim to the one-
	/// handed variant. Needed because a dual-wielding NPC's mainhand
	/// reads as two-handed to the native mount AI by default -- without
	/// this flag the agent can't rein the horse while holding a 1h.
	/// Gated on the <c>FreeReinHand</c> setting and only applied if
	/// the slot actually holds a 1h melee weapon.
	/// </summary>
	private static void FreeReinHand(Agent agent, EquipmentIndex slot, WeaponStatsData[] data)
	{
		if (DualWieldSettings.Get().FreeReinHand && DualWieldWieldingPatches.IsOneHandedMeleeWeapon(agent.Equipment[slot]))
		{
			for (int i = 0; i < data.Length; i++)
			{
				data[i].WeaponFlags |= 2097152uL;
			}
			if (_loggedRein < 6 || agent.IsMainAgent)
			{
				_loggedRein++;
				string name = agent.Name;
				object arg = slot + 1;
				MissionWeapon val = agent.Equipment[slot];
				ItemObject item = val.Item;
				DualWieldLog.Log($"[OffhandFlags] {name}: slot {arg} '{((item != null) ? ((MBObjectBase)item).StringId : null)}' right hand - left hand off the reins (TwoHandIdleOnMount, native copy only)");
			}
		}
	}

	/// <summary>
	/// Redirects an off-hand weapon's <c>ItemUsageIndex</c> to the
	/// <c>tor_dw_offhand</c> usage set so the engine picks left-stance
	/// animations and the tor_dw_offhand root-set is honoured by the
	/// mainhand's XSLT-injected defend variants. Resolves the usage
	/// index lazily once per session (cached).
	/// </summary>
	private static void SetLeftUsage(WeaponStatsData[] data)
	{
		if (_dwOffhandUsage == -2)
		{
			_dwOffhandUsage = MBItem.GetItemUsageIndex("tor_dw_offhand");
		}
		if (_dwOffhandUsage >= 0)
		{
			for (int i = 0; i < data.Length; i++)
			{
				data[i].ItemUsageIndex = _dwOffhandUsage;
			}
		}
	}

	/// <summary>
	/// Rotates the off-hand weapon's grip frame so a mesh designed
	/// for the right hand sits correctly in the left hand. Base roll
	/// is 180 deg for items flagged <c>HeldInOffHand</c> (grip already
	/// natural), 270 deg otherwise. User setting
	/// <c>OffhandWeaponRoll</c> adjusts this. An extra +50 (or -40
	/// for edge-lead swings, flag 0x200000000) tilts the blade so it
	/// leads cleanly on the arc. For edge-lead cases also flips the
	/// hand orientation via <see cref="TurnedInHand"/>. Returns the
	/// final applied roll in degrees for logging.
	/// </summary>
	private static float RollLeft(WeaponStatsData[] data, ItemObject item)
	{
		float num = (((item.ItemFlags & (ItemFlags)0x80000) != 0) ? 180f : 270f);
		try
		{
			num += DualWieldSettings.Get().OffhandWeaponRoll;
		}
		catch
		{
		}
		float result = (num + 50f) % 360f;
		for (int i = 0; i < data.Length; i++)
		{
			bool flag = (data[i].WeaponFlags & 0x200000000uL) != 0;
			float num2 = (flag ? (num + -40f) : (num + 50f)) % 360f;
			if (num2 < 0f)
			{
				num2 += 360f;
			}
			MatrixFrame val = data[i].WeaponFrame;
			if (num2 != 0f)
			{
				val.rotation.RotateAboutUp(num2 * ((float)Math.PI / 180f));
			}
			if (flag)
			{
				val = TurnedInHand(val);
			}
			data[i].WeaponFrame = val;
		}
		return result;
	}

	/// <summary>
	/// Mirrors a <see cref="MatrixFrame"/> across the y/z plane, so a
	/// right-hand-oriented weapon reads correctly when held in the
	/// left hand. Negates y and z components of each basis vector.
	/// Used by <see cref="RollLeft"/> for edge-lead swings.
	/// </summary>
	private static MatrixFrame TurnedInHand(MatrixFrame f)
	{
		f.rotation.s = new Vec3(f.rotation.s.x, 0f - f.rotation.s.y, 0f - f.rotation.s.z, -1f);
		f.rotation.f = new Vec3(f.rotation.f.x, 0f - f.rotation.f.y, 0f - f.rotation.f.z, -1f);
		f.rotation.u = new Vec3(f.rotation.u.x, 0f - f.rotation.u.y, 0f - f.rotation.u.z, -1f);
		f.origin = new Vec3(f.origin.x, 0f - f.origin.y, 0f - f.origin.z, -1f);
		return f;
	}

	/// <summary>
	/// Clears the two "attach bone" bits (<c>AttachMask = 0x300</c>)
	/// and sets the off-hand attach bits (<c>OffHandBits = 0x80100</c>)
	/// on the weapon's properties. Tells the engine to anchor this
	/// weapon entity to the left-hand bone.
	/// </summary>
	private static void SetLeftFlags(WeaponStatsData[] data)
	{
		for (int i = 0; i < data.Length; i++)
		{
			data[i].Properties = (data[i].Properties & 0xFFFFFCFFu) | 0x80100;
		}
	}
}
