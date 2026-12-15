using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TOR_Core.Extensions;

namespace TOR_Core.CampaignMechanics.WitchHunter
{
    /// <summary>
    /// Per-chapterhouse query for which bandit factions have an infested hideout
    /// nearby. Drives the regional bounty filter and the Scout Master's reveal
    /// service — both ask "what's happening around this lodge?" and resolve
    /// against the live world rather than a static per-lodge allowlist.
    ///
    /// <para>Cache is day-boundary invalidated: the first call on a new calendar
    /// day clears every entry. Hideouts clearing / re-infesting mid-day won't
    /// reshuffle a lodge's result until midnight, which matches a player's
    /// typical "check back tomorrow" rhythm at a chapterhouse.</para>
    ///
    /// <para>Trust rule: <see cref="Hideout.MapFaction"/> only reports the
    /// occupying bandit clan when <see cref="Hideout.IsInfested"/> is true;
    /// when empty it falls back to "any <c>IsBanditFaction</c> clan it finds",
    /// which lies for our purposes. We always pair the two checks.</para>
    /// </summary>
    public static class ChapterhouseRegionalAvailability
    {
        private static readonly Dictionary<string, HashSet<string>> _factionCache = new();
        private static CampaignTime _cacheStamp = CampaignTime.Zero;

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
            foreach (var h in Hideout.All)
            {
                if (!h.IsInfested) continue;
                if (h.Settlement.Position.Distance(chapterhouse.Position) > radius) continue;

                var faction = h.MapFaction;
                if (faction != null) result.Add(faction.StringId);
            }

            _factionCache[chapterhouse.StringId] = result;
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
