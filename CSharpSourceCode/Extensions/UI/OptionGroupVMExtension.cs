using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.ViewModelCollection.GameOptions;
using TOR_Core.CampaignMechanics;

namespace TOR_Core.Extensions.UI
{
    /// <summary>
    /// Adds a group-scoped "Reset to Defaults" affordance to any
    /// <see cref="OptionGroupVM"/> whose options are backed by TOR's own
    /// <see cref="IOptionData"/> adapters. Lets the shadowed
    /// <c>OptionsGroupedPage.xml</c> render a Reset button directly under
    /// each TOR subsection, instead of at the category footer.
    /// </summary>
    /// <remarks>
    /// Detection is content-based (no registry): scan the group's Options
    /// for VMs wrapping <see cref="TORShadowOptionData"/> or
    /// <see cref="TORNumericOptionData"/>. Vanilla groups return false and
    /// the widget stays hidden.
    /// </remarks>
    [ViewModelExtension(typeof(OptionGroupVM))]
    public class OptionGroupVMExtension : BaseViewModelExtension
    {
        public OptionGroupVMExtension(ViewModel vm) : base(vm)
        {
        }

        [DataSourceProperty]
        public bool ShowTorResetButton
        {
            get
            {
                if (_vm is not OptionGroupVM group || group.Options == null) return false;
                foreach (var row in group.Options)
                {
                    var data = row?.GetOptionData();
                    if (data is TORShadowOptionData || data is TORNumericOptionData) return true;
                }
                return false;
            }
        }

        [DataSourceProperty]
        public string TorResetText => new TextObject("{=RVIKFCno}Reset to Defaults").ToString();

        public void ExecuteTorResetDefaults()
        {
            if (_vm is not OptionGroupVM group || group.Options == null) return;
            foreach (var row in group.Options)
            {
                var data = row?.GetOptionData();
                if (data is TORShadowOptionData || data is TORNumericOptionData)
                {
                    row.ResetData();
                }
            }
        }
    }
}
