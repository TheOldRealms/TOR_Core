using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    /// <summary>Animates the sculpted storm shells, orbiting snow emitters and storm light.</summary>
    public sealed class TORUlricStormMotion : ScriptComponentBehavior
    {
        public float InnerAngularSpeed = 2.65f;
        public float MidAngularSpeed = 2.15f;
        public float OuterAngularSpeed = 1.55f;
        public float UpperAngularSpeed = 1.90f;

        private sealed class GaleOrbit
        {
            internal WeakGameEntity Entity;
            internal float Radius, Angle, Height, AngularSpeed, Phase;
        }

        private sealed class VortexShell
        {
            internal GameEntity Entity;
            internal Mesh Mesh;
            internal float SpinSpeed;
            internal float BaseAlpha;
            internal float BreathPhase;
            internal float BreathAmp;
            internal float ScrollSpeedU;
            internal float ScrollSpeedV;
            internal float ScrollU;
            internal float ScrollV;
        }

        private sealed class DriftSocket
        {
            internal GameEntity Entity;
            internal ParticleSystem Particle;
            internal float Radius, Height, AngleOffset, SpinSpeed, Phase;
        }

        private readonly List<GaleOrbit> _gales = new List<GaleOrbit>();
        private readonly List<ParticleSystem> _particles = new List<ParticleSystem>();
        private readonly List<VortexShell> _shells = new List<VortexShell>();
        private readonly List<DriftSocket> _driftSockets = new List<DriftSocket>();
        private Material _veilMat;
        private GameEntity _lightEntity;
        private Light _stormLight;
        private float _elapsed;
        private float _envelope = 1f;
        private float _appliedEnvelope = -1f;
        private bool _placed;
        private bool _shellsInitialized;
        private bool _driftPlaced;
        private bool _stopped;

        public override TickRequirement GetTickRequirement() => _stopped ? TickRequirement.None : TickRequirement.Tick;

        internal void SetEnvelope(float value)
        {
            _envelope = Math.Max(0f, Math.Min(1f, value));
        }

        protected override void OnInit()
        {
            base.OnInit();
            BindChildren();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnEditorInit()
        {
            base.OnEditorInit();
            BindChildren();
        }

        protected override void OnTick(float dt) => Advance(dt);

        protected override void OnEditorTick(float dt)
        {
            base.OnEditorTick(dt);
            // Keep Scene Editor smooth: do not spawn/mutate loose unparented scene entities every frame in Editor mode.
        }

        private void BindChildren()
        {
            _gales.Clear();
            _particles.Clear();
            WeakGameEntity root = GameEntity;
            if (!root.IsValid) return;

            for (int i = 0; i < root.ChildCount; i++)
            {
                WeakGameEntity child = root.GetChild(i);
                string name = child.Name ?? "";
                CollectParticles(child, _particles);

                if (!name.StartsWith("Gale", StringComparison.Ordinal)) continue;

                Vec3 local = child.GetFrame().origin;
                float radius = local.AsVec2.Length;
                if (radius < 0.05f) continue;

                float speed = name.StartsWith("GaleInner", StringComparison.Ordinal) ? InnerAngularSpeed
                            : name.StartsWith("GaleMid", StringComparison.Ordinal) ? MidAngularSpeed
                            : name.StartsWith("GaleUpper", StringComparison.Ordinal) ? UpperAngularSpeed
                            : OuterAngularSpeed;

                _gales.Add(new GaleOrbit
                {
                    Entity = child,
                    Radius = radius,
                    Angle = (float)Math.Atan2(local.y, local.x),
                    Height = local.z,
                    AngularSpeed = speed,
                    Phase = i * 1.37f
                });
            }
        }

        private static void CollectParticles(WeakGameEntity entity, List<ParticleSystem> into)
        {
            if (!entity.IsValid) return;
            int count = entity.GetComponentCount(TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced);
            for (int i = 0; i < count; i++)
                if (entity.GetComponentAtIndex(i, TaleWorlds.Engine.GameEntity.ComponentType.ParticleSystemInstanced) is ParticleSystem ps)
                    into.Add(ps);
            for (int i = 0; i < entity.ChildCount; i++)
                CollectParticles(entity.GetChild(i), into);
        }

        private void EnsureVortexEntities()
        {
            if (_veilMat == null || !_veilMat.IsValid)
                _veilMat = UlricFx.ShellMaterial(decree: false);

            var scene = Scene;
            if (scene == null || _veilMat == null) return;

            if (!_shellsInitialized)
            {
                _shellsInitialized = true;
                // The four imported Armory shells scroll and rotate independently.
                AddShell(scene, "storm_outer", spinSpeed: 2.25f, baseAlpha: 0.38f, breathPhase: 0.0f, breathAmp: 0.09f,
                    scrollSpeedU: 0.58f, scrollSpeedV: -0.34f);

                AddShell(scene, "storm_mid", spinSpeed: -3.45f, baseAlpha: 0.44f, breathPhase: 2.1f, breathAmp: 0.11f,
                    scrollSpeedU: -0.84f, scrollSpeedV: -0.48f);

                AddShell(scene, "storm_inner", spinSpeed: 4.65f, baseAlpha: 0.40f, breathPhase: 4.2f, breathAmp: 0.13f,
                    scrollSpeedU: 1.18f, scrollSpeedV: -0.66f);

                AddShell(scene, "storm_drift", spinSpeed: 3.80f, baseAlpha: 0.36f, breathPhase: 1.2f, breathAmp: 0.10f,
                    scrollSpeedU: -0.96f, scrollSpeedV: -0.24f);
            }

            if (_lightEntity == null)
            {
                _lightEntity = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
                _lightEntity.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
                _stormLight = Light.CreatePointLight(UlricVfxSettings.Current.StormLightRadius);
                if (_stormLight != null)
                {
                    _stormLight.LightColor = new Vec3(0.68f, 0.88f, 1.0f);
                    _stormLight.ShadowEnabled = false;
                    _stormLight.SetLightFlicker(0.22f, 0.12f);
                    _stormLight.Intensity = 0f;
                    _lightEntity.AddLight(_stormLight);
                }
            }
        }

        private void AddShell(
            Scene scene, string meshName,
            float spinSpeed, float baseAlpha, float breathPhase, float breathAmp,
            float scrollSpeedU, float scrollSpeedV)
        {
            Mesh mesh = UlricFx.CopyShellMesh(meshName, _veilMat);
            if (mesh == null) return;
            var ent = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
            ent.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
            ent.AddMesh(mesh, false);
            _shells.Add(new VortexShell
            {
                Entity = ent,
                Mesh = mesh,
                SpinSpeed = spinSpeed,
                BaseAlpha = baseAlpha,
                BreathPhase = breathPhase,
                BreathAmp = breathAmp,
                ScrollSpeedU = scrollSpeedU,
                ScrollSpeedV = scrollSpeedV
            });
        }

        private void EnsureDriftSockets(Scene scene, Vec3 rootOrigin)
        {
            if (_driftSockets.Count > 0 || scene == null || !rootOrigin.IsValid) return;

            float pi = (float)Math.PI;
            AddDriftSocket(scene, rootOrigin, "tor_ulric_gift_slipstream", radius: 2.65f, height: 0.16f, angleOffset: 0.0f, spinSpeed: 3.2f, phase: 0.0f);
            AddDriftSocket(scene, rootOrigin, "tor_ulric_gift_slipstream", radius: 3.65f, height: 0.22f, angleOffset: pi, spinSpeed: 2.9f, phase: 2.1f);
            AddDriftSocket(scene, rootOrigin, "tor_ulric_gift_powder", radius: 3.15f, height: 0.18f, angleOffset: pi * 0.5f, spinSpeed: -3.6f, phase: 1.0f);
            AddDriftSocket(scene, rootOrigin, "tor_ulric_gift_powder", radius: 4.10f, height: 0.26f, angleOffset: pi * 1.5f, spinSpeed: -3.3f, phase: 3.4f);
        }

        private void AddDriftSocket(Scene scene, Vec3 rootOrigin, string particleId, float radius, float height, float angleOffset, float spinSpeed, float phase)
        {
            var ent = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
            if (ent == null) return;
            ent.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);

            MatrixFrame idFrame = MatrixFrame.Identity;
            var ps = ParticleSystem.CreateParticleSystemAttachedToEntity(particleId, ent.WeakEntity, ref idFrame);
            if (ps == null)
            {
                ent.Remove(0);
                return;
            }
            float env = Math.Max(0f, _envelope * UlricVfxSettings.Current.StormEmissionScale);
            ps.SetRuntimeEmissionRateMultiplier(env);

            Vec3 p = rootOrigin + new Vec3(radius * (float)Math.Cos(angleOffset), radius * (float)Math.Sin(angleOffset), height);
            var initFrame = new MatrixFrame(Mat3.Identity, UlricFx.OnGround(p, height));
            ent.SetGlobalFrame(in initFrame, true);

            _driftSockets.Add(new DriftSocket
            {
                Entity = ent,
                Particle = ps,
                Radius = radius,
                Height = height,
                AngleOffset = angleOffset,
                SpinSpeed = spinSpeed,
                Phase = phase
            });
        }

        private void ApplyEnvelope()
        {
            var tuning = UlricVfxSettings.Current;
            float scaledEnv = _envelope * tuning.StormEmissionScale;
            if (Math.Abs(scaledEnv - _appliedEnvelope) < 0.001f) return;
            _appliedEnvelope = scaledEnv;
            foreach (var ps in _particles)
                ps?.SetRuntimeEmissionRateMultiplier(scaledEnv);
            foreach (var ds in _driftSockets)
                ds.Particle?.SetRuntimeEmissionRateMultiplier(scaledEnv);
            if (_stormLight != null)
            {
                float lightInt = tuning.StormLightIntensity * _envelope;
                _stormLight.Intensity = lightInt;
                _stormLight.SetVisibility(lightInt > 0.25f);
            }
        }

        private void Advance(float dt)
        {
            if (_stopped) return;
            try
            {
                var tuning = UlricVfxSettings.Current;
                _elapsed += Math.Max(dt, 0f) * tuning.StormSpeedScale;
                ApplyEnvelope();
                bool teleport = !_placed;

                // Volatile erratic wind-gust multiplier for turbulent squall surges
                float gustSurge = 1f + 0.28f * (float)Math.Sin(_elapsed * 4.7f) + 0.16f * (float)Math.Cos(_elapsed * 9.3f);

                foreach (var g in _gales)
                {
                    if (!g.Entity.IsValid) continue;
                    float a = g.Angle + g.AngularSpeed * 1.35f * _elapsed + 0.35f * (float)Math.Sin(_elapsed * 5.6f + g.Phase);
                    float r = (g.Radius + 0.65f * (float)Math.Sin(_elapsed * 5.8f + g.Phase) * gustSurge) * tuning.StormRadiusScale;
                    float z = Math.Max(0.18f, (g.Height + 0.55f * (float)Math.Sin(_elapsed * 6.9f + g.Phase * 1.7f) * gustSurge) * tuning.StormHeightScale);
                    var frame = new MatrixFrame(Mat3.Identity, new Vec3(r * (float)Math.Cos(a), r * (float)Math.Sin(a), z));
                    g.Entity.SetLocalFrame(ref frame, teleport);
                }
                _placed = true;

                EnsureVortexEntities();
                MatrixFrame rootFrame = GameEntity.GetGlobalFrame();
                if (!rootFrame.origin.IsValid) return;

                EnsureDriftSockets(Scene, rootFrame.origin);
                bool teleportDrift = !_driftPlaced;
                for (int i = 0; i < _driftSockets.Count; i++)
                {
                    var ds = _driftSockets[i];
                    if (ds.Entity == null || !ds.Entity.WeakEntity.IsValid) continue;
                    float ang = ds.AngleOffset + _elapsed * ds.SpinSpeed;
                    float r = (ds.Radius + 0.35f * (float)Math.Sin(_elapsed * 3.9f + ds.Phase)) * tuning.StormRadiusScale;
                    float zOff = ds.Height + 0.05f * (float)Math.Sin(_elapsed * 5.4f + ds.Phase);
                    Vec3 p = rootFrame.origin + new Vec3(r * (float)Math.Cos(ang), r * (float)Math.Sin(ang), 0f);
                    var df = new MatrixFrame(Mat3.Identity, UlricFx.OnGround(p, zOff));
                    ds.Entity.SetGlobalFrame(in df, teleportDrift);
                }
                _driftPlaced = true;

                if (_lightEntity != null)
                {
                    var lf = new MatrixFrame(Mat3.Identity, rootFrame.origin + Vec3.Up * (2.0f * tuning.StormHeightScale));
                    _lightEntity.SetGlobalFrame(in lf, false);
                }

                bool visible = _envelope > 0.01f;
                for (int i = 0; i < _shells.Count; i++)
                {
                    var sh = _shells[i];
                    if (sh.Entity == null || sh.Mesh == null) continue;
                    sh.Entity.SetVisibilityExcludeParents(visible);
                    if (!visible) continue;

                    float breath = 1f + sh.BreathAmp * (float)Math.Sin(_elapsed * 5.2f + sh.BreathPhase) * gustSurge;
                    float sx = tuning.StormRadiusScale * breath;
                    float sz = tuning.StormHeightScale * (1f + sh.BreathAmp * 1.15f * (float)Math.Cos(_elapsed * 4.1f + sh.BreathPhase));
                    float wobbleX = 0.095f * (float)Math.Sin(_elapsed * 3.8f + sh.BreathPhase);
                    float wobbleY = 0.095f * (float)Math.Cos(_elapsed * 4.6f + sh.BreathPhase * 1.3f);
                    Mat3 rot = Mat3.Identity;
                    rot.RotateAboutSide(wobbleX);
                    rot.RotateAboutForward(wobbleY);
                    rot.RotateAboutUp(_elapsed * sh.SpinSpeed + 0.25f * (float)Math.Sin(_elapsed * 4.2f + sh.BreathPhase));
                    rot.ApplyScaleLocal(new Vec3(sx, sx, sz));
                    var sf = new MatrixFrame(rot, rootFrame.origin);
                    sh.Entity.SetGlobalFrame(in sf, teleport);

                    float alphaGust = 0.84f + 0.16f * (float)Math.Sin(_elapsed * 7.4f + sh.BreathPhase);
                    float a = Math.Max(0f, Math.Min(1f, _envelope * sh.BaseAlpha * tuning.StormVeilAlphaScale * alphaGust));
                    uint col = new Color(0.72f * a, 0.90f * a, 1.0f * a, a).ToUnsignedInteger();
                    sh.Mesh.Color = col;
                    sh.Entity.SetFactorColor(col);

                    // Continuous gust-modulated GPU UV scrolling (120+ FPS, zero mesh rebuild, zero flicker!)
                    float stepDt = Math.Max(dt, 0f) * tuning.StormSpeedScale;
                    sh.ScrollU += stepDt * sh.ScrollSpeedU * gustSurge;
                    sh.ScrollV += stepDt * sh.ScrollSpeedV * gustSurge;
                    sh.ScrollU -= (float)Math.Floor(sh.ScrollU);
                    sh.ScrollV -= (float)Math.Floor(sh.ScrollV);
                    sh.Mesh.SetVectorArgument(1f, 1f, sh.ScrollU, sh.ScrollV);
                }
            }
            catch (Exception)
            {
                _stopped = true;
                SetScriptComponentToTick(TickRequirement.None);
            }
        }

        protected override void OnRemoved(int removeReason)
        {
            _stopped = true;
            var mission = Mission.Current;
            bool sceneTearingDown = mission != null && (mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding);

            for (int i = 0; i < _shells.Count; i++)
            {
                var sh = _shells[i];
                if (!sceneTearingDown && sh.Entity != null && sh.Entity.WeakEntity.IsValid && sh.Entity.Scene != null)
                {
                    if (sh.Mesh != null) sh.Entity.RemoveComponentWithMesh(sh.Mesh);
                    sh.Entity.Remove(0);
                }
                sh.Mesh?.ManualInvalidate();
            }
            _shells.Clear();

            for (int i = 0; i < _driftSockets.Count; i++)
            {
                var ds = _driftSockets[i];
                try
                {
                    ds.Particle?.SetRuntimeEmissionRateMultiplier(0f);
                    if (!sceneTearingDown && ds.Entity != null && ds.Entity.WeakEntity.IsValid && ds.Entity.Scene != null)
                    {
                        ds.Entity.RemoveAllParticleSystems();
                        ds.Entity.Remove(0);
                    }
                }
                catch (Exception) { }
            }
            _driftSockets.Clear();

            GameEntity le = _lightEntity;
            _lightEntity = null;
            _stormLight = null;
            if (!sceneTearingDown && le != null && le.WeakEntity.IsValid && le.Scene != null)
                le.Remove(0);

            base.OnRemoved(removeReason);
        }
    }
}
