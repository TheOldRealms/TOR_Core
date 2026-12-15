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
    /// Signature note: an earlier attempt patched
    /// <c>CampaignUIHelper.GetQuestStateOfHero</c> and declared
    /// <c>__result</c> as the method's full
    /// <c>List&lt;ValueTuple&lt;CampaignUIHelper.IssueQuestFlags, TextObject, TextObject&gt;&gt;</c>.
    /// The first version used the wrong nested enum
    /// (<c>GameMenuOption.IssueQuestFlags</c>) and Harmony correctly
    /// refused the signature. The second used the right nested enum and
    /// Harmony threw NullReferenceException during PatchAll, with no
    /// stacktrace — something in its generic-arg walk tripped on the
    /// nested-enum tuple. Using plain <c>object __result</c> also NREd.
    /// Switching to this parent-level void method sidesteps the tuple
    /// signature entirely and matches the shape of the other working
    /// TOR Harmony patches (<c>AmbushScoreboardPatch</c>,
    /// <c>AmbushResetDeploymentPatch</c>).
    /// </summary>
    [HarmonyPatch(typeof(MissionAgentMarkerTargetVM), nameof(MissionAgentMarkerTargetVM.UpdateQuestStatus))]
    public static class WitchHunterHelperMarkerPatch
    {
        static bool Prefix(MissionAgentMarkerTargetVM __instance)
        {
            var hero = (__instance?.Target?.Character as CharacterObject)?.HeroObject;
            if (hero?.Template?.StringId == WitchHunterChapterhousePOI.HelperTemplateId)
                return false;
            return true;
        }
    }
}
