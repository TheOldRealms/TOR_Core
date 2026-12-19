using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TOR_Core.Extensions;

namespace TOR_Core.CampaignMechanics.WitchHunter
{
    /// <summary>
    /// Scout Master's paid hideout-reveal service. Pays the Order a flat fee
    /// (per <see cref="Models.TORWitchHunterInquisitionModel.GetScoutMasterRevealPrice"/>)
    /// in exchange for revealing the nearest infested-but-unknown bandit
    /// hideout on the campaign map.
    ///
    /// <para>Deliberately does NOT fire <c>CampaignEventDispatcher.OnHideoutSpotted</c>
    /// after flipping <see cref="Settlement.IsVisible"/>. Vanilla's hourly auto-spot
    /// (<c>HideoutCampaignBehavior.HourlyTickSettlement</c>) fires that event, whose
    /// receiver calls <c>SkillLevelingManager.OnHideoutSpotted</c> and grants Scouting
    /// XP. This is a paid reveal, not a skill-earned spot — no XP should move.</para>
    /// </summary>
    public static class ScoutMasterHideoutService
    {
        /// <summary>
        /// Attempts to reveal the nearest infested, player-unknown hideout
        /// within the model's <c>ScoutMasterRevealRadius</c> of the given
        /// chapterhouse. Returns <c>false</c> (without side effects) if no
        /// candidate exists or the player can't afford the fee.
        /// </summary>
        public static bool TryReveal(Settlement chapterhouse, out Settlement revealed)
        {
            revealed = null;
            if (chapterhouse == null) return false;

            var pick = PeekNearest(chapterhouse);
            if (pick == null) return false;

            var model = Campaign.Current.Models.GetWitchHunterInquisitionModel();
            var price = model.GetScoutMasterRevealPrice(chapterhouse, pick.Settlement);
            if (Hero.MainHero.Gold < price) return false;

            pick.Settlement.IsVisible = true;
            // Pin the revealed hideout on the map so the player can find it
            // after leaving the chapterhouse. Vanilla-tracked settlements render
            // with the standard hostile-hideout nameplate once the player
            // re-enters the campaign map.
            Campaign.Current.VisualTrackerManager?.RegisterObject(pick.Settlement);
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price);
            revealed = pick.Settlement;
            return true;
        }

        /// <summary>True iff at least one infested-and-unknown hideout is in reveal radius.</summary>
        public static bool HasRevealableHideout(Settlement chapterhouse) =>
            PeekNearest(chapterhouse) != null;

        /// <summary>
        /// Nearest candidate without side effects. Used by dialog conditions to
        /// test eligibility and by <see cref="TryReveal"/> to pick the target.
        /// </summary>
        public static Hideout PeekNearest(Settlement chapterhouse)
        {
            if (chapterhouse == null) return null;
            var radius = Campaign.Current.Models.GetWitchHunterInquisitionModel().ScoutMasterRevealRadius;

            Hideout best = null;
            float bestDistSq = float.MaxValue;
            foreach (var h in Hideout.All)
            {
                if (!h.IsInfested) continue;                 // only active hideouts
                if (h.Settlement.IsVisible) continue;        // skip ones the player already sees

                var dsq = h.Settlement.Position.DistanceSquared(chapterhouse.Position);
                if (dsq > radius * radius) continue;
                if (dsq < bestDistSq) { bestDistSq = dsq; best = h; }
            }
            return best;
        }
    }
}
