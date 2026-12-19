using Helpers;
using NLog;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using System.Collections.Generic;
using System.Linq;
using TOR_Core.CampaignMechanics.CompanionRecruitment;
using TOR_Core.CampaignMechanics.WitchHunter;
using TOR_Core.CampaignMechanics.WitchHunter.Bounties;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics.SettlementPOIs
{
    /// <summary>
    /// Witch Hunter Chapterhouse POI — the Order of Sigmar chapterhouses. Reachable from the
    /// <c>town_artisan</c> submenu in whichever Empire settlements provide a scene override
    /// for <c>tor_witchhunter_chapterhouse</c> in <c>tor_settlements.xml</c> (currently Wurtbad,
    /// Leicheberg, Meissen, Bögenhafen, Bechafen, Eisental, Ferlangen). Race-locked to
    /// humans; no career gate. The chapterhouse NPC — currently the relocated BountyMaster —
    /// hosts the hub dialog defined in <see cref="RegisterDialogs"/>.
    /// </summary>
    public class WitchHunterChapterhousePOI : SettlementPOI, ISkillTrainerHost, ICompanionRecruitmentHost
    {
        public override string LocationId => "tor_witchhunter_chapterhouse";
        public override string ParentMenuId => "town_artisan";
        public override string AnchorEntryId => "town_artisan_leave";
        public override bool AnchorAbove => true;    // sit directly above "Leave"

        public override string EnterLabelId => "tor_poi_witchhunter_chapterhouse.EnterLabel";
        public override string EnterLabelDefault => "Visit the Witch Hunter Chapterhouse";

        public override string MapIconText => "H";   // text fallback until sprite art lands

        /// <summary>
        /// Per-settlement variant: show "H!" when any chapterhouse host
        /// (Inquisitor OR helpers) is carrying an unaccepted BountyIssue —
        /// visual hint on the map that there's work waiting. Falls back
        /// to the plain "H" otherwise.
        /// </summary>
        public override string MapIconTextFor(Settlement s)
        {
            if (s == null) return MapIconText;
            foreach (var h in WitchHunterInquisitionBehavior.ChapterhouseHosts(s))
                if (h.Issue is BountyIssue) return "H!";
            return MapIconText;
        }

        /// <summary>
        /// Template id for the chapterhouse's resident Inquisitor. Historically owned by the now-
        /// retired <c>BountyMasterCampaignBehavior</c>; moving the lifecycle into the POI
        /// framework collapsed that behavior but kept the same hero template so existing
        /// saves adopt their current bounty-master hero into the chapterhouse via
        /// <see cref="SettlementPOIManagerCampaignBehavior.GetOrCreateHero"/>'s orphan scan.
        /// </summary>
        public string InquisitorTemplateId  => "tor_bountymaster_empire_0";
        public string ScoutMasterTemplateId => "tor_scoutmaster_empire_0";

        /// <summary>
        /// Template id for the chapterhouse's bounty-helper witch hunters.
        /// Exposed as a const so the Harmony patch that suppresses their
        /// quest marker (see <c>WitchHunterHelperMarkerPatch</c>) can share
        /// the literal without a second declaration.
        /// </summary>
        public const string HelperTemplateId = "tor_witchhunter_helper_empire_0";

        // Chapterhouse residents:
        //   - Inquisitor:   dialog host (Hunts, Bounties UI, Turn-ins, Store)
        //   - Scout Master: scouting trainer + paid hideout-reveal service
        //   - Helpers x3:   silent bounty carriers. Each holds one BountyIssue in
        //                   its Hero.Issue slot so a chapterhouse can offer up to
        //                   4 pending bounties (Inquisitor + 3 helpers) — vanilla
        //                   issue_offer dialog runs against whichever host carries
        //                   the chosen offer; our offer inquiry on the Inquisitor
        //                   routes the player to the right one.
        public const int HelperCount = 3;
        public override void EnsurePlaced(Settlement s)
        {
            PlaceResident(s, InquisitorTemplateId);
            PlaceResident(s, ScoutMasterTemplateId);
            // Chapterhouse scene has 7 sp_npc_idle spawn points (4 original + 3
            // added in TOR_Environment for this feature), so Inq + Scout + 3
            // helpers fit without overflow.
            PlaceResidents(s, HelperTemplateId, HelperCount);
        }

        public override bool CheckAccess(Settlement s, Hero h, out TextObject denialReason)
        {
            if (!IsDiscovered(s))
            {
                denialReason = R("Undiscovered", "You have not yet found this place.");
                return false;
            }
            if (!AppliesTo(s))
            {
                denialReason = R("Sealed", "This place is sealed.");
                return false;
            }
            if (s.IsUnderSiege)
            {
                denialReason = R("SiegeSealed", "The chapterhouse is closed during the siege.");
                return false;
            }
            // Race lock — humans only. No career gate (the chapterhouse welcomes any human visitor).
            if (h.CharacterObject.Race != FaceGen.GetRaceOrDefault("human"))
            {
                denialReason = R("Rejected", "The templars turn you away.");
                return false;
            }

            denialReason = null;
            return true;
        }

        /// <summary>
        /// Inquisitor hub dialog. Design doc specifies six branches (plus Leave):
        /// Hunts, Bounties, Turn-ins, Store, Companion Recruitment, Witch Hunter
        /// Exclusive. Hunts and Store are rep-gated behind the <c>INQUISITION_KNOWN</c>
        /// attribute (and store further on <c>INQUISITION_RESPECTED</c> for the full
        /// tier — see T6). Witch Hunter Exclusive is career-gated. Companion
        /// Recruitment is open from Unknown rank per the design.
        /// </summary>
        public override void RegisterDialogs(CampaignGameStarter obj)
        {
            // Greeting — fires whenever the player speaks to the chapterhouse's
            // resident Inquisitor inside the chapterhouse location. Priority 300
            // keeps us above the 100-120 band of vanilla's start-state lines so
            // our hub always wins when IsInquisitorPartner. The hub's Hunts line
            // (below) routes to vanilla's issue_offer state when a Hunt is
            // available, so the vanilla brief → explanation → accept chain still
            // fires without the greet having to step aside.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_greet", "start", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "hub_greet",
                    "What brings you to the Chapterhouse?"),
                IsInquisitorPartner, null, 300, null);

            // Scout Master's mini-hub — a separate dialog branch so the Inquisitor
            // keeps his Hunts/Bounties/Turn-ins/Store/etc. tree uncluttered. The
            // training line attaches to this state via SkillTrainerConfig.HubState.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_scout_greet", "start", "tor_witchhunter_chapterhouse_scout_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_greet",
                    "The Order sent you? Fine. What do you need?"),
                IsScoutPartner, null, 200, null);

            // Scout Master's paid hideout-reveal. Price is shown inline in the
            // player line via WH_SCOUT_PRICE, set in the condition delegate.
            // Clicking the line is consent — no second confirm step.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_scout_ask_reveal", "tor_witchhunter_chapterhouse_scout_hub", "tor_witchhunter_chapterhouse_scout_reveal_reply",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_ask_reveal",
                    "Lord Scout, do your spies know of a bandit hole nearby? ({WH_SCOUT_PRICE} coin for the service.)"),
                ScoutRevealLineVisible, ScoutRevealConsequence, 210, null);

            // Below-rank variant — player sees the service exists but gets
            // politely refused. No gold check here; rep is the gate.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_scout_ask_reveal_locked", "tor_witchhunter_chapterhouse_scout_hub", "tor_witchhunter_chapterhouse_scout_reveal_locked",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_ask_reveal_locked",
                    "Lord Scout, do your spies know of a bandit hole nearby?"),
                () => !IsKnown(), null, 205, null);

            // Cooldown variant — rank-gate passed, but the Order's scouts are
            // still working on the previous assignment at this chapterhouse.
            // Days-remaining lands in WH_SCOUT_COOLDOWN via the condition.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_scout_ask_reveal_cooldown", "tor_witchhunter_chapterhouse_scout_hub", "tor_witchhunter_chapterhouse_scout_reveal_cooldown",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_ask_reveal_cooldown",
                    "[TODO] Lord Scout, have your spies brought back word yet?"),
                ScoutRevealCooldownLineVisible, null, 207, null);

            obj.AddDialogLine("tor_witchhunter_chapterhouse_scout_reveal_success", "tor_witchhunter_chapterhouse_scout_reveal_reply", "tor_witchhunter_chapterhouse_scout_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_reveal_success",
                    "A new mark on your map, witch hunter — {WH_SCOUT_HIDEOUT}. Walk carefully; my scouts are watchers, not an army."),
                () => _lastScoutRevealSucceeded, null, 220);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_scout_reveal_poor", "tor_witchhunter_chapterhouse_scout_reveal_reply", "tor_witchhunter_chapterhouse_scout_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_reveal_poor",
                    "Coin first, maps after. My scouts don't eat gratitude — return with heavier pockets."),
                null, null, 200);

            obj.AddDialogLine("tor_witchhunter_chapterhouse_scout_reveal_locked_reply", "tor_witchhunter_chapterhouse_scout_reveal_locked", "tor_witchhunter_chapterhouse_scout_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_reveal_locked_reply",
                    "Strangers get platitudes from me, not maps. Earn your mark with the Inquisitor first."),
                null, null, 200);

            obj.AddDialogLine("tor_witchhunter_chapterhouse_scout_reveal_cooldown_reply", "tor_witchhunter_chapterhouse_scout_reveal_cooldown", "tor_witchhunter_chapterhouse_scout_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_reveal_cooldown_reply",
                    "[TODO] My scouts are still out — give them {WH_SCOUT_COOLDOWN} more day(s) and ask again."),
                null, null, 200);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_scout_leave", "tor_witchhunter_chapterhouse_scout_hub", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "scout_leave",
                    "That is all. Good hunting."),
                null, null, 100, null);

            // Helper witch hunter greet. Helpers carry BountyIssues in their
            // Hero.Issue slot purely so the chapterhouse can host more than
            // one offer, but all bounty UI runs through the Inquisitor side.
            // Vanilla's issue_offer dialog would otherwise fire on them the
            // moment the player clicks a helper (any hero with a non-null
            // Issue is a valid issue-offer target to vanilla). Pre-empt at
            // the start state at priority 300, same as the Inquisitor hub,
            // so our dismissive line always wins.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_helper_greet", "start", "tor_witchhunter_chapterhouse_helper_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "helper_greet",
                    "[TODO] The Inquisitor handles the Order's business. Speak with him."),
                IsHelperPartner, null, 300, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_helper_leave", "tor_witchhunter_chapterhouse_helper_stub", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "helper_leave",
                    "[TODO] Very well."),
                null, null, 200, null);

            // --- Hunts: one player-facing line with three state-driven routes.
            // The condition set is mutually exclusive, so exactly one variant
            // shows in the hub at a time. The "has hunt" variant jumps into
            // vanilla's issue_offer state so the brief → explanation → accept
            // chain plays out without us re-implementing it.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_hunts_offer", "tor_witchhunter_chapterhouse_hub", "issue_offer",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_hunts",
                    "Inquisitor, I wish to aid the Empire! Do you have anything special that needs doing?"),
                () => IsKnown() && InquisitorHasHunt(), null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_hunts_none", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_hunts_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_hunts",
                    "Inquisitor, I wish to aid the Empire! Do you have anything special that needs doing?"),
                () => IsKnown() && !InquisitorHasHunt(), null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_hunts_locked", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_notrust_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_hunts",
                    "Inquisitor, I wish to aid the Empire! Do you have anything special that needs doing?"),
                () => !IsKnown(), null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_bounties_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_bounties",
                    "Are there any bounties the Inquisition needs done?"),
                null, null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_turnins", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_turnins_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_turnins",
                    "Lord Inquisitor! I have some things you might be interested in."),
                null, null, 200, null);

            // --- Store: gated by rank; T6 adds the tiered roster inside the stub.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_store", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_store_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_store",
                    "I wish to acquire some Inquisition armaments."),
                IsKnown, null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_store_locked", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_notrust_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_store",
                    "I wish to acquire some Inquisition armaments."),
                () => !IsKnown(), null, 200, null);

            // Companion Recruitment player line + NPC replies are registered by
            // CompanionRecruitmentBehavior from the config returned by
            // GetCompanionRecruits() below. Keeps the chapterhouse's dialog file free
            // of per-template companion plumbing.

            // --- Witch Hunter Exclusive: career-gated; design doc explicitly defers the mechanic.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_exclusive", "tor_witchhunter_chapterhouse_hub", "tor_witchhunter_chapterhouse_exclusive_stub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_exclusive",
                    "What of the Order's business for one of our own?"),
                IsWitchHunterCareer, null, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_leave", "tor_witchhunter_chapterhouse_hub", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "player_leave",
                    "Have a good day Lord Inquisitor!"),
                null, null, 200, null);

            // --- stub replies
            obj.AddDialogLine("tor_witchhunter_chapterhouse_hunts_todo", "tor_witchhunter_chapterhouse_hunts_stub", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "hunts_todo",
                    "Return soon — I will have hunts to assign."),
                null, null, 200);

            // --- Bounties dispatcher: three independent concerns per the design doc.
            // Pending failure (minor/major) must be excused before new bounties of that
            // tier can be taken. Voluntary abandonment opens an inquiry listing active
            // quests ≥ 3 days old (Phase B wires the real bounty quests; for now the
            // condition returns false, keeping the line hidden). Normal offers run only
            // when the player is under cap and has no pending failure of that tier.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_hub_npc", "tor_witchhunter_chapterhouse_bounties_stub", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "bounties_hub",
                    "What business will you take up with the Order?"),
                LogBountiesMenuStateOnEntry, null, 200);

            // Excuse — minor
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_excuse_minor", "tor_witchhunter_chapterhouse_bounties_menu", "tor_witchhunter_chapterhouse_bounties_excuse_minor_npc",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "excuse_minor",
                    "I beg forgiveness for the last minor hunt."),
                HasMinorFailurePending, ExcuseMinorFailure, 200, null);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_excuse_minor_npc", "tor_witchhunter_chapterhouse_bounties_excuse_minor_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "excuse_minor_reply",
                    "Granted. See the next one through to its end."),
                null, null, 200);

            // Excuse — major
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_excuse_major", "tor_witchhunter_chapterhouse_bounties_menu", "tor_witchhunter_chapterhouse_bounties_excuse_major_npc",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "excuse_major",
                    "I beg forgiveness for the last major hunt."),
                HasMajorFailurePending, ExcuseMajorFailure, 200, null);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_excuse_major_npc", "tor_witchhunter_chapterhouse_bounties_excuse_major_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "excuse_major_reply",
                    "The Order is slow to forgive, but you have paid for it. See the next through."),
                null, null, 200);

            // Turn in a completed bounty — any chapterhouse inquisitor honours it, not just
            // the one who gave it, so the dialog line is identical at every chapterhouse.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_turnin", "tor_witchhunter_chapterhouse_bounties_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "bounties_turnin",
                    "I have come to collect my due. The work is done."),
                HasTurnInBounty, OpenTurnInBountyInquiry, 200, null);

            // Voluntary abandon — hidden until Phase B wires an active-quest check.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_abandon", "tor_witchhunter_chapterhouse_bounties_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "bounties_abandon",
                    "I cannot finish a bounty."),
                HasAbandonableBounty, OpenAbandonBountyInquiry, 200, null);

            // "Any minor bounties?" — three variants, mutually exclusive by condition.
            // The offer variant (210) opens a custom MultiSelectionInquiry listing
            // every BountyIssue of this tier sitting on any chapterhouse host
            // (Inquisitor + helpers). Pick → brief → Accept fires StartIssueWithQuest.
            // The stub variant (200) plays the regional hint/gone-quiet/standard replies.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_ask_minor_offer", "tor_witchhunter_chapterhouse_bounties_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "ask_minor",
                    "Are there minor bounties the Order needs seen to?"),
                () => CanOfferMinor() && HasPendingBountyAtChapterhouse(BountyTier.Minor),
                () => OpenBountyOfferInquiry(BountyTier.Minor),
                210, null);
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_ask_minor_stub", "tor_witchhunter_chapterhouse_bounties_menu", "tor_witchhunter_chapterhouse_bounties_offer_minor_npc",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "ask_minor",
                    "Are there minor bounties the Order needs seen to?"),
                () => CanOfferMinor() && !HasPendingBountyAtChapterhouse(BountyTier.Minor), null, 200, null);

            // Three mutually-exclusive NPC replies on the "ask for minor" state.
            // Priorities tier the branches: hint > gone-quiet > standard, so
            // whichever condition is true wins. Standard is the default fallback.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_minor_hint", "tor_witchhunter_chapterhouse_bounties_offer_minor_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_minor_hint",
                    "My network has nothing to give you here. The chapterhouse at {WH_HINT_SETTLEMENT} should have fresher work for one of your rank."),
                () => TryEmitHint(BountyTier.Minor), null, 220);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_minor_gonequiet", "tor_witchhunter_chapterhouse_bounties_offer_minor_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_minor_gonequiet",
                    "My network has gone quiet across the Empire. Return in a week — the enemy stirs again soon enough."),
                () => IsRegionallyGoneQuiet(BountyTier.Minor), null, 210);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_minor_stub", "tor_witchhunter_chapterhouse_bounties_offer_minor_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_minor_stub",
                    "Nothing in the ledger right now — return in a few days."),
                null, null, 200);

            // Major-bounty symmetric to the Minor pair above.
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_ask_major_offer", "tor_witchhunter_chapterhouse_bounties_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "ask_major",
                    "Are there major bounties the Order needs seen to?"),
                () => CanOfferMajor() && HasPendingBountyAtChapterhouse(BountyTier.Major),
                () => OpenBountyOfferInquiry(BountyTier.Major),
                210, null);
            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_ask_major_stub", "tor_witchhunter_chapterhouse_bounties_menu", "tor_witchhunter_chapterhouse_bounties_offer_major_npc",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "ask_major",
                    "Are there major bounties the Order needs seen to?"),
                () => CanOfferMajor() && !HasPendingBountyAtChapterhouse(BountyTier.Major), null, 200, null);

            // Mirror of the Minor trio for Major. Same priorities, same gates.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_major_hint", "tor_witchhunter_chapterhouse_bounties_offer_major_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_major_hint",
                    "The Order's heavier hunts have gone cold near here. The chapterhouse at {WH_HINT_SETTLEMENT} may have what you seek."),
                () => TryEmitHint(BountyTier.Major), null, 220);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_major_gonequiet", "tor_witchhunter_chapterhouse_bounties_offer_major_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_major_gonequiet",
                    "The Empire's great foes have gone to ground. Return in a week — the Dark Gods never rest long."),
                () => IsRegionallyGoneQuiet(BountyTier.Major), null, 210);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_bounties_offer_major_stub", "tor_witchhunter_chapterhouse_bounties_offer_major_npc", "tor_witchhunter_chapterhouse_bounties_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_major_stub",
                    "The Order's heavier hunts can wait. Return when the days have turned."),
                null, null, 200);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_bounties_back", "tor_witchhunter_chapterhouse_bounties_menu", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "bounties_back",
                    "That is all for now."),
                null, null, 200, null);

            // Shared "not yet trusted" fallback — Hunts and Store both land here below rank.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_notrust", "tor_witchhunter_chapterhouse_notrust_stub", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "notrust",
                    "Return once you have earned our trust."),
                null, null, 200);

            obj.AddDialogLine("tor_witchhunter_chapterhouse_exclusive_todo", "tor_witchhunter_chapterhouse_exclusive_stub", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "exclusive_todo",
                    "The Order has nothing for you yet, brother. Return in time."),
                null, null, 200);

            // --- turn-ins dispatcher
            // NPC pivots the player into the sub-menu with a short line. The materials
            // and prisoners sub-flows live in WitchHunterTurnInHelper and each take over
            // the UI entirely (inquiry popup / donate-to-town screen), so both target
            // close_window as their consequence point.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_turnins_open", "tor_witchhunter_chapterhouse_turnins_stub", "tor_witchhunter_chapterhouse_turnins_menu",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "turnins_open",
                    "What have you brought the Order?"),
                null, null, 200);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_turnins_materials", "tor_witchhunter_chapterhouse_turnins_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "turnins_materials",
                    "Materials for the pyre — scrolls, warpstone."),
                null, WitchHunterTurnInHelper.OpenMaterialTurnIn, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_turnins_prisoners", "tor_witchhunter_chapterhouse_turnins_menu", "close_window",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "turnins_prisoners",
                    "Prisoners for the Order to deal with."),
                null, WitchHunterTurnInHelper.OpenPrisonerTurnIn, 200, null);

            obj.AddPlayerLine("tor_witchhunter_chapterhouse_turnins_done", "tor_witchhunter_chapterhouse_turnins_menu", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "turnins_done",
                    "That is all for now."),
                null, null, 200, null);

            // --- store (flat roster: witch-hunter kit from the three canonical templates,
            // plus musket-ball + silver-bullet ammo). Opens as trade so the player can both
            // buy and sell gear in one screen.
            obj.AddDialogLine("tor_witchhunter_chapterhouse_store_open", "tor_witchhunter_chapterhouse_store_stub", "tor_witchhunter_chapterhouse_store_reply",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "store_open",
                    "The Order's wares. These will serve you better than tavern-forged scrap."),
                null, OpenInquisitionStore, 200);
            obj.AddDialogLine("tor_witchhunter_chapterhouse_store_reply", "tor_witchhunter_chapterhouse_store_reply", "tor_witchhunter_chapterhouse_hub",
                TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "store_reply",
                    "What else can I do for you?"),
                null, null, 200);
        }

        private static bool IsInquisitorPartner()
        {
            var partner = CharacterObject.OneToOneConversationCharacter;
            if (partner?.HeroObject == null) return false;
            if (!partner.HeroObject.IsBountyMaster()) return false;

            // Scope strictly to the chapterhouse location — the same hero may also appear in a
            // tavern (Empire towns without a chapterhouse), and the hub must not show there.
            var complex = LocationComplex.Current;
            var loc = complex?.GetLocationOfCharacter(partner.HeroObject);
            return loc != null && loc.StringId == "tor_witchhunter_chapterhouse";
        }

        // Mirror of IsInquisitorPartner, scoped to the Scout Master's template.
        // No BountyMaster attribute check — the Scout isn't one.
        private static bool IsScoutPartner()
        {
            var partner = CharacterObject.OneToOneConversationCharacter;
            if (partner?.HeroObject?.Template == null) return false;
            if (partner.HeroObject.Template.StringId != "tor_scoutmaster_empire_0") return false;

            var complex = LocationComplex.Current;
            var loc = complex?.GetLocationOfCharacter(partner.HeroObject);
            return loc != null && loc.StringId == "tor_witchhunter_chapterhouse";
        }

        // Helper witch hunters (bounty carriers). Player clicking one gets a
        // dismissive line pointing back to the Inquisitor — the Inquisitor
        // hosts the offer UI even though helpers physically hold the issues.
        private static bool IsHelperPartner()
        {
            var partner = CharacterObject.OneToOneConversationCharacter;
            if (partner?.HeroObject?.Template == null) return false;
            if (partner.HeroObject.Template.StringId != HelperTemplateId) return false;

            var complex = LocationComplex.Current;
            var loc = complex?.GetLocationOfCharacter(partner.HeroObject);
            return loc != null && loc.StringId == "tor_witchhunter_chapterhouse";
        }

        private static bool InquisitorHasHunt()
        {
            // Hunts covers anything that ISN'T a bounty — HuntCultists, PlaguedVillage,
            // and whatever story-driven issue types land later. Bounties have their own
            // branch, so filter BountyIssue (both tiers) out.
            var issue = CharacterObject.OneToOneConversationCharacter?.HeroObject?.Issue;
            if (issue == null) return false;
            if (issue is BountyIssue) return false;
            return true;
        }

        private static bool InquisitorHasMinorBounty() => InquisitorBountyTier() == BountyTier.Minor;
        private static bool InquisitorHasMajorBounty() => InquisitorBountyTier() == BountyTier.Major;

        private static BountyTier? InquisitorBountyTier()
        {
            var issue = CharacterObject.OneToOneConversationCharacter?.HeroObject?.Issue;
            return (issue is BountyIssue b) ? b.Tier : (BountyTier?)null;
        }

        /// <summary>
        /// Collects every live BountyIssue of <paramref name="tier"/> sitting on
        /// any chapterhouse host (Inquisitor + helpers) at the current settlement.
        /// Used by the offer inquiry to present all tier-matching bounties even
        /// though the player is currently talking to the Inquisitor, not whichever
        /// host happens to carry a given offer.
        /// </summary>
        private static List<BountyIssue> PendingBountiesAtChapterhouse(BountyTier tier)
        {
            var result = new List<BountyIssue>();
            var s = Settlement.CurrentSettlement;
            if (s == null) return result;
            foreach (var h in WitchHunterInquisitionBehavior.ChapterhouseHosts(s))
            {
                // IsOngoingWithoutQuest filters out just-accepted issues — StartIssueWithQuest
                // flips the host's Issue slot to IsSolvingWithQuest but leaves the reference,
                // so a plain "Issue is BountyIssue" check would re-offer the same bounty on a
                // second trip through the picker and let the player claim it again.
                if (h.Issue is BountyIssue b && b.Tier == tier && b.IsOngoingWithoutQuest)
                    result.Add(b);
            }
            return result;
        }

        private static bool HasPendingBountyAtChapterhouse(BountyTier tier) =>
            PendingBountiesAtChapterhouse(tier).Count > 0;

        /// <summary>
        /// Shows the chapterhouse's current bounties of <paramref name="tier"/> as
        /// a single pick-list. Each row's hover tooltip carries the full brief,
        /// so picking from the list is the commitment — no separate Accept /
        /// Decline confirmation step.
        ///
        /// <para><see cref="IssueBase.StartIssueWithQuest"/> spawns the
        /// <see cref="BountyQuest"/> and stores it on <c>IssueBase.IssueQuest</c>,
        /// but does not transition the quest to Ongoing — vanilla relies on the
        /// <c>issue_classic_quest_start</c> dialog state firing
        /// <c>OnQuestAccepted</c> which calls <c>StartQuest</c>. This flow
        /// bypasses that dialog state (the player is talking to the Inquisitor,
        /// not the helper that holds the issue), so
        /// <see cref="BountyQuest.AcceptAndStart"/> drives the transition
        /// explicitly.</para>
        /// </summary>
        private static void OpenBountyOfferInquiry(BountyTier tier)
        {
            var pending = PendingBountiesAtChapterhouse(tier);
            if (pending.Count == 0) return;

            var elements = pending.Select(b => new InquiryElement(
                b,                                 // identifier — bounty we get back
                FormatPickerLabel(b),              // list display: title + reward tail
                null,                              // no portrait
                true,                              // enabled
                b.IssueBriefByIssueGiver.ToString())).ToList();   // hover tooltip = brief

            var picker = new MultiSelectionInquiryData(
                titleText: TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_list_title",
                    tier == BountyTier.Minor ? "Minor Bounties" : "Major Bounties").ToString(),
                descriptionText: TORTextHelper.GetTextForNative("tor_poi_witchhunter_chapterhouse", "offer_list_desc",
                    "Which bounty does the Order want to assign you?").ToString(),
                inquiryElements: elements,
                isExitShown: true,
                maxSelectableOptionCount: 1,
                minSelectableOptionCount: 1,
                affirmativeText: TORTextHelper.GetText("tor_inquiry_accept_text", "Accept").ToString(),
                negativeText: TORTextHelper.GetText("tor_inquiry_cancel_text", "Cancel").ToString(),
                affirmativeAction: picks =>
                {
                    if (picks == null || picks.Count == 0) return;
                    var bounty = (BountyIssue)picks[0].Identifier;
                    bounty.StartIssueWithQuest();
                    (bounty.IssueQuest as BountyQuest)?.AcceptAndStart();
                },
                negativeAction: _ => { });
            MBInformationManager.ShowMultiSelectionInquiry(picker, true);
        }

        /// <summary>
        /// Row label for the bounty picker: issue title plus a compact reward
        /// tail (<c>"— 2500g, 80 prestige"</c>) so the player sees the payout
        /// before committing. Flavor text stays in the hover tooltip; this is
        /// the glanceable bit. Both-zero rewards hide the tail entirely.
        /// </summary>
        private static string FormatPickerLabel(BountyIssue b)
        {
            var title = b.Title.ToString();
            var gold = b.RewardGoldValue;
            var prestige = b.RewardPrestige;
            if (gold <= 0 && prestige <= 0) return title;

            string tail;
            if (gold > 0 && prestige > 0) tail = $"{gold}g, {prestige} prestige";
            else if (gold > 0)            tail = $"{gold}g";
            else                          tail = $"{prestige} prestige";
            return $"{title} — {tail}";
        }

        private static bool IsKnown() =>
            Hero.MainHero?.HasAttribute(WitchHunterInquisitionBehavior.AttrKnown) == true;

        private static bool IsWitchHunterCareer() =>
            Hero.MainHero != null && Hero.MainHero.HasCareer(TORCareers.WitchHunter);

        private static WitchHunterInquisitionBehavior Inq() =>
            Campaign.Current?.GetCampaignBehavior<WitchHunterInquisitionBehavior>();

        private static bool HasMinorFailurePending() => Inq()?.MinorFailurePending == true;
        private static bool HasMajorFailurePending() => Inq()?.MajorFailurePending == true;
        private static void ExcuseMinorFailure() => Inq()?.ExcuseMinorFailure();
        private static void ExcuseMajorFailure() => Inq()?.ExcuseMajorFailure();

        private static bool CanOfferMinor()
        {
            var inq = Inq();
            if (inq == null) return false;
            return inq.MinorBountyCap > 0 && !inq.MinorFailurePending && inq.ActiveMinorBounties() < inq.MinorBountyCap;
        }

        private static bool CanOfferMajor()
        {
            var inq = Inq();
            if (inq == null) return false;
            return inq.MajorBountyCap > 0 && !inq.MajorFailurePending && inq.ActiveMajorBounties() < inq.MajorBountyCap;
        }

        // Regional-filter gates for the Bounties sub-menu's NPC reply. Three cases
        // per tier, mutually exclusive:
        //   HasWork       -> standard "roll hasn't fired, come back in a few days"
        //   Hint          -> regional pool empty + another chapterhouse has work
        //   GoneQuiet     -> regional pool empty + no chapterhouse has work anywhere
        // Hint sets the WH_HINT_SETTLEMENT text variable so the rendered dialog
        // line can substitute {WH_HINT_SETTLEMENT} with the nearest lead.
        private static bool RegionalPoolHasWork(BountyTier tier)
        {
            var s = Settlement.CurrentSettlement;
            return s != null && !BountyTemplates.PickRandom(tier, s).IsEmpty;
        }

        private static bool TryEmitHint(BountyTier tier)
        {
            var current = Settlement.CurrentSettlement;
            if (current == null) return false;
            if (!BountyTemplates.PickRandom(tier, current).IsEmpty) return false;   // pool non-empty, no hint needed

            var nearest = FindNearestChapterhouseWithBountyWork(current, tier);
            if (nearest == null) return false;
            MBTextManager.SetTextVariable("WH_HINT_SETTLEMENT", nearest.Name.ToString(), false);
            return true;
        }

        private static bool IsRegionallyGoneQuiet(BountyTier tier)
        {
            var current = Settlement.CurrentSettlement;
            if (current == null) return false;
            if (!BountyTemplates.PickRandom(tier, current).IsEmpty) return false;
            return FindNearestChapterhouseWithBountyWork(current, tier) == null;
        }

        /// <summary>
        /// Enumerates other chapterhouse settlements and returns the nearest one
        /// whose regional-filter pool for <paramref name="tier"/> has at least
        /// one eligible template. Returns null if no other chapterhouse has work.
        /// Cheap enough to run per dialog-check: at most 7-8 chapterhouses, and
        /// the regional pool lookup is daily-cached per chapterhouse.
        /// </summary>
        private static Settlement FindNearestChapterhouseWithBountyWork(Settlement current, BountyTier tier)
        {
            if (current == null) return null;

            Settlement best = null;
            float bestDistSq = float.MaxValue;
            foreach (var s in Settlement.All)
            {
                if (s == current) continue;
                if (!IsChapterhouseSettlement(s)) continue;
                if (BountyTemplates.PickRandom(tier, s).IsEmpty) continue;

                var dsq = s.Position.DistanceSquared(current.Position);
                if (dsq < bestDistSq) { bestDistSq = dsq; best = s; }
            }
            return best;
        }

        /// <summary>
        /// Scene-presence check; mirrors <see cref="SettlementPOI.AppliesTo"/>
        /// but as a free static so helpers can iterate <see cref="Settlement.All"/>
        /// without materialising a POI instance per settlement.
        /// </summary>
        private const string ChapterhouseLocationId = "tor_witchhunter_chapterhouse";
        private static bool IsChapterhouseSettlement(Settlement s)
        {
            var loc = s?.LocationComplex?.GetLocationWithId(ChapterhouseLocationId);
            return loc != null && loc.GetSceneCount() > 0;
        }

        /// <summary>
        /// One-shot diagnostic dumped to the TOR Say panel every time the
        /// Bounties sub-menu opens ("What business will you take up with the
        /// Order?"). Dumps every condition that gates the player lines inside
        /// the menu, so a tester reporting "selection is empty" can see at a
        /// glance which gate is false. Always returns true so the NPC line
        /// itself renders.
        /// </summary>
        private static bool LogBountiesMenuStateOnEntry()
        {
            DumpBountiesMenuState("menu-entry");
            return true;
        }

        internal static void DumpBountiesMenuState(string trigger)
        {
            var inq = Inq();
            var s = Settlement.CurrentSettlement;
            var partner = CharacterObject.OneToOneConversationCharacter;
            var issueType = partner?.HeroObject?.Issue?.GetType().Name ?? "<none>";

            var minorPool = s != null ? BountyTemplates.PickRandom(BountyTier.Minor, s) : default;
            var majorPool = s != null ? BountyTemplates.PickRandom(BountyTier.Major, s) : default;
            var nearby = s != null ? ChapterhouseRegionalAvailability.NearbyInfestedHideoutFactions(s) : new System.Collections.Generic.HashSet<string>();

            var line1 = $"[WH:{trigger}] settlement={s?.StringId ?? "<null>"} partner={partner?.StringId ?? "<null>"} partnerIssue={issueType}";
            var line2 = $"[WH:{trigger}] rank={inq?.Rank.ToString() ?? "<null>"} minorCap={inq?.MinorBountyCap} majorCap={inq?.MajorBountyCap} " +
                        $"minorActive={inq?.ActiveMinorBounties()} majorActive={inq?.ActiveMajorBounties()} " +
                        $"minorFailPending={inq?.MinorFailurePending} majorFailPending={inq?.MajorFailurePending}";
            var line3 = $"[WH:{trigger}] nearbyFactions=[{string.Join(",", nearby)}] " +
                        $"minorPoolSample={(minorPool.IsEmpty ? "<empty>" : minorPool.Id)} majorPoolSample={(majorPool.IsEmpty ? "<empty>" : majorPool.Id)}";
            var line4 = $"[WH:{trigger}] CanOfferMinor={CanOfferMinor()} CanOfferMajor={CanOfferMajor()} " +
                        $"InqHasMinor={InquisitorHasMinorBounty()} InqHasMajor={InquisitorHasMajorBounty()} " +
                        $"HasTurnIn={HasTurnInBounty()} HasAbandonable={HasAbandonableBounty()}";

            TORCommon.Say(line1);
            TORCommon.Say(line2);
            TORCommon.Say(line3);
            TORCommon.Say(line4);
            TORCommon.Log(line1, LogLevel.Info);
            TORCommon.Log(line2, LogLevel.Info);
            TORCommon.Log(line3, LogLevel.Info);
            TORCommon.Log(line4, LogLevel.Info);
        }

        // Scout Master reveal-service state. The visible/consequence pair sets
        // up the price text variable + runs the reveal; the NPC reply reads
        // _lastScoutRevealSucceeded to branch between success and can't-afford
        // dialog lines. Static is safe here — exactly one conversation is
        // active at a time in Bannerlord.
        private static bool _lastScoutRevealSucceeded;

        private static bool ScoutRevealLineVisible()
        {
            if (!IsKnown()) return false;
            var s = Settlement.CurrentSettlement;
            if (Inq()?.ScoutRevealCooldownDaysRemaining(s) > 0) return false;
            var pick = ScoutMasterHideoutService.PeekNearest(s);
            if (pick == null) return false;

            var price = Campaign.Current.Models.GetWitchHunterInquisitionModel()
                                .GetScoutMasterRevealPrice(s, pick.Settlement);
            MBTextManager.SetTextVariable("WH_SCOUT_PRICE", price.ToString(), false);
            return true;
        }

        /// <summary>
        /// Rank is passed but the cooldown clock is still running — show the
        /// player a variant line so they know the service exists and when to
        /// try again. Sets the WH_SCOUT_COOLDOWN text variable to the remaining
        /// day count.
        /// </summary>
        private static bool ScoutRevealCooldownLineVisible()
        {
            if (!IsKnown()) return false;
            var remaining = Inq()?.ScoutRevealCooldownDaysRemaining(Settlement.CurrentSettlement) ?? 0;
            if (remaining <= 0) return false;
            MBTextManager.SetTextVariable("WH_SCOUT_COOLDOWN", remaining, false);
            return true;
        }

        private static void ScoutRevealConsequence()
        {
            var s = Settlement.CurrentSettlement;
            _lastScoutRevealSucceeded = ScoutMasterHideoutService.TryReveal(s, out var revealed);
            if (_lastScoutRevealSucceeded && revealed != null)
            {
                MBTextManager.SetTextVariable("WH_SCOUT_HIDEOUT", revealed.Name.ToString(), false);
                Inq()?.MarkScoutRevealUsed(s);
            }
        }

        private static bool HasAbandonableBounty()
        {
            var quests = Campaign.Current?.QuestManager?.Quests;
            if (quests == null) return false;
            // Phase C: || q is MajorBountyQuest mjq && mjq.IsVoluntaryAbandonAvailable
            return quests.Any(q => q is BountyQuest mq && mq.IsVoluntaryAbandonAvailable);
        }

        private static bool HasTurnInBounty()
        {
            var quests = Campaign.Current?.QuestManager?.Quests;
            if (quests == null) return false;
            // Phase C: || q is MajorBountyQuest mjq && mjq.IsReadyForTurnIn
            return quests.Any(q => q is BountyQuest mq && mq.IsReadyForTurnIn);
        }

        private static void OpenTurnInBountyInquiry()
        {
            var quests = Campaign.Current?.QuestManager?.Quests;
            if (quests == null) return;

            var turnable = quests.OfType<BountyQuest>()
                .Where(q => q.IsReadyForTurnIn)
                .ToList();
            if (turnable.Count == 0) return;

            var elements = turnable
                .Select(q => new InquiryElement(q, q.Title.ToString(), null))
                .ToList();

            var inq = new MultiSelectionInquiryData(
                TORTextHelper.GetText("tor_wh_bounty_turnin_title", "Collect Your Due"),
                TORTextHelper.GetText("tor_wh_bounty_turnin_desc", "Which bounty will you claim payment for? Any chapterhouse will honour it."),
                elements, true, 1, elements.Count,
                TORTextHelper.GetText("tor_inquiry_accept_text", "Accept"),
                TORTextHelper.GetText("tor_inquiry_cancel_text", "Cancel"),
                picked => TurnInSelectedBounties(picked),
                null);
            MBInformationManager.ShowMultiSelectionInquiry(inq, true);
        }

        private static void TurnInSelectedBounties(List<InquiryElement> picked)
        {
            if (picked == null) return;
            foreach (var el in picked)
                if (el.Identifier is BountyQuest q) q.TurnInAndComplete();
        }

        private static void OpenAbandonBountyInquiry()
        {
            var quests = Campaign.Current?.QuestManager?.Quests;
            if (quests == null) return;

            var abandonable = quests
                .OfType<BountyQuest>()
                .Where(q => q.IsVoluntaryAbandonAvailable)
                .Cast<QuestBase>()
                .ToList();
            if (abandonable.Count == 0) return;

            var elements = abandonable
                .Select(q => new InquiryElement(q, q.Title.ToString(), null))
                .ToList();

            var inq = new MultiSelectionInquiryData(
                TORTextHelper.GetText("tor_wh_bounty_abandon_title", "Which bounty will you give up on?"),
                TORTextHelper.GetText("tor_wh_bounty_abandon_desc", "The Order will note your choice. No reward will follow."),
                elements, true, 1, 1,
                TORTextHelper.GetText("tor_inquiry_accept_text", "Accept"),
                TORTextHelper.GetText("tor_inquiry_cancel_text", "Cancel"),
                picked => AbandonSelectedBounty(picked),
                null);
            MBInformationManager.ShowMultiSelectionInquiry(inq, true);
        }

        private static void AbandonSelectedBounty(List<InquiryElement> picked)
        {
            if (picked == null || picked.Count == 0) return;
            if (picked[0].Identifier is QuestBase quest) quest.CompleteQuestWithCancel();
        }

        // Two-tier roster per the design: basic unlocks at Known (INQUISITION_KNOWN),
        // full set adds in at Respected (INQUISITION_RESPECTED). "Basic" is the
        // lower-end witch hunter kit — plain hat, boots, gloves, rapier mk1, handgun
        // mk1, standard ball. "Full-tier adds" layer in the heavier armor pieces,
        // the companion-grade hat, upgraded rapier + flintlock pistols, and the
        // thematic silver bullets.
        private static readonly string[] StoreTierBasic = new[]
        {
            "tor_empire_head_hat_witch_hunter_001",
            "tor_empire_arm_gauntlet_witch_hunter_001",
            "tor_empire_leg_boots_witch_hunter_001",
            "tor_empire_weapon_rapier_001",
            "tor_empire_weapon_gun_handgun_003",
            // Entry-level flintlock pistol (difficulty 30, lowest in the TOR
            // pistol catalogue). Covers Zedforen's "0 gunpowder pistol" ask —
            // pairs with the starter witch hunter hat so a newly-Known hunter
            // can scrape together a working shortrange firearm. If designers
            // want a genuinely gunpowder-free variant, mint a new item and
            // swap the id here.
            "tor_empire_weapon_gun_flintlock_pistol_006",
            "tor_neutral_weapon_ammo_musket_ball",
            "tor_empire_weapon_crossbow_empire_crossbow_001",
            // Vanilla simple light crossbow — tier-1 companion to the TOR
            // Empire crossbow for players that can't afford the Order's
            // bespoke variant or want a shorter-tier crossbow for a
            // companion.
            "crossbow_a",
            "bolt_a",
        };

        private static readonly string[] StoreTierFullAdds = new[]
        {
            "tor_empire_head_hat_witch_hunter_002",
            "tor_empire_head_hat_witch_hunter_003",
            "tor_empire_body_armor_witch_hunter_001",
            "tor_empire_shoulder_pauldron_witch_hunter_001",
            "tor_empire_weapon_rapier_002",
            "tor_empire_weapon_gun_flintlock_pistol_007",
            "tor_empire_weapon_gun_flintlock_pistol_008",
            "tor_neutral_weapon_ammo_silver_bullet",
        };

        private static void OpenInquisitionStore()
        {
            var full = Hero.MainHero?.HasAttribute(WitchHunterInquisitionBehavior.AttrRespected) == true;
            var roster = new ItemRoster();
            foreach (var id in StoreTierBasic)
            {
                var item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                if (item == null) continue;
                roster.Add(new ItemRosterElement(item, MBRandom.RandomInt(1, 4)));
            }
            if (full)
            {
                foreach (var id in StoreTierFullAdds)
                {
                    var item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                    if (item == null) continue;
                    roster.Add(new ItemRosterElement(item, MBRandom.RandomInt(1, 4)));
                }
            }
            TOR_Core.Framework.TORBuyOnlyShop.Open(roster,
                TORTextHelper.GetTextObject("tor_poi_witchhunter_chapterhouse", "store_title",
                    "[TODO] Order Armaments"));
        }

        // ---- ISkillTrainerHost
        // One config per trainer NPC. Both plug into the chapterhouse hub dialog
        // state so the "arrange training" line appears alongside Hunts,
        // Bounties, etc. TrainerCondition filters by partner.Template so
        // only the Crossbow line shows next to the Inquisitor and only
        // the Scouting line shows next to the Order Scout.
        public IEnumerable<SkillTrainerConfig> GetSkillTrainers()
        {
            yield return new SkillTrainerConfig(
                templateId:   InquisitorTemplateId,
                dialogSuffix: "InquisitorCrossbow",
                skillId:      "Crossbow",
                hubState:     "tor_witchhunter_chapterhouse_hub",
                reintroState: "tor_witchhunter_chapterhouse_hub");

            yield return new SkillTrainerConfig(
                templateId:   ScoutMasterTemplateId,
                dialogSuffix: "OrderScout",
                skillId:      "Scouting",
                hubState:     "tor_witchhunter_chapterhouse_scout_hub",
                reintroState: "tor_witchhunter_chapterhouse_scout_hub");
        }

        // ---- ICompanionRecruitmentHost
        // The Order's Inquisitor keeps one witch-hunter wanderer on offer at
        // a time; the slot refreshes every 60 days per the design doc.
        public IEnumerable<CompanionRecruitmentConfig> GetCompanionRecruits()
        {
            yield return new CompanionRecruitmentConfig(
                candidateTemplateIds: new[] { "tor_wanderer_empire_2" },
                hostTemplateId:       InquisitorTemplateId,
                dialogSuffix:         "WitchHunterChapterhouseHunter",
                hubState:             "tor_witchhunter_chapterhouse_hub",
                reintroState:         "tor_witchhunter_chapterhouse_hub",
                refreshDays:          60);
        }
    }
}
