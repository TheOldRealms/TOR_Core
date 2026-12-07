using HarmonyLib;
using SandBox.ViewModelCollection.Nameplate;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CampaignBehaviors.AiBehaviors;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TOR_Core.CampaignMechanics;

namespace TOR_Core.HarmonyPatches;

/// <summary>
/// Harmony patches that apply <see cref="AiThinkLod"/>-based gating to vanilla
/// per-entity tick methods, so distant entities don't pay the full per-tick cost.
/// </summary>
/// <remarks>
/// Problem:
///   The Nov 2026 BCA capture showed vanilla methods dominating campaign-map CPU,
///   with <c>PoliticalStagnationAndBorderIncidentCampaignBehavior.HourlyTickSettlement</c>
///   at 9.88 s cumulative / 362k calls. The report labelled this "Political
///   Stagnation" but the actual work is a spatial scan via
///   <c>MobileParty.StartFindingLocatablesAroundPosition</c> around every settlement
///   to compute nearby threat/ally intensities that feed defensive AI decisions.
///   Those fields only matter where the player can observe or interact with the
///   downstream AI behaviour, i.e. for settlements near the player.
///
/// Fix:
///   Prefix coarsens the call cadence by distance tier, instead of skipping
///   entirely. Vanilla's own 3-hour internal gate still applies on top, so our
///   gate only takes effect when its period exceeds 3 hours.
///
///   * Near: pass every call. Effective work cadence = 3h (vanilla default).
///   * Mid:  pass 1-in-6 calls, staggered by settlement hash. Effective ~6h.
///   * Far:  pass 1-in-12 calls, staggered. Effective ~12h.
///
///   Threat/ally values for Mid/Far still evolve, just coarsely. Catch-up on
///   player approach is natural: when the tier flips to Near the gate opens
///   and vanilla's internal elapsed-time check runs the full update on the
///   next matching tick.
///
/// Measurement:
///   Separate prefix+postfix pair records executed calls under
///   <c>Vanilla.PoliticalStagnation.HourlyTickSettlement</c>. Count × mean after
///   this patch lands indicates post-gating cost; compare against the pre-patch
///   baseline (9.88 s / 362k from the BCA report, or a fresh capture before this
///   patch is deployed) to measure the win.
///
/// Scope:
///   First application of AiThinkLod gating. If this validates, the same pattern
///   extends to <c>AiPartyThinkBehavior.PartyHourlyAiTick</c>,
///   <c>RecruitmentCampaignBehavior.HourlyTickParty</c>, and similar vanilla hot
///   paths. Delete this file (and <c>AiThinkLod.cs</c>) to remove.
/// </remarks>
public static class AiThinkLodPatches
{
    /// <summary>
    /// Why skipping the whole method (scan + decay bundled) is correct here,
    /// and why decoupling them would be worse. Kept as documentation because
    /// the instinct to "let decay run every hour and only throttle the scan"
    /// looks right on the surface but breaks the equilibrium behind these
    /// intensity values.
    /// </summary>
    /// <remarks>
    /// Vanilla's body pairs a spatial scan (via <c>UpdateNearbyValues</c>,
    /// which <c>+=</c>'s each nearby party's contribution <c>S</c> into
    /// <c>NearbyLandThreatIntensity</c> / <c>NearbyLandAllyIntensity</c>)
    /// with a multiplicative decay (<c>*= 0.85</c> for threat, <c>*= 0.8</c>
    /// for ally). The two together form a first-order low-pass estimator of
    /// "how contested is this place?". At equilibrium, each tick is
    /// <c>X_next = X · (1 − d) + S</c>, which solves to:
    /// <code>
    ///   X* = S / d
    /// </code>
    /// For vanilla's 0.85 decay (d = 0.15), that's <c>X* ≈ 6.67 S</c>, where
    /// <c>S</c> is the average per-scan contribution. <c>S</c> depends only on
    /// what parties are nearby, not on how often we scan — each scan is a
    /// snapshot. So the steady-state value is a function of decay rate and
    /// scan contribution, independent of scan frequency.
    ///
    /// Our tier gate slows the whole method body. Each gated tick still runs
    /// one scan and one decay together, so the recurrence stays
    /// <c>X_next = X · 0.85 + S</c>, and <c>X* = S / 0.15 ≈ 6.67 S</c> — same
    /// equilibrium as vanilla. What changes is transient response: the time
    /// to reach equilibrium when a new party appears is proportional to tick
    /// period, so Mid settlements take ~2× longer than vanilla to register a
    /// new threat, Far settlements ~4× longer. For settlements the player
    /// can't observe, that lag is exactly the LOD trade-off we want.
    ///
    /// Decoupling (run decay every vanilla 3h cycle, gate only the scan) is
    /// what the review instinct suggested. The math falls over though — if
    /// decay fires k times per scan, the recurrence over one full cycle is
    /// <c>X_next = X · 0.85^k + S</c>, giving <c>X* = S / (1 − 0.85^k)</c>:
    /// <list type="bullet">
    ///   <item>Mid (k=2, scan every 6h, decay every 3h): <c>X* ≈ 3.5 S</c>, about half of vanilla.</item>
    ///   <item>Far (k=4, scan every 12h, decay every 3h): <c>X* ≈ 2.1 S</c>, about a third.</item>
    /// </list>
    /// That's a permanent under-estimate of threat/ally intensity for Mid/Far
    /// settlements, feeding the defensive AI model wrong steady-state inputs.
    /// A biased estimator is worse than a slower one.
    ///
    /// The right fix if transient response lag ever matters would be a
    /// transpiler that re-tunes the decay constant to match the gated scan
    /// cadence (e.g. use 0.85^(gate_hours / 3h) per gated tick), preserving
    /// both equilibrium and transient speed. Not worth it until gameplay
    /// testing shows the lag is visible.
    /// </remarks>
    [HarmonyPatch(typeof(PoliticalStagnationAndBorderIncidentCampaignBehavior), "HourlyTickSettlement")]
    public static class PoliticalStagnationHourlyTickSettlementLodPatch
    {
        private const int MidPeriodHours = 6;
        private const int FarPeriodHours = 12;

        [HarmonyPrefix]
        public static bool Prefix(Settlement settlement)
        {
            if (!TORPerformancePreferences.AiLodEnabled) return true;
            if (settlement == null) return true;
            var tier = AiThinkLod.GetTier(settlement);
            if (tier == AiThinkLod.Tier.Near) return true;

            int hour = (int)CampaignTime.Now.ToHours;
            // Stagger via settlement hash so Mid/Far ticks don't synchronise onto
            // the same in-game hour. Masking the sign bit keeps modulo non-negative.
            int offset = settlement.StringId.GetHashCode() & 0x7FFFFFFF;
            int period = tier == AiThinkLod.Tier.Mid ? MidPeriodHours : FarPeriodHours;
            return ((hour + offset) % period) == 0;
        }
    }

    /// <summary>
    /// Tier-based cadence gate on <c>MapEvent.Update</c>. Called per-frame per-event
    /// by <c>MapEventManager.Tick</c>. The expensive combat work inside vanilla's
    /// body is already time-gated via <c>_nextSimulationTime.IsPast</c>, so this
    /// gate saves the cheap state-check overhead that fires every frame per event.
    /// </summary>
    /// <remarks>
    /// Cadence by tier (frame-based, not in-game-time-based):
    /// <list type="bullet">
    ///   <item>Near: pass every frame. Full vanilla responsiveness.</item>
    ///   <item>Mid:  pass 1-in-4 frames staggered by event hash.</item>
    ///   <item>Far:  pass 1-in-16 frames staggered.</item>
    /// </list>
    ///
    /// In-game battle duration is preserved because vanilla's internal
    /// <c>_nextSimulationTime</c> uses <c>CampaignTime</c>, which advances
    /// regardless of whether <c>Update</c> fired. When the gate finally opens, the
    /// vanilla body sees "sim time is well past" and runs the overdue sim session
    /// in one go. Casualties, retreats, outcomes all identical. Only the
    /// wall-clock latency between "sim is due" and "sim actually runs" shifts.
    ///
    /// Safety: skips gating for player-involved map events so the player's own
    /// battles behave exactly like vanilla. Also skips gating for raid events —
    /// <see cref="RaidEventComponent.Update"/> is the only
    /// <c>MapEventComponent.Update</c> override in vanilla, and it reads
    /// <c>CampaignTime.DeltaTime.ToHours</c> as a per-call accumulator
    /// multiplier in <c>DefaultRaidModel.CalculateHitDamage</c>. Skipping Update
    /// calls makes the accumulator miss the skipped frames' time contribution
    /// (the delta is per-frame-only, not cumulative), which permanently slows
    /// raid damage by the skip ratio rather than just delaying it.
    ///
    /// If this LOD is ever extended to <c>SiegeEventManager.Tick</c> or
    /// <c>SiegeEvent.Tick</c>, siege engine construction and bombard damage
    /// have the same accumulator shape and would hit the same bug class.
    /// </remarks>
    [HarmonyPatch(typeof(MapEvent), "Update")]
    public static class MapEventUpdateLodPatch
    {
        private const int MidPeriodFrames = 4;
        private const int FarPeriodFrames = 16;

        [HarmonyPrefix]
        public static bool Prefix(MapEvent __instance)
        {
            if (!TORPerformancePreferences.AiLodEnabled) return true;
            if (__instance == null) return true;
            // Never gate the player's own battle. MapEventManager.Tick already
            // short-circuits for the non-raid player event, but IsRaid cases still
            // reach here — keep them full speed.
            if (MobileParty.MainParty != null && __instance == MobileParty.MainParty.MapEvent) return true;
            // Never gate raids: RaidEventComponent.Update accumulates per-call
            // damage scaled by CampaignTime.DeltaTime, which is reset each frame.
            // Skipping calls permanently slows the raid rather than catching up.
            if (__instance.IsRaid) return true;

            var tier = AiThinkLod.GetTier(__instance);
            if (tier == AiThinkLod.Tier.Near) return true;

            int frame = AiThinkLod.CurrentFrame;
            int offset = __instance.GetHashCode() & 0x7FFFFFFF;
            int period = tier == AiThinkLod.Tier.Mid ? MidPeriodFrames : FarPeriodFrames;
            return ((frame + offset) % period) == 0;
        }
    }

    /// <summary>
    /// Zoom-aware shortcut on the per-settlement nameplate update. Called from
    /// <c>SettlementNameplatesVM.Update</c> inside a <c>TWParallel.For</c> over all
    /// ~1,100 settlement nameplates every frame. The expensive bit is
    /// <c>MBWindowManager.WorldToScreenInsideUsableArea</c> inside
    /// <c>CalculatePosition</c>. Vanilla's own <c>IsVisible</c> gate decides the
    /// nameplate is hidden at high camera altitude for non-fortifications
    /// (z &gt; 200) and non-towns (z &gt; 400), but only AFTER running the
    /// WorldToScreen projection. Mirror that decision up-front and force-write
    /// the two bind fields vanilla would have written, so the sequential
    /// <c>RefreshBindValues()</c> pass still sees consistent state.
    /// </summary>
    /// <remarks>
    /// Previous implementation used a flat 300f world-distance cull that fully
    /// short-circuited the method. That left <c>_bindIsVisibleOnMap</c> and
    /// <c>_bindPosition</c> frozen at their last-computed values for culled
    /// settlements. Zoom-out moved more settlements out of range, their updates
    /// were skipped, and on zoom-in the stale screen coordinates rendered as a
    /// half-ring of ghost nameplates where they had been pinned pre-zoom.
    ///
    /// New gate mirrors vanilla's own tiered importance filter
    /// (SettlementNameplateVM.IsVisible):
    ///   - cameraPosition.z &gt; 400f &amp;&amp; !Settlement.IsTown:          force-hide
    ///   - cameraPosition.z &gt; 200f &amp;&amp; !Settlement.IsFortification:  force-hide
    ///   - otherwise:                                                          let vanilla run
    ///
    /// Player-tracked settlements (IsTracked) are always visible by vanilla's
    /// rules, so they short-circuit to "let vanilla run" too.
    ///
    /// Force-hide writes <c>_bindIsVisibleOnMap = false</c> and
    /// <c>_bindPosition = (-1000, -1000)</c> via field-ref accessors. Those are
    /// exactly the values <c>RefreshPosition</c> would assign in vanilla after
    /// <c>IsVisible</c> returned false. The sequential pass then copies them to
    /// the public DataSourceProperties and the UI hides the widget correctly.
    /// </remarks>
    [HarmonyPatch(typeof(SettlementNameplateVM), "UpdateNameplateMT")]
    public static class SettlementNameplateUpdateMTLodPatch
    {
        private static readonly AccessTools.FieldRef<SettlementNameplateVM, bool> _bindIsVisibleOnMap =
            AccessTools.FieldRefAccess<SettlementNameplateVM, bool>("_bindIsVisibleOnMap");
        private static readonly AccessTools.FieldRef<SettlementNameplateVM, Vec2> _bindPosition =
            AccessTools.FieldRefAccess<SettlementNameplateVM, Vec2>("_bindPosition");

        [HarmonyPrefix]
        public static bool Prefix(SettlementNameplateVM __instance, Vec3 cameraPosition)
        {
            var settlement = __instance?.Settlement;
            if (settlement == null) return true;
            if (__instance.IsTracked) return true;

            bool forceHide = cameraPosition.z > 400f
                ? !settlement.IsTown
                : cameraPosition.z > 200f && !settlement.IsFortification;
            if (!forceHide) return true;

            _bindIsVisibleOnMap(__instance) = false;
            _bindPosition(__instance) = new Vec2(-1000f, -1000f);
            return false;
        }
    }

    /// <summary>
    /// Tier-based cadence gate on <c>AiPartyThinkBehavior.PartyHourlyAiTick</c>.
    /// Mid/Far tier parties fall through only once per period; the full method
    /// is skipped the other times.
    /// </summary>
    /// <remarks>
    /// Vanilla <c>PartyHourlyAiTick</c> ends with an unconditional
    /// <c>mobileParty.Ai.HourCounter++</c>. Other TOR code (notably
    /// <c>TORCustomSettlementCampaignBehavior.OnAiTick</c>, same
    /// <c>TickPartialHourlyAiEvent</c> subscriber) reads that counter as its
    /// own LOD clock: <c>HourCounter % 6</c>. Fully short-circuiting the
    /// vanilla call would freeze the counter for skipped parties and silently
    /// break those downstream gates. So when we skip we increment HourCounter
    /// ourselves before returning false, matching what vanilla would have
    /// done at the end of the method.
    /// </remarks>
    [HarmonyPatch(typeof(AiPartyThinkBehavior), "PartyHourlyAiTick")]
    public static class AiPartyThinkPartyHourlyAiTickLodPatch
    {
        private const int MidPeriodHours = 4;
        private const int FarPeriodHours = 8;

        [HarmonyPrefix]
        public static bool Prefix(MobileParty mobileParty)
        {
            if (!TORPerformancePreferences.AiLodEnabled) return true;
            if (mobileParty == null || mobileParty == MobileParty.MainParty) return true;
            // Respect vanilla's explicit rethink request. Battles, encounters,
            // settlement entry, and war-related events set this flag so the AI
            // reacts within one tick; don't gate past it.
            if (mobileParty.Ai != null && mobileParty.Ai.RethinkAtNextHourlyTick) return true;

            var tier = AiThinkLod.GetTier(mobileParty);
            if (tier == AiThinkLod.Tier.Near) return true;

            int hour = (int)CampaignTime.Now.ToHours;
            int offset = mobileParty.StringId.GetHashCode() & 0x7FFFFFFF;
            int period = tier == AiThinkLod.Tier.Mid ? MidPeriodHours : FarPeriodHours;
            if (((hour + offset) % period) == 0) return true;

            // Skipping vanilla this hour. Advance HourCounter so other listeners on
            // the same TickPartialHourlyAiEvent (TORCustomSettlement OnAiTick's
            // HourCounter % 6 gate) don't freeze for Mid/Far parties.
            if (mobileParty.Ai != null) mobileParty.Ai.HourCounter++;
            return false;
        }
    }
}
