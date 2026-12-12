using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.SFX
{
    /// <summary>
    /// Fades the Sigmar Healing Hand beam as it descends and before its 12 second ability ends.
    /// Runs only on the mission prefab; it carries no campaign save state.
    /// </summary>
    public sealed class SigmarHealingHandBeamFade : ScriptComponentBehavior
    {
        public float Duration = 12f;
        public float StrikeSeconds = 1.75f;
        public float MoteFadeInSeconds = 1.25f;
        public float FadeOutSeconds = 5f;
        public float SheathLevel = 0.035f;

        private static readonly Vec3 SheathTint = new Vec3(1f, 0.72f, 0.30f);
        private const float MinLevel = 0.002f;

        private WeakGameEntity _sheath;
        private MatrixFrame _authored;
        private Mat3 _unitRot;
        private Vec3 _scale;
        private float _maxZ = 1f;
        private bool _visible = true;
        private readonly List<ParticleSystem> _motes = new List<ParticleSystem>();
        private float _t;
        private bool _done;

        public override TickRequirement GetTickRequirement() => _done ? TickRequirement.None : TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            try
            {
                foreach (WeakGameEntity child in GameEntity.GetChildren())
                {
                    if (child.Name == "wp_heal_beam_sheath") _sheath = child;
                    else if (child.Name == "wp_heal_beam_axis")
                    {
                        foreach (WeakGameEntity m in child.GetChildren())
                        {
                            if (m.GetComponentCount(TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced) <= 0) continue;
                            if (m.GetComponentAtIndex(0, TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced) is ParticleSystem ps)
                            {
                                ps.SetDontRemoveFromEntity(true);
                                _motes.Add(ps);
                            }
                        }
                    }
                }
                if (_sheath.IsValid)
                {
                    _authored = _sheath.GetFrame();
                    _scale = new Vec3(_authored.rotation.s.Length, _authored.rotation.f.Length, _authored.rotation.u.Length);
                    _unitRot = _authored.rotation;
                    if (_unitRot.s.LengthSquared > 1e-6f) _unitRot.s.Normalize();
                    if (_unitRot.f.LengthSquared > 1e-6f) _unitRot.f.Normalize();
                    if (_unitRot.u.LengthSquared > 1e-6f) _unitRot.u.Normalize();
                    if (_sheath.MultiMeshComponentCount > 0)
                    {
                        MetaMesh mesh = _sheath.GetMetaMesh(0);
                        if (mesh != null)
                        {
                            BoundingBox box = mesh.GetBoundingBox();
                            if (IsFinite(box.max.z) && box.max.z - box.min.z > 0.0001f) _maxZ = box.max.z;
                        }
                    }
                }
                Apply(0f);
            }
            catch (Exception)
            {
                Stop();
                return;
            }
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            if (_done || !(dt > 0f) || float.IsInfinity(dt)) return;
            try
            {
                _t += dt;
                Apply(_t);
                if (_t >= Duration + 0.5f) Stop();
            }
            catch (Exception)
            {
                Stop();
            }
        }

        private void Apply(float t)
        {
            float strikeProgress = t / Math.Max(0.01f, StrikeSeconds);
            float reach = StrikeReach(strikeProgress);
            float fadeStart = Duration - Math.Max(0.1f, FadeOutSeconds);
            float fade = FadeLevel((t - fadeStart) / Math.Max(0.1f, FadeOutSeconds));
            float landed = t - StrikeSeconds;

            if (_sheath.IsValid)
            {
                float width = (0.55f + 0.45f * reach * reach) * (0.8f + 0.2f * fade);
                float sheathIn = Clamp01(strikeProgress);
                float opacity = (sheathIn * sheathIn) * fade;
                if (reach <= 0.001f || opacity <= MinLevel || SheathLevel <= 0f)
                {
                    SetVisible(false);
                }
                else
                {
                    // Grow downward from the fixed top: the beam falls out of the sky.
                    float sz = _scale.z * reach;
                    var frame = new MatrixFrame(_unitRot, _authored.origin + _unitRot.u * (_maxZ * (_scale.z - sz)));
                    frame.Scale(new Vec3(_scale.x * width, _scale.y * width, sz));
                    _sheath.SetFrame(ref frame, false);
                    _sheath.SetFactorColor(ToColor(SheathTint * Math.Min(1f, SheathLevel), opacity));
                    SetVisible(true);
                }
            }

            float moteIn = landed <= 0f ? 0f : Clamp01(landed / Math.Max(0.1f, MoteFadeInSeconds));
            float rate = moteIn * moteIn * fade * fade;
            foreach (ParticleSystem ps in _motes) ps.SetRuntimeEmissionRateMultiplier(rate);
        }

        private void SetVisible(bool visible)
        {
            if (_visible == visible) return;
            _sheath.SetVisibilityExcludeParents(visible);
            _visible = visible;
        }

        private void Stop()
        {
            _done = true;
            SetScriptComponentToTick(TickRequirement.None);
        }

        protected override void OnRemoved(int removeReason)
        {
            _done = true;
            _motes.Clear();
            _sheath = default(WeakGameEntity);
            base.OnRemoved(removeReason);
        }

        internal static float StrikeReach(float p) => TORAbilityFade.StrikeReach(p);

        internal static float FadeLevel(float u) => TORAbilityFade.FadeOutLevel(u);

        private static float Clamp01(float v) => TORAbilityFade.Clamp01(v);

        private static uint ToColor(Vec3 rgb, float opacity) => TORAbilityFade.ToFactorColor(rgb, opacity);

        private static bool IsFinite(float v) => TORAbilityFade.IsFinite(v);
    }
}
