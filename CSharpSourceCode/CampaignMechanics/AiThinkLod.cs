using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace TOR_Core.CampaignMechanics;

/// <summary>
/// Stateless tier classification for campaign entities based on Euclidean distance to
/// <see cref="MobileParty.MainParty"/>. Used by Harmony prefixes to coarsen or skip
/// vanilla per-entity ticks for distant parties/settlements, and by future TOR code
/// that wants to self-gate.
/// </summary>
/// <remarks>
/// Default thresholds derived from campaign-map landmarks:
/// <list type="bullet">
///   <item>Near (default 185): Altdorf to Middenheim distance. Player can plausibly
///   see or interact with entities within this range.</item>
///   <item>Mid (default 300): roughly "a neighbouring kingdom away". Updates still matter
///   for background AI consistency.</item>
///   <item>Far (beyond Mid): distant from the player. Safe to coarsen or skip
///   updates whose output only matters to AI, not visibility.</item>
/// </list>
/// Radii are tunable at runtime via Options -> Performance (wired through
/// <see cref="TORPerformancePreferences"/>). Setters recompute the squared value
/// so <see cref="FromDistanceSq"/> stays branch-friendly.
/// No cache: a single <c>DistanceSquared</c> compute per call is already in the
/// low-nanoseconds range.
/// </remarks>
public static class AiThinkLod
{
    private static float _nearRadius = TORPerformancePreferences.DefaultAiLodNearRadius;
    private static float _midRadius = TORPerformancePreferences.DefaultAiLodMidRadius;
    private static float _nearRadiusSq = TORPerformancePreferences.DefaultAiLodNearRadius * TORPerformancePreferences.DefaultAiLodNearRadius;
    private static float _midRadiusSq = TORPerformancePreferences.DefaultAiLodMidRadius * TORPerformancePreferences.DefaultAiLodMidRadius;

    public static float NearRadius
    {
        get => _nearRadius;
        set
        {
            _nearRadius = value;
            _nearRadiusSq = value * value;
        }
    }

    public static float MidRadius
    {
        get => _midRadius;
        set
        {
            _midRadius = value;
            _midRadiusSq = value * value;
        }
    }

    public enum Tier
    {
        Near,
        Mid,
        Far,
    }

    /// <summary>
    /// Monotonically increasing frame counter, updated once per application tick by
    /// <c>SubModule.OnApplicationTick</c>. Used by frame-based gates on per-frame
    /// vanilla methods (e.g. <see cref="MapEvent.Update"/>) to stagger their pass
    /// windows without per-entity state.
    /// </summary>
    public static int CurrentFrame { get; private set; }

    /// <summary>
    /// Advances <see cref="CurrentFrame"/>. Called from <c>SubModule.OnApplicationTick</c>.
    /// </summary>
    public static void TickFrame() => CurrentFrame++;

    public static Tier GetTier(MobileParty party)
    {
        if (party == null) return Tier.Far;
        var main = MobileParty.MainParty;
        if (main == null) return Tier.Far;
        return FromDistanceSq(main.Position.DistanceSquared(party.Position));
    }

    public static Tier GetTier(Settlement settlement)
    {
        if (settlement == null) return Tier.Far;
        var main = MobileParty.MainParty;
        if (main == null) return Tier.Far;
        return FromDistanceSq(main.Position.DistanceSquared(settlement.GatePosition));
    }

    public static Tier GetTier(MapEvent mapEvent)
    {
        if (mapEvent == null) return Tier.Far;
        var main = MobileParty.MainParty;
        if (main == null) return Tier.Far;
        return FromDistanceSq(main.Position.DistanceSquared(mapEvent.Position));
    }

    private static Tier FromDistanceSq(float distSq)
    {
        if (distSq < _nearRadiusSq) return Tier.Near;
        if (distSq < _midRadiusSq) return Tier.Mid;
        return Tier.Far;
    }
}
