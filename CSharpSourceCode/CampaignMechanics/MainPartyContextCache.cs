using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TOR_Core.CampaignMechanics.TORCustomSettlement.Component;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics;

/// <summary>
/// Hourly-refreshed snapshot of what sits near <see cref="MobileParty.MainParty"/> on the
/// campaign map. Callsites that previously called <see cref="TORCommon.FindNearestSettlement"/>
/// inside predicates or per-frame VM updates can read these cached references instead.
/// </summary>
/// <remarks>
/// Not serialised; rebuilt on session launch and at the top of every hourly tick inside
/// <see cref="CustomEvents.CustomEventsCampaignBehavior"/>. For tighter per-callsite
/// radii than the cache's scan window, use the <c>GetNearby*</c> helpers which apply an
/// additional squared-distance check against the cached candidate.
/// </remarks>
public static class MainPartyContextCache
{
    /// <summary>
    /// Scan radius used when refreshing the cache. Chosen to cover the widest radius
    /// any TOR callsite uses (<c>FindNearestSettlement(MainParty, 150f, ...)</c> in the
    /// InkStory variants). Smaller-radius callsites re-check distance via
    /// <see cref="GetNearbyTown"/> / <see cref="GetNearbySettlement"/> /
    /// <see cref="GetNearbyCursedSite"/>.
    /// </summary>
    private const float ScanRadius = 150f;

    private static Settlement _nearestSettlement;
    private static Settlement _nearestTown;
    private static Settlement _nearestCursedSite;
    private static bool _primed;

    /// <summary>
    /// Nearest settlement to the main party within <see cref="ScanRadius"/>.
    /// On first read before <see cref="Refresh"/> has ever been called, primes
    /// the cache lazily so UI consumers that run before
    /// <c>CustomEventsCampaignBehavior.OnSessionStart</c> still get a correct
    /// value instead of null.
    /// </summary>
    public static Settlement NearestSettlement
    {
        get { EnsurePrimed(); return _nearestSettlement; }
    }

    /// <summary>
    /// Nearest town to the main party within <see cref="ScanRadius"/>. See
    /// <see cref="NearestSettlement"/> for the lazy-prime semantics.
    /// </summary>
    public static Settlement NearestTown
    {
        get { EnsurePrimed(); return _nearestTown; }
    }

    /// <summary>
    /// Nearest cursed site to the main party within <see cref="ScanRadius"/>.
    /// See <see cref="NearestSettlement"/> for the lazy-prime semantics.
    /// </summary>
    public static Settlement NearestCursedSite
    {
        get { EnsurePrimed(); return _nearestCursedSite; }
    }

    public static string NearestTownCultureId => NearestTown?.Culture?.StringId;

    /// <summary>
    /// First-read fallback. If no explicit <see cref="Refresh"/> has run yet
    /// (e.g. a UI reads the cache before <c>CustomEventsCampaignBehavior</c>
    /// has had a chance to prime it on session launch), do one scan. After
    /// that the hourly tick keeps the values current and this is a no-op.
    /// </summary>
    private static void EnsurePrimed()
    {
        if (_primed) return;
        Refresh();
    }

    /// <summary>
    /// Recomputes all cached references against the current <see cref="MobileParty.MainParty"/>
    /// position. Called at session launch and at the top of each hourly tick.
    /// </summary>
    /// <remarks>
    /// Single spatial query + single-pass evaluation. Previously this did three
    /// independent <see cref="TORCommon.FindNearestSettlement"/> calls, which
    /// meant 3× <c>StartFindingLocatablesAroundPosition</c> grid queries plus
    /// 3× path-aware <c>MapDistanceModel.GetDistance</c> sweeps even though
    /// all three queries covered the same 150f window. Now we walk the window
    /// once, compute squared Euclidean distance per candidate, and update
    /// three winners in-flight. Switching to squared Euclidean also brings
    /// <c>Refresh()</c> into alignment with the consumer-side
    /// <see cref="WithinRadius"/> check (which also uses squared Euclidean)
    /// so the "nearest" we cache is measured the same way callers filter it.
    /// </remarks>
    public static void Refresh()
    {
        _primed = true;
        var main = MobileParty.MainParty;
        if (main == null)
        {
            _nearestSettlement = null;
            _nearestTown = null;
            _nearestCursedSite = null;
            return;
        }

        Settlement nearest = null;
        Settlement nearestTown = null;
        Settlement nearestCursed = null;
        float nearestSq = float.MaxValue;
        float nearestTownSq = float.MaxValue;
        float nearestCursedSq = float.MaxValue;

        var mainPos = main.Position;
        var search = Settlement.StartFindingLocatablesAroundPosition(mainPos.ToVec2(), ScanRadius);
        for (var s = Settlement.FindNextLocatable(ref search); s != null; s = Settlement.FindNextLocatable(ref search))
        {
            float dSq = mainPos.DistanceSquared(s.GatePosition);
            if (dSq < nearestSq)
            {
                nearestSq = dSq;
                nearest = s;
            }
            if (s.IsTown && dSq < nearestTownSq)
            {
                nearestTownSq = dSq;
                nearestTown = s;
            }
            if (s.SettlementComponent is CursedSiteComponent && dSq < nearestCursedSq)
            {
                nearestCursedSq = dSq;
                nearestCursed = s;
            }
        }

        _nearestSettlement = nearest;
        _nearestTown = nearestTown;
        _nearestCursedSite = nearestCursed;
    }

    /// <summary>
    /// Returns the cached nearest town if it is within <paramref name="radius"/> of the
    /// main party right now, otherwise null. Uses squared Euclidean distance to the
    /// town's gate position.
    /// </summary>
    public static Settlement GetNearbyTown(float radius) => WithinRadius(NearestTown, radius);

    /// <summary>
    /// Returns the cached nearest settlement (any kind) if it is within
    /// <paramref name="radius"/> of the main party right now, otherwise null.
    /// </summary>
    public static Settlement GetNearbySettlement(float radius) => WithinRadius(NearestSettlement, radius);

    /// <summary>
    /// Returns the cached nearest cursed site if it is within <paramref name="radius"/>
    /// of the main party right now, otherwise null.
    /// </summary>
    public static Settlement GetNearbyCursedSite(float radius) => WithinRadius(NearestCursedSite, radius);

    /// <summary>
    /// Shared squared-distance gate for the Get-nearby helpers.
    /// </summary>
    private static Settlement WithinRadius(Settlement cached, float radius)
    {
        if (cached == null) return null;
        var main = MobileParty.MainParty;
        if (main == null) return null;
        return main.Position.DistanceSquared(cached.GatePosition) < radius * radius ? cached : null;
    }
}
