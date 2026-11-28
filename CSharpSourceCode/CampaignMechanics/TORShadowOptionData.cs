using System;
using TaleWorlds.Engine.Options;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.CampaignMechanics
{
    /// <summary>
    /// <see cref="IBooleanOptionData"/> adapter that backs a vanilla Performance-tab
    /// toggle with a mod-owned static bool in <see cref="TORPerformancePreferences"/>.
    /// </summary>
    /// <remarks>
    /// Vanilla <c>OptionsVM.SetConfig</c> unconditionally casts <see cref="GetOptionType"/>
    /// to <c>ManagedOptions.ManagedOptionsType</c> in its non-native branch, so this adapter
    /// returns a synthetic <c>ManagedOptionsType</c> value (out-of-range on purpose).
    /// The value is unique per instance so the overall-preset dictionary lookups
    /// can distinguish rows; it's never used as a real managed-option key because
    /// it's absent from <c>OptionsProvider.GetDefaultManagedOptions</c>.
    /// </remarks>
    public class TORShadowOptionData : IBooleanOptionData
    {
        private readonly Func<bool> _getter;
        private readonly Action<bool> _setter;
        private readonly bool _defaultValue;
        private readonly int _syntheticTypeId;

        public TORShadowOptionData(int syntheticTypeId, bool defaultValue, Func<bool> getter, Action<bool> setter)
        {
            _syntheticTypeId = syntheticTypeId;
            _defaultValue = defaultValue;
            _getter = getter ?? throw new ArgumentNullException(nameof(getter));
            _setter = setter ?? throw new ArgumentNullException(nameof(setter));
        }

        public float GetDefaultValue()
        {
            return _defaultValue ? 1f : 0f;
        }

        public void Commit()
        {
        }

        public float GetValue(bool forceRefresh)
        {
            return _getter() ? 1f : 0f;
        }

        public void SetValue(float value)
        {
            _setter((int)value == 1);
        }

        public object GetOptionType()
        {
            return (ManagedOptions.ManagedOptionsType)_syntheticTypeId;
        }

        public bool IsNative()
        {
            return false;
        }

        public bool IsAction()
        {
            return false;
        }

        public (string, bool) GetIsDisabledAndReasonID()
        {
            return (string.Empty, false);
        }
    }
}
