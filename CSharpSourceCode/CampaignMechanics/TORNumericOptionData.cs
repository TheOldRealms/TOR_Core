using System;
using TaleWorlds.Engine.Options;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.CampaignMechanics
{
    /// <summary>
    /// <see cref="INumericOptionData"/> adapter that backs a vanilla Performance-tab
    /// slider row with a mod-owned static float.
    /// </summary>
    /// <remarks>
    /// Returns a synthetic <c>ManagedOptionsType</c> for the same reason as
    /// <see cref="TORShadowOptionData"/>: <c>NumericOptionDataVM.GetValueAsString</c>
    /// and <c>OptionsVM.SetConfig</c> unconditionally cast <c>GetOptionType()</c>
    /// to <c>ManagedOptionsType</c>, so the boxed value must survive the cast
    /// while staying out of the preset dictionaries.
    /// </remarks>
    public class TORNumericOptionData : INumericOptionData
    {
        private readonly Func<float> _getter;
        private readonly Action<float> _setter;
        private readonly float _defaultValue;
        private readonly float _minValue;
        private readonly float _maxValue;
        private readonly bool _isDiscrete;
        private readonly int _discreteIncrementInterval;
        private readonly int _syntheticTypeId;

        public TORNumericOptionData(
            int syntheticTypeId,
            float defaultValue,
            float minValue,
            float maxValue,
            bool isDiscrete,
            int discreteIncrementInterval,
            Func<float> getter,
            Action<float> setter)
        {
            _syntheticTypeId = syntheticTypeId;
            _defaultValue = defaultValue;
            _minValue = minValue;
            _maxValue = maxValue;
            _isDiscrete = isDiscrete;
            _discreteIncrementInterval = discreteIncrementInterval;
            _getter = getter ?? throw new ArgumentNullException(nameof(getter));
            _setter = setter ?? throw new ArgumentNullException(nameof(setter));
        }

        public float GetDefaultValue() => _defaultValue;

        public void Commit()
        {
        }

        public float GetValue(bool forceRefresh) => _getter();

        public void SetValue(float value) => _setter(value);

        public object GetOptionType() => (ManagedOptions.ManagedOptionsType)_syntheticTypeId;

        public bool IsNative() => false;

        public bool IsAction() => false;

        public (string, bool) GetIsDisabledAndReasonID() => (string.Empty, false);

        public float GetMinValue() => _minValue;

        public float GetMaxValue() => _maxValue;

        public bool GetIsDiscrete() => _isDiscrete;

        public int GetDiscreteIncrementInterval() => _discreteIncrementInterval;

        public bool GetShouldUpdateContinuously() => false;
    }
}
