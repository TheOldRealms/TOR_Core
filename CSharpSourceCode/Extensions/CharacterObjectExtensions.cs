using Helpers;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.ObjectSystem;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.CampaignMechanics.CustomResources;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.CharacterDevelopment.CareerSystem.CareerButton;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Utilities;
using static TOR_Core.Utilities.TORConstants;

namespace TOR_Core.Extensions
{
    public static class CharacterObjectExtensions
    {
        public static bool IsTORTemplate(this CharacterObject characterObject)
        {
            return characterObject.StringId.StartsWith("tor_");
        }

        public static bool IsTORTemplate(this BasicCharacterObject characterObject)
        {
            return characterObject.StringId.StartsWith("tor_");
        }

        public static List<string> GetAbilities(this BasicCharacterObject characterObject)
        {
            var list = new List<string>();
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId);
            if (info != null)
            {
                list.AddRange(info.Abilities);
            }
            return list;
        }

        public static List<string> GetAttributes(this BasicCharacterObject characterObject)
        {
            var list = new List<string>();
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId);
            if (info != null)
            {
                list.AddRange(info.CharacterAttributes);
            }
            return list;
        }

        public static int GetAdditionalHealth(this CharacterObject characterObject)
        {
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId);
            if (info != null) return info.AdditionalHealth;

            // promoted
            if (characterObject.OriginalCharacter != null)
            {
                return ExtendedInfoManager.GetCharacterInfoFor(characterObject.OriginalCharacter.StringId)?.AdditionalHealth ?? 0;
            }

            return 0;
        }

        public static bool HasAttribute(this BasicCharacterObject characterObject, string attributeName)
        {
            return characterObject.GetAttributes().Contains(attributeName);
        }

        public static bool IsMonstrous(this BasicCharacterObject characterObject)
        {
            return characterObject != null && characterObject.HasAttribute(CharacterAttributes.MONSTROUS);
        }

        public static bool CanClimbLadders(this BasicCharacterObject characterObject)
        {
            return !characterObject.IsMonstrous();
        }

        public static List<ResistanceTuple> GetDefenseProperties(this BasicCharacterObject characterObject)
        {
            var list = new List<ResistanceTuple>();
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId)?.Resistances;
            if (info != null)
            {
                list.AddRange(info);
            }
            return list;
        }

        public static List<AmplifierTuple> GetAttackProperties(this BasicCharacterObject characterObject)
        {
            var list = new List<AmplifierTuple>();
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId)?.DamageAmplifiers;
            if (info != null)
            {
                list.AddRange(info);
            }
            return list;
        }

        public static List<DamageProportionTuple> GetUnitDamageProportions(this BasicCharacterObject characterObject)
        {
            var list = new List<DamageProportionTuple>();
            var info = ExtendedInfoManager.GetCharacterInfoFor(characterObject.StringId)?.DamageProportions;
            if (info != null)
            {
                list.AddRange(info);
            }
            else
            {
                TORCommon.Log("Couldn't find damage propotions for " + characterObject.Name.ToString(), LogLevel.Warn);
                var defaultProp = new DamageProportionTuple(DamageType.Physical, 1);
                list.Add(defaultProp);
            }
            return list;
        }

        public static bool IsUndead(this CharacterObject characterObject)
        {
            if (characterObject.IsHero)
            {
                return characterObject.HeroObject.IsUndead();
            }
            return characterObject.HasAttribute(CharacterAttributes.UNDEAD);
        }
                
        public static bool IsVampire(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("vampire") || characterObject.Race == FaceGen.GetRaceOrDefault("necrarch");
        }

        public static bool IsNecrarch(this BasicCharacterObject basicCharacterObject)
        {
            return basicCharacterObject.Race == FaceGen.GetRaceOrDefault("necrarch");
        }
        
        public static bool IsDwarf(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("dwarf");
        }

        public static bool IsDwarf(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("dwarf");
        }

        public static bool IsOrc(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("orc");
        }
        public static bool IsGoblin(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("goblin");
        }

        public static bool IsGreenskin(this CharacterObject characterObject)
        {
            return characterObject.IsOrc() || characterObject.IsGoblin();
        }

        public static bool IsTroll(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("troll");
        }
        
        public static bool IsTroll(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("troll");
        }

        public static bool IsMinotaur(this BasicCharacterObject basicCharacterObject)
        {
            return basicCharacterObject.Race == FaceGen.GetRaceOrDefault("minotaur");
        }

        public static bool IsCygor(this BasicCharacterObject basicCharacterObject)
        {
            return basicCharacterObject != null && basicCharacterObject.Race == FaceGen.GetRaceOrDefault("cygor");
        }

        public static bool IsTreeman(this BasicCharacterObject basicCharacterObject)
        {
            return basicCharacterObject.Race == FaceGen.GetRaceOrDefault("large_humanoid_monster");
        }

        public static bool IsLargeTarget(this CharacterObject characterObject)
        {
            return characterObject != null && (characterObject.IsMounted || characterObject.IsMonstrous());
        }

        public static bool IsHuman(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("human") || characterObject.Race == FaceGen.GetRaceOrDefault("marauder") || characterObject.Race == FaceGen.GetRaceOrDefault("bretonnian");
        }

        public static bool IsHuman(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("human") || characterObject.Race == FaceGen.GetRaceOrDefault("marauder") || characterObject.Race == FaceGen.GetRaceOrDefault("bretonnian");
        }

        public static bool IsElf(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("elf");
        }

        public static bool IsElf(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("elf");
        }

        public static bool IsTreeSpirit(this CharacterObject characterObject)
        {
            if (characterObject.IsHero) return characterObject.HeroObject.IsTreeSpirit();
            else return characterObject.HasAttribute(CharacterAttributes.TREE_SPIRIT);
        }

        public static bool IsTreeSpirit(this BasicCharacterObject characterObject)
        {
            return characterObject.HasAttribute(CharacterAttributes.TREE_SPIRIT);
        }

        public static bool IsKnightUnit(this CharacterObject characterObject)
        {
            return !characterObject.IsHero && characterObject.IsMounted && (IsEliteTroop(characterObject) || characterObject.HasAttribute(CharacterAttributes.EMPIRE_KNIGHT) || characterObject.HasAttribute(CharacterAttributes.BRETONNIAN_KNIGHT));
        }

        public static bool IsRunesmith(this CharacterObject characterObject)
        {
            return characterObject.IsHero && characterObject.HasAttribute(CharacterAttributes.RUNESMITH);
        }

        public static bool CanOperateArtillery(this BasicCharacterObject characterObject)
        {
            var attributes = characterObject.GetAttributes();
            return attributes.Contains(CharacterAttributes.CREW_1) ||
                   attributes.Contains(CharacterAttributes.CREW_2) ||
                   attributes.Contains(CharacterAttributes.CREW_3);
        }


        public static bool HasUnitRune(this BasicCharacterObject characterObject)
        {
            var partyExtendedInfo = ExtendedInfoManager.Instance.GetPartyInfoFor(Hero.MainHero.PartyBelongedTo.StringId);
            var attributes = partyExtendedInfo.TroopAttributes.FirstOrDefault(x => x.Key == characterObject.StringId).Value;
            if (attributes == null) return false;
            var runes = RunelordCareerButtonBehavior.GetRuneIds;

            return attributes.Any(x => runes.Contains(x));
        }

        public static bool IsKnightUnit(this BasicCharacterObject characterObject)
        {
            return !characterObject.IsHero && characterObject.IsMounted && IsEliteTroop(characterObject);
        }

        public static bool IsEliteTroop(this CharacterObject characterObject)
        {
            var basicCharacterObject = (BasicCharacterObject)characterObject;
            return IsEliteTroop(basicCharacterObject);
        }
        public static bool IsEliteTroop(this BasicCharacterObject character)
        {
            var cultures = MBObjectManager.Instance.GetObjectTypeList<CultureObject>();
            bool result = false;
            foreach (var culture in cultures)
            {
                var elite = culture.EliteBasicTroop;
                if (elite == character)
                {
                    return true;
                }

                result = IsTroopInUpgradeTree(character, elite);
                if (result)
                    break;
            }
            return result;
        }

        private static bool IsTroopInUpgradeTree(this BasicCharacterObject character, CharacterObject basicCharacter)
        {
            bool result = false;
            if (basicCharacter == character) result = true;
            else if (basicCharacter.UpgradeTargets.Count() > 0)
            {
                foreach (var target in basicCharacter.UpgradeTargets)
                {
                    if (target == character)
                    {
                        result = true;
                        break;
                    }

                    result = IsTroopInUpgradeTree(character, target);

                    if (result)
                    {
                        break;
                    }
                }
            }
            return result;
        }

        public static CultureObject GetCultureObject(this BasicCharacterObject characterObject)
        {
            return (CultureObject)characterObject.Culture;
        }

        public static bool IsBeastman(this CharacterObject characterObject)
        {
            var cultureId = characterObject?.Culture?.StringId;
            return cultureId == TORConstants.Cultures.BEASTMEN
                || cultureId == TORConstants.Cultures.BEASTMEN_BANDIT;
        }

        public static bool IsBeastman(this BasicCharacterObject characterObject)
        {
            var cultureId = characterObject?.Culture?.StringId;
            return cultureId == TORConstants.Cultures.BEASTMEN
                || cultureId == TORConstants.Cultures.BEASTMEN_BANDIT;
        }

        public static bool IsUndead(this BasicCharacterObject characterObject)
        {
            return characterObject.HasAttribute(CharacterAttributes.UNDEAD);
        }

        public static bool IsSkeleton(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("skeleton");
        }

        public static bool IsGhost(this CharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("spirit_host") || characterObject.Race == FaceGen.GetRaceOrDefault("wraith");
        }

        public static bool IsGhost(this BasicCharacterObject basicCharacterObject)
        {
            return basicCharacterObject.Race == FaceGen.GetRaceOrDefault("spirit_host") || basicCharacterObject.Race == FaceGen.GetRaceOrDefault("wraith");
        }

        // ironbreaker troop tree, formerly had the attribute Ironbreaker
        public static bool IsIronbreakerUnit(this BasicCharacterObject characterObject)
        {
            return characterObject?.StringId != null && characterObject.StringId.StartsWith("tor_dw_iron");
        }

        // dawi firearms troops, formerly had the attribute DwarfGun
        public static bool IsDwarfGunUnit(this BasicCharacterObject characterObject)
        {
            return characterObject?.StringId is
                "tor_dw_thunderer"
                or "tor_dw_sharpshooter"
                or "tor_dw_grudge_raker"
                or "tor_dw_irondrake"
                or "tor_dw_irondrake_trollhammer";
        }

        // troops that can be donated to miners guild, formerly had the attribute DwarfMiner
        public static bool IsDwarfMinerUnit(this BasicCharacterObject characterObject)
        {
            return characterObject?.StringId is
                "tor_dw_miner"
                or "tor_dw_prospector";
        }

        // harbinger family, formerly had the attribute NecromancerChampion
        public static bool IsNecromancerChampion(this BasicCharacterObject characterObject)
        {
            return characterObject?.StringId != null && characterObject.StringId.Contains("harbinger");
        }

        public static bool IsVampire(this BasicCharacterObject characterObject)
        {
            return characterObject.Race == FaceGen.GetRaceOrDefault("vampire");
        }

        public static bool IsCultist(this BasicCharacterObject characterObject)
        {
            return characterObject?.Culture?.StringId == TORConstants.Cultures.CHAOS_CULTIST;//Sly : this has been changed from using the race because the cultist race was applied to a bunch of unrelated troops among the undead cultures which lead to misdetection. When this is fixed, this could be switched back to the cultist race if that's more performant/clear.
        }

        public static bool IsChaos(this CharacterObject characterObject)
        {
            var cultureId = characterObject?.Culture?.StringId;
            return cultureId == TORConstants.Cultures.CHAOS || cultureId == TORConstants.Cultures.CHAOS_CULTIST;
        }

        public static bool IsChaos(this BasicCharacterObject characterObject)
        {
            var cultureId = characterObject?.Culture?.StringId;
            return cultureId == TORConstants.Cultures.CHAOS || cultureId == TORConstants.Cultures.CHAOS_CULTIST;
        }

        // Norscans in TOR's world model are the sea_raiders culture — renamed
        // "Norscan Raiders" in tor_cultures.xml, with tor_bandit_norscan_*
        // troops spawned by the norscan_sea_raider_bandit_party template.
        // The tor_chaos_norscan_* troops under chaos_culture are the Chaos
        // warhost variant (IsChaos / IsChaosWarrior territory), not these.
        public static bool IsNorscan(this CharacterObject characterObject)
        {
            return characterObject?.Culture?.StringId == "sea_raiders";
        }

        // Chaos Warriors are the canonical plate-armoured Northmen under
        // chaos_culture whose ids contain "warrior" or "knight":
        // tor_chaos_aspiring_warrior (26), tor_chaos_undivided_warrior (36),
        // tor_chaos_{slaanesh,khorne,nurgle,tzeench}_warrior (36),
        // tor_chaos_undivided_knight (46). Excludes caravan troops, pit
        // fighters, enslaved villagers, cultist militia, darksouls, acolytes
        // and the tor_cult_* cults that share chaos_culture. Major bounties
        // target these.
        public static bool IsChaosWarrior(this CharacterObject characterObject)
        {
            return characterObject.Culture.StringId == TORConstants.Cultures.CHAOS
                   && (characterObject.StringId.Contains("warrior")
                       || characterObject.StringId.Contains("knight"));
        }

        public static bool IsBloodDragon(this BasicCharacterObject characterObject)
        {
            return characterObject.IsVampire() && characterObject.HasAttribute(CharacterAttributes.BLOOD_DRAGON);
        }

        public static bool IsBrassKeepLord(this BasicCharacterObject characterObject)
        {
            return characterObject.HasAttribute(CharacterAttributes.BRASS_KEEP);
        }

        public static bool IsReligiousUnit(this CharacterObject characterObject)
        {
            return ReligionObject.All.Any(x => x.ReligiousTroops.Contains(characterObject));
        }

        public static bool IsReligiousUnit(this BasicCharacterObject characterObject)
        {
            return ReligionObject.All.Any(x => x.ReligiousTroops.Contains(characterObject));
        }

        public static bool UnitBelongsToCult(this CharacterObject characterObject, string cultId)
        {
            var cult = ReligionObject.All.FirstOrDefault(x => x.StringId == cultId);
            return cult != null && cult.ReligiousTroops.Contains(characterObject);
        }
        public static bool UnitBelongsToCult(this BasicCharacterObject characterObject, string cultId)
        {
            var cult = ReligionObject.All.FirstOrDefault(x => x.StringId == cultId);
            return cult != null && cult.ReligiousTroops.Contains(characterObject);
        }

        public static bool IsReligiousEliteUnit(this CharacterObject characterObject)
        {
            return ReligionObject.All.Any(x => x.EliteUnits.Contains(characterObject));
        }

        public static bool IsReligiousEliteUnit(this BasicCharacterObject characterObject)
        {
            return ReligionObject.All.Any(x => x.EliteUnits.Contains(characterObject));
        }

        public static ReligionObject GetReligionForReligiousEliteUnit(this CharacterObject characterObject)
        {
            return ReligionObject.All.FirstOrDefault(x => x.EliteUnits.Contains(characterObject));
        }

        public static ReligionObject GetReligionForReligiousEliteUnit(this BasicCharacterObject characterObject)
        {
            return ReligionObject.All.FirstOrDefault(x => x.EliteUnits.Contains(characterObject));
        }

        public static bool HasCustomResourceUpgradeRequirement(this CharacterObject character)
        {
            var info = ExtendedInfoManager.GetCharacterInfoFor(character.StringId);
            if (info != null)
            {
                return info.ResourceCost != null && info.ResourceCost.UpgradeCost > 0;
            }
            return false;
        }

        public static bool HasCustomResourceUpkeepRequirement(this CharacterObject character)
        {
            var info = ExtendedInfoManager.GetCharacterInfoFor(character.StringId);
            if (info != null)
            {
                return info.ResourceCost != null && info.ResourceCost.UpkeepCost > 0;
            }
            return false;
        }

        public static Tuple<CustomResource, int> GetCustomResourceRequiredForUpgrade(this CharacterObject character, bool belongsToMainParty = false)
        {
            var info = ExtendedInfoManager.GetCharacterInfoFor(character.StringId);
            if (info != null && character.HasCustomResourceUpgradeRequirement())
            {
                var cost = info.ResourceCost.UpgradeCost;

                if (belongsToMainParty)
                {
                    var explainedNumber = new ExplainedNumber(cost);
                    CareerHelper.ApplyBasicCareerPassives(Hero.MainHero, ref explainedNumber, PassiveEffectType.CustomResourceUpgradeCostModifier, true, character);
                    
                    // Waaagh3 and Waaagh4 : Teef upgrade penalty for Greenskins
                    if (Hero.MainHero.Culture.StringId == TORConstants.Cultures.GREENSKIN &&
                        info.ResourceCost.ResourceType == "Teef")//resource type check is redundant because upgrades should be disabled prior to this for other culture troops who would cost a different resource.
                        //Perhaps this would change if goblins had a different currency, but atm not relevant.
                    {
                        if (Hero.MainHero.HasAttribute(CharacterAttributes.WAAAAGH_3))
                            explainedNumber.AddFactor(1.0f);
                        else if (Hero.MainHero.HasAttribute(CharacterAttributes.WAAAAGH_2))
                            explainedNumber.AddFactor(0.5f);
                    }

                    
                    cost = Math.Max((int)explainedNumber.ResultNumber, 1);
                }

                return new Tuple<CustomResource, int>(CustomResourceManager.GetResourceObject(info.ResourceCost.ResourceType), cost);
            }
            return null;
        }

        public static List<TooltipProperty> GetExtendedInfoToolTipText(this CharacterObject character)
        {
            return TORExtendedInfoHelper.GenererateExtendedTroopInfoToolTip(character);
        }

        public static Tuple<CustomResource, int> GetCustomResourceRequiredForUpkeep(this CharacterObject character)
        {
            var info = ExtendedInfoManager.GetCharacterInfoFor(character.StringId);
            if (info != null && character.HasCustomResourceUpkeepRequirement())
            {
                return new Tuple<CustomResource, int>(CustomResourceManager.GetResourceObject(info.ResourceCost.ResourceType), info.ResourceCost.UpkeepCost);
            }
            return null;
        }

        /// <summary>
        /// Access item objects from the equipment of the character
        /// Equipment Indexes can define the Range. Note that horses are not a valid item object to be accessed
        /// </summary>
        public static List<ItemObject> GetCharacterEquipment(this BasicCharacterObject characterObject,
            EquipmentIndex BeginningFrom = EquipmentIndex.Weapon0, EquipmentIndex EndingAt = EquipmentIndex.ArmorItemEndSlot)
        {
            int index = (int)BeginningFrom;
            int end = (int)EndingAt;
            List<ItemObject> CharacterEquipmentItems = new List<ItemObject>();
            for (int i = index; i <= end; i++)
            {
                if (characterObject.Equipment[i].Item != null)
                {
                    CharacterEquipmentItems.Add(characterObject.Equipment[i].Item);
                }
            }
            return CharacterEquipmentItems;
        }

        /// <summary>
        /// Adjusts armour weight for Athletics perk and career passives.
        /// </summary>
        /// <param name="character"></param>
        /// <param name="forHuman">True for the 5 humanoid armour slots. False for mount armour.</param>
        /// <returns></returns>
        public static float GetEffectiveArmorWeight(this CharacterObject character, bool forHuman)
        {
            var effectiveWeight = new ExplainedNumber(character.FirstBattleEquipment.GetTotalWeightOfArmor(forHuman));
            
            PerkHelper.AddPerkBonusForCharacter(DefaultPerks.Athletics.FormFittingArmor, character, true, ref effectiveWeight, BattleEnvironment.Any);

            if (CharacterObject.PlayerCharacter != null && character == CharacterObject.PlayerCharacter)
            {
                CareerHelper.ApplyBasicCareerPassives(character.HeroObject, ref effectiveWeight, PassiveEffectType.EquipmentWeightReduction, true);
            }

            return effectiveWeight.ResultNumber;
        }
    }
}
