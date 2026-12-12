using System.Runtime.CompilerServices;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Classification helpers that answer "is this loadout dual-wield
/// eligible?". Two overloads work on <see cref="Equipment"/> (spawn
/// equipment, pre-mission) and <see cref="MissionEquipment"/>
/// (live, in-mission). The dual-wield shape is: slot 0 is a one-
/// handed melee weapon AND either slot 1 OR slot 4 (Yotthani's
/// banner reshuffle target) also holds a one-handed melee weapon.
/// The <c>allowShield</c> flag lets callers ask the stricter
/// question "and no slot holds a shield".
/// </summary>
public static class DualWieldDetector
{
	private static readonly WeaponClass[] ValidWeaponClasses;

	/// <summary>
	/// Spawn-equipment variant. See the class summary.
	/// </summary>
	public static bool IsDualWieldEquipped(Equipment spawnEquipment, bool allowShield = true)
	{
		if (spawnEquipment == null)
		{
			return false;
		}
		if (!allowShield)
		{
			for (EquipmentIndex val = (EquipmentIndex)0; (int)val < 5; val = (EquipmentIndex)(val + 1))
			{
				EquipmentElement val2 = spawnEquipment[val];
				if (!val2.IsEmpty)
				{
					ItemObject item = val2.Item;
					if (((item != null) ? item.PrimaryWeapon : null) != null && val2.Item.PrimaryWeapon.IsShield)
					{
						return false;
					}
				}
			}
		}
		EquipmentElement element = spawnEquipment[(EquipmentIndex)0];
		EquipmentElement element2 = spawnEquipment[(EquipmentIndex)1];
		EquipmentElement element3 = spawnEquipment[(EquipmentIndex)4];
		if (IsValidOneHandedWeapon(element))
		{
			if (!IsValidOneHandedWeapon(element2))
			{
				return IsValidOneHandedWeapon(element3);
			}
			return true;
		}
		return false;
	}

	/// <summary>
	/// Mission-equipment (live) variant. See the class summary.
	/// </summary>
	public static bool IsDualWieldEquipped(MissionEquipment equipment, bool allowShield = true)
	{
		if (equipment == null)
		{
			return false;
		}
		if (!allowShield)
		{
			for (EquipmentIndex val = (EquipmentIndex)0; (int)val < 5; val = (EquipmentIndex)(val + 1))
			{
				MissionWeapon val2 = equipment[val];
				if (!val2.IsEmpty)
				{
					ItemObject item = val2.Item;
					if (((item != null) ? item.PrimaryWeapon : null) != null && val2.Item.PrimaryWeapon.IsShield)
					{
						return false;
					}
				}
			}
		}
		MissionWeapon weapon = equipment[(EquipmentIndex)0];
		MissionWeapon weapon2 = equipment[(EquipmentIndex)1];
		MissionWeapon weapon3 = equipment[(EquipmentIndex)4];
		if (IsValidOneHandedMissionWeapon(weapon))
		{
			if (!IsValidOneHandedMissionWeapon(weapon2))
			{
				return IsValidOneHandedMissionWeapon(weapon3);
			}
			return true;
		}
		return false;
	}

	/// <summary>
	/// Specifically for the player's on-demand draw path: returns true
	/// iff the player carries at least TWO one-handed melee weapons
	/// across slots 0-3 (the vanilla weapon slots, excludes slot 4
	/// banner). Used by the scroll-wheel cycle + draw-left-as-main
	/// paths to decide whether dual-wield is even an option right now.
	/// </summary>
	public static bool PlayerCanDualWield(MissionEquipment equipment)
	{
		if (equipment == null)
		{
			return false;
		}
		int num = 0;
		for (EquipmentIndex val = (EquipmentIndex)0; (int)val <= 3; val = (EquipmentIndex)(val + 1))
		{
			if (IsValidOneHandedMissionWeapon(equipment[val]))
			{
				num++;
			}
		}
		return num >= 2;
	}

	/// <summary>
	/// True for the human player agent: either controlled locally
	/// (Controller == 2 is player-by-mouse-and-keyboard) or an agent
	/// whose character identity matches <c>Game.Current.PlayerTroop</c>.
	/// Used to gate player-vs-NPC branches that mostly diverge on
	/// what triggers off-hand paired-weapon logic.
	/// </summary>
	public static bool IsPlayer(Agent agent)
	{
		if (agent != null)
		{
			if ((int)agent.Controller != 2)
			{
				if (agent.Character != null && Game.Current != null)
				{
					return agent.Character == Game.Current.PlayerTroop;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	/// <summary>
	/// A "valid one-handed weapon" for DW purposes: non-empty slot,
	/// has a primary weapon component, is NOT a shield, and whose
	/// <see cref="WeaponClass"/> is one of
	/// <see cref="ValidWeaponClasses"/> (OneHandedSword / OneHandedAxe
	/// / Mace / Dagger). Spawn-equipment overload.
	/// </summary>
	private static bool IsValidOneHandedWeapon(EquipmentElement element)
	{
		if (!element.IsEmpty)
		{
			ItemObject item = element.Item;
			if (((item != null) ? item.PrimaryWeapon : null) != null)
			{
				WeaponComponentData primaryWeapon = element.Item.PrimaryWeapon;
				if (primaryWeapon.IsShield)
				{
					return false;
				}
				WeaponClass[] validWeaponClasses = ValidWeaponClasses;
				foreach (WeaponClass val in validWeaponClasses)
				{
					if (primaryWeapon.WeaponClass == val)
					{
						return true;
					}
				}
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Mission-weapon overload of <see cref="IsValidOneHandedWeapon"/>.
	/// Reads the current usage item rather than the primary weapon,
	/// so a weapon whose usage changed at wield time (e.g. polearm
	/// switch) is evaluated by what it IS right now.
	/// </summary>
	private static bool IsValidOneHandedMissionWeapon(MissionWeapon weapon)
	{
		if (weapon.IsEmpty || weapon.CurrentUsageItem == null)
		{
			return false;
		}
		if (weapon.CurrentUsageItem.IsShield)
		{
			return false;
		}
		WeaponClass[] validWeaponClasses = ValidWeaponClasses;
		foreach (WeaponClass val in validWeaponClasses)
		{
			if (weapon.CurrentUsageItem.WeaponClass == val)
			{
				return true;
			}
		}
		return false;
	}

	static DualWieldDetector()
	{
		// The four one-handed melee weapon classes that qualify for dual-wield
		// (non-shield, non-two-handed, non-ranged). Hand-written to replace the
		// ilspycmd-emitted __ldtoken init that doesn't compile.
		ValidWeaponClasses = new WeaponClass[]
		{
			WeaponClass.OneHandedSword,
			WeaponClass.OneHandedAxe,
			WeaponClass.Mace,
			WeaponClass.Dagger
		};
	}
}
