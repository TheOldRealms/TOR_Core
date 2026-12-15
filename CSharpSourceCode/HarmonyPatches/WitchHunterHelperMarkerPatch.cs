using System.Collections;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TOR_Core.CampaignMechanics.SettlementPOIs;

namespace TOR_Core.HarmonyPatches
{
    /// <summary>
    /// Problem: the chapterhouse helper witch hunters hold BountyIssues in their
    /// Hero.Issue slot purely so the chapterhouse can host more than one
    /// pending offer. All bounty UI runs through the Inquisitor's custom
    /// inquiry, so the vanilla "!" quest marker above the helpers' heads
    /// (and the Alt-key overlay badge next to their name) is noise — the
    /// player cannot act on it anyway.
    ///
    /// Fix: postfix <see cref="CampaignUIHelper.GetQuestStateOfHero"/> and
    /// clear the result list when the queried hero is a chapterhouse helper.
    /// Marker paths iterate the list; empty list → no marker. The method is
    /// UI-only (zero callers in gameplay DLLs, 8 in ViewModelCollection
    /// DLLs), so no game state is touched.
    ///
    /// Signature note: the return type is
    /// <c>List&lt;ValueTuple&lt;CampaignUIHelper.IssueQuestFlags, TextObject, TextObject&gt;&gt;</c>.
    /// Declaring __result as that full tuple type made Harmony throw NRE
    /// during PatchAll — probably something in its generic-arg walk when a
    /// ref parameter's tuple element is a nested enum. Declaring __result
    /// as plain <c>object</c> and reaching through the non-generic IList
    /// interface sidesteps the match entirely: Harmony accepts object as
    /// a universal __result type, and List already implements IList.Clear.
    /// </summary>
    [HarmonyPatch(typeof(CampaignUIHelper), nameof(CampaignUIHelper.GetQuestStateOfHero))]
    public static class WitchHunterHelperMarkerPatch
    {
        public static void Postfix(Hero queriedHero, object __result)
        {
            if (queriedHero?.Template?.StringId != WitchHunterChapterhousePOI.HelperTemplateId)
                return;

            (__result as IList)?.Clear();
        }
    }
}
