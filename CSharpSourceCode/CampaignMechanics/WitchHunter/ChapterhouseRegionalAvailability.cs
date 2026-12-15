using System.Collections.Generic;
using NLog;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics.WitchHunter
{
    /// <summary>
    /// Per-chapterhouse query for which bandit factions have a hideout present
    /// in the region. Drives the regional bounty filter and the Scout Master's
    /// reveal service — both ask "what's happening around this lodge?" and
    /// resolve against the live world rather than a static per-lodge allowlist.
    ///
    /// <para>Cache is day-boundary invalidated: the first call on a new calendar
    /// day clears every entry. Hideouts clearing / re-infesting mid-day won't
    /// reshuffle a lodge's result until midnight, which matches a player's
    /// typical "check back tomorrow" rhythm at a chapterhouse.</para>
    ///
    /// <para>Presence signal uses <see cref="Settlement.Culture"/> (stable) and
    /// a deactivated-hideouts set maintained from
    /// <see cref="CampaignEvents.OnHideoutDeactivatedEvent"/>. We deliberately
    /// avoid <see cref="Hideout.IsInfested"/> and <see cref="Hideout.MapFaction"/>:
    /// IsInfested flickers with raid state (both bandit parties out = temporarily
    /// false even though the hideout is a live base), and MapFaction returns a
    /// "fallback bandit clan" lie when IsInfested is false. The deactivated
    /// signal is persistent across raid cycles and only clears when the hideout
    /// actually refills (vanilla's <c>BanditSpawnCampaignBehavior.AddNewHideouts</c>
    /// does this on its own DailyTick; we detect reactivation by watching
    /// IsInfested flip back to true on a subsequent query).</para>
    /// </summary>
    public static class ChapterhouseRegionalAvailability
    {
        private static readonly Dictionary<string, HashSet<string>> _factionCache = new();
        private static CampaignTime _cacheStamp = CampaignTime.Zero;

        /// <summary>
        /// Hideout StringIds that have fired <c>OnHideoutDeactivated</c> and
        /// not yet been observed re-infested. Populated from
        /// <see cref="WitchHunterInquisitionBehavior"/>'s event listener.
        /// </summary>
        private static readonly HashSet<string> _deactivatedHideouts = new();

        public static void NoteHideoutDeactivated(Settlement hideout)
        {
            if (hideout == null) return;
            _deactivatedHideouts.Add(hideout.StringId);
            TORCommon.Log($"[WH:regional] hideout deactivated: {hideout.StringId} culture={hideout.Culture?.StringId ?? "<null>"}", LogLevel.Info);
        }

        /// <summary>
        /// Debug-only override set. Chapterhouse StringIds in this set return an
        /// empty faction list from <see cref="NearbyInfestedHideoutFactions"/>
        /// regardless of actual world state. Populated by the
        /// <c>tor.wh_force_empty_region</c> console cmd for playtesting the
        /// cross-chapterhouse hint flow without manipulating live bandit parties.
        /// </summary>
        private static readonly HashSet<string> _forcedEmpty = new();

        public static void SetForcedEmpty(string chapterhouseId, bool empty)
        {
            if (empty) _forcedEmpty.Add(chapterhouseId);
            else _forcedEmpty.Remove(chapterhouseId);
            _factionCache.Remove(chapterhouseId);   // drop stale cache so next query reflects the override
        }

        public static bool IsForcedEmpty(string chapterhouseId) => _forcedEmpty.Contains(chapterhouseId);

        public static HashSet<string> NearbyInfestedHideoutFactions(Settlement chapterhouse)
        {
            if (chapterhouse == null) return new HashSet<string>();
            if (_forcedEmpty.Contains(chapterhouse.StringId)) return new HashSet<string>();

            if (_cacheStamp.ToDays < CampaignTime.Now.ToDays)
            {
                _factionCache.Clear();
                _cacheStamp = CampaignTime.Now;
            }
            if (_factionCache.TryGetValue(chapterhouse.StringId, out var cached))
                return cached;

            var radius = Campaign.Current.Models.GetWitchHunterInquisitionModel().BountyRegionalFilterRadius;
            var result = new HashSet<string>();
            int considered = 0, skippedDead = 0, skippedFarAway = 0;
            foreach (var h in Hideout.All)
            {
                if (h.Settlement.Position.Distance(chapterhouse.Position) > radius) { skippedFarAway++; continue; }
                considered++;

                // Clear the deactivated flag if the hideout has refilled since.
                // Vanilla's BanditSpawnCampaignBehavior re-fills non-infested
                // hideouts on DailyTick; our only way to detect that is to
                // observe IsInfested flipping back to true.
                var wasDeactivated = _deactivatedHideouts.Contains(h.Settlement.StringId);
                if (wasDeactivated && h.IsInfested)
                {
                    _deactivatedHideouts.Remove(h.Settlement.StringId);
                    wasDeactivated = false;
                }
                if (wasDeactivated) { skippedDead++; continue; }

                // Culture is the stable regional-presence signal; MapFaction
                // lies when IsInfested is false, which is the common case
                // during active raid cycles. Culture doesn't flicker.
                var cultureId = h.Settlement.Culture?.StringId;
                if (!string.IsNullOrEmpty(cultureId)) result.Add(cultureId);
            }

            _factionCache[chapterhouse.StringId] = result;
            TORCommon.Log(
                $"[WH:regional] cache-miss {chapterhouse.StringId}: in-radius={considered} deadSkipped={skippedDead} " +
                $"outOfRadius={skippedFarAway} factions=[{string.Join(",", result)}]",
                LogLevel.Info);
            return result;
        }

        /// <summary>
        /// Clears the in-memory cache. Used by the regional-filter debug console
        /// command so an operator can force a fresh scan without waiting for the
        /// next day boundary.
        /// </summary>
        public static void ClearCache()
        {
            _factionCache.Clear();
            _cacheStamp = CampaignTime.Zero;
        }
    }
}
