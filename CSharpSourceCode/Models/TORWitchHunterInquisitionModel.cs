using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TOR_Core.CampaignMechanics.WitchHunter;

namespace TOR_Core.Models
{
    /// <summary>
    /// Unified tuning surface for the Witch Hunter Chapterhouse feature.
    /// Rank thresholds, active-bounty caps, regional-filter + Scout Master radii,
    /// Scout Master reveal price, and the prisoner heretical multiplier all live
    /// here so designers can rebalance without chasing magic numbers across the
    /// behavior, the turn-in helper, and the regional-availability helper.
    /// Resolved via <c>Campaign.Current.Models.GetWitchHunterInquisitionModel()</c>.
    /// </summary>
    public class TORWitchHunterInquisitionModel : GameModel
    {
        public virtual int MinorCompletionsForKnown     => 5;
        public virtual int MinorCompletionsForTrusted   => 20;
        public virtual int MajorCompletionsForRespected => 5;

        public virtual int GetMinorBountyCap(InquisitionRank rank) => rank switch
        {
            InquisitionRank.Unknown   => 1,
            InquisitionRank.Known     => 2,
            InquisitionRank.Trusted   => 2,
            InquisitionRank.Respected => 3,
            _ => 0,
        };

        public virtual int GetMajorBountyCap(InquisitionRank rank) => rank switch
        {
            InquisitionRank.Trusted   => 1,
            InquisitionRank.Respected => 2,
            _ => 0,
        };

        public virtual float BountyRegionalFilterRadius => 150f;
        public virtual float ScoutMasterRevealRadius    => 150f;

        public virtual int GetScoutMasterRevealPrice(Settlement chapterhouse, Settlement hideout) => 500;

        public virtual float PrisonerHereticalMultiplier => 2.5f;
    }
}
