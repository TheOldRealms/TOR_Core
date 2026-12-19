using HarmonyLib;
using SandBox.ViewModelCollection.Missions.NameMarker.Targets;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.CampaignMechanics.SettlementPOIs;

namespace TOR_Core.HarmonyPatches
{
    /// <summary>
    /// Problem: chapterhouse helper witch hunters hold BountyIssues in their
    /// Hero.Issue slot so the chapterhouse can host more than one pending
    /// offer, but all bounty UI runs through the Inquisitor. The resulting
    /// "!" marker over their heads plus the Alt-key overlay badge next to
    /// their name was noise the player could not act on.
    ///
    /// Fix: prefix <see cref="MissionAgentMarkerTargetVM.UpdateQuestStatus"/>
    /// and skip vanilla's marker computation when the marker's target
    /// agent is a chapterhouse helper hero. No markers get added for
    /// helpers; the Inquisitor and every other NPC still run the vanilla
    /// path unchanged.
    ///
    /// Scheduled via the <c>LatePatches</c> category so registration runs
    /// from <c>OnGameInitializationFinished</c>, not <c>OnSubModuleLoad</c>.
    /// Resolving this target at load-time triggers Mono's eager type-init
    /// on <c>CampaignUIHelper</c> (same assembly), whose static constructor
    /// NREs against an unloaded <c>GameTexts</c> table on Linux/Proton.
    /// Mirrors the <c>CampaignMapLevitationPatches</c> precedent in this
    /// folder: patches that touch late-initialized state belong in the
    /// late category. Shipping Harmony patches (<c>AmbushScoreboardPatch</c>,
    /// <c>AmbushResetDeploymentPatch</c>) don't hit the issue only because
    /// their targets live in types that don't reference CampaignUIHelper's
    /// static state from their method bodies.
    /// </summary>
    [HarmonyPatch]
    [HarmonyPatchCategory("LatePatches")]
    public static class WitchHunterHelperMarkerPatch
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MissionAgentMarkerTargetVM), nameof(MissionAgentMarkerTargetVM.UpdateQuestStatus))]
        static bool Prefix(MissionAgentMarkerTargetVM __instance)
        {
            var hero = (__instance?.Target?.Character as CharacterObject)?.HeroObject;
            if (hero?.Template?.StringId == WitchHunterChapterhousePOI.HelperTemplateId)
                return false;
            return true;
        }
    }
}
