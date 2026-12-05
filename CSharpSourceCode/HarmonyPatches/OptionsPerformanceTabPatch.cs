using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.Engine.Options;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.Options;
using TOR_Core.CampaignMechanics;

namespace TOR_Core.HarmonyPatches
{
    /// <summary>
    /// Appends TOR performance knobs to the vanilla Performance <see cref="OptionCategory"/>
    /// under a "The Old Realms" subsection.
    /// </summary>
    /// <remarks>
    /// Problem: no non-patch hook exists to add rows to the Performance tab.
    /// <c>OptionCategory</c> has readonly <c>BaseOptions</c> / <c>Groups</c> fields,
    /// built inside <c>OptionsProvider.GetPerformanceOptionCategory</c> and fed into
    /// <c>OptionsVM</c>'s constructor.
    /// Fix: a single postfix on <see cref="OptionsProvider.GetPerformanceOptionCategory"/>
    /// that replaces the returned category with one carrying an extra
    /// <see cref="OptionGroup"/> containing our four <see cref="IOptionData"/> entries.
    /// Row labels come from <c>str_options_type.9000x</c> / <c>str_options_description.9000x</c>
    /// variations registered in <c>global_strings.xml</c>, matching the integer
    /// <c>.ToString()</c> of the synthetic <c>ManagedOptionsType</c> values our data
    /// adapters return. The native Options VM / Gauntlet pipeline builds and renders
    /// the rows normally from that point; the secondary "Reset to Defaults" button
    /// is wired via <see cref="TOR_Core.Extensions.UI.GroupedOptionCategoryVMExtension"/>
    /// and the shadowed <c>OptionsGroupedPage.xml</c> prefab.
    /// </remarks>
    [HarmonyPatch(typeof(OptionsProvider), nameof(OptionsProvider.GetPerformanceOptionCategory))]
    public static class OptionsPerformanceTabPatch
    {
        public const int ShadowRadiusTypeId = 90001;
        public const int ShadowsDisabledTypeId = 90002;
        public const int AiLodNearTypeId = 90003;
        public const int AiLodMidTypeId = 90004;
        public const int AiLodEnabledTypeId = 90005;

        private const float AiLodNearMin = 50f;
        private const float AiLodNearMax = 500f;
        private const int AiLodNearStep = 5;

        private const float AiLodMidMin = 100f;
        private const float AiLodMidMax = 800f;
        private const int AiLodMidStep = 10;

        [HarmonyPostfix]
        public static void AppendTorPerformanceRows(ref OptionCategory __result)
        {
            var torRows = new IOptionData[]
            {
                new TORNumericOptionData(
                    ShadowRadiusTypeId,
                    TORPerformancePreferences.DefaultShadowRadiusMultiplier,
                    0f,
                    1f,
                    false,
                    0,
                    () => TORPerformancePreferences.ShadowRadiusMultiplier,
                    TORPerformancePreferences.SetShadowRadiusMultiplier),
                new TORShadowOptionData(
                    ShadowsDisabledTypeId,
                    false,
                    () => TORPerformancePreferences.ShadowsDisabled,
                    v =>
                    {
                        TORPerformancePreferences.SetShadowsDisabled(v);
                        TORPerformancePreferences.ApplyShadowsFlagImmediate();
                    }),
                new TORShadowOptionData(
                    AiLodEnabledTypeId,
                    true,
                    () => TORPerformancePreferences.AiLodEnabled,
                    TORPerformancePreferences.SetAiLodEnabled),
                new TORNumericOptionData(
                    AiLodNearTypeId,
                    TORPerformancePreferences.DefaultAiLodNearRadius,
                    AiLodNearMin,
                    AiLodNearMax,
                    true,
                    AiLodNearStep,
                    () => TORPerformancePreferences.AiLodNearRadius,
                    TORPerformancePreferences.SetAiLodNearRadius),
                new TORNumericOptionData(
                    AiLodMidTypeId,
                    TORPerformancePreferences.DefaultAiLodMidRadius,
                    AiLodMidMin,
                    AiLodMidMax,
                    true,
                    AiLodMidStep,
                    () => TORPerformancePreferences.AiLodMidRadius,
                    TORPerformancePreferences.SetAiLodMidRadius),
            };

            var torGroup = new OptionGroup(
                new TextObject("{=str_tor_performance_group}The Old Realms"),
                torRows);

            var groups = new List<OptionGroup>();
            if (__result.Groups != null)
            {
                groups.AddRange(__result.Groups);
            }
            groups.Add(torGroup);

            __result = new OptionCategory(__result.BaseOptions, groups);
        }
    }
}
