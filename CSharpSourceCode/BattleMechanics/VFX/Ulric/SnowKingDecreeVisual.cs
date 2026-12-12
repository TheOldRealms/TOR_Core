using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem.Scripts;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    public sealed class SnowKingDecreeVisual : ScriptComponentBehavior
    {
        public float FrontSeconds = 0.36f;
        public float FrontRadius = 0f;
        public float CarpetSeconds = 0.65f;
        public float CarpetCentreBonus = 0.30f;
        public float ClimbSeconds = 0.45f;
        public float ClimbHeight = 1.35f;
        // Ground-rupturing Ulric blue/white pyre: ONE unified fire shaped like an expanding blast crown at eruption,
        // blooming in smoothly and settling into the cobalt after-burn pyre before a Pillar-of-Radiance staggered burn-out.
        public float BodyDelay = 0f;
        public float RoarSeconds = 1.8f;
        public float GroundLinger = 0.45f;
        public float TaperSeconds = 1.05f;
        public float PyreHelixLift = 0.65f;
        public string FrostWaveParticle = "tor_ulric_heart_wave";
        public float PyreSpin = 1.35f;
        public float GroundSpin = 0.65f;
        private Vec3 _impactScale = new Vec3(0.50f, 0.50f, 5.00f);

        private sealed class Part
        {
            internal WeakGameEntity Entity;
            internal readonly List<ParticleSystem> Particles = new List<ParticleSystem>();
            private float _level = -1f;
            private float _timeScale = -1f;

            internal void SetLevel(float level)
            {
                float clamped = level <= 0.001f ? 0f : level;
                if (Math.Abs(clamped - _level) < 0.01f) return;
                _level = clamped;
                UlricFx.SetEmission(Particles, clamped);
            }

            internal void SetTimeScale(float mult)
            {
                if (Math.Abs(mult - _timeScale) < 0.02f) return;
                _timeScale = mult;
                foreach (var p in Particles) p?.SetRuntimeTimeMultiplier(mult);
            }

            internal void Emit(bool on) => SetLevel(on ? 1f : 0f);

            internal void Place(Vec3 position, Mat3 rotation, bool teleport)
            {
                if (Entity.IsValid)
                {
                    var frame = new MatrixFrame(rotation, position);
                    Entity.SetGlobalFrame(in frame, teleport);
                }
            }
        }

        private struct Hit { internal Agent Agent; internal float At; }
        private int _nextHit;
        private sealed class Climb { internal Part Part; internal Agent Agent; internal float Start = -1f; }
        private sealed class Carpet { internal Part Part; internal Vec3 Point; internal float On = float.MaxValue, Off = float.MaxValue; internal bool Lit, Out; }

        private readonly List<Carpet> _carpets = new List<Carpet>();
        private readonly List<Climb> _climbs = new List<Climb>();
        private readonly List<Hit> _hits = new List<Hit>();
        private sealed class Orbiter
        {
            internal Part Part;
            internal int Layer;
            internal float Radius, Angle, Height, Speed, Phase;
            internal bool FollowTerrain, Helical;
        }
        private readonly List<Orbiter> _pyre = new List<Orbiter>();
        private readonly List<Orbiter> _ground = new List<Orbiter>();
        private sealed class PillarShell
        {
            internal GameEntity Entity;
            internal Mesh Mesh;
            internal float SpinSpeed;
            internal float BaseAlpha;
            internal float ScrollSpeedU;
            internal float ScrollSpeedV;
            internal bool CrownOnly;
            internal Vec3 Tint;
        }
        private readonly List<PillarShell> _pillarShells = new List<PillarShell>();
        private Vec3 _groundPoint;
        private Light _pyreLight;
        private float _bodyOn, _bodyOff, _coreOff, _mistOff, _groundOff;
        private AbilityScript _ability;
        private Agent _caster;
        private UlricPrayerVisuals _visuals;
        private Vec3 _center;
        private float _age = -1f, _openAt, _radius, _frontTurn, _triggerAt, _endAt;
        private bool _opened, _done, _secondWave;
        private UlricVfxSettingsSnapshot _tuning;

        public override TickRequirement GetTickRequirement() => TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        private Orbiter Orbit(Part part, WeakGameEntity child, int layer, float speed, float phase, bool followTerrain, bool helical)
        {
            // Read authored local offset inside tor_ulric_decree_impact and apply the prefab root scale (0.50, 0.50, 5.00)
            // so in-game base width and vertical stretch match the Scene Editor look 1:1.
            Vec3 local = child.GetFrame().origin;
            float sx = Math.Max(0.05f, _impactScale.x);
            float sy = Math.Max(0.05f, _impactScale.y);
            float lx = local.x * sx;
            float ly = local.y * sy;
            return new Orbiter
            {
                Part = part,
                Layer = layer,
                Radius = (float)Math.Sqrt(lx * lx + ly * ly),
                Angle = (float)Math.Atan2(ly, lx),
                Height = local.z,
                Speed = speed,
                Phase = phase,
                FollowTerrain = followTerrain,
                Helical = helical,
            };
        }

        private void Carry(Orbiter orbiter, float since, float surge, bool teleport)
        {
            var t = _tuning ?? UlricVfxSettings.Current;
            float angle = orbiter.Angle + orbiter.Speed * since;
            float radius = orbiter.Radius;
            float lift = orbiter.Height;
            Mat3 basis = Mat3.Identity;
            if (orbiter.Layer == 2)
            {
                // Dense, ground-hugging icy frost-mist bed wrapping the base of the 0.50x flame pillar
                radius = Math.Max(1.45f, orbiter.Radius * 1.45f) * (0.94f + 0.14f * (float)Math.Sin(since * 4.5f + orbiter.Phase * 6.28f));
                lift = 0.18f;
                basis.ApplyScaleLocal(new Vec3(1.25f, 1.25f, 0.85f));
            }
            else
            {
                if (orbiter.Helical)
                {
                    // Keep flames tightly grounded inside the user-tuned shorter, narrower (0.50x) pillar
                    float wave = 0.5f * (1f - (float)Math.Cos((since * 1.65f + orbiter.Phase) * 2f * Math.PI));
                    lift += (t.DecreePyreHelixLift * 0.30f) * wave + (t.DecreeSurgeLift * 0.25f) * surge;
                    radius *= (0.98f - 0.16f * wave) * (1f + 0.08f * surge);
                }
                basis.ApplyScaleLocal(_impactScale);
            }
            var xy = _groundPoint + new Vec3(radius * (float)Math.Cos(angle), radius * (float)Math.Sin(angle), 0f);
            var position = (orbiter.FollowTerrain || orbiter.Layer == 2) ? UlricFx.OnGround(xy, lift) : new Vec3(xy.x, xy.y, _groundPoint.z + lift);
            orbiter.Part.Place(position, basis, teleport);
        }

        private void BindParts(WeakGameEntity root)
        {
            // Keep the authored ImpactScale (0.50, 0.50, 5.00) — do NOT overwrite it with Mat3.Identity from Instantiate()!
            int pyreIdx = 0;
            int bodyIdx = 0;
            float[] bodyHeights = { 0.08f, 0.35f, 0.65f, 0.20f };
            float spin = Math.Max(2.35f, PyreSpin * 1.9f);
            for (int i = 0; i < root.ChildCount; i++)
            {
                var child = root.GetChild(i);
                var part = new Part { Entity = child };
                UlricFx.CollectParticles(child, part.Particles);
                part.SetLevel(0f);
                string name = child.Name ?? "";
                if (name.StartsWith("Climb", StringComparison.Ordinal)) _climbs.Add(new Climb { Part = part });
                else if (name.StartsWith("Carpet", StringComparison.Ordinal)) _carpets.Add(new Carpet { Part = part });
                else if (name.StartsWith("PyreCore", StringComparison.Ordinal))
                {
                    float phase = (pyreIdx++ * 0.5f) % 1f;
                    var orb = Orbit(part, child, 1, spin * 1.25f, phase, false, true);
                    orb.Height += (pyreIdx % 2 == 0) ? 0.45f : 0.05f;
                    _pyre.Add(orb);
                }
                else if (name.StartsWith("Pyre", StringComparison.Ordinal))
                {
                    float phase = (pyreIdx++ * 0.25f) % 1f;
                    var orb = Orbit(part, child, 0, spin, phase, false, true);
                    orb.Height = bodyHeights[bodyIdx++ % bodyHeights.Length];
                    _pyre.Add(orb);
                }
                else if (name.StartsWith("FrostMist", StringComparison.Ordinal))
                {
                    float phase = (pyreIdx++ * 0.333f) % 1f;
                    _pyre.Add(Orbit(part, child, 2, -spin * 0.65f, phase, false, true));
                }
                else if (name.StartsWith("GroundOuter", StringComparison.Ordinal))
                    _ground.Add(Orbit(part, child, 0, GroundSpin * 1.4f, 0f, true, false));
                else if (name.StartsWith("Ground", StringComparison.Ordinal))
                    _ground.Add(Orbit(part, child, 0, spin * 0.85f, 0f, true, false));
            }
        }

        protected override void OnTick(float dt)
        {
            if (_done) return;
            if (_age < 0f)
            {
                if (!Resolve()) return;
                _age = 0f;
                if (_age >= _triggerAt) Open();
                if (_opened) TickFront();
                return;
            }
            _age += dt;
            if (!_opened && _age >= _triggerAt) Open();
            if (!_opened) return;
            TickFront();
            if (_age >= _endAt)
            {
                _pyreLight?.SetVisibility(false);
                _done = true;
            }
        }

        private bool Resolve()
        {
            
            var parent = GameEntity.Parent;
            _ability = parent.IsValid ? parent.GetFirstScriptOfType<AbilityScript>() : null;
            _caster = _ability?.CasterAgent;
            if (_caster == null || _ability?.Ability?.Template == null) return false;
            _tuning = UlricVfxSettings.Current;
            _center = GameEntity.GetGlobalFrame().origin;
            _visuals = Mission.Current?.GetMissionBehavior<UlricPrayerVisuals>();
            var template = _ability.Ability.Template;
            var effects = template.AssociatedTriggeredEffectTemplates;
            _radius = FrontRadius > 0f ? FrontRadius : (effects != null && effects.Count > 0 && effects[0].Radius > 0f ? effects[0].Radius : 8f);
            _triggerAt = Math.Max(0f, template.TickInterval);
            _endAt = Math.Max(_triggerAt + 0.1f, _tuning.DecreeDuration > 0.1f ? _tuning.DecreeDuration : template.Duration);
            _frontTurn = (_caster.Index * 0.618f % 1f) * 2f * (float)Math.PI;
            return true;
        }

        private static float FadeEnvelope(float age, float start, float stop, float rampIn, float taperOut)
        {
            if (age < start || age >= stop + taperOut) return 0f;
            float up = rampIn > 0.001f ? UlricFx.Smooth((age - start) / rampIn) : 1f;
            float down = age <= stop ? 1f : 1f - UlricFx.Smooth((age - stop) / Math.Max(0.05f, taperOut));
            return up * down;
        }

        private void Open()
        {
            _opened = true;
            _openAt = _age;
            var t = _tuning ?? (_tuning = UlricVfxSettings.Current);
            var mission = Mission.Current;
            if (mission == null || mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding) { _done = true; return; }
            var ground = UlricFx.OnGround(_center, 0.05f);
            _groundPoint = ground;
            var impact = TaleWorlds.Engine.GameEntity.Instantiate(Scene, "tor_ulric_decree_impact", new MatrixFrame(Mat3.Identity, ground), true);
            if (impact != null)
            {
                // autoLocalizeFrame: true preserves world ground placement without doubling parent translation!
                GameEntity.AddChild(impact.WeakEntity, true);
                BindParts(impact.WeakEntity);
                _pyreLight = Light.CreatePointLight(t.DecreeLightRadius);
                _pyreLight.LightColor = new Vec3(0.28f, 0.65f, 1.0f);
                _pyreLight.ShadowEnabled = false;
                _pyreLight.SetLightFlicker(0.18f, 0.08f);
                _pyreLight.Frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, t.DecreeLightHeight));
                _pyreLight.Intensity = 0f;
                _pyreLight.SetVisibility(true);
                impact.AddLight(_pyreLight);
            }
            BuildPillarMeshes(ground);
            // Teleport all orbiting sources onto their exact ground sockets BEFORE enabling any emission (prevents frame-0 streaks).
            foreach (var orbiter in _pyre) Carry(orbiter, 0f, 1f, true);
            foreach (var orbiter in _ground) Carry(orbiter, 0f, 1f, true);

            // Punchy layered ground impact on frame 0 (lifted 0.35m so hillside slopes never clip the expanding frost ring!):
            //  1) Heart of the Wolf's 15m expanding frost ring (wide battlefield shockwave)
            //  2) Axe of Ulric's crisp close-range frost ring + ice shards right at the base so the eruption impact always reads clearly
            _secondWave = false;
            Vec3 impactPos = ground + Vec3.Up * 0.35f;
            if (!string.IsNullOrEmpty(FrostWaveParticle))
                UlricFx.Burst(FrostWaveParticle, new MatrixFrame(Mat3.Identity, impactPos));
            UlricFx.Burst("tor_ulric_axe_wave", new MatrixFrame(Mat3.Identity, ground + Vec3.Up * 0.22f));
            UlricFx.Burst("tor_ulric_axe_shards", new MatrixFrame(Mat3.Identity, ground + Vec3.Up * 0.18f));

            _bodyOn = _openAt;
            _bodyOff = Math.Max(_bodyOn + 0.45f, _endAt - 1.65f);
            _coreOff = Math.Max(_bodyOn + 0.65f, _endAt - 1.30f);
            _mistOff = Math.Max(_bodyOn + 0.70f, _endAt - 1.15f);
            _groundOff = Math.Max(_openAt + 0.65f, _endAt - 1.25f);

            foreach (var orbiter in _ground) orbiter.Part.SetLevel(1.5f);
            LayCarpet();
            var team = _caster?.Team;
            if (team == null || _climbs.Count == 0) return;
            var enemies = mission.GetNearbyEnemyAgents(_center.AsVec2, _radius, team, new MBList<Agent>());
            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsHuman) continue;
                float reach = enemy.Position.AsVec2.Distance(_center.AsVec2) / Math.Max(0.1f, _radius);
                float arrival = _openAt + FrontSeconds * UlricFx.Clamp01(reach);
                KeepNearestHit(_hits, enemy, arrival, _climbs.Count);
            }
        }

        private static void KeepNearestHit(List<Hit> hits, Agent enemy, float arrival, int capacity)
        {
            if (capacity == 0) return;
            int slot = hits.Count;
            if (slot == capacity)
            {
                if (arrival >= hits[slot - 1].At) return;
                hits.RemoveAt(--slot);
            }
            while (slot > 0 && arrival < hits[slot - 1].At) slot--;
            hits.Insert(slot, new Hit { Agent = enemy, At = arrival });
        }

        private void TickFront()
        {
            var t = _tuning ?? UlricVfxSettings.Current;
            float since = _age - _openAt;
            // Second expanding frost wave pulse at 0.35s so the shockwave visibly rolls past the flame base
            if (!_secondWave && since >= 0.35f)
            {
                _secondWave = true;
                if (!string.IsNullOrEmpty(FrostWaveParticle))
                    UlricFx.Burst(FrostWaveParticle, new MatrixFrame(Mat3.Identity, _groundPoint + Vec3.Up * 0.35f));
                UlricFx.Burst("tor_ulric_axe_wave", new MatrixFrame(Mat3.Identity, _groundPoint + Vec3.Up * 0.22f));
            }
            float taper = Math.Max(0.25f, t.DecreeTaperSeconds);
            float surge = 1f - UlricFx.Smooth(since / 0.90f);
            float rampIn = UlricFx.Smooth(since / 0.18f);

            float bodyBase = FadeEnvelope(_age, _bodyOn, _bodyOff, 0.18f, taper);
            float coreBase = FadeEnvelope(_age, _bodyOn, _coreOff, 0.16f, taper + 0.10f);
            float groundBase = FadeEnvelope(_age, _openAt, _groundOff, 0.15f, 1.00f);
            float mistLevel = FadeEnvelope(_age, _openAt, _mistOff, 0.12f, 1.05f) * t.DecreeMistLevelMult * 2.0f;

            float bodyLevel = bodyBase * (1f + 0.50f * surge) * t.DecreeBodyLevelMult;
            float coreLevel = coreBase * (1f + 0.55f * surge) * t.DecreeCoreLevelMult;
            float groundLevel = groundBase * (1f + 0.35f * surge) * t.DecreeGroundLevelMult;
            float fireSpeed = 1f + 0.85f * surge;

            if (_pyreLight != null)
            {
                float lightInt = t.DecreeLightIntensity * rampIn * Math.Max(coreBase, groundBase * 0.35f) * (0.55f + 0.45f * surge);
                _pyreLight.Intensity = lightInt;
                _pyreLight.SetVisibility(lightInt > 0.5f);
            }
            UpdatePillarMeshes(since, surge, rampIn, coreBase, bodyBase);
            foreach (var orbiter in _pyre)
            {
                Carry(orbiter, since, surge, false);
                if (orbiter.Layer != 2) orbiter.Part.SetTimeScale(fireSpeed);
                orbiter.Part.SetLevel(orbiter.Layer == 1 ? coreLevel : (orbiter.Layer == 2 ? mistLevel : bodyLevel));
            }
            foreach (var orbiter in _ground) { Carry(orbiter, since, surge, false); orbiter.Part.SetLevel(groundLevel); }
            foreach (var carpet in _carpets)
            {
                if (!carpet.Lit && _age >= carpet.On)
                {
                    carpet.Lit = true;
                    carpet.Part.Place(UlricFx.OnGround(carpet.Point, 0.02f), Mat3.Identity, true);
                    carpet.Part.Emit(true);
                }
                if (carpet.Lit && !carpet.Out && _age >= carpet.Off) { carpet.Out = true; carpet.Part.Emit(false); }
            }
            float now = Mission.Current?.CurrentTime ?? 0f;
            // At most one new wearer per cast per tick, including after a long frame.
            if (_nextHit < _hits.Count && _age >= _hits[_nextHit].At)
            {
                var hit = _hits[_nextHit];
                var climb = _climbs[_nextHit++];
                if (UlricFx.Alive(hit.Agent))
                {
                    _visuals?.Arm(hit.Agent, UlricWornRole.DecreeFlames, UlricPrayerVisuals.DecreeBurnStatus, _ability.CastID, now, false, UlricPrayerVisuals.CreateDecreeFlames);
                    climb.Agent = hit.Agent;
                    climb.Start = _age;
                    climb.Part.Place(hit.Agent.Position, Mat3.Identity, true);
                    climb.Part.Emit(true);
                }
            }
            foreach (var climb in _climbs)
            {
                if (climb.Start < 0f || climb.Agent == null) continue;
                float k = (_age - climb.Start) / Math.Max(0.05f, ClimbSeconds);
                if (k >= 1.3f || !UlricFx.Alive(climb.Agent)) { climb.Part.Emit(false); climb.Agent = null; continue; }
                climb.Part.Place(climb.Agent.Position + Vec3.Up * (ClimbHeight * UlricFx.Smooth(k)), Mat3.Identity, false);
            }
        }

        private void LayCarpet()
        {
            int count = _carpets.Count;
            for (int i = 0; i < count; i++)
            {
                float share = (float)Math.Sqrt((i + 0.5f) / count);
                float distance = _radius * 0.95f * share;
                float angle = _frontTurn + i * 2.39996f;
                var point = _center + new Vec3((float)Math.Cos(angle) * distance, (float)Math.Sin(angle) * distance, 0f);
                var carpet = _carpets[i];
                carpet.Point = point;
                carpet.On = _openAt + FrontSeconds * distance / _radius;
                carpet.Off = carpet.On + CarpetSeconds + CarpetCentreBonus * (1f - share);
            }
        }

        private void BuildPillarMeshes(Vec3 ground)
        {
            var scene = Scene;
            if (scene == null) return;
            Material mat = UlricFx.ShellMaterial(decree: true);
            if (mat == null) return;

            // Each imported plume has its own tint, spin and upward texture scroll.
            AddPillarShell(scene, mat, ground, "wkd_core", spinSpeed: 2.3f, baseAlpha: 0.09f, scrollSpeedU: 0.45f, scrollSpeedV: -1.75f, crownOnly: false, tint: new Vec3(0.42f, 0.80f, 1.00f));
            AddPillarShell(scene, mat, ground, "wkd_body", spinSpeed: -1.7f, baseAlpha: 0.07f, scrollSpeedU: -0.35f, scrollSpeedV: -1.25f, crownOnly: false, tint: new Vec3(0.14f, 0.48f, 0.96f));
        }

        private void AddPillarShell(
            Scene scene, Material mat, Vec3 ground, string meshName,
            float spinSpeed, float baseAlpha, float scrollSpeedU, float scrollSpeedV, bool crownOnly, Vec3 tint)
        {
            Mesh mesh = UlricFx.CopyShellMesh(meshName, mat);
            if (mesh == null) return;
            var ent = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
            ent.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
            ent.AddMesh(mesh, false);
            var initFrame = new MatrixFrame(Mat3.Identity, ground);
            ent.SetGlobalFrame(in initFrame, true);
            _pillarShells.Add(new PillarShell
            {
                Entity = ent, Mesh = mesh, SpinSpeed = spinSpeed, BaseAlpha = baseAlpha,
                ScrollSpeedU = scrollSpeedU, ScrollSpeedV = scrollSpeedV, CrownOnly = crownOnly, Tint = tint
            });
        }

        private void UpdatePillarMeshes(float since, float surge, float rampIn, float coreBase, float bodyBase)
        {
            for (int i = 0; i < _pillarShells.Count; i++)
            {
                var sh = _pillarShells[i];
                if (sh.Entity == null || sh.Mesh == null) continue;
                float env = sh.CrownOnly
                    ? rampIn * surge
                    : rampIn * (i == 0 ? coreBase : bodyBase);
                float alpha = Math.Max(0f, Math.Min(1f, env * sh.BaseAlpha));
                bool visible = alpha > 0.01f;
                sh.Entity.SetVisibilityExcludeParents(visible);
                if (!visible) continue;

                float rScale = (sh.CrownOnly
                    ? (0.70f + 0.50f * (1f - surge))
                    : (0.85f + 0.25f * surge + 0.05f * (float)Math.Sin(since * 6.5f + i * 1.7f))) * Math.Max(0.25f, _impactScale.x);
                float hScale = (sh.CrownOnly
                    ? (0.45f + 0.75f * rampIn)
                    : (0.35f + 0.75f * rampIn) * (0.82f + 0.28f * surge) * (0.55f + 0.45f * env)) * 0.55f;

                Mat3 rot = Mat3.Identity;
                float swayX = 0.048f * (float)Math.Sin(since * 4.4f + i * 2.1f);
                float swayY = 0.048f * (float)Math.Cos(since * 3.7f + i * 1.6f);
                rot.RotateAboutSide(swayX);
                rot.RotateAboutForward(swayY);
                rot.RotateAboutUp(since * sh.SpinSpeed);
                rot.ApplyScaleLocal(new Vec3(rScale, rScale, Math.Max(0.15f, hScale)));
                var f = new MatrixFrame(rot, _groundPoint);
                sh.Entity.SetGlobalFrame(in f, false);

                float su = (since * sh.ScrollSpeedU) % 1f;
                float sv = (since * sh.ScrollSpeedV) % 1f;
                sh.Mesh.SetVectorArgument(1f, 1f, su, sv);

                uint c = new Color(sh.Tint.x * alpha, sh.Tint.y * alpha, sh.Tint.z * alpha, alpha).ToUnsignedInteger();
                sh.Mesh.Color = c;
                sh.Entity.SetFactorColor(c);
            }
        }

        protected override void OnRemoved(int removeReason)
        {
            var mission = Mission.Current;
            bool sceneTearingDown = mission != null && (mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding);
            for (int i = 0; i < _pillarShells.Count; i++)
            {
                var sh = _pillarShells[i];
                if (!sceneTearingDown && sh.Entity != null && sh.Entity.WeakEntity.IsValid && sh.Entity.Scene != null)
                {
                    if (sh.Mesh != null) sh.Entity.RemoveComponentWithMesh(sh.Mesh);
                    sh.Entity.Remove(0);
                }
                sh.Mesh?.ManualInvalidate();
            }
            _pillarShells.Clear();
            base.OnRemoved(removeReason);
        }
    }
}
