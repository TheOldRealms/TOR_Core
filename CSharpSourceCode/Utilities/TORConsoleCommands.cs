using Helpers;
using SandBox.View.Map;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.LinQuick;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.Reinforcements;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TOR_Core.CampaignMechanics.Ambush;
using TOR_Core.Missions.AmbushMission;
using TOR_Core.CampaignMechanics.Crafting;
using TOR_Core.CampaignMechanics.CustomResources;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.CampaignMechanics.SettlementPOIs;
using TOR_Core.CampaignMechanics.UniqueSpawns;
using TaleWorlds.CampaignSystem.Issues;
using TOR_Core.CampaignMechanics.WitchHunter;
using TOR_Core.CampaignMechanics.WitchHunter.Bounties;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Ink;
using TOR_Core.Items;
using TOR_Core.Missions;
using TOR_Core.Quests;
using static TOR_Core.Utilities.TORConstants;
using FaceGen = TaleWorlds.Core.FaceGen;

namespace TOR_Core.Utilities
{
    public class TORConsoleCommands
    {
        private static List<string> torSpellNames = AbilityFactory.GetAllSpellNamesAsList();

        [CommandLineFunctionality.CommandLineArgumentFunction("whereAreAICompanions", "tor")]
        public static string ShowCompanionPosition(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (CampaignCheats.CheckHelp(arguments))
            {
                string helpInfo = "Will attempt to find and describe the state of every AI companion. Expect a delay as it iterates through every hero and lordParty.";
                return helpInfo;
            }

            string result = "";

            //Witch Hunter quest givers and town magic trainers are Special, but they also are Supporters of a clan leader whereas AICompanions aren't
            var aiCompanions = Hero.FindAll(x => x.IsSpecial && x.SupporterOf == null);
            //a companion only has the AICompanion attribute if they are still alive, the dictionary entry is removed on death
            var aliveAiCompanions = aiCompanions.Where(x => x.IsAICompanion());
            result = result.Add("Alive companions : " + aliveAiCompanions.Count().ToString());
            foreach (var companion in aliveAiCompanions)
            {
                var partResult = "";
                partResult = partResult.Add(companion.Name.ToString() + "'s state is " + companion.HeroState.ToString() + ".", false);
                if (companion.HeroDeveloper == null)
                {
                    partResult = partResult.Add(" HeroDev is null.", false);
                }

                if (companion.CurrentSettlement != null)
                {
                    partResult = partResult.Add(companion.Name.ToString() + " " + " is currently in " + companion.CurrentSettlement);
                    result += partResult;
                    continue;
                }

                if (companion.PartyBelongedTo != null)
                {
                    partResult = partResult.Add(companion.Name.ToString() + " " + " is part of  " + companion.PartyBelongedTo.LeaderHero.Name + " Party" + companion.PartyBelongedTo.GetPosition2D);
                    result += partResult;
                    continue;
                }

                if (companion.CurrentSettlement == null && companion.PartyBelongedTo == null)
                {
                    partResult = partResult.Add(companion.Name.ToString() + " " + " is nowhere to be found.");
                    result += partResult;
                    continue;
                }
            }

            var deadAiCompanions = aiCompanions.Where(x => !aliveAiCompanions.Contains(x));

            //unsure how to set up lambas in a single line to put it into an enumerable
            //var partiesForDeads = MobileParty.AllLordParties.Where(x => x.GetMemberHeroes().Exists(y => y.)
            //if i'm checking all of these anyways, would it be worthwhile to create a tuple so that each hero can have a list of parties they are part of in case there are multiple, then I can use the tuple after to read out the parties that are in when printing? Do I expect to have multiple parties that a single hero is supposed to be in?
            List<MobileParty> lordParties = new();
            foreach (var lordParty in MobileParty.AllLordParties)
            {
                foreach (var deadHero in deadAiCompanions)
                {
                    if (lordParty.MemberRoster.Contains(deadHero.CharacterObject))
                    {
                        lordParties.Add(lordParty);
                    }
                }
            }

            result = result.Add("");
            result = result.Add("Dead special heroes : " + deadAiCompanions.Count().ToString());
            result = result.Add("Parties containing a dead specHero : " + lordParties.Count().ToString());

            foreach (var deadCompanion in deadAiCompanions)
            {
                string deadCompanionStates = "\n";
                deadCompanionStates = deadCompanionStates.Add(deadCompanion.Name.ToString() + "'s state is " + deadCompanion.HeroState.ToString() + ".", false);
                var deadHerosParties = lordParties.Where(x => x.MemberRoster.Contains(deadCompanion.CharacterObject));
                foreach (var party in deadHerosParties)
                {
                    if (party.Owner != null)
                    {
                        deadCompanionStates = deadCompanionStates.Add(" Party owned by : " + party.Owner.Name.ToString() + ".", false);
                    }

                    if (party.LeaderHero == null) { deadCompanionStates = deadCompanionStates.Add(" Leader is null.", false); }

                    else { deadCompanionStates = deadCompanionStates.Add(" LeaderHero is " + party.LeaderHero.Name.ToString() + ".", false); }
                }
                result += deadCompanionStates;
            }
            return result;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("set_alliance", "tor")]
        public static string SetAlliance(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            string usage = "tor.set_alliance [Kingdom1] | [Kingdom2]\nCreates an alliance between two kingdoms. Use kingdom StringIds (e.g., 'empire', 'bretonnia').";

            if (CampaignCheats.CheckParameters(strings, 0) || CampaignCheats.CheckParameters(strings, 1) || CampaignCheats.CheckHelp(strings))
                return usage;

            List<string> separatedNames = CampaignCheats.GetSeparatedNames(strings, true);
            if (separatedNames.Count != 2)
                return usage;

            string kingdom_str1 = separatedNames[0].ToLower().Replace(" ", "");
            string kingdom_str2 = separatedNames[1].ToLower().Replace(" ", "");

            Kingdom faction1 = null;
            Kingdom faction2 = null;

            foreach (var kingdom in Campaign.Current.Kingdoms)
            {
                if (kingdom_str1 == kingdom.StringId.ToLower())
                {
                    faction1 = kingdom;
                }
                if (kingdom_str2 == kingdom.StringId.ToLower())
                {
                    faction2 = kingdom;
                }
            }

            if (faction1 == null)
                return "Kingdom not found: " + kingdom_str1 + "\n" + usage;

            if (faction2 == null)
                return "Kingdom not found: " + kingdom_str2 + "\n" + usage;

            if (faction1 == faction2)
                return "Cannot create alliance with self.\n" + usage;

            if (faction1.IsAtWarWith(faction2))
                return "Cannot create alliance - kingdoms are at war. Use tor.declare_peace first.\n";

            if (faction1.IsAllyWith(faction2))
                return faction1.Name + " and " + faction2.Name + " are already allies.\n";

            // Use the clean alliance method that removes native Call to War decisions
            // This is preferred for TOR since we use our own HonorAllianceDecision system
            faction1.SetAlliance(faction2);

            return "Alliance created between " + faction1.Name + " and " + faction2.Name + ".\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("break_alliance", "tor")]
        public static string BreakAlliance(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            string usage = "tor.break_alliance [Kingdom1] | [Kingdom2]\nBreaks an alliance between two kingdoms.";

            if (CampaignCheats.CheckParameters(strings, 0) || CampaignCheats.CheckParameters(strings, 1) || CampaignCheats.CheckHelp(strings))
                return usage;

            List<string> separatedNames = CampaignCheats.GetSeparatedNames(strings, true);
            if (separatedNames.Count != 2)
                return usage;

            string kingdom_str1 = separatedNames[0].ToLower().Replace(" ", "");
            string kingdom_str2 = separatedNames[1].ToLower().Replace(" ", "");

            Kingdom faction1 = null;
            Kingdom faction2 = null;

            foreach (var kingdom in Campaign.Current.Kingdoms)
            {
                if (kingdom_str1 == kingdom.StringId.ToLower())
                {
                    faction1 = kingdom;
                }
                if (kingdom_str2 == kingdom.StringId.ToLower())
                {
                    faction2 = kingdom;
                }
            }

            if (faction1 == null)
                return "Kingdom not found: " + kingdom_str1 + "\n" + usage;

            if (faction2 == null)
                return "Kingdom not found: " + kingdom_str2 + "\n" + usage;

            if (!faction1.IsAllyWith(faction2))
                return faction1.Name + " and " + faction2.Name + " are not allies.\n";

            // Use the IAllianceCampaignBehavior to break the alliance
            var allianceBehavior = Campaign.Current.GetCampaignBehavior<IAllianceCampaignBehavior>();
            if (allianceBehavior != null)
            {
                allianceBehavior.EndAlliance(faction1, faction2);
                return "Alliance broken between " + faction1.Name + " and " + faction2.Name + ".\n";
            }

            return "Error: Could not find alliance behavior.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("list_kingdoms", "tor")]
        public static string ListKingdoms(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (CampaignCheats.CheckHelp(strings))
                return "Lists all kingdoms with their StringIds for use with alliance/war commands.";

            string result = "Available Kingdoms:\n";
            foreach (var kingdom in Campaign.Current.Kingdoms.OrderBy(k => k.StringId))
            {
                string allies = kingdom.AlliedKingdoms.Count > 0
                    ? " [Allies: " + string.Join(", ", kingdom.AlliedKingdoms.Select(a => a.StringId)) + "]"
                    : "";
                result += $"  {kingdom.StringId} - {kingdom.Name}{allies}\n";
            }
            return result;
        }

        /// <summary>
        /// Blueprints are campaign-wide, so there is no hero to add one to - the old
        /// "[Hero Name] | [TraitId]" form is gone. The learned event still carries a hero,
        /// but nothing reads it, so this reports the main hero as the learner.
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("add_enchantment_blueprint", "tor")]
        public static string AddEnchantmentBlueprint(List<string> arguments)
        {
            if (Campaign.Current == null) return "Function only available when playing in campaign mode.";

            string usage = "tor.add_enchantment_blueprint [TraitId]\n" +
                           "Blueprints are known campaign-wide, so no hero is named.";

            if (CampaignCheats.CheckHelp(arguments)) return usage;

            // Trait ids never contain spaces, so anything past the first token is a mistake -
            // most likely the retired "[Hero Name] | [TraitId]" form.
            if (arguments.Count != 1) return usage;

            var trait = arguments[0].Trim();
            if (string.IsNullOrEmpty(trait)) return usage;

            var obj = ItemTrait.All.FirstOrDefault(x => x.ItemTraitStringId == trait);
            if (obj == null)
            {
                return ("There exists no trait with the id " + trait);
            }

            if (!EnchantmentBlueprints.Learn(trait))
            {
                return "Blueprint " + trait + " is already known.";
            }

            return "Blueprint added: " + trait;
        }

        /// <summary>
        /// Reports what the party knows and, for anything it cannot currently enchant with,
        /// why. Blueprint knowledge is campaign-wide and permanent, so the only interesting
        /// question left is whether the crafting-time requirements are met.
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("check_enchantment_blueprints", "tor")]
        public static string CheckEnchantmentBlueprints(List<string> arguments)
        {
            if (Campaign.Current == null) return "Function only available when playing in campaign mode.";

            var store = EnchantmentBlueprintBehavior.Instance;
            if (store == null) return "EnchantmentBlueprintBehavior is not registered.";

            var known = EnchantmentBlueprints.GetKnown().OrderBy(x => x).ToList();
            if (known.Count == 0) return "No enchantment blueprints known.";

            var requirements = EnchantmentHelper.GetBlueprintRequirements();
            var craftable = new List<string>();
            var blocked = new List<string>();

            foreach (var blueprintId in known)
            {
                var unmet = requirements.TryGetValue(blueprintId, out var requirement)
                    ? EnchantmentHelper.GetUnmetRequirement(blueprintId, requirement)
                    : null;

                if (unmet == null) craftable.Add(blueprintId);
                else blocked.Add(blueprintId + " - " + unmet);
            }

            var result = $"known: {known.Count} (craftable now: {craftable.Count}, blocked: {blocked.Count})";

            if (craftable.Count > 0) result += "\n  craftable:\n    " + string.Join("\n    ", craftable);
            if (blocked.Count > 0) result += "\n  known but not craftable right now:\n    " + string.Join("\n    ", blocked);

            return result;
        }

        /// <summary>Prints every error in the enchantment blueprint nodes of tor_itemtraits.xml.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("check_blueprint_xml", "tor")]
        public static string CheckBlueprintXml(List<string> arguments)
        {
            if (Campaign.Current == null) return "Function only available when playing in campaign mode.";

            var errors = EnchantmentBlueprintBehavior.CheckBlueprintXml();
            if (errors.Count == 0) return "0 errors";

            return $"{errors.Count} errors:\n" + string.Join("\n", errors.Select(error => error.ToMessage()));
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("list_spells", "tor")]
        public static string ListSpells(List<string> argumentNames) =>
            AggregateOutput("Available spells are:", torSpellNames);

        [CommandLineFunctionality.CommandLineArgumentFunction("list_player_spells", "tor")]
        public static string ListPlayerSpells(List<string> argumentNames) =>
            !CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)
                ? CampaignCheats.ErrorType
                : AggregateOutput("Player got these spells:", Hero.MainHero.GetExtendedInfo().AllAbilities);

        [CommandLineFunctionality.CommandLineArgumentFunction("add_spells_to_player", "tor")]
        public static string AddSpells(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            var matchedArguments = new List<string>();
            var newSpells = new List<string>();
            var knownSpells = new List<string>();

            foreach (var argument in arguments)
                foreach (var torSpell in torSpellNames)
                    if (string.Equals(torSpell, argument, StringComparison.CurrentCultureIgnoreCase))
                    {
                        matchedArguments.Add(torSpell);

                        if (Hero.MainHero.HasAbility(torSpell))
                            knownSpells.Add(torSpell);
                        else
                        {
                            Hero.MainHero.AddAbility(torSpell);
                            newSpells.Add(torSpell);
                        }
                    }

            if (newSpells.Count > 0)
                MakePlayerSpellCaster(null);

            return FormatAddedSpellsOutput(matchedArguments, knownSpells, newSpells);
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_random_spellcasters", "tor")]
        public static string AddRandomSpellcasters(List<string> arguments)
        {
            var companionTemplates = MBObjectManager.Instance.GetObjectTypeList<CharacterObject>()
                .Where(character => character.IsTemplate && character.Occupation == Occupation.Wanderer)
                .ToList();

            for (var i = 0; i < 5; i++)
            {
                var hero = HeroCreator.CreateSpecialHero(
                    companionTemplates.GetRandomElementInefficiently(),
                    MobileParty.MainParty.CurrentSettlement,
                    null,
                    null,
                    40);

                AddCompanionAction.Apply(Clan.PlayerClan, hero);
                AddHeroToPartyAction.Apply(hero, MobileParty.MainParty);

                hero.AddAttribute(CharacterAttributes.SPELLCASTER);
                hero.AddAttribute(CharacterAttributes.ABILITY_USER);
                hero.SetSpellCastingLevel(TOR_Core.AbilitySystem.Spells.SpellCastingLevel.Master);

                foreach (var spellId in torSpellNames)
                {
                    hero.AddAbility(spellId);
                }

                var heroInfo = hero.GetExtendedInfo();
                heroInfo.AddCustomResource(
                    "WindsOfMagic",
                    500f - heroInfo.GetCustomResourceValue("WindsOfMagic"),
                    true);
            }

            return "5 random spellcasters added";
        }

        private static string FormatAddedSpellsOutput(List<string> matchedArguments, List<string> knownSpells,
            List<string> newSpells) =>
            AggregateOutput("Matched spells:", matchedArguments) +
            AggregateOutput("Already known spells in request:", knownSpells) +
            AggregateOutput("Added spells :", newSpells
            );

        [CommandLineFunctionality.CommandLineArgumentFunction("make_player_necromancer", "tor")]
        public static string MakePlayerNecromancer(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (!Hero.MainHero.IsNecromancer())
                Hero.MainHero.AddAttribute(CharacterAttributes.NECROMANCER);

            return MakePlayerSpellCaster(null) + "Player is necromancer now.\n ";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("make_player_spell_caster", "tor")]
        public static string MakePlayerSpellCaster(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (!Hero.MainHero.IsSpellCaster())
                Hero.MainHero.AddAttribute(CharacterAttributes.SPELLCASTER);

            if (!Hero.MainHero.IsAbilityUser())
                Hero.MainHero.AddAttribute(CharacterAttributes.ABILITY_USER);

            return "Player is spell caster now. \n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("damage_agent", "tor")]
        public static string DamageAgent(List<string> arguments)
        {
            if (Campaign.Current != null)
            {
                if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                    return CampaignCheats.ErrorType;
            }

            if (Mission.Current == null)
                return "not in mission";

            Agent target = null;
            int damage;
            if (int.TryParse(arguments[0], out damage))
            {
                target = Mission.Current.MainAgent;
            }
            else
            {
                if (arguments.Count == 2 && int.TryParse(arguments[1], out damage))
                {
                    target = Mission.Current.Agents.FirstOrDefault(x => x.Name == arguments[0]);
                }
            }

            if (target == null) return "Couldn't find agent";
            target.ApplyDamage(damage, target.Position);
            return "Damaged " + target.Name + " with " + damage + "\n";

        }

        [CommandLineFunctionality.CommandLineArgumentFunction("spawn_green_knight", "tor")]
        public static string SpawnGreenKnight(List<string> arguments)
        {

            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            var greenKnightLogic = Mission.Current.GetMissionBehavior<GreenKnightMissionLogic>();
            if (!greenKnightLogic.ScheduleCheatArrival())
                return "arrival is already scheduled or no arrival can be scheduled";

            return "wait 10 seconds";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_blessing", "tor")]
        public static string AddBlessingToPlayer(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            var deityName = arguments[0];
            var religion = ReligionObject.All.FirstOrDefault(x => x.DeityName.ToString().Equals(deityName, StringComparison.OrdinalIgnoreCase));
            if (religion != null)
            {
                if (Hero.MainHero.PartyBelongedTo == null) return "not in a party";
                var blessingText = religion.BlessingEffectName;
                if (blessingText == null) return "blessing description not found";
                Hero.MainHero.PartyBelongedTo.AddBlessingToParty(religion.StringId);

                return string.Format("Player now has the {0}. \n", blessingText);
            }
            else return "No religion with the deity name '" + deityName + "' found. \n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_devotion", "tor")]
        public static string AddDevotionToPlayer(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (CampaignCheats.CheckHelp(arguments))
                return "Usage: tor.add_devotion [DeityName] [Amount]\nAdds the specified amount of devotion to the player for the given religion.\n";

            if (arguments == null || arguments.Count < 2)
                return "Incorrect arguments. Usage: tor.add_devotion [DeityName] [Amount]\n";

            var deityName = arguments[0];
            if (!int.TryParse(arguments[1], out int amount))
                return "Amount must be a valid integer.\n";

            var religion = ReligionObject.All.FirstOrDefault(x => x.DeityName.ToString().Equals(deityName, StringComparison.OrdinalIgnoreCase));
            if (religion == null)
            {
                religion = ReligionObject.All.FirstOrDefault(x => x.StringId.Equals(deityName, StringComparison.OrdinalIgnoreCase));
            }

            if (religion != null)
            {
                Hero.MainHero.AddReligiousInfluence(religion, amount);
                var currentLevel = Hero.MainHero.GetDevotionLevelForReligion(religion);
                return string.Format("Added {0} devotion to {1}. Current devotion level: {2}.\n", amount, religion.DeityName, currentLevel);
            }
            else
            {
                return "No religion with the deity name or id '" + deityName + "' found.\n";
            }
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_career", "tor")]
        public static string AddCareerToPlayer(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (arguments == null || arguments.Count == 0)
                return "Usage: tor.add_career <career_id>. Example: tor.add_career Necrarch\n";

            try
            {
                var careerId = arguments[0];
                var career = TORCareers.All.FirstOrDefault(x => x.StringId == careerId);
                if (career != null)
                {
                    Hero.MainHero.AddCareer(career);
                    return string.Format("Player now has {0} career. \n", career.StringId);
                }
                return "No career with the given argument found. \n";
            }
            catch (Exception ex)
            {
                return "tor.add_career crashed: " + ex.GetType().Name + ": " + ex.Message + "\n";
            }
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("open_ink_story", "tor")]
        public static string OpenInkStory(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (arguments == null || arguments.Count == 0)
            {
                return "Argument cannot be null. Pass in the name of the story to open. \n";
            }

            var storyName = arguments[0];
            var story = InkStoryManager.GetStory(storyName);
            if (story == null) return "No story found with the specified name. \n";
            InkStoryManager.OpenStory(storyName);

            return "Story opened. \n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("reload_ink_stories", "tor")]
        public static string ReloadInkStories(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            InkStoryManager.ReloadStories();

            return "Ink Stories reloaded. \n";
        }
        [CommandLineFunctionality.CommandLineArgumentFunction("orion_status", "tor")]
        public static string OrionStatus(List<string> arguments)
        {
            if (Campaign.Current == null)
            {
                return "campaign is not active.";
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.GetOrionDebugStatus();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("locate_orion", "tor")]
        public static string LocateOrion(List<string> arguments)
        {
            return Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>().GetOrionLocation();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("spawn_orion", "tor")]
        public static string SpawnOrion(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.TestSpawnOrion();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("retreat_orion", "tor")]
        public static string RetreatOrion(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.TestRetreatOrion();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("complete_orion_retreat", "tor")]
        public static string CompleteOrionRetreat(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.TestRetreatCompleteOrion();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("defeat_orion", "tor")]
        public static string DefeatOrion(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.TestDefeatOrion();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("reset_orion", "tor")]
        public static string ResetOrion(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();
            if (uniqueSpawnBehavior == null)
            {
                return "unique spawn behavior is not active.";
            }

            return uniqueSpawnBehavior.TestResetOrion();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("orion_plan", "tor")]
        public static string ForceOrionPlan(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            if (arguments == null || arguments.Count == 0 || CampaignCheats.CheckHelp(arguments))
            {
                return "usage: tor.orion_plan own|deep|raid|siege|hunt";
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();

            return uniqueSpawnBehavior.TestSetOrionPlan(arguments[0]);
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("orion_plan_weights", "tor")]
        public static string OrionPlanWeights(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
            {
                return CampaignCheats.ErrorType;
            }

            var uniqueSpawnBehavior = Campaign.Current.GetCampaignBehavior<OrionCampaignBehavior>();

            return uniqueSpawnBehavior.GetOrionPlanWeightDebug();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("reload_config", "tor")]
        public static string ReloadTorConfig(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            TORConfig.ReadConfig();

            return "TOR config reloaded. \n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("enable_free_race_selection", "tor")]
        public static string EnableFreeRaceSelection(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (arguments == null || arguments.Count == 0)
                return "Password required.\n";

            if (TORConfig.EnableFreeRaceSelection(arguments[0]))
                return "Free race selection enabled for this session.\n";

            return "Incorrect password.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("open_test_mission", "tor")]
        public static string OpenTestMission(List<string> arguments)
        {
            var template = MBObjectManager.Instance.GetObject<PartyTemplateObject>("chaos_cultists");
            TorMissionManager.OpenQuestMission("tor_test_scene_for_stuff", template, 9, null, false);
            return "Scene opened.";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("change_player_race", "tor")]
        public static string ChangeRace(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (arguments == null || arguments.Count == 0)
            {
                return "Argument cannot be null. Pass in the race id. \n";
            }

            var raceId = arguments[0];
            var raceIndex = FaceGen.GetRaceOrDefault(raceId);

            if (raceIndex == -1)
                return "race is not existent";

            Hero.MainHero.CharacterObject.Race = raceIndex;

            return string.Format("Successfully changed player race to {0}.", raceId);
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_player_attribute", "tor")]
        public static string AddPlayerAttribute(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (arguments == null || arguments.Count == 0)
            {
                return "Argument cannot be null. Pass in attribute to add. \n";
            }

            var attribute = arguments[0];
            Hero.MainHero.AddAttribute(attribute);

            return string.Format("Successfully added attribute: {0} to player.", attribute);
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("reload_animation_triggers", "tor")]
        public static string ReloadAnimationTriggers(List<string> arguments)
        {
            AnimationTriggerManager.ReloadAnimationTriggers();

            return string.Format("Successfully reloaded animation triggers");
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("add_custom_resource", "tor")]
        public static string AddCustomResource(List<string> arguments)
        {
            if (arguments.Count != 2) return string.Format("Incorrect arguments. Usage is \"tor.add_custom_resource ResourceName amount\" ");

            string resourceId = arguments[0];
            int amount = 0;
            if (int.TryParse(arguments[1], out amount))
            {
                var resource = CustomResourceManager.GetResourceObject(resourceId);
                if (resource != null)
                {
                    Hero.MainHero.AddCustomResource(resourceId, amount);
                    return string.Format("Successfully added {0} {1} to main hero.", amount.ToString(), resource.Name);
                }
                return string.Format("Custom resource with id {0} not found.", resourceId);
            }

            return string.Format("Incorrect arguments. Usage is \"tor.add_custom_resource ResourceName amount\" ");
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("trigger_fatal_crash", "tor")]
        public static string TriggerFatalCrash(List<string> arguments)
        {
            TORTests.Instance.TriggerCorruptedMemoryStateException();
            return "Should crash before this gets returned.";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("print_map_patch_data", "tor")]
        public static string PrintMapPatchData(List<string> arguments)
        {
            if (Campaign.Current == null) return "Function only available when playing in campaign mode.";

            if (ScreenManager.TopScreen is MapScreen && Campaign.Current.MapSceneWrapper != null)
            {
                var patch = Campaign.Current.MapSceneWrapper.GetMapPatchAtPosition(MobileParty.MainParty.Position);
                return $"Battle scene index at position ({MobileParty.MainParty.Position.ToString()}) is: {patch.sceneIndex}";
            }
            else return "Function only available while on the world map.";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("print_map_position_data", "tor")]
        public static string PrintMapPositionData(List<string> arguments)
        {
            if (CampaignCheats.CheckHelp(arguments))
            {
                return "\nPrints out x, y, z position of the main party on the campaign map, the battle scene index, and possible scene names.\n";
            }

            var campaign = Campaign.Current;
            if (campaign == null) return "\nFunction only available when playing in campaign mode.\n";
            if (!campaign.GameStarted) return "\nFunction only available when a game is started.\n";
            if (campaign.MapSceneWrapper == null) return "\nMap scene wrapper is null.\n";

            string result = "\nCampaign Position Data\n";

            var mainParty = MobileParty.MainParty;
            result = result.Add("Main party position as (x, y, z) : " + mainParty.GetPositionAsVec3().ToString());


            var mapPatch = campaign.MapSceneWrapper.GetMapPatchAtPosition(mainParty.Position);
            result = result.Add("Battle scene index is " + mapPatch.sceneIndex);


            var possibleScenes = GameSceneDataManager.Instance.SingleplayerBattleScenes.WhereQ((SingleplayerBattleSceneData scene) => scene.MapIndices.Contains(mapPatch.sceneIndex)).ToMBList();
            var scenesConcatenated = "";
            possibleScenes.ForEach(x => scenesConcatenated = scenesConcatenated.Add("\n" + x.SceneID, false));
            //scenesConcatenated.TrimEnd([' ', '|']);
            result = result.Add("Battle scenes at position : " + scenesConcatenated);


            return result;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("print_mission_position_data", "tor")]
        public static string PrintMissionPositionData(List<string> arguments)
        {
            if (CampaignCheats.CheckHelp(arguments))
            {
                return "\nPrints out x, y, z position of the main agent (or the camera if dead), and the battle scene name.\n";
            }

            var mission = Mission.Current;
            if (mission == null) return "\nFunction only available when a mission is open.\n";

            string result = "\nMission Position Data\n";

            result = result.Add("Scene name : " + mission.SceneName);


            if (mission.MainAgent?.IsActive() == true) //I think the Z value is the terrain height of the agent at their feet, so I'm leaving the cases split for the moment.
            {
                result = result.Add("Player position as (x, y, z) : " + mission.MainAgent.Position.ToString());
            }
            else //player dead, use camera instead
            {
                var missionScreen = ScreenManager.TopScreen as MissionScreen;
                if (missionScreen == null)
                {
                    result = result.Add("Mission screen null, that's not good.");
                }
                else
                {
                    result = result.Add("Camera position with (x, y, z) : " + missionScreen.CombatCamera.Position.ToString());
                }
            }

            return result;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("list_mission_npcs", "tor")]
        public static string ListMissionNpcs(List<string> arguments)
        {
            if (CampaignCheats.CheckHelp(arguments))
            {
                return "\nLists all NPC agents (name, ids, position, distance) in the current non-combat mission, plus POI residents for the current settlement.\n";
            }

            if (arguments != null && arguments.Count > 0)
            {
                return "\nThis command takes no arguments. Run 'tor.list_mission_npcs help' to see what it does.\n";
            }

            var mission = Mission.Current;
            if (mission == null) return "\nFunction only available when a mission is open.\n";

            if (!mission.IsFriendlyMission ||
                mission.Mode == MissionMode.Battle ||
                mission.Mode == MissionMode.Deployment ||
                mission.Mode == MissionMode.Duel ||
                mission.Mode == MissionMode.Tournament)
            {
                return "\nFunction only available in non-combat missions.\n";
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine();
            sb.AppendLine("Mission NPCs");
            sb.AppendLine($"Scene: {mission.SceneName}");

            var settlement = Settlement.CurrentSettlement;
            var currentLocation = CampaignMission.Current?.Location;
            if (settlement != null)
            {
                sb.AppendLine($"Settlement: {settlement.Name} ({settlement.StringId}) | Location: {currentLocation?.StringId ?? "<none>"}");
            }

            var mainAgent = mission.MainAgent;
            if (mainAgent != null && mainAgent.IsActive())
            {
                var p = mainAgent.Position;
                sb.AppendLine($"Player pos: ({p.x:F2}, {p.y:F2}, {p.z:F2})");
            }

            if (mission.Scene != null)
            {
                var waterLevel = mission.Scene.GetWaterLevel();
                var spawnPoints = mission.Scene.FindEntitiesWithTag("npc_common").ToList();
                sb.AppendLine($"Scene waterZ={waterLevel:F2} | npc_common spawn points: {spawnPoints.Count}");
                foreach (var sp in spawnPoints)
                {
                    var spPos = sp.GlobalPosition;
                    var spDist = mainAgent != null ? $"{mainAgent.Position.Distance(spPos):F1}m" : "n/a";
                    sb.AppendLine($"  spawn '{sp.Name}' pos=({spPos.x:F2}, {spPos.y:F2}, {spPos.z:F2}) dist={spDist}");
                }
            }

            var npcs = mission.Agents
                .Where(a => a != null && a.IsHuman && !a.IsMainAgent)
                .OrderBy(a => mainAgent != null ? mainAgent.Position.Distance(a.Position) : 0f)
                .ToList();

            sb.AppendLine($"NPC agents spawned: {npcs.Count}");
            foreach (var agent in npcs)
            {
                var pos = agent.Position;
                var distStr = "n/a";
                var deltaStr = "";
                if (mainAgent != null)
                {
                    var d = pos - mainAgent.Position;
                    distStr = $"{d.Length:F1}m";
                    deltaStr = $" delta=({d.x:+0.0;-0.0}, {d.y:+0.0;-0.0}, {d.z:+0.0;-0.0})";
                }
                var charObj = agent.Character as CharacterObject;
                var hero = charObj?.HeroObject;
                var idInfo = hero != null
                    ? $"hero={hero.StringId}, tpl={hero.Template?.StringId ?? "<none>"}"
                    : $"char={agent.Character?.StringId ?? "<none>"}";
                var heroLoc = (hero != null && settlement?.LocationComplex != null)
                    ? $" loc={settlement.LocationComplex.GetLocationOfCharacter(hero)?.StringId ?? "<none>"}"
                    : "";
                var navFace = agent.GetCurrentNavigationFaceId();
                sb.AppendLine($"- {agent.Name} [{idInfo}] state={agent.State}{heroLoc} navFace={navFace} pos=({pos.x:F2}, {pos.y:F2}, {pos.z:F2}) dist={distStr}{deltaStr}");
            }

            if (currentLocation != null)
            {
                var locChars = currentLocation.GetCharacterList().ToList();
                sb.AppendLine($"Location '{currentLocation.StringId}' LocationCharacters: {locChars.Count}");
                foreach (var lc in locChars)
                {
                    var h = lc.Character?.HeroObject;
                    var tag = h != null
                        ? $"hero={h.StringId}, tpl={h.Template?.StringId ?? "<none>"}"
                        : $"char={lc.Character?.StringId ?? "<none>"}";
                    sb.AppendLine($"- {lc.Character?.Name} [{tag}] spawnTag={lc.SpecialTargetTag ?? "<none>"}");
                }
            }

            if (settlement != null && Campaign.Current != null)
            {
                var mgr = Campaign.Current.GetCampaignBehavior<SettlementPOIManagerCampaignBehavior>();
                if (mgr != null)
                {
                    var applicablePois = SettlementPOIManagerCampaignBehavior.All
                        .Where(p => p.AppliesTo(settlement))
                        .ToList();
                    if (applicablePois.Count > 0)
                    {
                        sb.AppendLine("Settlement POI residents:");
                        foreach (var poi in applicablePois)
                        {
                            var residents = mgr.GetResidents(settlement, poi.LocationId).ToList();
                            if (residents.Count == 0)
                            {
                                sb.AppendLine($"- [{poi.LocationId}] <no registered residents>");
                                continue;
                            }
                            foreach (var r in residents)
                            {
                                var locOfHero = settlement.LocationComplex?.GetLocationOfCharacter(r)?.StringId ?? "<none>";
                                var inWithoutParty = settlement.HeroesWithoutParty.Contains(r);
                                sb.AppendLine($"- [{poi.LocationId}] {r.Name} (id={r.StringId}, tpl={r.Template?.StringId ?? "<none>"}) state={r.HeroState} inLoc={locOfHero} inHeroesWithoutParty={inWithoutParty} curSettlement={r.CurrentSettlement?.StringId ?? "<none>"} party={r.PartyBelongedTo?.StringId ?? "<none>"}");
                            }
                        }
                    }
                }
            }

            return sb.ToString();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("teleport_to_coordinates", "tor")]
        public static string TeleportToCoordinates(List<string> arguments)
        {
            if (CampaignCheats.CheckHelp(arguments))
            {
                return "\nTeleports MainParty to a pair of coordinates on the campaign map with disregard for terrain.\nArguments are interpreted as floats with a period as the decimal separator.\nEnter as form : x value | y value, eg. 1203.956 | 957.18).\n";
            }
            if (arguments.Count() != 3)
            {
                return "\nIncorrect arguments. Check that there is a space before and after the vertical bar, and that there are only 2 numbers.\n";
            }

            if (float.TryParse(arguments[0], NumberStyles.AllowDecimalPoint, NumberFormatInfo.InvariantInfo, out float x) && float.TryParse(arguments[2], NumberStyles.AllowDecimalPoint, NumberFormatInfo.InvariantInfo, out float y))
            {
                CampaignVec2 coordinates = new(new Vec2(x, y), true);

                MobileParty.MainParty.SetPositionAfterMapChange(coordinates);

                if (GameStateManager.Current.ActiveState is MapState mapState)
                {
                    mapState.Handler.ResetCamera(false, true);
                }
                return "MainParty teleported to : " + x.ToString() + ", " + y.ToString() + ".";
            }
            
            return "Possibly an incorrect separator has broken the parsing for the coordinate value.";
        }
        /* Sly : Finish in a future commit. I want to be able to visualize distances from a position by drawing circles of specific radii.
        [CommandLineFunctionality.CommandLineArgumentFunction("add_circle_to_player_party", "tor")]
        public static string AddCircleToPlayerParty(List<string> arguments)
        {
            if (CampaignCheats.CheckHelp(arguments))
            {
                return "\nDraws a decal around the player party with the radius of choice.\n";
            }

            
            MapScene mapScene = Campaign.Current.MapSceneWrapper as MapScene;
            _markerEntity = GameEntity.CreateEmpty(mapScene.Scene, true);
            _markerEntity.Name = "PartyMeasurementDecal+" + arguments[0];
            _markerDecal = Decal.CreateDecal();
            if (_markerDecal != null && _markerEntity != null)
            {
                Material resource = Material.GetFromResource("decal_city_circle_a");
                _markerDecal.SetMaterial(resource);
                mapScene.Scene.AddDecalInstance(_markerDecal, "editor_set", false);
                _markerEntity.AddComponent(_markerDecal);
            }


            if (_markerEntity == null) CreateVisuals();
            if (_markerEntity != null)
            {
                MatrixFrame frame = new MatrixFrame(Mat3.Identity, PartyVisualManager.Current.GetVisualOfParty(Settlement.Party).GetVisualPosition());
                frame.Scale(new Vec3(32, 32, 1));
                _markerEntity.SetGlobalFrame(frame);
                _markerDecal.SetFactor1Linear(4281663744U);
                _markerEntity.SetVisibilityExcludeParents(shouldShow);
            }
            _isMarkerShown = shouldShow;

            
            return "";
        }
        */

        [CommandLineFunctionality.CommandLineArgumentFunction("spawn_hostile_party", "tor")]
        public static string SpawnHostileParty(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (CampaignCheats.CheckHelp(arguments))
                return "Usage: tor.spawn_hostile_party\nopens a troop selection screen. move troops to spawn a hostile party nearby";

            if (ScreenManager.TopScreen is not MapScreen)
                return "function only available while on the campaign map";

            if (Mission.Current != null ||
                MobileParty.MainParty.MapEvent != null ||
                MobileParty.MainParty.SiegeEvent != null ||
                Campaign.Current.ConversationManager.OneToOneConversationCharacter != null)
            {
                return "end the encounter to use the function";
            }

            OpenHostilePartySpawnScreen();

            return "move troops and press done to spawn a hostile party";
        }

        private static void OpenHostilePartySpawnScreen()
        {
            const int hostilePartyCheatPartySizeLimit = 5000;

            var availableTroopsRoster = GetRosterWithAllGameTroopsForHostilePartyCheat();
            var selectedTroopsRoster = TroopRoster.CreateDummyTroopRoster();

            var partyScreenLogic = new PartyScreenLogic();
            var initializationData = new PartyScreenLogicInitializationData
            {
                LeftOwnerParty = null,
                RightOwnerParty = null,
                LeftMemberRoster = availableTroopsRoster,
                LeftPrisonerRoster = TroopRoster.CreateDummyTroopRoster(),
                RightMemberRoster = selectedTroopsRoster,
                RightPrisonerRoster = TroopRoster.CreateDummyTroopRoster(),
                LeftLeaderHero = null,
                RightLeaderHero = null,
                LeftPartyMembersSizeLimit = availableTroopsRoster.TotalManCount,
                LeftPartyPrisonersSizeLimit = 0,
                RightPartyMembersSizeLimit = hostilePartyCheatPartySizeLimit,
                RightPartyPrisonersSizeLimit = 0,
                LeftPartyName = new TextObject("{=!}Available troops"),
                RightPartyName = new TextObject("{=!}Hostile party"),
                Header = new TextObject("{=!}Spawn Hostile Party"),
                TroopTransferableDelegate = HostilePartySpawnTroopTransferableDelegate,
                PartyPresentationDoneButtonDelegate = SpawnHostilePartyDoneHandler,
                PartyPresentationDoneButtonConditionDelegate = HostilePartySpawnDoneCondition,
                PartyPresentationCancelButtonActivateDelegate = null,
                PartyPresentationCancelButtonDelegate = null,
                PartyScreenClosedDelegate = null,
                DoNotApplyGoldTransactions = true,
                IsDismissMode = false,
                TransferHealthiesGetWoundedsFirst = false,
                IsTroopUpgradesDisabled = true,
                ShowProgressBar = false,
                MemberTransferState = PartyScreenLogic.TransferState.Transferable,
                PrisonerTransferState = PartyScreenLogic.TransferState.NotTransferable,
                AccompanyingTransferState = PartyScreenLogic.TransferState.NotTransferable,
                PartyScreenMode = PartyScreenHelper.PartyScreenMode.TroopsManage
            };

            partyScreenLogic.Initialize(initializationData);

            var partyState = Game.Current.GameStateManager.CreateState<PartyState>();
            partyState.PartyScreenLogic = partyScreenLogic;
            partyState.IsDonating = false;
            partyState.PartyScreenMode = PartyScreenHelper.PartyScreenMode.TroopsManage;

            Game.Current.GameStateManager.PushState(partyState);
        }

        private static TroopRoster GetRosterWithAllGameTroopsForHostilePartyCheat()
        {
            const int hostilePartyCheatTroopStackCount = 500;
            const int hostilePartyCheatHeroStackCount = 1;

            var troopRoster = TroopRoster.CreateDummyTroopRoster();

            var normalTroops = CharacterObject.All
                .Where(character => !character.IsHero)
                .Where(CanUseCharacterInHostilePartyCheat)
                .OrderBy(character => character.Name.ToString());

            foreach (var character in normalTroops)
            {
                troopRoster.AddToCounts(character, hostilePartyCheatTroopStackCount);
            }

            var heroes = Hero.AllAliveHeroes
                .Where(CanUseHeroInHostilePartyCheat)
                .OrderBy(hero => hero.Name.ToString());

            foreach (var hero in heroes)
            {
                troopRoster.AddToCounts(hero.CharacterObject, hostilePartyCheatHeroStackCount);
            }

            return troopRoster;
        }

        private static bool CanUseCharacterInHostilePartyCheat(CharacterObject character)
        {
            if (character == null ||
                character == CharacterObject.PlayerCharacter ||
                character.IsTemplate ||
                !character.StringId.StartsWith("tor", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (character.IsHero)
            {
                return CanUseHeroInHostilePartyCheat(character.HeroObject);
            }

            return true;
        }
        private static bool HasHostilePartyCheatHeroRole(Hero hero)
        {
            if (hero.IsSpellCaster() ||
                hero.HasAttribute(CharacterAttributes.SPELLCASTER) ||
                hero.HasAttribute(CharacterAttributes.RUNESMITH) ||
                hero.HasAttribute(CharacterAttributes.CAN_PLACE_ARTILLERY) ||
                hero.HasAttribute(CharacterAttributes.ENGINEER_COMPANION))
            {
                return true;
            }

            var extendedInfo = hero.GetExtendedInfo();
            if (extendedInfo?.AllAbilities == null)
            {
                return false;
            }

            foreach (var abilityId in extendedInfo.AllAbilities)
            {
                if (torSpellNames.Contains(abilityId))
                {
                    return true;
                }
            }

            return false;
        }
        private static bool CanUseHeroInHostilePartyCheat(Hero hero)
        {
            if (hero == null ||
                hero == Hero.MainHero ||
                !hero.IsAlive ||
                hero.IsPrisoner ||
                hero.CharacterObject == null ||
                hero.CharacterObject.IsTemplate)
            {
                return false;
            }

            if (hero.PartyBelongedTo != null &&
                (hero.PartyBelongedTo.MapEvent != null ||
                 hero.PartyBelongedTo.SiegeEvent != null))
            {
                return false;
            }

            if (!HasHostilePartyCheatHeroRole(hero))
            {
                return false;
            }

            return hero.Age >= Campaign.Current.Models.AgeModel.HeroComesOfAge;
        }

        private static bool HostilePartySpawnTroopTransferableDelegate(
            CharacterObject character,
            PartyScreenLogic.TroopType type,
            PartyScreenLogic.PartyRosterSide side,
            PartyBase leftOwnerParty)
        {
            return type == PartyScreenLogic.TroopType.Member &&
                   CanUseCharacterInHostilePartyCheat(character);
        }

        private static Tuple<bool, TextObject> HostilePartySpawnDoneCondition(
            TroopRoster leftMemberRoster,
            TroopRoster leftPrisonRoster,
            TroopRoster rightMemberRoster,
            TroopRoster rightPrisonRoster,
            int leftPartyMembersSizeLimit,
            int leftPartyPrisonersSizeLimit)
        {
            if (rightMemberRoster.TotalManCount <= 0)
            {
                return new Tuple<bool, TextObject>(false, new TextObject("{=!}pick at least one troop."));
            }

            return new Tuple<bool, TextObject>(true, TextObject.GetEmpty());
        }

        private static bool SpawnHostilePartyDoneHandler(
            TroopRoster leftMemberRoster,
            TroopRoster leftPrisonRoster,
            TroopRoster rightMemberRoster,
            TroopRoster rightPrisonRoster,
            FlattenedTroopRoster takenPrisonerRoster,
            FlattenedTroopRoster releasedPrisonerRoster,
            bool isForced,
            PartyBase leftParty = null,
            PartyBase rightParty = null)
        {
            const string hostilePartyCheatClanId = "forest_bandits";

            var cultistClan = Clan.All.FirstOrDefault(clan => clan.StringId == hostilePartyCheatClanId);
            if (cultistClan == null)
            {
                ShowHostilePartyCheatMessage("hostile party clan not found: " + hostilePartyCheatClanId);
                return false;
            }

            var normalTroopRoster = TroopRoster.CreateDummyTroopRoster();
            var selectedHeroes = new List<Hero>();

            SplitSelectedHostilePartyRoster(rightMemberRoster, normalTroopRoster, selectedHeroes);

            if (normalTroopRoster.TotalManCount == 0 && selectedHeroes.Count == 0)
            {
                ShowHostilePartyCheatMessage("pick at least one troop");
                return false;
            }

            var hostileParty = CreateHostilePartyNearPlayer(cultistClan, normalTroopRoster);

            foreach (var selectedHero in selectedHeroes)
            {
                var sourceParty = selectedHero.PartyBelongedTo;

                if (sourceParty != null &&
                    sourceParty.IsActive &&
                    sourceParty != MobileParty.MainParty &&
                    sourceParty.LeaderHero == selectedHero)
                {
                    DestroyPartyAction.Apply(null, sourceParty);
                }

                AddHeroToPartyAction.Apply(selectedHero, hostileParty, showNotification: false);
            }

            const float hostilePartyCheatMorale = 40f;
            hostileParty.RecentEventsMorale += hostilePartyCheatMorale - hostileParty.Morale;

            hostileParty.SetMoveEngageParty(MobileParty.MainParty, MobileParty.NavigationType.Default);

            ShowHostilePartyCheatMessage("spawned hostile party with " + hostileParty.MemberRoster.TotalManCount + " troops.");

            return true;
        }

        private static void SplitSelectedHostilePartyRoster(
            TroopRoster selectedRoster,
            TroopRoster normalTroopRoster,
            List<Hero> selectedHeroes)
        {
            for (var index = 0; index < selectedRoster.Count; index++)
            {
                var selectedElement = selectedRoster.GetElementCopyAtIndex(index);
                var selectedCharacter = selectedElement.Character;

                if (!CanUseCharacterInHostilePartyCheat(selectedCharacter))
                {
                    continue;
                }

                if (selectedCharacter.IsHero)
                {
                    var selectedHero = selectedCharacter.HeroObject;
                    if (!selectedHeroes.Contains(selectedHero))
                    {
                        selectedHeroes.Add(selectedHero);
                    }

                    continue;
                }

                normalTroopRoster.AddToCounts(
                    selectedCharacter,
                    selectedElement.Number,
                    insertAtFront: false,
                    selectedElement.WoundedNumber,
                    selectedElement.Xp);
            }
        }

        private static MobileParty CreateHostilePartyNearPlayer(Clan cultistClan, TroopRoster normalTroopRoster)
        {
            const float hostilePartyCheatSpawnRadius = 2f;

            var spawnPosition = NavigationHelper.FindReachablePointAroundPosition(
                MobileParty.MainParty.Position,
                MobileParty.NavigationType.Default,
                hostilePartyCheatSpawnRadius);

            var nearestSettlement = SettlementHelper.FindNearestSettlementToMobileParty(
                MobileParty.MainParty,
                MobileParty.NavigationType.Default);

            var hostileParty = BanditPartyComponent.CreateLooterParty(
                "tor_spawned_hostile_party_" + Guid.NewGuid().ToString("N"),
                cultistClan,
                nearestSettlement,
                false,
                null,
                spawnPosition);

            for (var index = 0; index < normalTroopRoster.Count; index++)
            {
                var troopElement = normalTroopRoster.GetElementCopyAtIndex(index);
                hostileParty.MemberRoster.AddToCounts(
                    troopElement.Character,
                    troopElement.Number,
                    insertAtFront: false,
                    troopElement.WoundedNumber,
                    troopElement.Xp);
            }

            return hostileParty;
        }

        private static void ShowHostilePartyCheatMessage(string message)
        {
            MBInformationManager.AddQuickInformation(
                new TextObject("{=!}" + message),
                0,
                null,
                null,
                "");
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("finalize_quest", "tor")]
        public static string FinalizeQuest(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (Campaign.Current == null) return "Function only available when playing in campaign mode.";

            if (arguments.Count == 0)
                return "Please provide a quest ID. Usage: tor.finalize_quest <questId>\n";

            string questId = arguments[0];

            // Only allow specific quests that support this completion method
            var supportedQuests = new[] { "OrcBossQuest1", "OrcBossQuest2", "OrcShamanQuest1", "OrcShamanQuest2", "runelord_quest_1", "runelord_quest_2" };
            if (!supportedQuests.Contains(questId))
                return $"Quest '{questId}' cannot be finalized this way. Supported quests: {string.Join(", ", supportedQuests)}\n";

            // Find the quest by ID
            var quest = Campaign.Current.QuestManager.Quests.FirstOrDefault(q => q.StringId == questId);
            if (quest == null)
                return $"Quest with ID '{questId}' is not active.\n";

            // Complete all tasks by setting progress to max
            foreach (var entry in quest.JournalEntries)
            {
                entry.UpdateCurrentProgress(Int32.MaxValue);
            }

            // The Runelord career quests are finalized by the Runesmith guildmaster dialogue rather than by their own tick.
            if (questId == "runelord_quest_1" || questId == "runelord_quest_2")
                return $"Quest '{questId}' requirements completed! Talk to the Runesmith guildmaster after the next hourly tick to finalize it.\n";

            return $"Quest '{questId}' requirements completed! Quest will finalize on next hourly tick.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("establish_poi", "tor")]
        public static string EstablishPOI(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;
            if (Campaign.Current == null) return "Function only available in campaign mode.\n";

            if (arguments.Count < 2)
                return "Usage: tor.establish_poi <settlementId> <poiLocationId> [sceneName]\n" +
                       "  <settlementId>: e.g. town_ML1 (Middenheim)\n" +
                       "  <poiLocationId>: e.g. tor_empire_engineer_hall\n" +
                       "  [sceneName]: optional, defaults to a POI-known scene when supported\n";

            var settlementId = arguments[0];
            var poiLocationId = arguments[1];
            var sceneName = arguments.Count >= 3 ? arguments[2] : null;

            var s = Settlement.All.FirstOrDefault(x => x.StringId == settlementId);
            if (s == null) return $"Settlement '{settlementId}' not found.\n";

            var poi = SettlementPOIManagerCampaignBehavior.Get(poiLocationId);
            if (poi == null) return $"POI '{poiLocationId}' not found.\n";

            // Known POI → scene defaults, so testers don't have to remember scene asset names.
            if (string.IsNullOrEmpty(sceneName))
            {
                if (poi is EmpireEngineerHallPOI) sceneName = "TOR_engineer_office_002";
                else return $"No default scene for POI '{poiLocationId}'. Pass sceneName.\n";
            }

            var mgr = Campaign.Current.GetCampaignBehavior<SettlementPOIManagerCampaignBehavior>();
            if (mgr == null) return "POI manager unavailable.\n";

            return mgr.EstablishAt(s, poi, sceneName)
                ? $"Established {poiLocationId} at {s.Name} ({settlementId}) with scene '{sceneName}'.\n"
                : $"Failed to establish {poiLocationId} at {settlementId} (Location row missing in complex?).\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("discover_all_pois", "tor")]
        public static string DiscoverAllPOIs(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;
            if (Campaign.Current == null) return "Function only available in campaign mode.\n";

            if (arguments.Count < 1)
                return "Usage: tor.discover_all_pois <settlementId>\n";

            var s = Settlement.All.FirstOrDefault(x => x.StringId == arguments[0]);
            if (s == null) return $"Settlement '{arguments[0]}' not found.\n";

            Campaign.Current.GetCampaignBehavior<SettlementPOIManagerCampaignBehavior>()?.MarkAllApplicableDiscovered(s);
            return $"Marked all applicable POIs at {s.Name} as discovered.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("undiscover_all_pois", "tor")]
        public static string UndiscoverAllPOIs(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;
            if (Campaign.Current == null) return "Function only available in campaign mode.\n";

            if (arguments.Count < 1)
                return "Usage: tor.undiscover_all_pois <settlementId>\n";

            var s = Settlement.All.FirstOrDefault(x => x.StringId == arguments[0]);
            if (s == null) return $"Settlement '{arguments[0]}' not found.\n";

            var mgr = Campaign.Current.GetCampaignBehavior<SettlementPOIManagerCampaignBehavior>();
            if (mgr == null) return "POI manager unavailable.\n";
            foreach (var poi in SettlementPOIManagerCampaignBehavior.All)
                mgr.UnmarkDiscovered(s, poi);
            return $"Unmarked all POIs at {s.Name} as undiscovered.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("wh_bounty_offer_now", "tor")]
        public static string ForceWitchHunterBountyOffer(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments))
                return "Force a Bounty offer onto the inquisitor in the player's current chapterhouse town. Optional arg: template id (any of the minor_* or major_* keys from BountyTemplates). No arg = random Minor.\n";

            var s = Settlement.CurrentSettlement;
            if (s == null) return "Not in a settlement.\n";

            var chapterhouse = s.LocationComplex?.GetLocationWithId("tor_witchhunter_chapterhouse");
            if (chapterhouse == null || chapterhouse.GetSceneCount() == 0) return $"{s.Name} has no Witch Hunter Chapterhouse.\n";

            var inquisitor = s.HeroesWithoutParty.FirstOrDefault(h => h.IsBountyMaster());
            if (inquisitor == null) return $"No inquisitor found at {s.Name}. Try leaving + re-entering the settlement so the POI framework can place one.\n";

            if (inquisitor.Issue != null) return $"Inquisitor {inquisitor.Name} already has an active issue ({inquisitor.Issue.GetType().Name}). Clear it first.\n";

            // Pick a template: arg if valid, random Minor otherwise.
            BountyTemplate template = default;
            if (arguments.Count > 0)
            {
                template = BountyTemplates.Get(arguments[0]);
                if (template.IsEmpty)
                {
                    var all = BountyTemplates.AllMinor().Concat(BountyTemplates.AllMajor()).Select(t => t.Id);
                    return $"Unknown template id '{arguments[0]}'. Options: " + string.Join(", ", all) + "\n";
                }
            }
            else
            {
                template = BountyTemplates.PickRandomMinor();
                if (template.IsEmpty) return "No Minor Bounty templates registered.\n";
            }

            var tier     = template.Tier;
            var count    = MBRandom.RandomInt(template.CountMin,    template.CountMax + 1);
            var gold     = MBRandom.RandomInt(template.GoldMin,     template.GoldMax + 1);
            var prestige = MBRandom.RandomInt(template.PrestigeMin, template.PrestigeMax + 1);

            Campaign.Current.IssueManager.CreateNewIssue(
                new PotentialIssueData(
                    (in PotentialIssueData pid, Hero owner) => new BountyIssue(owner, template.Id, tier, count, gold, prestige),
                    typeof(BountyIssue),
                    IssueBase.IssueFrequency.VeryCommon),
                inquisitor);

            return $"Spawned '{template.Id}' ({tier}) on {inquisitor.Name} at {s.Name}: {count} {template.TargetLabel}, {gold}g + {prestige} prestige.\n";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("wh_force_rank", "tor")]
        public static string ForceWitchHunterRank(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments) || arguments.Count == 0)
                return "Force the player's Inquisition rank. Arg: unknown, known, trusted, or respected. Note: attribute flags are monotonic — downgrading leaves prior flags in place.\n";

            if (!System.Enum.TryParse<InquisitionRank>(arguments[0], ignoreCase: true, out var rank))
                return $"Unknown rank '{arguments[0]}'. Options: unknown, known, trusted, respected.\n";

            var inq = Campaign.Current?.GetCampaignBehavior<WitchHunterInquisitionBehavior>();
            if (inq == null) return "Inquisition behavior not available (no active campaign?).\n";

            inq.DebugSetRank(rank);
            return $"Set Inquisition rank to {inq.Rank}. Counters: minor={inq.MinorCompleted}, major={inq.MajorCompleted}. Minor cap={inq.MinorBountyCap}, major cap={inq.MajorBountyCap}.\n";
        }

        /// <summary>
        /// Debug: dump the nearby-infested-hideout faction set for a chapterhouse
        /// settlement. Clears the day cache first so the operator always sees a
        /// fresh scan. Arg: chapterhouse settlement StringId (e.g. town_ST1).
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("wh_debug_regional", "tor")]
        public static string DumpChapterhouseRegionalAvailability(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments) || arguments.Count == 0)
                return "Dump the nearby-infested-hideout faction set for a chapterhouse. Arg: settlement StringId (e.g. town_ST1).\n";

            var s = Settlement.Find(arguments[0]);
            if (s == null) return $"Settlement '{arguments[0]}' not found.\n";

            ChapterhouseRegionalAvailability.ClearCache();
            var factions = ChapterhouseRegionalAvailability.NearbyInfestedHideoutFactions(s);
            if (factions.Count == 0)
                return $"{s.Name} ({s.StringId}): no infested hideouts in radius.\n";
            return $"{s.Name} ({s.StringId}): {factions.Count} nearby bandit faction(s): {string.Join(", ", factions)}\n";
        }

        /// <summary>
        /// Debug: toggle a chapterhouse's regional-availability result to empty
        /// regardless of actual world state, so the cross-chapterhouse-hint and
        /// gone-quiet dialog flows can be exercised without manipulating live
        /// bandit parties. Second arg: on / off (default on).
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("wh_force_empty_region", "tor")]
        public static string ForceChapterhouseRegionEmpty(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments) || arguments.Count == 0)
                return "Force a chapterhouse's regional pool to be empty regardless of world state. Args: <settlement_id> [on|off]. Default on.\n";

            var s = Settlement.Find(arguments[0]);
            if (s == null) return $"Settlement '{arguments[0]}' not found.\n";

            var toggle = arguments.Count < 2 || !string.Equals(arguments[1], "off", System.StringComparison.OrdinalIgnoreCase);
            ChapterhouseRegionalAvailability.SetForcedEmpty(s.StringId, toggle);
            return $"{s.Name} ({s.StringId}): regional-pool override = {(toggle ? "FORCED EMPTY" : "cleared")}.\n";
        }

        /// <summary>
        /// Debug: dump every condition that gates the Bounties sub-menu's
        /// player lines. Use when the tester reports "selection is empty" —
        /// this prints each gate's result (CanOfferMinor, InqHasMinor,
        /// MinorFailPending, HasAbandonable, regional pool sample, etc.)
        /// so we can see which condition is flipping the line off.
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("wh_debug_bounties_menu", "tor")]
        public static string DumpBountiesMenuState(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments))
                return "Dump every condition that gates the chapterhouse Bounties sub-menu's player lines. No args; operates on CurrentSettlement and OneToOneConversationCharacter.\n";

            WitchHunterChapterhousePOI.DumpBountiesMenuState("cheat");
            return "Dumped bounties-menu condition state to the Say panel.\n";
        }

        /// <summary>
        /// Debug: directly call <see cref="ScoutMasterHideoutService.TryReveal"/>
        /// on a chapterhouse. Bypasses the dialog's rep gate (useful for testing
        /// the reveal flow at Unknown rank or outside the chapterhouse scene).
        /// Still subject to the service's own gold + candidate checks, so the
        /// output reports which gate failed when it does.
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("wh_scout_reveal", "tor")]
        public static string ForceScoutMasterReveal(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (CampaignCheats.CheckHelp(arguments) || arguments.Count == 0)
                return "Force the Scout Master's reveal service at a chapterhouse. Arg: settlement StringId (e.g. town_ST1).\n";

            var s = Settlement.Find(arguments[0]);
            if (s == null) return $"Settlement '{arguments[0]}' not found.\n";

            var pick = ScoutMasterHideoutService.PeekNearest(s);
            if (pick == null) return $"{s.Name}: no revealable hideout in radius.\n";

            var model = Campaign.Current.Models.GetWitchHunterInquisitionModel();
            var price = model.GetScoutMasterRevealPrice(s, pick.Settlement);
            var goldBefore = Hero.MainHero.Gold;
            var scoutingBefore = Hero.MainHero.GetSkillValue(DefaultSkills.Scouting);

            if (!ScoutMasterHideoutService.TryReveal(s, out var revealed))
                return $"{s.Name}: reveal failed. Candidate {pick.Settlement.Name} costs {price}g; player has {goldBefore}g.\n";

            var scoutingAfter = Hero.MainHero.GetSkillValue(DefaultSkills.Scouting);
            return $"{s.Name}: revealed {revealed.Name} ({revealed.StringId}). Cost {price}g; Scouting XP delta = {scoutingAfter - scoutingBefore} (should be 0).\n";
        }

        private static string AggregateOutput(string topicHeader, List<string> matchedSpells) =>
            matchedSpells.Aggregate(
                $"\n{topicHeader}\n",
                (current, spell) =>
                    $"{current}{spell}\n"
            );

        /// <summary>
        /// Debug: force the nearest hostile party to ambush the player.
        /// Smoke-tests the Phase F mission (OpenAmbushedMission) before the
        /// Slice 2 AI decision tick exists. Scope is deliberately narrow:
        /// uses the current main party position, picks the closest at-war
        /// MobileParty within <c>DebugAmbusherSearchRadius</c>, forces a
        /// PlayerEncounter with the player as defender, opens the mission.
        /// Removed once the AI tick drives this naturally.
        /// </summary>
        private const float DebugAmbusherSearchRadius = 30f;

        [CommandLineFunctionality.CommandLineArgumentFunction("trigger_ambush", "tor")]
        public static string TriggerAmbush(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;
            if (Campaign.Current == null) return "no active campaign";
            var main = MobileParty.MainParty;
            if (main == null || !main.IsActive) return "main party not active";
            if (main.CurrentSettlement != null) return "leave the settlement first";
            if (MapEvent.PlayerMapEvent != null) return "player is already in an encounter";

            var mainFaction = main.MapFaction;
            var mainPos = main.Position;
            MobileParty closest = null;
            float closestDistSq = DebugAmbusherSearchRadius * DebugAmbusherSearchRadius;
            foreach (var p in MobileParty.All)
            {
                if (p == null || !p.IsActive || p == main) continue;
                if (p.MapFaction == null || mainFaction == null) continue;
                if (!FactionManager.IsAtWarAgainstFaction(mainFaction, p.MapFaction)) continue;
                if (!p.IsLordParty && !p.IsBandit) continue;
                if (p.MemberRoster == null || p.MemberRoster.TotalHealthyCount < 5) continue;
                float distSq = p.Position.DistanceSquared(mainPos);
                if (distSq > closestDistSq) continue;
                closestDistSq = distSq;
                closest = p;
            }
            if (closest == null)
                return $"no eligible hostile lord/bandit party with 5+ healthy troops within {DebugAmbusherSearchRadius} units";

            // Mirror AmbushCampaignBehavior.OnStrike's success branch:
            // teleport onto target, open the ambush mission directly. Skips
            // the chance roll (this is a cheat) and the stealth-prep chain.
            main.Position = closest.Position;

            // Set _lastAmbushTarget so post-mission paths (OnPlayerBattleEnd,
            // escape menu, XP math) have the party reference they expect.
            var behavior = Campaign.Current.GetCampaignBehavior<AmbushCampaignBehavior>();
            var field = typeof(AmbushCampaignBehavior).GetField("_lastAmbushTarget",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field?.SetValue(behavior, closest);

            PlayerEncounter.RestartPlayerEncounter(closest.Party, PartyBase.MainParty, false);
            if (PlayerEncounter.Battle == null)
            {
                PlayerEncounter.StartBattle();
                PlayerEncounter.Update();
            }
            AmbushRetreatZone.ResetRegistry();
            TorMissionManager.OpenAmbushMission(AmbushCampaignBehavior.PickAmbushScene());

            return "ambushing " + (closest.LeaderHero?.Name?.ToString() ?? closest.Name?.ToString() ?? "?") + " (forced 100%)";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("trigger_ambushed", "tor")]
        public static string TriggerAmbushed(List<string> arguments)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;
            if (Campaign.Current == null) return "no active campaign";
            var main = MobileParty.MainParty;
            if (main == null || !main.IsActive) return "main party not active";
            if (main.CurrentSettlement != null) return "leave the settlement first";
            if (MapEvent.PlayerMapEvent != null) return "player is already in an encounter";

            var mainFaction = main.MapFaction;
            var mainPos = main.Position;
            MobileParty closest = null;
            float closestDistSq = DebugAmbusherSearchRadius * DebugAmbusherSearchRadius;
            foreach (var p in MobileParty.All)
            {
                if (p == null || !p.IsActive || p == main) continue;
                if (p.MapFaction == null || mainFaction == null) continue;
                if (!FactionManager.IsAtWarAgainstFaction(mainFaction, p.MapFaction)) continue;
                // Only lord / bandit parties ambush — caravans and villagers
                // are non-combatants. Matches the "AI ambusher eligibility"
                // design in ai-ambushes-player-design.md § 7.
                if (!p.IsLordParty && !p.IsBandit) continue;
                // Filter out parties with no healthy troops. A roster of
                // wounded troops reports IsActive=true but PartyGroupTroopSupplier
                // only spawns healthy agents, so the ambusher team would be
                // empty — the "4 wounded ungors" case.
                if (p.MemberRoster == null || p.MemberRoster.TotalHealthyCount < 5) continue;
                float distSq = p.Position.DistanceSquared(mainPos);
                if (distSq > closestDistSq) continue;
                closestDistSq = distSq;
                closest = p;
            }
            if (closest == null)
                return $"no eligible hostile lord/bandit party with 5+ healthy troops within {DebugAmbusherSearchRadius} units";

            // Teleport the AI ambusher onto the player — Phase F fiction is
            // "they were lying in wait and sprang on you", so the engagement
            // happens at the player's position, not at the ambusher's. (Phase D
            // teleports the opposite direction for the same reason: the player
            // chose to walk up and strike.)
            closest.Position = main.Position;

            // Natural fiction wiring: ambusher goes on Attacker side,
            // victim on Defender side. RestartPlayerEncounter arg order is
            // (defender, attacker), so player→Defender, AI→Attacker.
            PlayerEncounter.RestartPlayerEncounter(PartyBase.MainParty, closest.Party, false);
            if (PlayerEncounter.Battle == null)
            {
                PlayerEncounter.StartBattle();
                PlayerEncounter.Update();
            }
            // Open the intro menu instead of jumping straight to the mission.
            // The "Prepare to fight!" option fires OnAmbushedIntroPrepare which
            // opens the mission; a tick in between lets the MapEvent finalize
            // its attacker/defender sides.
            GameMenu.ActivateGameMenu(AmbushCampaignBehavior.AmbushedIntroMenuId);
            return "ambushed by " + (closest.LeaderHero?.Name?.ToString() ?? closest.Name?.ToString() ?? "?");
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("ambush_force_scene", "tor")]
        public static string ForceAmbushScene(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            string usage =
                "tor.ambush_force_scene <scene>\n"
                + "Forces every subsequent ambush pick to load <scene> until cleared.\n"
                + "Candidates: " + string.Join(", ", AmbushCampaignBehavior.AmbushScenes) + "\n"
                + "Clear with tor.ambush_clear_scene.";

            if (CampaignCheats.CheckParameters(strings, 0) || CampaignCheats.CheckHelp(strings))
                return usage;

            string scene = strings[0];
            if (!AmbushCampaignBehavior.AmbushScenes.Contains(scene))
                return "Unknown ambush scene '" + scene + "'. Valid: "
                    + string.Join(", ", AmbushCampaignBehavior.AmbushScenes);

            AmbushCampaignBehavior.ForcedNextSceneForCheats = scene;
            return "Ambush picker forced to: " + scene;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("ambush_clear_scene", "tor")]
        public static string ClearAmbushScene(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType))
                return CampaignCheats.ErrorType;

            if (CampaignCheats.CheckHelp(strings))
                return "tor.ambush_clear_scene\nResets ambush picker to random selection.";

            string previous = AmbushCampaignBehavior.ForcedNextSceneForCheats;
            AmbushCampaignBehavior.ForcedNextSceneForCheats = null;
            return previous == null
                ? "Ambush picker was already random."
                : "Ambush picker reset to random (was forced to: " + previous + ").";
        }
    }
}