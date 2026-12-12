using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    public sealed partial class ChainStormArcs : ScriptComponentBehavior
    {
        internal const int DefaultGroundArcsPerPulse = 1;
        internal const int DefaultSurfaceArcCount = 3;
        internal const float DefaultSurfaceArcScale = 1f;
        internal const bool DefaultAttachSurfaceArcsToHead = false;
        internal const int MaxArcCount = 10;

        // Per-prefab Inspector settings. Forks and the return stroke belong to their main bolt.
        public int GroundArcsPerPulse = DefaultGroundArcsPerPulse;
        public int SurfaceArcCount = DefaultSurfaceArcCount;
        public float SurfaceArcScale = DefaultSurfaceArcScale;
        public bool AttachSurfaceArcsToHead = DefaultAttachSurfaceArcsToHead;
        public bool EnableSurroundingStrikes = false;
        public bool EnableThunderBeats = false;

        private const float MinSurfaceArcScale = .1f;
        private const float MaxSurfaceArcScale = 8f;
        private const string ImpactParticle = "tor_hv_chain_storm_impact";
        private readonly Random _random = new Random(Guid.NewGuid().GetHashCode());
        private Lane[] _lanes;
        private Wire[] _corona;
        private Material _material;
        private WeakGameEntity _head;
        private GameEntity _rig;
        private GameEntity _lightCarrier;
        private Light _contactLight;
        private int _impactId;
        private int _strike;
        private float _time, _next = .11f, _azimuth, _litAge = 1f;
        private float _lightPeak = 26f;
        private Wire _outerBolt;
        private Contact _outerContact;
        private Vec3 _outerStart;
        private float _outerRoll, _outerAzimuth, _nextOuter = .72f, _outerAge = ChainDischarge.End;
        private bool _stopped;
        private bool _prepared;

        private sealed class Wire
        {
            internal GameEntity Entity;
            internal Mesh Core, Halo;
            internal bool Visible;
            internal bool ParentLocal;
            internal void Draw(MatrixFrame frame, float intensity)
            {
                bool shown = intensity > .012f;
                if (shown)
                {
                    if (ParentLocal) Entity.WeakEntity.SetLocalFrame(ref frame, false);
                    else Entity.SetGlobalFrame(frame, false);
                    // The beam material is additive. Set the actual mesh factors so the inner channel
                    // stays bright and the wider blue sheath falls away during the dim interval.
                    Core.Color = Tint(.56f, .93f, 1f, intensity);
                    Halo.Color = Tint(.025f, .26f, .70f, intensity*.78f);
                }
                if (Visible != shown) Entity.SetVisibilityExcludeParents(shown);
                Visible = shown;
            }
        }

        private sealed class Contact
        {
            internal MatrixFrame Surface;
            internal MatrixFrame Pending;
            internal Wire Trace;
            internal float Age = 1f;
            internal void Draw()
            {
                float level = Age < .42f ? .86f*(float)Math.Exp(-Age*7f) : 0f;
                MatrixFrame frame = Surface;
                if (level > .012f)
                {
                    float growth = Math.Min(1f, .23f + Age*15f);
                    frame.rotation.s *= growth;
                    frame.rotation.f *= growth;
                }
                Trace.Draw(frame, level);
            }
        }

        private sealed class Lane
        {
            internal ChainDischarge Stroke;
            internal Wire Channel, Fork, Feeder;
            internal Contact MainContact, ForkContact;
        }

        public override TickRequirement GetTickRequirement() => _stopped ? TickRequirement.None : TickRequirement.Tick;

        private void ClampArcCounts()
        {
            GroundArcsPerPulse = ClampArcCount(GroundArcsPerPulse);
            SurfaceArcCount = ClampArcCount(SurfaceArcCount);
            SurfaceArcScale = ClampSurfaceArcScaleValue(SurfaceArcScale);
        }

        internal static int ClampArcCount(int count) => Math.Max(0, Math.Min(MaxArcCount, count));

        internal static float ClampSurfaceArcScaleValue(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f)
                return DefaultSurfaceArcScale;
            return Math.Max(MinSurfaceArcScale, Math.Min(MaxSurfaceArcScale, scale));
        }

        internal static MatrixFrame CoronaFrame(Mat3 rotation, Vec3 head, bool parentLocal) =>
            new MatrixFrame(rotation, parentLocal ? Vec3.Zero : head);

        protected override void OnEditorVariableChanged(string variableName)
        {
            base.OnEditorVariableChanged(variableName);
            ClampArcCounts();
        }

        protected override void OnInit()
        {
            base.OnInit();
            ClampArcCounts();
            _stopped = GroundArcsPerPulse == 0 && SurfaceArcCount == 0;
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            if (_stopped || !(dt > 0f) || float.IsInfinity(dt)) return;
            try
            {
                if (!_prepared)
                {
                    Prepare();
                    _prepared = true;
                }
                _time += dt;
                Vec3 head = _head.GlobalPosition;
                _litAge += dt;
                DrawCorona(head);
                if (_thunderTop != null) DrawThunder(head, dt);
                bool ordinary = _thunderTop == null || BetweenThunderBeats(_time);
                if (ordinary && _lanes.Length > 0 && _time >= _next)
                {
                    // Two alternating sets let the preceding pulse finish fading while this one grows.
                    int arcsPerPulse = _lanes.Length / 2;
                    float firstAngle = _azimuth + ChainDischarge.Range(_random, 1.55f, 2.98f);
                    float spacing = 2f * (float)Math.PI / arcsPerPulse;
                    for (int i = 0; i < arcsPerPulse; i++)
                    {
                        _azimuth = firstAngle + i * spacing;
                        BeginStrike(head);
                    }
                    // Do not replay missed strikes after a pause or a stalled frame.
                    _next = _time + ChainDischarge.Range(_random, .245f, .39f);
                }
                foreach (Lane lane in _lanes)
                {
                    lane.MainContact.Age += dt;
                    lane.ForkContact.Age += dt;
                    if (lane.Stroke.Active)
                    {
                        var frame = lane.Stroke.Advance(head, dt);
                        lane.Channel.Draw(frame.Main, frame.MainLight);
                        lane.Fork.Draw(frame.Fork, frame.ForkLight);
                        lane.Feeder.Draw(frame.Feeder, frame.FeederLight);
                        if (frame.HitMain) Land(lane.MainContact, true);
                        if (frame.HitFork) Land(lane.ForkContact, false);
                    }
                    lane.MainContact.Draw();
                    lane.ForkContact.Draw();
                }
                if (_outerBolt != null) DrawSurroundingStrike(head, dt, ordinary);
                if (_contactLight != null)
                    _contactLight.Intensity = _litAge < .18f ? _lightPeak*(float)Math.Exp(-_litAge*20f) : 0f;
            }
            catch (Exception ex)
            {
                Debug.Print("[TOR_Core] Chain Lightning visuals stopped: " + ex);
                _stopped = true;
                SetScriptComponentToTick(TickRequirement.None);
                ReleaseRig();
            }
        }

        private void Prepare()
        {
            foreach (WeakGameEntity child in GameEntity.GetChildren())
                if (child.Name == "hv_chain_ball") { _head = child; break; }
            // Grounded uses its raised child anchor. Other prefabs emit from the script owner.
            if (!_head.IsValid) _head = GameEntity;
            _material = Material.GetFromResource("tor_hysh_column_mat");
            if (_material == null || !_material.IsValid)
                throw new InvalidOperationException("Missing discharge material");
            if (GroundArcsPerPulse > 0)
            {
                _impactId = ParticleSystemManager.GetRuntimeIdByName(ImpactParticle);
                if (_impactId < 0) throw new InvalidOperationException("Missing " + ImpactParticle);
            }

            // Ground strikes and the original corona stay on the world-space rig. An opt-in
            // attached corona uses head-local children so a moving parent cannot leave a tick lag.
            bool needsWorldRig = GroundArcsPerPulse > 0 || (SurfaceArcCount > 0 && !AttachSurfaceArcsToHead)
                              || EnableSurroundingStrikes || EnableThunderBeats;
            if (needsWorldRig)
            {
                _rig = TaleWorlds.Engine.GameEntity.CreateEmpty(Scene, false, false, false);
                _rig.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
            }
            _lanes = new Lane[GroundArcsPerPulse * 2];
            _corona = new Wire[SurfaceArcCount];
            for (int i = 0; i < _lanes.Length; i++)
            {
                var stroke = new ChainDischarge(_random);
                _lanes[i] = new Lane {
                    Stroke = stroke, Channel = MakeWire(
                        ChainStrokeFactory.VariantResource("main", stroke.MainVariant, "core"),
                        ChainStrokeFactory.VariantResource("main", stroke.MainVariant, "halo")),
                    Fork = MakeWire(
                        ChainStrokeFactory.VariantResource("fork", stroke.ForkVariant, "core"),
                        ChainStrokeFactory.VariantResource("fork", stroke.ForkVariant, "halo")),
                    Feeder = MakeWire(
                        ChainStrokeFactory.VariantResource("feeder", stroke.ForkVariant, "core"),
                        ChainStrokeFactory.VariantResource("feeder", stroke.ForkVariant, "halo")),
                    MainContact = MakeContact(1f), ForkContact = MakeContact(.68f)
                };
            }
            for (int i = 0; i < _corona.Length; i++)
                _corona[i] = MakeWire(
                    ChainStrokeFactory.IndexedResource("shell", i, "core"),
                    ChainStrokeFactory.IndexedResource("shell", i, "halo"),
                    AttachSurfaceArcsToHead, SurfaceArcScale);
            if (_lanes.Length == 0) return;
            _lightCarrier = MakeChild();
            _contactLight = Light.CreatePointLight(2.35f);
            _contactLight.LightColor = new Vec3(.13f, .73f, 1f);
            _contactLight.SetShadowType(Light.ShadowType.NoShadow);
            _contactLight.Intensity = 0f;
            _lightCarrier.AddLight(_contactLight);
            _azimuth = ChainDischarge.Range(_random, 0f, 6.283f);
            if (EnableThunderBeats) PrepareThunder();
            if (EnableSurroundingStrikes)
            {
                int outerVariant = ChainStrokeFactory.SelectVariant(_random, 12);
                _outerBolt = MakeWire(
                    ChainStrokeFactory.VariantResource("outer", outerVariant, "core"),
                    ChainStrokeFactory.VariantResource("outer", outerVariant, "halo"));
                _outerContact = MakeContact(.75f);
                _outerAzimuth = _azimuth;
            }
        }

        private GameEntity MakeChild(bool attachToHead = false)
        {
            var e = TaleWorlds.Engine.GameEntity.CreateEmpty(Scene, false, false, false);
            if (attachToHead) _head.AddChild(e.WeakEntity, false);
            else _rig.AddChild(e);
            e.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
            return e;
        }

        private Wire MakeWire(string coreResource, string haloResource, bool attachToHead = false, float meshScale = 1f)
        {
            Mesh core = ChainStrokeFactory.Create(_material, coreResource, uint.MaxValue, meshScale);
            Mesh halo = ChainStrokeFactory.Create(_material, haloResource, uint.MaxValue, meshScale);
            if (core == null || !core.IsValid || halo == null || !halo.IsValid)
                throw new InvalidOperationException("Cannot attach imported Armory lightning meshes " + coreResource + " and " + haloResource);

            var w = new Wire { Entity = MakeChild(attachToHead), ParentLocal = attachToHead, Core = core, Halo = halo };
            w.Entity.SetVisibilityExcludeParents(false);
            w.Entity.AddMesh(w.Halo);
            w.Entity.AddMesh(w.Core);
            return w;
        }

        private Contact MakeContact(float size)
        {
            // Size is applied as a local mesh frame, preserving the authored path and draw count.
            return new Contact { Trace = MakeWire(
                "tor_hv_chain_contact_core", "tor_hv_chain_contact_halo", false, size) };
        }

        private void DrawCorona(Vec3 head)
        {
            for (int i = 0; i < _corona.Length; i++)
            {
                var rot = Mat3.Identity;
                float phase = _time*(1.54f + .23f*i) + i*2.17f;
                rot.RotateAboutSide(.38f*(float)Math.Sin(phase));
                rot.RotateAboutUp(phase);
                float pulse = .5f + .5f*(float)Math.Sin(phase*5f + i);
                float intensity = .19f + .75f*pulse*pulse;
                if (_thunderTop != null)
                {
                    float tighten = Math.Max(0f, Math.Min(1f, (FinalBeat - _time) / .52f));
                    float swell = 1f + .075f*(float)Math.Sin(Math.PI*tighten);
                    rot.s *= swell;
                    rot.f *= swell;
                    rot.u *= swell;
                    intensity *= Math.Min(1f, Math.Max(0f, 1f - (_time - FinalBeat) / .67f));
                }
                _corona[i].Draw(CoronaFrame(rot, head, AttachSurfaceArcsToHead), intensity);
            }
        }

        private void BeginStrike(Vec3 head)
        {
            Lane lane = _lanes[_strike % _lanes.Length];
            ++_strike;
            float radius = _strike % 3 == 0 ? ChainDischarge.Range(_random, .6f, 1.6f) :
                                              ChainDischarge.Range(_random, 2.0f, 3.7f);
            var radial = new Vec3((float)Math.Cos(_azimuth), (float)Math.Sin(_azimuth), 0f);
            Vec3 main = head + radial*radius;
            Vec3 other = main + new Vec3(-radial.y, radial.x, 0f)*ChainDischarge.Range(_random, .95f, 2.1f)
                              - radial*ChainDischarge.Range(_random, .1f, .9f);
            bool forked = _strike % 3 != 1;
            MatrixFrame a, b = MatrixFrame.Identity;
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                if (!SampleSurface(Scene, head, main, _azimuth, out a)) return;
                if (forked) forked = SampleSurface(Scene, head, other, _azimuth, out b);
            }
            lane.MainContact.Pending = a;
            lane.ForkContact.Pending = b;
            lane.Stroke.Begin(a.origin, b.origin, forked, ChainDischarge.Range(_random, -3.14f, 3.14f));
        }

        internal static bool SampleSurface(Scene scene, Vec3 head, Vec3 target, float azimuth, out MatrixFrame frame)
        {
            frame = MatrixFrame.Identity;
            float z = scene.GetGroundHeightAndBodyFlagsAtPosition(target, out var flags, BodyFlags.CommonCollisionExcludeFlags);
            if (!(z <= head.z - .60f && z >= head.z - 12f)) return false;

            // In 1.5.7 the ground-height overload with an out normal always writes Vec3.Invalid.
            // The terrain query is safe only on terrain. Keep collision samples for bridges and floors.
            Vec3 normal = Vec3.Invalid;
            if ((flags & BodyFlags.BodyOwnerTerrain) != 0)
            {
                scene.GetTerrainHeightAndNormal(target.AsVec2, out float height, out var terrain);
                if (Math.Abs(height - z) < .025f && terrain.IsValid && terrain.z > 0f &&
                    Math.Abs(terrain.x) <= 2f * terrain.z && Math.Abs(terrain.y) <= 2f * terrain.z)
                    normal = terrain.NormalizedCopy();
            }
            if (!normal.IsValid)
            {
                const float step = .20f;
                float dx = scene.GetGroundHeightAtPosition(target + new Vec3(step, 0f, 0f)) - z;
                float dy = scene.GetGroundHeightAtPosition(target + new Vec3(0f, step, 0f)) - z;
                // A missing neighbor or a ledge is a different surface, not a steep tangent.
                if (!(Math.Abs(dx) <= 2f * step)) dx = 0f;
                if (!(Math.Abs(dy) <= 2f * step)) dy = 0f;
                normal = new Vec3(-dx, -dy, step).NormalizedCopy();
            }
            target.z = z;
            Vec3 seed = Math.Abs(normal.y) > .9f ? Vec3.Side : Vec3.Forward;
            Vec3 side = Vec3.CrossProduct(seed, normal).NormalizedCopy();
            var ground = new Mat3(side, Vec3.CrossProduct(normal, side), normal);
            ground.RotateAboutUp(azimuth);
            frame = new MatrixFrame(ground, target + normal*.035f);
            return true;
        }

        private void DrawSurroundingStrike(Vec3 head, float dt, bool allowNew)
        {
            if (allowNew && _time >= _nextOuter && _outerAge >= ChainDischarge.End)
            {
                _nextOuter = _time + ChainDischarge.Range(_random, .80f, 1.30f);
                _outerAzimuth = (_outerAzimuth + ChainDischarge.Range(_random, 1.9f, 3.5f)) % 6.283185f;
                var radial = new Vec3((float)Math.Cos(_outerAzimuth), (float)Math.Sin(_outerAzimuth), 0f);
                Vec3 target = head + radial * ChainDischarge.Range(_random, 4.8f, 6.6f);
                MatrixFrame surface;
                using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
                {
                    if (SampleSurface(Scene, head, target, _outerAzimuth, out surface))
                    {
                        _outerContact.Pending = surface;
                        _outerStart = surface.origin + Vec3.Up * ChainDischarge.Range(_random, 5.4f, 7.6f)
                                      - radial * ChainDischarge.Range(_random, .3f, 1.1f);
                        _outerRoll = ChainDischarge.Range(_random, -3.14f, 3.14f);
                        _outerAge = 0f;
                    }
                }
            }
            _outerContact.Age += dt;
            if (_outerAge < ChainDischarge.End)
            {
                float previous = _outerAge;
                _outerAge += dt;
                float reach = Math.Min(1f, _outerAge / ChainDischarge.MainContact);
                var frame = ChainDischarge.Along(_outerStart, _outerContact.Pending.origin, _outerRoll, reach);
                _outerBolt.Draw(frame, ChainDischarge.StrokeLight(_outerAge, ChainDischarge.MainContact));
                if (previous < ChainDischarge.MainContact && _outerAge >= ChainDischarge.MainContact)
                    Land(_outerContact, true);
            }
            _outerContact.Draw();
        }

        private void Land(Contact contact, bool light)
        {
            contact.Age = 0f;
            contact.Surface = contact.Pending;
            // Engine-owned one-shot: motes continue in the scene after this channel or the cast is gone.
            Scene.CreateBurstParticle(_impactId, contact.Surface);
            if (light)
                LightContact(contact.Surface, 26f);
        }

        private void LightContact(MatrixFrame surface, float peak)
        {
            surface.origin += surface.rotation.u*.23f;
            _lightCarrier.SetGlobalFrame(surface);
            _lightPeak = peak;
            _litAge = 0f;
        }

        private static uint Tint(float r, float g, float b, float power) =>
            new Color(r*power, g*power, b*power, 1f).ToUnsignedInteger();

        protected override void OnRemoved(int removeReason)
        {
            _stopped = true;
            ReleaseRig();
            base.OnRemoved(removeReason);
        }

        private void ReleaseRig()
        {
            var mission = Mission.Current;
            bool sceneTearingDown = mission != null &&
                (mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding);
            if (!sceneTearingDown && AttachSurfaceArcsToHead && _corona != null)
            {
                foreach (Wire wire in _corona)
                    if (wire != null && wire.Entity != null && wire.Entity.WeakEntity.IsValid && wire.Entity.Scene != null)
                        wire.Entity.Remove(0);
            }
            var rig = _rig;
            _rig = null;
            // During scene teardown the engine already owns destruction of all its root entities.
            if (rig != null && !sceneTearingDown
                            && rig.WeakEntity.IsValid && rig.Scene != null) rig.Remove(0);
        }
    }
}
