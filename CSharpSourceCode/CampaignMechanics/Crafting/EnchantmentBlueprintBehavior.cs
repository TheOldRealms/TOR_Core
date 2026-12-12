using NLog;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics.Crafting
{
    /// <summary>
    /// The campaign-wide store of enchantment blueprints the player has learned — the only
    /// place blueprint knowledge lives. Read and written through
    /// <see cref="EnchantmentBlueprints"/> rather than directly.
    ///
    /// There is no migration path off the retired per-hero lists: a save written before
    /// blueprints were centralised starts empty here, and in fact will not load cleanly at
    /// all now that <c>HeroExtendedInfo</c>'s slot 10 is gone. A new campaign is required.
    ///
    /// Persisted as a <see cref="List{T}"/> rather than a <see cref="HashSet{T}"/> because
    /// nothing in this codebase syncs a HashSet through <see cref="IDataStore"/> and the
    /// save system's container support for one is unverified. <see cref="_index"/> is the
    /// runtime lookup, rebuilt from the list on load.
    /// </summary>
    public class EnchantmentBlueprintBehavior : CampaignBehaviorBase
    {
        private List<string> _knownBlueprints = [];
        private readonly HashSet<string> _index = [];

        public static EnchantmentBlueprintBehavior Instance =>
            Campaign.Current?.GetCampaignBehavior<EnchantmentBlueprintBehavior>();

        public IReadOnlyCollection<string> Known => _index;

        /// <summary>
        /// Set-backed membership test. Exists so callers do not reach for LINQ's
        /// <c>Contains</c> on <see cref="Known"/>, which would degrade the hash lookup to a
        /// linear scan - this is called per trait inside UI population loops.
        /// </summary>
        internal bool Contains(string blueprintId) => _index.Contains(blueprintId);

        /// <summary>
        /// Only the XML check: the store is written directly by
        /// <see cref="EnchantmentBlueprints.Learn"/> rather than by listening for the
        /// learned event, which it raises itself afterwards.
        /// </summary>
        public override void RegisterEvents() =>
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => ReportBlueprintXmlErrors());

        /// <summary>Every error in every blueprint node. Skills and lores exist only once a session runs.</summary>
        public static List<BlueprintError> CheckBlueprintXml() =>
            EnchantmentHelper.GetAllBlueprintItems().SelectMany(item => BlueprintArguments.Read(item).Errors).ToList();

        /// <summary>Logs each error and shows one red summary line. Bad items stay out of every shop.</summary>
        private static void ReportBlueprintXmlErrors()
        {
            var errors = CheckBlueprintXml();
            if (errors.Count == 0) return;

            foreach (var error in errors) TORCommon.Log(error.ToMessage(), LogLevel.Error);

            var text = TORTextHelper.GetTextObject("tor_enchantment_blueprint_xml_errors",
                    "{COUNT} enchantment blueprints in tor_itemtraits.xml have errors. They are not in the shops. See the TOR log.")
                .SetTextVariable("COUNT", errors.Select(error => error.ItemId).Distinct().Count());
            InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Colors.Red));
        }

        /// <summary>
        /// Adds <paramref name="blueprintId"/> to the store. Returns false if it was already
        /// present, so <see cref="EnchantmentBlueprints.Learn"/> can tell a real grant from a
        /// repeat and avoid raising the learned event twice.
        /// </summary>
        internal bool Record(string blueprintId)
        {
            if (string.IsNullOrEmpty(blueprintId)) return false;
            if (!_index.Add(blueprintId)) return false;
            _knownBlueprints.Add(blueprintId);
            return true;
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_knownBlueprints", ref _knownBlueprints);
            _knownBlueprints ??= [];
            RebuildIndex();
        }

        private void RebuildIndex()
        {
            _index.Clear();
            foreach (var blueprintId in _knownBlueprints)
            {
                if (!string.IsNullOrEmpty(blueprintId)) _index.Add(blueprintId);
            }
        }
    }
}
