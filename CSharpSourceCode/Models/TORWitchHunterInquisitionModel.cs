using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TOR_Core.CampaignMechanics.WitchHunter;
using TOR_Core.CampaignMechanics.WitchHunter.Bounties;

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

        public virtual int GetScoutMasterRevealPrice(Settlement chapterhouse, Settlement hideout) => 1000;

        /// <summary>
        /// Days the player must wait between Scout Master reveals at the same
        /// chapterhouse. Higher-rank witch hunters get the service faster as
        /// the Order's scouts prioritise their requests.
        /// </summary>
        public virtual int GetScoutMasterCooldownDays(InquisitionRank rank) => rank switch
        {
            InquisitionRank.Respected => 1,
            InquisitionRank.Trusted   => 2,
            _                         => 3,
        };

        public virtual float PrisonerHereticalMultiplier => 1.3f;

        /// <summary>
        /// Relative chance that a bounty of this objective type is picked out
        /// of the eligible tier pool when the Inquisitor rolls a fresh offer.
        /// A value of 0.5 means the per-template chance is half of a 1.0
        /// objective; the roll normalises across the pool so the absolute
        /// value does not matter, only the ratios. Non-positive chances fall
        /// back to a uniform pick (defence against designer typos).
        /// </summary>
        public virtual float GetObjectivePickChance(BountyObjectiveType objectiveType) => objectiveType switch
        {
            BountyObjectiveType.ClearHideout => 0.5f,
            _ => 1.0f,
        };
    }
}
