using System.Collections.Generic;
using System.Linq;
using NLog;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TOR_Core.CampaignMechanics.SettlementPOIs;
using TOR_Core.CampaignMechanics.WitchHunter.Bounties;
using TOR_Core.Extensions;
using TOR_Core.Utilities;
using TOR_Core.Models;

namespace TOR_Core.CampaignMechanics.WitchHunter
{
    /// <summary>
    /// Player's reputation with the Order of Sigmar. Source of truth for the Witch
    /// Hunter Chapterhouse's rank gates: completed-bounty counters are the stored state,
    /// <see cref="Rank"/> and the per-tier caps are derived, and tier crossings
    /// emit <c>INQUISITION_KNOWN/TRUSTED/RESPECTED</c> hero attributes so cross-
    /// system readers (store gates, hunt gates, future career perks, dialog
    /// visibility) consult <c>HasAttribute</c> without touching this behavior.
    /// Pattern mirrors <see cref="TOR_Core.CampaignMechanics.Menagery.OathGoldBehavior"/>'s
    /// <c>GUILD_RUNESMITH_1/2/3</c> convention.
    ///
    /// <para>Design doc: <c>TORTasks/witchhunter feature/Witch Hunter Chapterhouse.odp</c>.
    /// Implementation plan: <c>TORTasks/witchhunter feature/README.md</c> and
    /// sibling task docs.</para>
    /// </summary>
    public class WitchHunterInquisitionBehavior : CampaignBehaviorBase
    {
        // Attribute ids applied to Hero.MainHero on tier crossings. Readers (store
        // gates, hunt visibility, future career perks) key off these rather than
        // taking a direct dependency on this behavior.
        public const string AttrKnown     = "INQUISITION_KNOWN";
        public const string AttrTrusted   = "INQUISITION_TRUSTED";
        public const string AttrRespected = "INQUISITION_RESPECTED";

        private int _minorCompleted;
        private int _majorCompleted;
        private bool _minorFailurePending;
        private bool _majorFailurePending;

        // Last template picked per tier — used by the picker to avoid rolling
        // the same bounty back-to-back. Persists across save/load so the player
        // can't quit/reload to re-roll to a different template.
        private string _lastMinorTemplateId;
        private string _lastMajorTemplateId;

        // Last-used timestamp per chapterhouse settlement for the Scout Master
        // reveal service. Persists across save/load. Keyed by Settlement.StringId
        // so we don't hold Settlement references that could shift on load.
        private Dictionary<string, CampaignTime> _scoutRevealLastUsedAt = new();

        // ---- Public read surface

        public int MinorCompleted => _minorCompleted;
        public int MajorCompleted => _majorCompleted;
        public bool MinorFailurePending => _minorFailurePending;
        public bool MajorFailurePending => _majorFailurePending;

        /// <summary>
        /// Rank is monotonic by design. The Respected branch's guard on
        /// trusted-minor threshold is defensive: in normal play Majors can't be
        /// completed before Trusted (vanilla gating via <see cref="MajorBountyCap"/>),
        /// but debug-granting counters directly shouldn't jump a player past the ladder.
        /// Thresholds live on <see cref="TORWitchHunterInquisitionModel"/>.
        /// </summary>
        public InquisitionRank Rank
        {
            get
            {
                var model = Campaign.Current.Models.GetWitchHunterInquisitionModel();
                if (_minorCompleted >= model.MinorCompletionsForTrusted && _majorCompleted >= model.MajorCompletionsForRespected)
                    return InquisitionRank.Respected;
                if (_minorCompleted >= model.MinorCompletionsForTrusted) return InquisitionRank.Trusted;
                if (_minorCompleted >= model.MinorCompletionsForKnown)   return InquisitionRank.Known;
                return InquisitionRank.Unknown;
            }
        }

        public int MinorBountyCap =>
            Campaign.Current.Models.GetWitchHunterInquisitionModel().GetMinorBountyCap(Rank);

        public int MajorBountyCap =>
            Campaign.Current.Models.GetWitchHunterInquisitionModel().GetMajorBountyCap(Rank);

        // Active-bounty count = number of ACCEPTED bounty quests of the matching
        // tier only. Un-accepted issues sitting at the chapterhouse don't fill the cap;
        // the cap is about concurrent commitments. Must filter by IsOngoing —
        // vanilla QuestManager.Quests retains finished quests, so without it
        // every completed Minor keeps occupying its cap slot and the player
        // can't accept a new one even after rank-up.
        public int ActiveMinorBounties() => CountActive(BountyTier.Minor);
        public int ActiveMajorBounties() => CountActive(BountyTier.Major);

        private static int CountActive(BountyTier tier)
        {
            var quests = Campaign.Current?.QuestManager?.Quests;
            if (quests == null) return 0;
            return quests.Count(q => q is BountyQuest bq && bq.Tier == tier && q.IsOngoing);
        }

        // ---- Mutators (invoked by dialog consequences and quest OnTimedOut)

        public void CompleteMinor()
        {
            _minorCompleted++;
            ApplyRankAttributes();
        }

        public void CompleteMajor()
        {
            _majorCompleted++;
            ApplyRankAttributes();
        }

        public void MarkMinorFailurePending() => _minorFailurePending = true;
        public void MarkMajorFailurePending() => _majorFailurePending = true;
        public void ExcuseMinorFailure() => _minorFailurePending = false;
        public void ExcuseMajorFailure() => _majorFailurePending = false;

        /// <summary>
        /// Days still remaining on the Scout Master's reveal cooldown at this
        /// chapterhouse, rounded up to the next whole day for display. Returns
        /// 0 if no cooldown is active (never used, or the window has elapsed).
        /// </summary>
        public int ScoutRevealCooldownDaysRemaining(Settlement chapterhouse)
        {
            if (chapterhouse == null) return 0;
            if (!_scoutRevealLastUsedAt.TryGetValue(chapterhouse.StringId, out var lastUsed)) return 0;

            var model = Campaign.Current.Models.GetWitchHunterInquisitionModel();
            var cooldownDays = model.GetScoutMasterCooldownDays(Rank);
            var elapsed = (CampaignTime.Now - lastUsed).ToDays;
            var remaining = cooldownDays - elapsed;
            return remaining <= 0f ? 0 : (int)System.Math.Ceiling(remaining);
        }

        /// <summary>Records the current campaign time as the last Scout reveal at this chapterhouse.</summary>
        public void MarkScoutRevealUsed(Settlement chapterhouse)
        {
            if (chapterhouse == null) return;
            _scoutRevealLastUsedAt[chapterhouse.StringId] = CampaignTime.Now;
        }

        /// <summary>
        /// Debug/console helper — jumps the counters to the thresholds for a
        /// specific rank and re-applies the attribute flags. Attribute flags
        /// are monotonic (never removed), so downgrading leaves the hero
        /// permanently flagged for the previously-reached ranks — acceptable
        /// for debug use.
        /// </summary>
        public void DebugSetRank(InquisitionRank rank)
        {
            var model = Campaign.Current.Models.GetWitchHunterInquisitionModel();
            switch (rank)
            {
                case InquisitionRank.Unknown:   _minorCompleted = 0;                                _majorCompleted = 0; break;
                case InquisitionRank.Known:     _minorCompleted = model.MinorCompletionsForKnown;   _majorCompleted = 0; break;
                case InquisitionRank.Trusted:   _minorCompleted = model.MinorCompletionsForTrusted; _majorCompleted = 0; break;
                case InquisitionRank.Respected: _minorCompleted = model.MinorCompletionsForTrusted; _majorCompleted = model.MajorCompletionsForRespected; break;
            }
            ApplyRankAttributes();
        }

        // ---- Lifecycle

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.OnPrisonerDonatedToSettlementEvent.AddNonSerializedListener(this, OnPrisonersSold);
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, OnDailyTickSettlement);
            CampaignEvents.OnIssueUpdatedEvent.AddNonSerializedListener(this, OnIssueUpdated);
            // Daily tick covers the long game, but a chapterhouse whose inquisitor hasn't
            // been placed yet (first visit on a fresh campaign) is skipped by that
            // tick. SettlementEntered catches the follow-up: same fill logic, now
            // the hero exists. Idempotent: no-op if the slot is already full.
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            // Regional-filter needs to know when a hideout empties so it can
            // stop offering that faction's bounties until vanilla refills it.
            // Only this event fires; reactivation is detected at query time.
            CampaignEvents.OnHideoutDeactivatedEvent.AddNonSerializedListener(this,
                ChapterhouseRegionalAvailability.NoteHideoutDeactivated);

            // Vanilla issue creation can target chapterhouse hosts (Inquisitor
            // or any of the 3 helpers) because their templates look like
            // ordinary notables. That occupies the Hero.Issue slot and blocks
            // BountyGen from placing on them. Silently cancel any non-Bounty
            // issue landing on a chapterhouse host — vanilla retries elsewhere.
            CampaignEvents.OnNewIssueCreatedEvent.AddNonSerializedListener(this, OnAnyIssueCreated);
        }

        private void OnAnyIssueCreated(IssueBase issue)
        {
            if (issue is BountyIssue) return;
            if (!IsChapterhouseHost(issue.IssueOwner)) return;
            TORCommon.Log(
                $"[WH] redirected vanilla issue {issue.StringId} ({issue.GetType().Name}) off chapterhouse host {issue.IssueOwner.StringId}",
                LogLevel.Info);
            issue.CompleteIssueWithCancel();
        }

        private void OnDailyTickSettlement(Settlement settlement) => TryFillChapterhouse(settlement);

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero visitor)
        {
            if (party != MobileParty.MainParty) return;
            TryFillChapterhouse(settlement);
        }

        /// <summary>
        /// Fill the chapterhouse inquisitor's offer slot if it is empty and the player
        /// is under the tier cap. Deterministic (no RNG gate) — design brief is
        /// "a chapterhouse is probably worth checking after a week"; the old 25% roll
        /// produced week-long dry spells on unlucky rolls and was the root cause
        /// of PR #46 feedback point 8. Minor rolls first; if it fills the slot,
        /// Major silently skips (single-slot vanilla constraint).
        /// </summary>
        private void TryFillChapterhouse(Settlement settlement)
        {
            if (settlement == null) return;

            var chapterhouse = settlement.LocationComplex?.GetLocationWithId("tor_witchhunter_chapterhouse");
            if (chapterhouse == null || chapterhouse.GetSceneCount() == 0) return;

            // Chapterhouse hosts that can carry a BountyIssue: the Inquisitor plus
            // the three helper witch hunters. Scout Master is deliberately not a
            // host — his dialog serves the hideout-reveal service, not bounties.
            // Order: Inquisitor first (keeps his slot dedicated to Bounties when
            // free; vanilla issues get redirected off him by OnAnyIssueCreated),
            // then helpers in whatever order HeroesWithoutParty enumerates.
            var hosts = ChapterhouseHosts(settlement).Where(h => h.Issue == null).ToList();
            if (hosts.Count == 0) return;

            // Distribute: fill Minor slots first (more common at low rank), then
            // Major. Each roll writes into the first free host and bails out of
            // its slot; the loop moves to the next free host for the next roll.
            foreach (var host in hosts)
            {
                TryRollBounty(host, BountyTier.Minor);
                if (host.Issue != null) continue;  // placed, this host done
                TryRollBounty(host, BountyTier.Major);
            }
        }

        /// <summary>
        /// Enumerates heroes at <paramref name="settlement"/> that can carry a
        /// BountyIssue — the Inquisitor template + the Helper template. Used by
        /// BountyGen (place issues) AND the vanilla-issue redirect listener
        /// (cancel non-bounties landing on these heroes).
        /// </summary>
        internal static IEnumerable<Hero> ChapterhouseHosts(Settlement settlement)
        {
            if (settlement == null) yield break;
            foreach (var h in settlement.HeroesWithoutParty)
            {
                if (!h.IsAlive) continue;
                var templateId = h.Template?.StringId;
                if (templateId == "tor_bountymaster_empire_0" ||
                    templateId == "tor_witchhunter_helper_empire_0")
                    yield return h;
            }
        }

        internal static bool IsChapterhouseHost(Hero hero)
        {
            if (hero?.CurrentSettlement == null) return false;
            var templateId = hero.Template?.StringId;
            return templateId == "tor_bountymaster_empire_0" ||
                   templateId == "tor_witchhunter_helper_empire_0";
        }

        private void TryRollBounty(Hero inquisitor, BountyTier tier)
        {
            // Per-rank cap gate — don't generate what the player can't accept.
            var cap = tier == BountyTier.Minor ? MinorBountyCap : MajorBountyCap;
            var active = tier == BountyTier.Minor ? ActiveMinorBounties() : ActiveMajorBounties();
            if (cap <= 0 || active >= cap)
            {
                var msg = $"BountyGen[{tier}] skipped at {inquisitor.CurrentSettlement?.StringId}: cap={cap} active={active}";
                TORCommon.Say(msg);
                TORCommon.Log(msg, LogLevel.Info);
                return;
            }

            // Regional-availability gate — skip the vanilla issue-registration
            // dance when no template passes the nearby-hideouts filter. Avoids
            // handing vanilla's IssueManager a factory that will return null.
            var chapterhouse = inquisitor.CurrentSettlement;
            if (chapterhouse != null)
            {
                var avoidCheck = tier == BountyTier.Minor ? _lastMinorTemplateId : _lastMajorTemplateId;
                if (BountyTemplates.PickRandom(tier, chapterhouse, avoidCheck).IsEmpty)
                {
                    var msg = $"BountyGen[{tier}] skipped at {chapterhouse.StringId}: no templates match regional filter";
                    TORCommon.Say(msg);
                    TORCommon.Log(msg, LogLevel.Info);
                    return;
                }
            }

            PotentialIssueData.StartIssueDelegate factory =
                tier == BountyTier.Minor
                    ? new PotentialIssueData.StartIssueDelegate(OnMinorBountyIssueSelected)
                    : new PotentialIssueData.StartIssueDelegate(OnMajorBountyIssueSelected);

            Campaign.Current.IssueManager.CreateNewIssue(
                new PotentialIssueData(factory, typeof(BountyIssue), IssueBase.IssueFrequency.VeryCommon),
                inquisitor);

            var placeMsg = $"BountyGen[{tier}] placed at {inquisitor.CurrentSettlement?.StringId} (issue assigned: {inquisitor.Issue != null})";
            TORCommon.Say(placeMsg);
            TORCommon.Log(placeMsg, LogLevel.Info);

            // Tell nameplate VMs to re-render — the chapterhouse icon flips to its
            // "offer available" variant when the inquisitor picks up an issue.
            SettlementPOIManagerCampaignBehavior.NotifyIconsChanged();
        }

        private IssueBase OnMinorBountyIssueSelected(in PotentialIssueData pid, Hero issueOwner) => CreateBountyIssue(issueOwner, BountyTier.Minor);
        private IssueBase OnMajorBountyIssueSelected(in PotentialIssueData pid, Hero issueOwner) => CreateBountyIssue(issueOwner, BountyTier.Major);

        private IssueBase CreateBountyIssue(Hero issueOwner, BountyTier tier)
        {
            var avoid = tier == BountyTier.Minor ? _lastMinorTemplateId : _lastMajorTemplateId;
            var chapterhouse = issueOwner.CurrentSettlement;
            var template = chapterhouse != null
                ? BountyTemplates.PickRandom(tier, chapterhouse, avoid)
                : BountyTemplates.PickRandom(tier, avoid);
            if (template.IsEmpty) return null;

            if (tier == BountyTier.Minor) _lastMinorTemplateId = template.Id;
            else                           _lastMajorTemplateId = template.Id;

            var count    = MBRandom.RandomInt(template.CountMin,    template.CountMax + 1);
            var gold     = MBRandom.RandomInt(template.GoldMin,     template.GoldMax + 1);
            var prestige = MBRandom.RandomInt(template.PrestigeMin, template.PrestigeMax + 1);
            return new BountyIssue(issueOwner, template.Id, tier, count, gold, prestige);
        }

        /// <summary>
        /// Counter bump on successful bounty completion. Fail paths bump nothing —
        /// the pending-failure flag is set from the quest's <c>OnTimedOut</c>
        /// directly against the behavior. Both tiers routed via the issue's
        /// <see cref="BountyIssue.Tier"/>.
        /// </summary>
        private void OnIssueUpdated(IssueBase issue, IssueBase.IssueUpdateDetails details, Hero relatedHero)
        {
            if (!(issue is BountyIssue bounty)) return;

            // Any state change on a bounty issue (accepted, cancelled, expired, done)
            // means the chapterhouse icon should re-evaluate — "H!" goes back to "H" once
            // the inquisitor isn't carrying an offer anymore.
            SettlementPOIManagerCampaignBehavior.NotifyIconsChanged();

            if (details == IssueBase.IssueUpdateDetails.IssueFinishedWithSuccess)
            {
                switch (bounty.Tier)
                {
                    case BountyTier.Minor: CompleteMinor(); break;
                    case BountyTier.Major: CompleteMajor(); break;
                }
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_wh_inq_minor_completed", ref _minorCompleted);
            dataStore.SyncData("_wh_inq_major_completed", ref _majorCompleted);
            dataStore.SyncData("_wh_inq_minor_failure", ref _minorFailurePending);
            dataStore.SyncData("_wh_inq_major_failure", ref _majorFailurePending);
            dataStore.SyncData("_wh_inq_last_minor_template", ref _lastMinorTemplateId);
            dataStore.SyncData("_wh_inq_last_major_template", ref _lastMajorTemplateId);
            dataStore.SyncData("_wh_inq_scout_reveal_last_used", ref _scoutRevealLastUsedAt);
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // Re-apply tier attributes on load — covers both existing saves that
            // predate the behavior (counters default to 0, no-op) and the natural
            // case where attributes were already applied in a prior session.
            ApplyRankAttributes();
        }

        /// <summary>
        /// Prisoner-donation callback. Fires on every donation (ours, Eonir's,
        /// vanilla's); checks our chapterhouse-donation flag first and bails out
        /// cleanly otherwise. Rewards are ransom-broker-style gold per troop
        /// with a 2.5× multiplier for heretical categories, plus a small
        /// prestige stipend. Hero prisoners pay a flat high-tier rate and
        /// are released via <see cref="EndCaptivityAction.ApplyByRansom"/>
        /// (matches the Eonir envoy's "release immediately" model —
        /// avoids forcing the player to micro-manage captured heroes).
        /// </summary>
        private void OnPrisonersSold(MobileParty seller, FlattenedTroopRoster roster, Settlement receiving)
        {
            if (!WitchHunterTurnInHelper.IsChapterhouseDonationActive) return;
            if (seller != MobileParty.MainParty) return;

            // Defensive: if we're not actually in a chapterhouse town, bail. Stale flag
            // from a cancelled screen would otherwise fire against the wrong town.
            var chapterhouse = receiving?.LocationComplex?.GetLocationWithId("tor_witchhunter_chapterhouse");
            if (chapterhouse == null || chapterhouse.GetSceneCount() == 0)
            {
                WitchHunterTurnInHelper.EndChapterhouseDonation();
                return;
            }

            try
            {
                int gold = 0, prestige = 0;
                foreach (var el in roster)
                {
                    gold     += WitchHunterTurnInHelper.CalculateHereticalGoldFor(el.Troop);
                    prestige += WitchHunterTurnInHelper.CalculateHereticalPrestigeFor(el.Troop);

                    if (el.Troop.IsHero && el.Troop.HeroObject != null && el.Troop.HeroObject.IsAlive)
                    {
                        // Clean release — the envoy / chapterhouse takes care of them. No vanilla
                        // execution path (that's a design non-goal; the Inquisition handles
                        // disposal off-screen).
                        EndCaptivityAction.ApplyByRansom(el.Troop.HeroObject, null);
                    }
                    else
                    {
                        // Remove from the receiving settlement's prison roster so vanilla
                        // doesn't swell the garrison with our handed-off prisoners.
                        receiving.Party.PrisonRoster.RemoveTroop(el.Troop);
                    }
                }
                if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold);
                if (prestige > 0) Hero.MainHero.AddCustomResource("Prestige", prestige);

                // Push the donation into every active bounty quest so capture-type
                // quests can tick progress. Non-capture subclasses ignore via the
                // base's no-op default. Pushed from here (not subscribed per-quest)
                // to avoid racing the suppression-flag teardown in the finally below.
                var quests = Campaign.Current?.QuestManager?.Quests;
                if (quests != null)
                {
                    foreach (var q in quests.OfType<Bounties.BountyQuest>())
                        q.OnChapterhousePrisonersDonated(roster);
                }
            }
            finally
            {
                WitchHunterTurnInHelper.EndChapterhouseDonation();
            }
        }

        /// <summary>
        /// Idempotently add the attribute flags for the current rank. Attributes
        /// are monotonic (we never remove them), matching OathGold's guild-tier
        /// attributes.
        /// </summary>
        private void ApplyRankAttributes()
        {
            var hero = Hero.MainHero;
            if (hero == null) return;
            var rank = Rank;
            if (rank >= InquisitionRank.Known     && !hero.HasAttribute(AttrKnown))     hero.AddAttribute(AttrKnown);
            if (rank >= InquisitionRank.Trusted   && !hero.HasAttribute(AttrTrusted))   hero.AddAttribute(AttrTrusted);
            if (rank >= InquisitionRank.Respected && !hero.HasAttribute(AttrRespected)) hero.AddAttribute(AttrRespected);
        }
    }
}
