using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TOR_Core.Extensions;

namespace TOR_Core.CampaignMechanics.WitchHunter.Bounties
{
    /// <summary>
    /// Static registry of bounty templates for both tiers. Values anchor on the
    /// Empire Quests Mechanics spreadsheet (<c>TORTasks/witchhunter feature/Empire
    /// Quests_Mechanics.ods</c>); tune after playtest. Single dict keyed by id;
    /// per-tier views (<see cref="AllMinor"/>, <see cref="AllMajor"/>,
    /// <see cref="PickRandom"/>) filter by <see cref="BountyTemplate.Tier"/>.
    /// </summary>
    public static class BountyTemplates
    {
        // Bandit-clan StringIds for regional eligibility. Audited against
        // ModuleData/tor_clans.xml (2026-12-14): the seven is_bandit="true"
        // clans. Hideout cultures map onto these clans via default_party_template:
        //   forest_bandits   -> chaos_cultists party template
        //   sea_raiders      -> norscan_sea_raider_bandit_party
        //   steppe_bandits   -> ungor_bandit_party (beastmen)
        //   greenskin_bandits-> greenskin_bandit_template
        //   mountain_bandits -> empire_deserters
        //   desert_bandits   -> br_bandit_party (Bretonnian)
        //   looters          -> tor_looter_template (goblin raiders)
        private static readonly string[] CultHideouts      = { "forest_bandits" };
        private static readonly string[] NorscanHideouts   = { "sea_raiders" };
        private static readonly string[] BeastHideouts     = { "steppe_bandits" };
        private static readonly string[] DeserterHideouts  = { "mountain_bandits" };
        private static readonly string[] GreenskinHideouts = { "greenskin_bandits", "looters" };
        // Chaos Warriors have no dedicated hideout culture — treat any Chaos-flavored
        // region (Norscan or cultist) as plausible for their larger warbands.
        private static readonly string[] ChaosWarriorHideouts = { "sea_raiders", "forest_bandits" };
        // Undead hosts rise wherever there is unrest. No hideout culture is a
        // clean proxy; accept any infested bandit presence as "this region has
        // trouble" and let the narrative carry it.
        private static readonly string[] AnyBanditHideouts =
            { "looters", "mountain_bandits", "forest_bandits", "steppe_bandits",
              "sea_raiders", "desert_bandits", "greenskin_bandits" };

        private static readonly Dictionary<string, BountyTemplate> _all = new()
        {
            // ---- Minor: KillTroops
            ["minor_kill_cultists"] = new BountyTemplate(
                id: "minor_kill_cultists", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "Chaos Cultists",
                countMin: 15, countMax: 25,
                goldMin: 0, goldMax: 0,
                prestigeMin: 60, prestigeMax: 100,
                briefKey: "tor_wh_bounty_minor_kill_cultists_brief",
                briefFallback: "There is cult activity we have confirmed. Put {COUNT} of them to the sword and the Order will pay you in prestige.",
                titleKey: "tor_wh_bounty_minor_kill_cultists_title",
                titleFallback: "Cull the Cultists",
                eligibleHideoutFactions: CultHideouts),

            // Template id retained for save compatibility; matcher and copy
            // now target Norscan specifically. Chaos Warriors (non-Norscan
            // chaos_culture) are handled by the Major tier.
            ["minor_kill_chaos"] = new BountyTemplate(
                id: "minor_kill_chaos", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsNorscan() == true,
                targetLabel: "Norscan raiders",
                countMin: 30, countMax: 50,
                goldMin: 1500, goldMax: 2500,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_kill_chaos_brief",
                briefFallback: "The Norscans raid our villages. Put {COUNT} of their heads on pikes — the Order can spare gold for that work.",
                titleKey: "tor_wh_bounty_minor_kill_chaos_title",
                titleFallback: "Thin the Norscan Hordes",
                eligibleHideoutFactions: NorscanHideouts),

            // Commented out per Zedforen's PR #46 feedback #10: undead belong
            // to the Major tier (vampire counts / necromantic hosts), not the
            // Minor. Leaving the dict entry for reference; restore if we add
            // a lower-stakes undead encounter (e.g. village revenants) later.
            //
            // ["minor_kill_undead"] = new BountyTemplate(
            //     id: "minor_kill_undead", tier: BountyTier.Minor,
            //     objectiveType: BountyObjectiveType.KillTroops,
            //     targetMatches: t => t?.IsUndead() == true,
            //     targetLabel: "undead",
            //     countMin: 15, countMax: 25,
            //     goldMin: 0, goldMax: 0,
            //     prestigeMin: 60, prestigeMax: 100,
            //     briefKey: "tor_wh_bounty_minor_kill_undead_brief",
            //     briefFallback: "Undead walk the lands near our chapterhouse. Burn {COUNT} of them and return — this is the Order's work.",
            //     titleKey: "tor_wh_bounty_minor_kill_undead_title",
            //     titleFallback: "Cleanse the Walking Dead"),

            // ---- Minor: CaptureTroops
            ["minor_capture_cultists"] = new BountyTemplate(
                id: "minor_capture_cultists", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.CaptureTroops,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "chaos cultists",
                countMin: 10, countMax: 20,
                goldMin: 0, goldMax: 0,
                prestigeMin: 50, prestigeMax: 100,
                briefKey: "tor_wh_bounty_minor_capture_cultists_brief",
                briefFallback: "The Order needs captives for interrogation. Bring {COUNT} living chaos cultists to the chapterhouse — any chapterhouse will do.",
                titleKey: "tor_wh_bounty_minor_capture_cultists_title",
                titleFallback: "Captives for the Interrogators",
                eligibleHideoutFactions: CultHideouts),

            ["minor_capture_chaos"] = new BountyTemplate(
                id: "minor_capture_chaos", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.CaptureTroops,
                targetMatches: t => t?.IsNorscan() == true,
                targetLabel: "Norscan raiders",
                countMin: 10, countMax: 20,
                goldMin: 2000, goldMax: 4000,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_capture_chaos_brief",
                briefFallback: "Norscan warbands grow bold. Take {COUNT} of them alive — the Order will pay well for prisoners of their calibre.",
                titleKey: "tor_wh_bounty_minor_capture_chaos_title",
                titleFallback: "Norscan Prisoners Wanted Alive",
                eligibleHideoutFactions: NorscanHideouts),

            // ---- Minor: DefeatParties
            ["minor_defeat_cultists"] = new BountyTemplate(
                id: "minor_defeat_cultists", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "chaos cultist bands",
                countMin: 2, countMax: 4,
                goldMin: 0, goldMax: 0,
                prestigeMin: 50, prestigeMax: 100,
                briefKey: "tor_wh_bounty_minor_defeat_cultists_brief",
                briefFallback: "Our scouts have spotted {COUNT} cultist bands on the roads. Scatter them.",
                titleKey: "tor_wh_bounty_minor_defeat_cultists_title",
                titleFallback: "Scatter the Cultist Bands",
                eligibleHideoutFactions: CultHideouts),

            ["minor_defeat_chaos_raids"] = new BountyTemplate(
                id: "minor_defeat_chaos_raids", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsNorscan() == true,
                targetLabel: "Norscan raiding parties",
                countMin: 2, countMax: 3,
                goldMin: 3000, goldMax: 4500,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_defeat_chaos_raids_brief",
                briefFallback: "Norscans are burning villages. Break {COUNT} of their raiding parties and the Order will see you paid.",
                titleKey: "tor_wh_bounty_minor_defeat_chaos_raids_title",
                titleFallback: "Break the Norscan Raiders",
                eligibleHideoutFactions: NorscanHideouts),

            // ---- Minor: Beastmen (bandit-tier ungor/gor raids). Prestige-focused
            // since the Order treats beastmen as prime targets — chaos-touched
            // creatures the chapterhouse exists to cull.
            ["minor_kill_beastmen"] = new BountyTemplate(
                id: "minor_kill_beastmen", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.Culture?.StringId == "steppe_bandits",
                targetLabel: "beastmen raiders",
                countMin: 20, countMax: 30,
                goldMin: 0, goldMax: 0,
                prestigeMin: 60, prestigeMax: 100,
                briefKey: "tor_wh_bounty_minor_kill_beastmen_brief",
                briefFallback: "[TODO] Ungor raiders have crept out of the forests. Put {COUNT} to the pyre and the chapterhouse will remember your work.",
                titleKey: "tor_wh_bounty_minor_kill_beastmen_title",
                titleFallback: "[TODO] Cull the Beastmen Raiders",
                eligibleHideoutFactions: BeastHideouts),

            ["minor_defeat_beastmen_warbands"] = new BountyTemplate(
                id: "minor_defeat_beastmen_warbands", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.Culture?.StringId == "steppe_bandits",
                targetLabel: "beastmen warbands",
                countMin: 2, countMax: 3,
                goldMin: 0, goldMax: 0,
                prestigeMin: 80, prestigeMax: 120,
                briefKey: "tor_wh_bounty_minor_defeat_beastmen_warbands_brief",
                briefFallback: "[TODO] The herds are stirring. Break {COUNT} of their warbands before they coalesce.",
                titleKey: "tor_wh_bounty_minor_defeat_beastmen_warbands_title",
                titleFallback: "[TODO] Scatter the Beastmen Herds",
                eligibleHideoutFactions: BeastHideouts),

            // ---- Minor: Empire Deserters (secular bandit work). Gold-only —
            // the Order treats this as civic maintenance, not heresy.
            ["minor_kill_deserters"] = new BountyTemplate(
                id: "minor_kill_deserters", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.Culture?.StringId == "mountain_bandits",
                targetLabel: "Empire deserters",
                countMin: 20, countMax: 30,
                goldMin: 1500, goldMax: 2500,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_kill_deserters_brief",
                briefFallback: "[TODO] Deserters from the Count's muster have taken to the hills. Put {COUNT} back under the Emperor's law.",
                titleKey: "tor_wh_bounty_minor_kill_deserters_title",
                titleFallback: "[TODO] Hunt the Deserters",
                eligibleHideoutFactions: DeserterHideouts),

            ["minor_defeat_deserters"] = new BountyTemplate(
                id: "minor_defeat_deserters", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.Culture?.StringId == "mountain_bandits",
                targetLabel: "deserter bands",
                countMin: 2, countMax: 4,
                goldMin: 2500, goldMax: 4000,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_defeat_deserters_brief",
                briefFallback: "[TODO] Deserter bands prey on the trade roads. Break {COUNT} and the chapterhouse will see you paid.",
                titleKey: "tor_wh_bounty_minor_defeat_deserters_title",
                titleFallback: "[TODO] Break the Deserter Bands",
                eligibleHideoutFactions: DeserterHideouts),

            // ---- Minor: Greenskin raiders (orc + goblin bandits lumped).
            // Mixed reward — foreign threat, routine but dangerous.
            ["minor_kill_greenskin_raiders"] = new BountyTemplate(
                id: "minor_kill_greenskin_raiders", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.Culture?.StringId == "greenskin_bandits" || t?.Culture?.StringId == "looters",
                targetLabel: "greenskin raiders",
                countMin: 25, countMax: 40,
                goldMin: 1500, goldMax: 2500,
                prestigeMin: 20, prestigeMax: 40,
                briefKey: "tor_wh_bounty_minor_kill_greenskin_raiders_brief",
                briefFallback: "[TODO] Greenskin raiders push south again. Kill {COUNT} and the Order will reward both coin and standing.",
                titleKey: "tor_wh_bounty_minor_kill_greenskin_raiders_title",
                titleFallback: "[TODO] Thin the Greenskin Raiders",
                eligibleHideoutFactions: GreenskinHideouts),

            ["minor_defeat_greenskin_raiders"] = new BountyTemplate(
                id: "minor_defeat_greenskin_raiders", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.Culture?.StringId == "greenskin_bandits" || t?.Culture?.StringId == "looters",
                targetLabel: "greenskin warbands",
                countMin: 3, countMax: 4,
                goldMin: 2500, goldMax: 4000,
                prestigeMin: 30, prestigeMax: 60,
                briefKey: "tor_wh_bounty_minor_defeat_greenskin_raiders_brief",
                briefFallback: "[TODO] Greenskin warbands skirt the border forts. Break {COUNT} of them and the chapterhouse will remember.",
                titleKey: "tor_wh_bounty_minor_defeat_greenskin_raiders_title",
                titleFallback: "[TODO] Break the Greenskin Warbands",
                eligibleHideoutFactions: GreenskinHideouts),

            // ---- Minor: ClearHideout. HideoutMatches checks the hideout
            // settlement id directly — the troop rosters inside hideouts use
            // vanilla bandit cultures (sea_raiders, forest_bandits, …) rather
            // than TOR cultures, so a troop-level predicate would never fire
            // for the actual defenders. TargetMatches on these templates is
            // unused but kept for log/API symmetry.
            //
            // TOR currently ships no cult-coded hideouts, so the cultist
            // template temporarily targets beastmen hideouts (thematically
            // the closest "chaos-touched wilderness lairs"). Revisit when /
            // if dedicated cult hideouts are added.
            ["minor_clear_cultist_hideouts"] = new BountyTemplate(
                id: "minor_clear_cultist_hideouts", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.ClearHideout,
                targetMatches: t => t?.IsCultist() == true,
                hideoutMatches: s => s?.StringId?.StartsWith("hideout_beastmen_") == true,
                targetLabel: "beastmen lairs",
                countMin: 2, countMax: 3,
                goldMin: 0, goldMax: 0,
                prestigeMin: 80, prestigeMax: 120,
                briefKey: "tor_wh_bounty_minor_clear_cultist_hideouts_brief",
                briefFallback: "The Order has mapped {COUNT} active beastmen lairs. Burn them out.",
                titleKey: "tor_wh_bounty_minor_clear_cultist_hideouts_title",
                titleFallback: "Burn the Beastmen Lairs",
                eligibleHideoutFactions: BeastHideouts),

            ["minor_clear_chaos_hideouts"] = new BountyTemplate(
                id: "minor_clear_chaos_hideouts", tier: BountyTier.Minor,
                objectiveType: BountyObjectiveType.ClearHideout,
                targetMatches: t => t?.IsNorscan() == true,
                hideoutMatches: s => s?.StringId?.StartsWith("hideout_norscan_") == true,
                targetLabel: "Norscan hideouts",
                countMin: 2, countMax: 3,
                goldMin: 3000, goldMax: 4500,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_minor_clear_chaos_hideouts_brief",
                briefFallback: "Norscan bands have dug in near our settlements. Dig {COUNT} of them out.",
                titleKey: "tor_wh_bounty_minor_clear_chaos_hideouts_title",
                titleFallback: "Root Out the Norscan Hideouts",
                eligibleHideoutFactions: NorscanHideouts),

            // ---- Major: higher-stakes rewards, broader counts, mid-to-late-game pitch.
            // Values anchor on the Empire Quests Mechanics spreadsheet with Major-tier
            // scaling (roughly 2x Minor counts, 2-3x rewards). Pool currently covers
            // Chaos Warriors, Norscans, Cultists and Undead across the three vanilla
            // objective shapes (kill / defeat parties / clear hideout). Capture
            // objectives are intentionally skipped at Major tier — vanilla's
            // CaptureTroops cap doesn't scale cleanly past ~20.

            ["major_kill_chaos"] = new BountyTemplate(
                id: "major_kill_chaos", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsChaosWarrior() == true,
                targetLabel: "chaos warriors",
                countMin: 60, countMax: 100,
                goldMin: 6000, goldMax: 10000,
                prestigeMin: 100, prestigeMax: 150,
                briefKey: "tor_wh_bounty_major_kill_chaos_brief",
                briefFallback: "The plate-armoured warriors of the Dark Gods march south. Put {COUNT} chaos warriors in the ground. The Order will reward you handsomely.",
                titleKey: "tor_wh_bounty_major_kill_chaos_title",
                titleFallback: "Cull the Chaos Warriors",
                eligibleHideoutFactions: ChaosWarriorHideouts),

            ["major_defeat_chaos_warbands"] = new BountyTemplate(
                id: "major_defeat_chaos_warbands", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsChaosWarrior() == true,
                targetLabel: "chaos warbands",
                countMin: 3, countMax: 5,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_defeat_chaos_warbands_brief",
                briefFallback: "Full warbands of chaos warriors bear down on the north. Break {COUNT} of them — not Norscan raiders, warbands led by the warriors of the Dark Gods. The Order will know your name afterwards.",
                titleKey: "tor_wh_bounty_major_defeat_chaos_warbands_title",
                titleFallback: "Break the Chaos Warbands",
                eligibleHideoutFactions: ChaosWarriorHideouts),

            ["major_clear_chaos_lairs"] = new BountyTemplate(
                id: "major_clear_chaos_lairs", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.ClearHideout,
                targetMatches: t => t?.IsChaosWarrior() == true,
                targetLabel: "chaos strongholds",
                countMin: 1, countMax: 3,
                goldMin: 8000, goldMax: 15000,
                prestigeMin: 0, prestigeMax: 0,
                briefKey: "tor_wh_bounty_major_clear_chaos_lairs_brief",
                briefFallback: "Fortified strongholds held by the warriors of Chaos have taken root. Burn {COUNT} of them — these are not minor cells. The Order will pay a king's ransom for the service.",
                titleKey: "tor_wh_bounty_major_clear_chaos_lairs_title",
                titleFallback: "Burn the Chaos Strongholds",
                eligibleHideoutFactions: ChaosWarriorHideouts),

            // Major Norscan — larger-scale raids than the Minor variants.
            ["major_kill_norscan"] = new BountyTemplate(
                id: "major_kill_norscan", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsNorscan() == true,
                targetLabel: "Norscan raiders",
                countMin: 60, countMax: 100,
                goldMin: 5000, goldMax: 8000,
                prestigeMin: 50, prestigeMax: 100,
                briefKey: "tor_wh_bounty_major_kill_norscan_brief",
                briefFallback: "A Norscan horde has crossed the Sea of Claws in force. Put {COUNT} of them in the ground before they reach the heartlands.",
                titleKey: "tor_wh_bounty_major_kill_norscan_title",
                titleFallback: "Scour the Norscan Horde",
                eligibleHideoutFactions: NorscanHideouts),

            ["major_defeat_norscan_warbands"] = new BountyTemplate(
                id: "major_defeat_norscan_warbands", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsNorscan() == true,
                targetLabel: "Norscan warbands",
                countMin: 4, countMax: 6,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_defeat_norscan_warbands_brief",
                briefFallback: "The Norscans move as a warhost, not raiders. Scatter {COUNT} of their warbands and the Order will see your deeds remembered.",
                titleKey: "tor_wh_bounty_major_defeat_norscan_warbands_title",
                titleFallback: "Scatter the Norscan Warhost",
                eligibleHideoutFactions: NorscanHideouts),

            // Major Cultists — the heretical campaigns the Order answers in force.
            ["major_kill_cultists"] = new BountyTemplate(
                id: "major_kill_cultists", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "chaos cultists",
                countMin: 40, countMax: 70,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_kill_cultists_brief",
                briefFallback: "A cult has grown bold enough to muster in the hundreds. Purge {COUNT} of the heretics and the Order will know your work.",
                titleKey: "tor_wh_bounty_major_kill_cultists_title",
                titleFallback: "Grand Purge of the Cults",
                eligibleHideoutFactions: CultHideouts),

            ["major_defeat_cultist_warbands"] = new BountyTemplate(
                id: "major_defeat_cultist_warbands", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "cult warbands",
                countMin: 4, countMax: 6,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_defeat_cultist_warbands_brief",
                briefFallback: "Cult cells have organised into warbands and march in the open. Break {COUNT} of them before their numbers grow further.",
                titleKey: "tor_wh_bounty_major_defeat_cultist_warbands_title",
                titleFallback: "Break the Cult Warbands",
                eligibleHideoutFactions: CultHideouts),

            ["major_clear_cultist_lairs"] = new BountyTemplate(
                id: "major_clear_cultist_lairs", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.ClearHideout,
                targetMatches: t => t?.IsCultist() == true,
                targetLabel: "cult sanctums",
                countMin: 2, countMax: 4,
                goldMin: 2000, goldMax: 4000,
                prestigeMin: 100, prestigeMax: 150,
                briefKey: "tor_wh_bounty_major_clear_cultist_lairs_brief",
                briefFallback: "The cult has built sanctums deep enough to require a proper burning. Clear {COUNT} of them — root and branch.",
                titleKey: "tor_wh_bounty_major_clear_cultist_lairs_title",
                titleFallback: "Burn the Cult Sanctums",
                eligibleHideoutFactions: CultHideouts),

            // Major Undead — Sylvanian risings and necromantic hosts.
            ["major_kill_undead"] = new BountyTemplate(
                id: "major_kill_undead", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.KillTroops,
                targetMatches: t => t?.IsUndead() == true,
                targetLabel: "undead",
                countMin: 40, countMax: 70,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_kill_undead_brief",
                briefFallback: "A necromancer has raised a host from the barrows. Return {COUNT} of them to the earth and the Order will reward you.",
                titleKey: "tor_wh_bounty_major_kill_undead_title",
                titleFallback: "Cleanse the Risen Host",
                eligibleHideoutFactions: AnyBanditHideouts),

            ["major_defeat_undead_warbands"] = new BountyTemplate(
                id: "major_defeat_undead_warbands", tier: BountyTier.Major,
                objectiveType: BountyObjectiveType.DefeatParties,
                targetMatches: t => t?.IsUndead() == true,
                targetLabel: "undead legions",
                countMin: 4, countMax: 6,
                goldMin: 0, goldMax: 0,
                prestigeMin: 150, prestigeMax: 250,
                briefKey: "tor_wh_bounty_major_defeat_undead_warbands_brief",
                briefFallback: "The dead walk in companies, not knots and stragglers. Scatter {COUNT} of their legions.",
                titleKey: "tor_wh_bounty_major_defeat_undead_warbands_title",
                titleFallback: "Scatter the Legions of the Dead",
                eligibleHideoutFactions: AnyBanditHideouts),
        };

        public static BountyTemplate Get(string id) =>
            _all.TryGetValue(id, out var t) ? t : default;

        // Backwards-compat helper for the ByTier lookups used by the console
        // command and generation code; Minor-only kept to avoid a wider rename.
        public static BountyTemplate GetMinor(string id)
        {
            var t = Get(id);
            return t.Tier == BountyTier.Minor ? t : default;
        }

        public static IEnumerable<BountyTemplate> AllMinor() => _all.Values.Where(t => t.Tier == BountyTier.Minor);
        public static IEnumerable<BountyTemplate> AllMajor() => _all.Values.Where(t => t.Tier == BountyTier.Major);

        /// <summary>
        /// Random pick from the tier pool. If <paramref name="avoidId"/> is
        /// supplied and the pool has more than one entry, retries up to four
        /// times to pick a different template — a cheap "don't repeat the last
        /// one back to back" weighting. Still returns the avoided template as
        /// the last resort rather than failing, so a single-entry pool keeps
        /// working.
        /// </summary>
        public static BountyTemplate PickRandom(BountyTier tier, string avoidId = null)
            => PickFromPool(_all.Values.Where(t => t.Tier == tier).ToList(), avoidId);

        /// <summary>
        /// Regional overload. Filters the tier pool by the chapterhouse's
        /// nearby-infested-hideout factions before picking. Returns <c>default</c>
        /// when no template matches — callers use that to trigger the
        /// cross-chapterhouse hint flow instead of offering a bogus bounty.
        /// </summary>
        public static BountyTemplate PickRandom(BountyTier tier, Settlement offeringChapterhouse, string avoidId = null)
        {
            if (offeringChapterhouse == null) return PickRandom(tier, avoidId);

            var nearby = ChapterhouseRegionalAvailability.NearbyInfestedHideoutFactions(offeringChapterhouse);
            var pool = _all.Values
                .Where(t => t.Tier == tier)
                .Where(t => t.EligibleHideoutFactions != null && t.EligibleHideoutFactions.Any(nearby.Contains))
                .ToList();
            return PickFromPool(pool, avoidId);
        }

        /// <summary>
        /// Random draw across <paramref name="pool"/>. Each template's chance
        /// is <see cref="TOR_Core.Models.TORWitchHunterInquisitionModel.GetObjectivePickChance"/>
        /// for its objective type — designers tune bounty-type rates on the
        /// model, this helper only consumes those numbers. Falls back to
        /// uniform if the model is not yet registered (only possible before
        /// <c>OnGameStart</c>) or if every chance resolves to zero. The
        /// retry against <paramref name="avoidId"/> re-rolls through the same
        /// chance distribution.
        /// </summary>
        private static BountyTemplate PickFromPool(List<BountyTemplate> pool, string avoidId)
        {
            if (pool.Count == 0) return default;

            var model = Campaign.Current?.Models?.GetWitchHunterInquisitionModel();

            var first = Draw(pool, model);
            if (string.IsNullOrEmpty(avoidId) || pool.Count == 1 || first.Id != avoidId)
                return first;

            for (int i = 0; i < 4; i++)
            {
                var retry = Draw(pool, model);
                if (retry.Id != avoidId) return retry;
            }
            return first;
        }

        private static BountyTemplate Draw(List<BountyTemplate> pool, TOR_Core.Models.TORWitchHunterInquisitionModel model)
        {
            if (model == null) return pool[MBRandom.RandomInt(pool.Count)];

            float total = 0f;
            foreach (var t in pool)
                total += System.Math.Max(0f, model.GetObjectivePickChance(t.ObjectiveType));
            if (total <= 0f) return pool[MBRandom.RandomInt(pool.Count)];

            float roll = MBRandom.RandomFloat * total;
            float acc = 0f;
            foreach (var t in pool)
            {
                acc += System.Math.Max(0f, model.GetObjectivePickChance(t.ObjectiveType));
                if (roll <= acc) return t;
            }
            return pool[pool.Count - 1];
        }

        public static BountyTemplate PickRandomMinor() => PickRandom(BountyTier.Minor);
    }
}
