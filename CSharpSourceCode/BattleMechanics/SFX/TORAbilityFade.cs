using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TOR_Core.AbilitySystem.Scripts;

namespace TOR_Core.BattleMechanics.SFX
{
    /// <summary>
    /// Reusable XML/prefab script that smoothly fades lights, particle emitters, and/or mesh factor alpha
    /// in over FadeInSeconds and out over FadeOutSeconds ending at Duration (or at the owning AbilityScript's
    /// live duration when Duration <= 0). Holds cleanly at zero until the owning entity removes the prefab.
    /// </summary>
    public sealed class TORAbilityFade : ScriptComponentBehavior
    {
        public float FadeInSeconds = 0f;
        public float FadeOutSeconds = 0f;
        public float Duration = 0f;
        public bool FadeLight = true;
        public bool FadeParticles = true;
        public bool FadeMeshAlpha = false;

        private readonly List<(Light Light, float BaseIntensity)> _lights = new();
        private readonly List<(ParticleSystem Particle, float BaseMultiplier)> _particles = new();
        private readonly List<(WeakGameEntity Entity, Vec3 Rgb, float BaseAlpha)> _meshes = new();

        private AbilityScript _ability;
        private float _elapsed;
        private float _lastLevel = -1f;
        private bool _done;

        public override TickRequirement GetTickRequirement() => _done ? TickRequirement.None : TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            InitTargets();
            ApplyEnvelope(0f);
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnEditorInit()
        {
            base.OnEditorInit();
            InitTargets();
            ApplyEnvelope(FadeInSeconds > 0f ? 0f : 1f);
            SetScriptComponentToTick(GetTickRequirement());
        }

        private void InitTargets()
        {
            _lights.Clear();
            _particles.Clear();
            _meshes.Clear();
            CollectRecursive(GameEntity);
        }

        private void CollectRecursive(WeakGameEntity entity)
        {
            if (!entity.IsValid) return;

            if (FadeLight)
            {
                var light = entity.GetLight();
                if (light != null && light.Intensity > 0f)
                    _lights.Add((light, light.Intensity));
            }

            if (FadeParticles)
            {
                int pCount = entity.GetComponentCount(TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced);
                for (int i = 0; i < pCount; i++)
                {
                    if (entity.GetComponentAtIndex(i, TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced) is ParticleSystem ps)
                        _particles.Add((ps, 1f));
                }
            }

            if (FadeMeshAlpha && entity.MultiMeshComponentCount > 0)
            {
                uint factor = entity.GetFactorColor();
                Color c = Color.FromUint(factor);
                float alpha = c.Alpha > 0.001f ? c.Alpha : 1f;
                var rgb = factor == 0 ? Vec3.One : new Vec3(c.Red, c.Green, c.Blue);
                _meshes.Add((entity, rgb, alpha));
            }

            for (int i = 0; i < entity.ChildCount; i++)
                CollectRecursive(entity.GetChild(i));
        }

        protected override void OnTick(float dt) => Step(dt, isEditor: false);
        protected override void OnEditorTick(float dt) => Step(dt, isEditor: true);

        private void Step(float dt, bool isEditor)
        {
            if (_done || !(dt > 0f) || float.IsInfinity(dt)) return;
            _elapsed += dt;

            if (!isEditor && Duration <= 0f && _ability == null)
                _ability = AbilityVisualClock.FindOwner(GameEntity);

            float totalDuration;
            float age;
            if (!isEditor && Duration <= 0f && _ability != null)
            {
                age = AbilityVisualClock.Life(_ability, _elapsed);
                float remaining = AbilityVisualClock.Remaining(_ability, _elapsed);
                totalDuration = Math.Max(0f, age + remaining);
            }
            else
            {
                age = _elapsed;
                totalDuration = Duration > 0f
                    ? Duration
                    : (_ability?.Ability?.Template?.Duration ?? 0f);
            }

            float level = ComputeEnvelope(age, totalDuration, FadeInSeconds, FadeOutSeconds);
            ApplyEnvelope(level);

            if (totalDuration > 0f && age >= totalDuration + 0.25f)
            {
                ApplyEnvelope(0f);
                _done = true;
                SetScriptComponentToTick(TickRequirement.None);
            }
        }

        private void ApplyEnvelope(float level)
        {
            float clamped = level <= 0.002f ? 0f : (level >= 0.998f ? 1f : level);
            if (Math.Abs(clamped - _lastLevel) < 0.002f) return;
            _lastLevel = clamped;

            foreach (var entry in _lights)
            {
                entry.Light.Intensity = entry.BaseIntensity * clamped;
                entry.Light.SetVisibility(clamped > 0f);
            }

            foreach (var entry in _particles)
                entry.Particle.SetRuntimeEmissionRateMultiplier(entry.BaseMultiplier * clamped);

            foreach (var entry in _meshes)
            {
                if (!entry.Entity.IsValid) continue;
                float a = entry.BaseAlpha * clamped;
                uint col = ToFactorColor(entry.Rgb, a);
                entry.Entity.SetFactorColor(col);
                entry.Entity.SetVisibilityExcludeParents(clamped > 0f);
            }
        }

        internal static float ComputeEnvelope(float age, float duration, float fadeInSeconds, float fadeOutSeconds)
        {
            float up = fadeInSeconds > 0.001f ? SmoothStep(age / fadeInSeconds) : 1f;
            float down = (duration > 0f && fadeOutSeconds > 0.001f)
                ? FadeOutLevel((age - (duration - fadeOutSeconds)) / fadeOutSeconds)
                : 1f;
            return Math.Min(up, down);
        }

        internal static float SmoothStep(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }

        internal static float FadeOutLevel(float u) => 1f - SmoothStep(u);

        internal static float StrikeReach(float p) => p <= 0f ? 0f : p >= 1f ? 1f : p * p;

        internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        internal static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static uint ToFactorColor(Vec3 rgb, float alpha = 1f) =>
            new Color(Clamp01(rgb.x), Clamp01(rgb.y), Clamp01(rgb.z), Clamp01(alpha)).ToUnsignedInteger();

        protected override void OnRemoved(int removeReason)
        {
            _done = true;
            _lights.Clear();
            _particles.Clear();
            _meshes.Clear();
            _ability = null;
            base.OnRemoved(removeReason);
        }
    }
}
