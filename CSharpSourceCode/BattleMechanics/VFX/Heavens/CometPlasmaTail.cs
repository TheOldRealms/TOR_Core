using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    /// <summary>
    /// Local-space, mesh filament wake for the moving comet. Geometry/entities are created
    /// once; the wake grows only as the socket travels and then follows its parent locally.
    /// </summary>
    public sealed class CometPlasmaTail : ScriptComponentBehavior
    {
        public bool Enabled = true;
        public float TailLength = 45f;
        public float TailWidth = 4f;

        private const int FilamentCount = 11;
        private const int ProfilePointCount = 9;
        private const float MinimumTailLength = 5f;
        private const float MaximumTailLength = 60f;
        private const float MinimumTailWidth = 1f;
        private const float MaximumTailWidth = 8f;
        private const float VisibleLengthThreshold = .18f;
        private const float MaxContinuousStep = 24f;
        private const float Tau = 6.283185307179586f;
        private const string MaterialName = "tor_hysh_column_mat";
        private static readonly float[] LengthFractions = { .95f, 1f, .93f, .89f, .90f, .96f, .92f, .86f, .17f, .15f, .13f };
        private static readonly float[] StartFractions  = { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, .48f, .61f, .72f };
        private static readonly float[] StartZ          = { 0f, .12f, .25f, .05f, .19f, .08f, .22f, .14f, 0f, 0f, 0f };
        private static readonly float[] Sides            = { -1f, 1f, 1f, -1f, 1f, -1f, 1f, -1f, 1f, -1f, 1f };
        private static readonly float[] Rates            = { 7.5f, 8.8f, 10.2f, 11.4f, 9.5f, 12.2f, 8.1f, 10.9f, 11.8f, 9.0f, 12.7f };

        private sealed class Filament
        {
            internal GameEntity Entity;
            internal Mesh Mesh;
            internal float StartDistance;
            internal float Length;
            internal float Phase;
            internal float Rate;
            internal float Side;
            internal float OffsetX;
            internal float OffsetY;
            internal uint Color;
            internal bool Visible;
        }

        private readonly Filament[] _filaments = new Filament[FilamentCount];
        private Material _material;
        private Vec3 _lastPosition;
        private float _travelled;
        private float _time;
        private bool _sampled;
        private bool _initialized;
        private bool _stopped;

        public override TickRequirement GetTickRequirement() => _stopped || !Enabled
            ? TickRequirement.None : TickRequirement.Tick;

        protected override void OnEditorVariableChanged(string variableName)
        {
            base.OnEditorVariableChanged(variableName);
            NormalizeSettings();
            if (_initialized) ReleaseFilaments();
            _travelled = 0f;
            _time = 0f;
            _sampled = false;
            _stopped = !Enabled;
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnInit()
        {
            base.OnInit();
            NormalizeSettings();
            _stopped = !Enabled;
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            if (_stopped || !(dt > 0f) || float.IsNaN(dt) || float.IsInfinity(dt)) return;
            Mission mission = Mission.Current;
            if (mission == null || mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding)
            {
                _stopped = true;
                SetScriptComponentToTick(TickRequirement.None);
                ReleaseFilaments();
                return;
            }

            try
            {
                if (!_initialized)
                {
                    BuildFilaments();
                    _initialized = true;
                }

                Vec3 position = GameEntity.GlobalPosition;
                if (!position.IsValid)
                {
                    ResetTailGrowth();
                    _sampled = false;
                    return;
                }
                if (!_sampled)
                {
                    _lastPosition = position;
                    _sampled = true;
                    return;
                }

                Vec3 displacement = position - _lastPosition;
                _lastPosition = position;
                float distance = displacement.Length;
                if (float.IsNaN(distance) || float.IsInfinity(distance) || distance > MaxContinuousStep)
                {
                    ResetTailGrowth();
                    _lastPosition = position;
                    DrawFilaments();
                    return;
                }
                if (distance > 0f)
                    _travelled = Math.Min(TailLength, _travelled + distance);

                _time += dt;
                DrawFilaments();
            }
            catch (Exception ex)
            {
                Debug.Print("[TOR_Core] Comet plasma tail stopped: " + ex);
                _stopped = true;
                SetScriptComponentToTick(TickRequirement.None);
                ReleaseFilaments();
            }
        }

        private void NormalizeSettings()
        {
            TailLength = NormalizeTailLength(TailLength);
            TailWidth = NormalizeTailWidth(TailWidth);
        }

        internal static float NormalizeTailLength(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 45f;
            return Math.Max(MinimumTailLength, Math.Min(MaximumTailLength, value));
        }

        internal static float NormalizeTailWidth(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 4f;
            return Math.Max(MinimumTailWidth, Math.Min(MaximumTailWidth, value));
        }

        internal static float VisibleLength(float travelled, float startDistance, float strandLength)
        {
            if (float.IsNaN(travelled) || float.IsInfinity(travelled) ||
                float.IsNaN(startDistance) || float.IsInfinity(startDistance) ||
                float.IsNaN(strandLength) || float.IsInfinity(strandLength) ||
                strandLength <= 0f || travelled <= startDistance) return 0f;
            return Math.Min(strandLength, travelled - startDistance);
        }

        /// <summary>Normalized curved tube profile; all path points advance along local +Z.</summary>
        internal static Vec3[] BuildFilamentProfile(int index, float width, float length)
        {
            if (index < 0 || index >= FilamentCount) throw new ArgumentOutOfRangeException("index");
            width = NormalizeTailWidth(width);
            if (float.IsNaN(length) || float.IsInfinity(length) || length <= 0f)
                throw new ArgumentOutOfRangeException("length");
            length = Math.Min(MaximumTailLength, length);
            float phase = (index * 2.39996323f) % Tau;
            var path = new Vec3[ProfilePointCount];
            bool wisp = index >= 8;
            float angle = ((index * 2 + 1) * (float)Math.PI / 8f) + .045f * (index % 3);
            float startRadius = (1.66f + .11f * (index % 3)) * width / 4f;
            Vec3 radial = new Vec3((float)Math.Cos(angle), (float)Math.Sin(angle), 0f) * startRadius;
            Vec3 tangent = new Vec3(-radial.y, radial.x, 0f).NormalizedCopy();
            float wispX = (index == 8 ? -.62f : (index == 9 ? .55f : -.38f)) * width / 4f;
            float wispY = (index == 8 ? .38f : (index == 9 ? -.45f : -.58f)) * width / 4f;
            for (int i = 0; i < ProfilePointCount; i++)
            {
                float t = i / (float)(ProfilePointCount - 1);
                float envelope = (float)Math.Sin((float)Math.PI * t);
                float wave = (float)Math.Sin(Tau * (1.12f + .09f * (index % 4)) * t + phase);
                float radialFactor = .025f + .975f * (float)Math.Pow(1f - t, 1.12f + .07f * (index % 3));
                Vec3 curve;
                if (wisp)
                    curve = new Vec3(wispX * t, wispY * t, 0f) + tangent * (width * .035f * wave * envelope);
                else
                    curve = radial * radialFactor + tangent * (width * .065f * wave * envelope);
                path[i] = new Vec3(curve.x, curve.y, t * length);
            }
            return path;
        }

        private void BuildFilaments()
        {
            _material = Material.GetFromResource(MaterialName);
            if (_material == null || !_material.IsValid)
                throw new InvalidOperationException("Missing comet tail material " + MaterialName);

            for (int i = 0; i < FilamentCount; i++)
            {
                Filament filament = CreateSpec(i);
                _filaments[i] = filament;
                filament.Entity = TaleWorlds.Engine.GameEntity.CreateEmpty(Scene, false, false, false);
                GameEntity.AddChild(filament.Entity.WeakEntity, false);
                filament.Entity.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
                MatrixFrame parked = MatrixFrame.Identity;
                parked.origin = new Vec3(filament.OffsetX, filament.OffsetY, filament.StartDistance);
                filament.Entity.WeakEntity.SetLocalFrame(ref parked, false);
                filament.Entity.SetVisibilityExcludeParents(false);
                filament.Mesh = ChainStrokeFactory.Create(
                    _material, "tor_hv_comet_filament_" + i.ToString("00"), filament.Color);
                if (filament.Mesh == null || !filament.Mesh.IsValid)
                    throw new InvalidOperationException("Missing imported Armory comet filament mesh " + i);
                filament.Entity.AddMesh(filament.Mesh);
            }
        }

        private Filament CreateSpec(int index)
        {
            // Eight long shoulder filaments and three late-starting broken wisps.
            Vec3 branchAnchor = GetFilamentAnchor(index, TailWidth, TailLength);
            float r = index < 8 ? .27f : .14f;
            float g = index < 8 ? .86f : .62f;
            float b = index < 8 ? 1f : .98f;
            float a = index < 8 ? .92f : .72f;
            return new Filament {
                StartDistance = StartFractions[index] * TailLength + (index < 8 ? StartZ[index] : 0f),
                Length = (index < 8 ? TailLength - StartZ[index] : TailLength) * LengthFractions[index],
                Phase = (index * 2.39996323f) % Tau,
                Rate = Rates[index], Side = Sides[index],
                OffsetX = index < 8 ? 0f : branchAnchor.x,
                OffsetY = index < 8 ? 0f : branchAnchor.y,
                Color = new Color(r, g, b, a).ToUnsignedInteger()
            };
        }

        internal static Vec3 GetFilamentAnchor(int index, float width, float tailLength)
        {
            if (index < 0 || index >= FilamentCount) throw new ArgumentOutOfRangeException("index");
            width = NormalizeTailWidth(width);
            tailLength = NormalizeTailLength(tailLength);
            if (index < 8) return new Vec3(0f, 0f, StartZ[index]);
            int parentStrand = 5 + (index - 8);
            float parentLength = (tailLength - StartZ[parentStrand]) * LengthFractions[parentStrand];
            float t = (StartFractions[index] * tailLength - StartZ[parentStrand]) / parentLength;
            t = Math.Max(0f, Math.Min(1f, t));
            Vec3[] parentPath = BuildFilamentProfile(parentStrand, width, parentLength);
            float position = t * (parentPath.Length - 1);
            int lower = (int)position;
            int upper = Math.Min(parentPath.Length - 1, lower + 1);
            float blend = position - lower;
            Vec3 anchor = parentPath[lower] * (1f - blend) + parentPath[upper] * blend;
            return new Vec3(anchor.x, anchor.y, StartFractions[index] * tailLength);
        }

        private void DrawFilaments()
        {
            for (int i = 0; i < _filaments.Length; i++)
            {
                Filament filament = _filaments[i];
                float visibleLength = VisibleLength(_travelled, filament.StartDistance, filament.Length);
                bool visible = visibleLength >= VisibleLengthThreshold;
                if (visible)
                {
                    float sway = (float)Math.Sin(_time * filament.Rate + filament.Phase);
                    float turn = .032f * (float)Math.Sin(_time * filament.Rate * .67f + filament.Phase);
                    float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn);
                    float widthScale = TailWidth / 4f;
                    var frame = new MatrixFrame(
                        new Mat3(new Vec3(c, s, 0f) * widthScale, new Vec3(-s, c, 0f) * widthScale,
                                 new Vec3(0f, 0f, visibleLength)),
                        new Vec3(filament.OffsetX + .10f * sway,
                                 filament.OffsetY + filament.Side * .08f * sway,
                                 filament.StartDistance));
                    filament.Entity.WeakEntity.SetLocalFrame(ref frame, false);
                }
                if (filament.Visible != visible)
                    filament.Entity.SetVisibilityExcludeParents(visible);
                filament.Visible = visible;
            }
        }

        protected override void OnRemoved(int removeReason)
        {
            _stopped = true;
            SetScriptComponentToTick(TickRequirement.None);
            ReleaseFilaments();
            base.OnRemoved(removeReason);
        }

        private void ReleaseFilaments()
        {
            Mission mission = Mission.Current;
            bool sceneTearingDown = mission != null &&
                (mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding);
            if (!sceneTearingDown)
            {
                for (int i = 0; i < _filaments.Length; i++)
                {
                    GameEntity entity = _filaments[i]?.Entity;
                    if (entity != null && entity.WeakEntity.IsValid && entity.Scene != null)
                        entity.Remove(0);
                }
            }
            for (int i = 0; i < _filaments.Length; i++) _filaments[i] = null;
            _initialized = false;
        }

        private void ResetTailGrowth()
        {
            _travelled = 0f;
            for (int i = 0; i < _filaments.Length; i++)
            {
                Filament filament = _filaments[i];
                if (filament == null || filament.Entity == null) continue;
                if (filament.Visible) filament.Entity.SetVisibilityExcludeParents(false);
                filament.Visible = false;
            }
        }
    }
}
