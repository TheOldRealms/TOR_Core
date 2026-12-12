namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    internal static class UlricVfxSettings
    {
        internal static readonly UlricVfxSettingsSnapshot Current = new UlricVfxSettingsSnapshot();
    }

    internal sealed class UlricVfxSettingsSnapshot
    {
        internal readonly float DecreeDuration = 3.75f;
        internal readonly float DecreeLightIntensity = 10f;
        internal readonly float DecreeLightRadius = 10.5f;
        internal readonly float DecreeLightHeight = 3.8f;
        internal readonly float DecreePyreHelixLift = 1.85f;
        internal readonly float DecreeSurgeLift = 2.65f;
        internal readonly float DecreeBodyLevelMult = 0.65f;
        internal readonly float DecreeCoreLevelMult = 0.60f;
        internal readonly float DecreeGroundLevelMult = 0.55f;
        internal readonly float DecreeMistLevelMult = 1.25f;
        internal readonly float DecreeTaperSeconds = 1.05f;

        internal readonly float StormRadiusScale = 1.0f;
        internal readonly float StormHeightScale = 1.0f;
        internal readonly float StormSpeedScale = 1.0f;
        internal readonly float StormVeilAlphaScale = 0.50f;
        internal readonly float StormEmissionScale = 1.0f;
        internal readonly float StormLightIntensity = 11f;
        internal readonly float StormLightRadius = 10f;

        internal readonly float GiftLengthScale = 1.0f;
        internal readonly float GiftAlphaScale = 1.0f;
        internal readonly float GiftFadeInSeconds = 0.45f;
        internal readonly float GiftFadeOutSeconds = 1.0f;

        internal readonly float HeartPulseSpeed = 1.0f;
        internal readonly float HeartLightIntensityScale = 1.0f;
        internal readonly float HeartEmissionScale = 1.0f;
    }
}
