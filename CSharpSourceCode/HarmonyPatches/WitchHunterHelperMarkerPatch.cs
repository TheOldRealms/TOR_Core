using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Localization;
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
    /// Fix: prefix <see cref="CampaignUIHelper.GetQuestStateOfHero"/> and
    /// return an empty flag list when the queried hero is a chapterhouse
    /// helper. The method is UI-only (zero callers in the gameplay DLLs,
    /// 8 in the ViewModelCollection DLLs), so skipping it suppresses the
    /// marker without touching any game state.
    ///
    /// Signature note: the tuple uses <c>CampaignUIHelper.IssueQuestFlags</c>,
    /// the nested enum on this type. Confused with the similarly-named
    /// <c>GameMenuOption.IssueQuestFlags</c> in a first pass; Harmony
    /// silently failed to match that signature and the patch never ran.
    /// Only ilspycmd's IL dump surfaced the nested path, not the C# view.
    /// </summary>
    [HarmonyPatch(typeof(CampaignUIHelper), nameof(CampaignUIHelper.GetQuestStateOfHero))]
    public static class WitchHunterHelperMarkerPatch
    {
        public static bool Prefix(Hero queriedHero,
            ref List<(CampaignUIHelper.IssueQuestFlags, TextObject, TextObject)> __result)
        {
            if (queriedHero?.Template?.StringId != WitchHunterChapterhousePOI.HelperTemplateId)
                return true;

            __result = new List<(CampaignUIHelper.IssueQuestFlags, TextObject, TextObject)>();
            return false;
        }
    }
}
