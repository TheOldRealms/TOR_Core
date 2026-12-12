using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.Items;

namespace TOR_Core.Extensions
{
    public static class ItemObjectExtensions
    {
        private static ItemTrait GetItemTraitByStringId(string itemTraitStringId)
        {
            return ItemTraitManager.Instance.GetItemTraitByStringId(itemTraitStringId);
        }

        public static bool IsMeleeWeapon(this ItemObject item)
        {
            return item.ItemType == ItemObject.ItemTypeEnum.OneHandedWeapon ||
                item.ItemType == ItemObject.ItemTypeEnum.TwoHandedWeapon ||
                item.ItemType == ItemObject.ItemTypeEnum.Polearm;
        }

        public static bool IsWeapon(this ItemObject item)
        {
            var itemType = item.ItemType;
            var result = itemType == ItemObject.ItemTypeEnum.OneHandedWeapon ||
                     itemType == ItemObject.ItemTypeEnum.TwoHandedWeapon ||
                     itemType == ItemObject.ItemTypeEnum.Thrown ||
                     itemType == ItemObject.ItemTypeEnum.Bow ||
                     itemType == ItemObject.ItemTypeEnum.Crossbow ||
                     itemType == ItemObject.ItemTypeEnum.Polearm ||
                     itemType == ItemObject.ItemTypeEnum.Musket ||
                     itemType == ItemObject.ItemTypeEnum.Pistol ||
                     itemType == ItemObject.ItemTypeEnum.Sling;
            return result;
        }

        public static bool IsArmor(this ItemObject item)
        {
            var itemType = item.ItemType;
            var result = itemType == ItemObject.ItemTypeEnum.BodyArmor ||
                     itemType == ItemObject.ItemTypeEnum.Cape ||
                     itemType == ItemObject.ItemTypeEnum.ChestArmor ||
                     itemType == ItemObject.ItemTypeEnum.HandArmor ||
                     itemType == ItemObject.ItemTypeEnum.HeadArmor ||
                     itemType == ItemObject.ItemTypeEnum.LegArmor;
            return result;
        }

        public static bool IsShield(this ItemObject item)
        {
            var itemType = item.ItemType;
            var result = itemType == ItemObject.ItemTypeEnum.Shield;
            return result;
        }

        public static bool IsBannerItem(this ItemObject item)
        {
            return item?.HasWeaponComponent == true &&
                   item.PrimaryWeapon != null &&
                   item.PrimaryWeapon.WeaponClass == WeaponClass.Banner;
        }

        public static bool IsEnchantable(this ItemObject item)
        {
            if (item.StringId == "tor_dw_weapon_gun_drakegun" || item.StringId == "tor_dw_weapon_gun_trollhammer")
                return false;

            return (item.HasArmorComponent || item.HasWeaponComponent) && !item.IsMagicalItem();
        }

        public static bool IsInventoryUsable(this ItemObject item)
        {
            if (item == null) return false;

            var props = item.GetTorSpecificDataReadOnly();
            if (props?.ItemTraits == null || props.ItemTraits.Count == 0)
                return false;

            foreach (var traitId in props.ItemTraits)
            {
                var trait = GetItemTraitByStringId(traitId);
                if (trait?.OnInventoryUseScript != null &&
                    !string.IsNullOrWhiteSpace(trait.OnInventoryUseScript.InventoryScriptName))
                {
                    return true;
                }
            }

            return false;

        }

        public static List<ItemTrait> GetTraits(this ItemObject item)
        {
            if (item == null) return [];

            var props = item.GetTorSpecificDataReadOnly();
            if (props?.ItemTraits == null || props.ItemTraits.Count == 0) return [];

            var result = new List<ItemTrait>(props.ItemTraits.Count);
            foreach (var traitId in props.ItemTraits)
            {
                var itemTrait = GetItemTraitByStringId(traitId);
                if (itemTrait != null)
                {
                    result.Add(itemTrait);
                }
            }
            return result;
        }

        public static List<ItemTrait> GetTraits(this ItemObject item, Agent agent)
        {
            var result = item.GetTraits();
            var comp = agent.GetComponent<ItemTraitAgentComponent>();
            if (comp != null)
            {
                if (result == null) result = new List<ItemTrait>();
                result.AddRange(comp.GetDynamicTraits(item));
            }

            return result;
        }

        public static ExtendedItemObjectProperties GetTorSpecificDataReadOnly(this ItemObject item)
        {
            return item == null ? null : ExtendedItemObjectManager.GetAdditionalPropertiesReadOnly(item.StringId);
        }
        public static ExtendedItemObjectProperties GetTorSpecificData(this ItemObject item)
        {
            var result = ExtendedItemObjectManager.GetAdditionalProperties(item.StringId);
            if (result == null) result = ExtendedItemObjectProperties.CreateDefault(item.StringId);
            return result;
        }

        public static ExtendedItemObjectProperties GetTorSpecificData(this ItemObject item, Agent agent)
        {
            var result = item.GetTorSpecificData();
            if (result == null) result = ExtendedItemObjectProperties.CreateDefault(item.StringId);
            var comp = agent.GetComponent<ItemTraitAgentComponent>();
            if (comp != null)
            {
                result.ItemTraits.AddRange(comp.GetDynamicTraitIds(item));
            }

            return result;
        }

        public static bool HasAnyTrait(this ItemObject item)
        {
            if (item == null) return false;

            var props = item.GetTorSpecificDataReadOnly();
            return props?.ItemTraits != null && props.ItemTraits.Count > 0;
        }

        /// <summary>
        /// Number of Dawi runes (dw_rune_* and dw_master_rune_* traits) inscribed on the item.
        /// </summary>
        public static int GetDawiRuneCount(this ItemObject item)
        {
            return item.GetTraits().Count(trait => trait.ItemTraitStringId.StartsWith("dw_rune_", StringComparison.Ordinal) ||
                                                   trait.ItemTraitStringId.StartsWith("dw_master_rune_", StringComparison.Ordinal));
        }

        public static bool HasAnyLootTraits(this ItemObject item)
        {
            var traits = item.GetTraits();
            if (!traits.Any()) return false;
            foreach (var trait in traits)
            {
                return trait.ItemTraitStringId.Contains("lesser_loot");
            }

            return false;
        }

        public static bool HasAnyTrait(this ItemObject item, Agent agent)
        {
            if (item == null) return false;

            var props = item.GetTorSpecificDataReadOnly();
            if (props?.ItemTraits != null && props.ItemTraits.Count > 0)
                return true;

            var comp = agent.GetComponent<ItemTraitAgentComponent>();
            return comp != null && comp.HasDynamicTraits(item);
        }

        public static bool IsTorItem(this ItemObject item)
        {
            return item.StringId.StartsWith("tor_");
        }

        public static bool IsMagicalItem(this ItemObject item)
        {
            var info = item.GetTorSpecificDataReadOnly();
            if (info == null) return false;

            return info.DamageProportions.Any(x => x.DamageType != DamageType.Physical) ||
                   (info.ItemTraits != null && info.ItemTraits.Count > 0);
        }

        /// <summary>
        /// True if the item is, or can have, ammo and its id contains "grenade" or is WeaponClass.Boulder
        /// </summary>
        /// <remarks>
        /// Has a usage in the dismemberment system to determine if the body parts need to be flung away from the impact point.
        /// </remarks>
        public static bool IsExplosiveAmmunition(this ItemObject itemObject)
        {
            return itemObject.WeaponComponent?.PrimaryWeapon.WeaponClass == WeaponClass.Boulder || 
                IsAreaAffectingAmmunition(itemObject) && (itemObject.StringId is "tor_dw_weapon_blasting_charges" or
                    "tor_dw_iron_drake_trollhammer_torpedo" || itemObject.StringId.Contains("grenade"));
        }

        /// <summary>
        /// True if the item has a weapon component of IsAmmo and has one of the AffectsArea flags.
        /// </summary>
        /// <remarks>Introduced for the Bullet Proof gunpowder perk to exclude both grenades and flamethrowers as IsExplosiveAmmunition couldn't be adapted without affecting its usage in the dismemberment system and drakegun canisters are cartridge-typed ammos like musket balls.
        /// </remarks>
        public static bool IsAreaAffectingAmmunition(this ItemObject itemObject)
        {
            return IsAmmoItem(itemObject) && itemObject.WeaponComponent.PrimaryWeapon.WeaponFlags.HasAnyFlag(WeaponFlags.AffectsArea | WeaponFlags.AffectsAreaBig);
        }

        //Sly : this should be used by a gunpowder perk but the code is currently missing.
        /// <summary>
        /// True if the the item is a simple projectile shot from a ranged weapon, and has no AffectArea flag.
        /// </summary>
        /// <remarks>Current usage is by TORAgentApplyDamageModel where !weapon.IsEmpty; may need to add IsAmmunitionItem in the future if its usage is expanded to include contexts that can have null items, components, etc...
        /// </remarks>
        public static bool IsSmallArmsAmmunition(this ItemObject itemObject)
        {
            return itemObject.WeaponComponent.PrimaryWeapon.IsSmallArmsAmmunition() && !itemObject.IsAreaAffectingAmmunition();
        }

        private static bool IsSmallArmsAmmunition(this WeaponComponentData weapon)
        {
            bool result = false;
            switch (weapon.WeaponClass)
            {
                case WeaponClass.Arrow:
                case WeaponClass.Bolt:
                case WeaponClass.SlingStone:
                case WeaponClass.Cartridge:
                    result = true;
                    break;
                default:
                    break;
            }
            return result;
        }

        public static bool IsMagicalStaff(this ItemObject itemObject)
        {
            if (itemObject == null) return false;
            return itemObject.WeaponComponent.PrimaryWeapon.IsMeleeWeapon && itemObject.StringId.Contains("staff");
        }

        public static bool IsGunPowderWeapon(this ItemObject itemObject)
        {
            if (itemObject == null) return false;
            if (itemObject.WeaponComponent?.PrimaryWeapon != null)
            {
                return itemObject.WeaponComponent.PrimaryWeapon.IsGunPowderWeapon();
            }

            return false;
        }

        public static bool IsGunPowderWeapon(this WeaponComponentData weapon)
        {
            if (weapon == null || (!weapon.IsRangedWeapon && !weapon.IsAmmo)) return false;
            return weapon.WeaponClass == WeaponClass.Cartridge || weapon.AmmoClass == WeaponClass.Cartridge;
        }

        // ===== Weapon Platform Checks =====
        public static bool IsDrakeGunWeapon(this ItemObject itemObject)
        {
            if (!IsRangedItem(itemObject)) return false;
            return itemObject.StringId.Contains("weapon_gun_drakegun");
        }

        public static bool IsTrollhammerWeapon(this ItemObject itemObject)
        {
            if (!IsRangedItem(itemObject)) return false;
            return itemObject.StringId.Contains("weapon_gun_trollhammer");
        }

        public static bool IsBlunderbussWeapon(this ItemObject itemObject)
        {
            if (!IsRangedItem(itemObject)) return false;
            return itemObject.StringId.Contains("blunderbuss");
        }

        // ===== Ammo Type Checks =====
        public static bool IsDrakeGunCanister(this ItemObject itemObject)
        {
            if (!IsAmmoItem(itemObject)) return false;
            return itemObject.StringId.Contains("canister") || itemObject.StringId.Contains("drakefire");
        }

        public static bool IsTrollhammerTorpedo(this ItemObject itemObject)
        {
            if (!IsAmmoItem(itemObject)) return false;
            return itemObject.StringId.Contains("trollhammer_torpedo");
        }

        public static bool IsScatterShot(this ItemObject itemObject)
        {
            if (!IsAmmoItem(itemObject)) return false;
            return itemObject.StringId.Contains("scatter");
        }

        public static bool IsGrenadeAmmo(this ItemObject itemObject)
        {
            if (!IsAmmoItem(itemObject)) return false;
            return itemObject.StringId.Contains("grenade");
        }

        // ===== Compatibility Group Checks =====
        /// <summary>
        /// Returns true if item is drake gun weapon OR compatible ammo (canister only)
        /// </summary>
        public static bool IsDrakeGunCompatible(this ItemObject itemObject)
        {
            return itemObject.IsDrakeGunWeapon() || itemObject.IsDrakeGunCanister();
        }

        /// <summary>
        /// Returns true if item is trollhammer weapon OR compatible ammo (torpedoes only)
        /// </summary>
        public static bool IsTrollhammerCompatible(this ItemObject itemObject)
        {
            return itemObject.IsTrollhammerWeapon() || itemObject.IsTrollhammerTorpedo();
        }

        /// <summary>
        /// Returns true if item is blunderbuss weapon OR compatible ammo (scatter OR grenade)
        /// </summary>
        public static bool IsBlunderbussCompatible(this ItemObject itemObject)
        {
            return itemObject.IsBlunderbussWeapon() || itemObject.IsScatterShot() || itemObject.IsGrenadeAmmo();
        }

        // ===== Dwarf Shotgun System (Grudge Raker / Dronazgrund) =====
        /// <summary>
        /// Returns true if item is a dwarf shotgun (Grudge Raker or Dronazgrund)
        /// </summary>
        public static bool IsDwarfShotgunWeapon(this ItemObject itemObject)
        {
            if (!IsRangedItem(itemObject)) return false;
            return itemObject.StringId.Contains("grudge_raker") || itemObject.StringId.Contains("dronazgrund");
        }

        /// <summary>
        /// Returns true if item is dwarf buckshot ammo
        /// </summary>
        public static bool IsDwarfBuckshot(this ItemObject itemObject)
        {
            if (!IsAmmoItem(itemObject)) return false;
            return itemObject.StringId.Contains("tor_dw_weapon_ammo_buckshot");
        }

        /// <summary>
        /// Returns true if item is dwarf shotgun weapon OR dwarf buckshot ammo (buckshot ONLY - exclusive ammo)
        /// </summary>
        public static bool IsDwarfShotgunCompatible(this ItemObject itemObject)
        {
            return itemObject.IsDwarfShotgunWeapon() || itemObject.IsDwarfBuckshot();
        }

        // ===== Legacy Method - Kept for backwards compatibility =====
        /// <summary>
        /// Legacy method - returns true for drake gun weapon or canister ammo (flamethrower mode)
        /// </summary>
        public static bool IsFlameThrowerItem(this ItemObject itemObject)
        {
            if (!IsRangedOrAmmoItem(itemObject)) return false;
            return itemObject.IsDrakeGunWeapon() || itemObject.IsDrakeGunCanister();
        }

        public static bool IsRangedOrAmmoItem(this ItemObject itemObject)
        {
            if (itemObject?.WeaponComponent?.PrimaryWeapon == null) return false;

            return itemObject.WeaponComponent.PrimaryWeapon.IsRangedWeapon ||
                   itemObject.WeaponComponent.PrimaryWeapon.IsAmmo;
        }

        /// <summary>
        /// Returns true when an item has a PrimaryWeapon that is Ranged.
        /// </summary>
        public static bool IsRangedItem(this ItemObject itemObject)
        {
            if (itemObject?.WeaponComponent?.PrimaryWeapon == null) return false;

            return itemObject.WeaponComponent.PrimaryWeapon.IsRangedWeapon;
        }
        
        /// <summary>
        /// Returns true when an item has a PrimaryWeapon that is Ammo.
        /// </summary>
        public static bool IsAmmoItem(this ItemObject itemObject)
        {
            if (itemObject?.WeaponComponent?.PrimaryWeapon == null) return false;

            return itemObject.WeaponComponent.PrimaryWeapon.IsAmmo;
        }

        public static void CopyPropertiesFrom(this ItemObject item, ItemObject other)
        {
            AccessTools.Property(typeof(ItemObject), "Culture").SetValue(item, other.Culture);
            AccessTools.Property(typeof(ItemObject), "ItemComponent").SetValue(item, other.ItemComponent);
            AccessTools.Property(typeof(ItemObject), "MultiMeshName").SetValue(item, other.MultiMeshName);
            AccessTools.Property(typeof(ItemObject), "HolsterMeshName").SetValue(item, other.HolsterMeshName);
            AccessTools.Property(typeof(ItemObject), "HolsterWithWeaponMeshName").SetValue(item, other.HolsterWithWeaponMeshName);
            AccessTools.Property(typeof(ItemObject), "ItemHolsters").SetValue(item, other.ItemHolsters);
            AccessTools.Property(typeof(ItemObject), "HolsterPositionShift").SetValue(item, other.HolsterPositionShift);
            AccessTools.Property(typeof(ItemObject), "FlyingMeshName").SetValue(item, other.FlyingMeshName);
            AccessTools.Property(typeof(ItemObject), "BodyName").SetValue(item, other.BodyName);
            AccessTools.Property(typeof(ItemObject), "SkeletonName").SetValue(item, other.SkeletonName);
            AccessTools.Property(typeof(ItemObject), "StaticAnimationName").SetValue(item, other.StaticAnimationName);
            AccessTools.Property(typeof(ItemObject), "HolsterBodyName").SetValue(item, other.HolsterBodyName);
            AccessTools.Property(typeof(ItemObject), "CollisionBodyName").SetValue(item, other.CollisionBodyName);
            AccessTools.Property(typeof(ItemObject), "RecalculateBody").SetValue(item, other.RecalculateBody);
            AccessTools.Property(typeof(ItemObject), "PrefabName").SetValue(item, other.PrefabName);
            AccessTools.Property(typeof(ItemObject), "Name").SetValue(item, other.Name);
            AccessTools.Property(typeof(ItemObject), "ItemFlags").SetValue(item, other.ItemFlags);
            AccessTools.Property(typeof(ItemObject), "Value").SetValue(item, other.Value);
            AccessTools.Property(typeof(ItemObject), "Weight").SetValue(item, other.Weight);
            AccessTools.Property(typeof(ItemObject), "Difficulty").SetValue(item, other.Difficulty);
            AccessTools.Property(typeof(ItemObject), "ArmBandMeshName").SetValue(item, other.ArmBandMeshName);
            AccessTools.Property(typeof(ItemObject), "IsFood").SetValue(item, other.IsFood);
            AccessTools.Property(typeof(ItemObject), "ScaleFactor").SetValue(item, other.ScaleFactor);
            AccessTools.Property(typeof(ItemObject), "WeaponDesign").SetValue(item, other.WeaponDesign);
            item.Type = other.Type;
        }

        public static HideHandType GetHideHandType(this ItemObject item)
        {
            if (item == null) return HideHandType.None;
            var info = item.GetTorSpecificDataReadOnly();
            return info != null ? info.HideHand : HideHandType.None;
        }

        public static string GetForearmMeshName(this ItemObject item)
        {
            if (item == null) return "";
            var info = item.GetTorSpecificDataReadOnly();
            return info != null && !string.IsNullOrEmpty(info.ForearmMesh) ? info.ForearmMesh : "";
        }

        /// <summary>
        /// Left-arm variant of the forearm graft mesh. Used for the
        /// offhand-side slot so the same item can graft a differently
        /// rigged mesh onto the left arm when dual-wielded. Falls back
        /// to empty when the item declares no left variant.
        /// </summary>
        public static string GetForearmMeshLeftName(this ItemObject item)
        {
            if (item == null) return "";
            var info = item.GetTorSpecificDataReadOnly();
            return info != null && !string.IsNullOrEmpty(info.ForearmMeshLeft) ? info.ForearmMeshLeft : "";
        }

        /// <summary>
        /// True for weapon slots the engine treats as the left/offhand
        /// side: slot 1 (vanilla left-hand / shield slot) and slot 4
        /// (banner slot, repurposed by Yotthani's dual-wield reshuffle
        /// in <c>DualWieldNpcBannerSlotPatch</c>). An item whose
        /// <c>HideHand</c> points at Right (the natural mesh-replacement
        /// side) still replaces the LEFT arm when wielded here, so the
        /// hide-side must flip.
        /// </summary>
        private static bool IsOffhandSideSlot(EquipmentIndex i)
        {
            return i == EquipmentIndex.Weapon1 || i == EquipmentIndex.ExtraWeaponSlot;
        }

        /// <summary>
        /// Combines the HideHand side across all four weapon slots with
        /// per-slot awareness: a claw declaring <c>HideHand=Right</c>
        /// hides the right hand in slot 0 and the left hand in slot 1
        /// or 4. Lets the same item serve as either hand's prosthesis
        /// without a separate "left-hand" variant.
        /// </summary>
        public static HideHandType GetCombinedHideHandType(this Equipment equipment)
        {
            if (equipment == null) return HideHandType.None;

            bool hideRight = false;
            bool hideLeft = false;

            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                var element = equipment[i];
                if (element.IsEmpty || element.Item == null) continue;

                AccumulateHideHand(element.Item, IsOffhandSideSlot(i), ref hideRight, ref hideLeft);
            }

            if (hideRight && hideLeft) return HideHandType.Both;
            if (hideRight) return HideHandType.Right;
            if (hideLeft) return HideHandType.Left;
            return HideHandType.None;
        }

        /// <summary>
        /// Mission-equipment overload of <see cref="GetCombinedHideHandType(Equipment)"/>.
        /// </summary>
        public static HideHandType GetCombinedHideHandType(this MissionEquipment equipment)
        {
            if (equipment == null) return HideHandType.None;

            bool hideRight = false;
            bool hideLeft = false;

            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                var element = equipment[i];
                if (element.IsEmpty || element.Item == null) continue;

                AccumulateHideHand(element.Item, IsOffhandSideSlot(i), ref hideRight, ref hideLeft);
            }

            if (hideRight && hideLeft) return HideHandType.Both;
            if (hideRight) return HideHandType.Right;
            if (hideLeft) return HideHandType.Left;
            return HideHandType.None;
        }

        private static void AccumulateHideHand(ItemObject item, bool offhandSide, ref bool hideRight, ref bool hideLeft)
        {
            var mode = item.GetHideHandType();
            if (mode == HideHandType.None) return;

            bool itemHidesRight = mode == HideHandType.Right || mode == HideHandType.Both;
            bool itemHidesLeft = mode == HideHandType.Left || mode == HideHandType.Both;

            if (offhandSide)
            {
                (itemHidesRight, itemHidesLeft) = (itemHidesLeft, itemHidesRight);
            }

            if (itemHidesRight) hideRight = true;
            if (itemHidesLeft) hideLeft = true;
        }

        /// <summary>
        /// True if the item declares <c>GovernedBy=DualWield</c> in
        /// <c>ExtendedItemObjectProperties</c>. Signals that this is
        /// a dual-wield attack weapon: it should pair into an agent's
        /// offhand via <c>DualWieldMissionLogic</c> and later earn
        /// XP toward the DualWield skill instead of its weapon-class
        /// default. Does NOT include defensive-forearm items; they're
        /// not DualWield-governed.
        /// </summary>
        public static bool IsDualWieldItem(this ItemObject item)
        {
            if (item == null) return false;
            var info = item.GetTorSpecificDataReadOnly();
            return info != null && info.GovernedBy == WeaponGovernance.DualWield;
        }
    }
}