using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.ViewModelCollection.GameOptions;
using TOR_Core.CampaignMechanics;
using TOR_Core.Utilities;

namespace TOR_Core.HarmonyPatches
{
    /// <summary>
    /// Appends two TOR shadow toggles to the vanilla Options -> Performance tab.
    /// </summary>
    /// <remarks>
    /// Problem: the Options tab list in <c>OptionsVM</c> is hard-coded as six
    /// <c>GroupedOptionCategoryVM</c> fields plus a Gauntlet prefab that references
    /// each by name; there is no registry to extend. The rows themselves come from
    /// <c>OptionCategory.BaseOptions</c> via <c>GroupedOptionCategoryVM.InitializeOptions</c>.
    /// Fix: postfix the <c>OptionsVM</c> constructor, reach into the private
    /// <c>_performanceOptionCategory</c> field, and append two
    /// <c>BooleanOptionDataVM</c>s backed by mod-owned <see cref="TORShadowOptionData"/>.
    /// <see cref="TORShadowOptionData"/> returns a synthetic <c>ManagedOptionsType</c>
    /// so <c>OptionsVM.SetConfig</c>'s non-native branch doesn't throw on the cast,
    /// while still being absent from the preset dictionaries.
    /// </remarks>
    [HarmonyPatch(typeof(OptionsVM), MethodType.Constructor,
        new[] {
            typeof(bool),
            typeof(OptionsVM.OptionsMode),
            typeof(System.Action<KeyOptionVM>),
            typeof(System.Action),
            typeof(System.Action)
        })]
    public static class OptionsPerformanceTabPatch
    {
        private const int ReducedRadiusTypeId = 90001;
        private const int ShadowsDisabledTypeId = 90002;

        [HarmonyPostfix]
        public static void AppendTorShadowRows(OptionsVM __instance)
        {
            try
            {
                var performanceCategory = AccessTools.Field(typeof(OptionsVM), "_performanceOptionCategory")
                    .GetValue(__instance) as GroupedOptionCategoryVM;
                if (performanceCategory == null) return;

                var reducedRadiusOption = new TORShadowOptionData(
                    ReducedRadiusTypeId,
                    true,
                    () => CampaignShadowSettings.ReducedRadius,
                    CampaignShadowSettings.SetReducedRadius);

                var disableShadowsOption = new TORShadowOptionData(
                    ShadowsDisabledTypeId,
                    false,
                    () => CampaignShadowSettings.ShadowsDisabled,
                    v =>
                    {
                        CampaignShadowSettings.SetShadowsDisabled(v);
                        CampaignShadowSettings.ApplyShadowsFlagImmediate();
                    });

                var group = new OptionGroupVM(
                    new TextObject("{=str_tor_performance_group}The Old Realms"),
                    __instance,
                    System.Linq.Enumerable.Empty<TaleWorlds.Engine.Options.IOptionData>());

                group.Options.Add(new BooleanOptionDataVM(
                    __instance,
                    reducedRadiusOption,
                    new TextObject("{=str_tor_performance_reduced_shadow_radius_name}TOR Reduced Campaign Shadow Radius"),
                    new TextObject("{=str_tor_performance_reduced_shadow_radius_desc}Campaign map only. Reduces the dynamic shadow cascade radius multiplier from 1.0 to 0.25. Small FPS gain with a subtle visual trade-off. Does not affect battles.")));

                group.Options.Add(new BooleanOptionDataVM(
                    __instance,
                    disableShadowsOption,
                    new TextObject("{=str_tor_performance_disable_campaign_shadows_name}TOR Disable Campaign Shadows"),
                    new TextObject("{=str_tor_performance_disable_campaign_shadows_desc}Campaign map only. Turns all campaign-map shadows off. Large FPS gain, but removes visual lighting cues. Does not affect battles.")));

                performanceCategory.Groups.Add(group);
            }
            catch (System.Exception e)
            {
                TORCommon.Log("TOR Performance options append failed: " + e.Message, NLog.LogLevel.Warn);
            }
        }
    }
}
