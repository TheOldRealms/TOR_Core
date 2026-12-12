using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    /// <summary>Place on a prefab root. Optional direct children Star1, Star2 and Star3 are placement handles.</summary>
    public sealed class TORConstellation : ScriptComponentBehavior
    {
        public int StarCount = 3;
        public float Star1Size = 1f;
        public float Star2Size = 1f;
        public float Star3Size = 1f;
        public Color CoreColor = new Color(.94f, .99f, 1f, 1f);
        public Color HaloColor = new Color(.13f, .67f, 1f, 1f);
        public float PulseSeconds = 4f;
        public bool ShowCastTrace = true;
        public bool ShowSweep = true;

        internal const string MaterialName = "tor_hysh_column_mat";
        private HarmonicStars _drawing;
        private ConstellationLayout _layout;
        private GameEntity _preview;
        private bool _driven, _dirty = true;
        private float _age, _inspectIn;
        internal float Period => ConstellationPulse.Period(PulseSeconds);

        public override TickRequirement GetTickRequirement() => _driven ? TickRequirement.None : TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        // The spell supplies the cast-wide clock. A workshop or scenery instance runs its own clock.
        internal bool BindToSpell(Material material)
        {
            _driven = true;
            SetScriptComponentToTick(TickRequirement.None);
            return EnsureDrawing(material, false);
        }

        internal void Draw(float age, float brightness, float opacity, float phase) =>
            _drawing?.Draw(age, brightness, opacity, phase);

        protected override void OnTick(float dt)
        {
            if (_driven || _preview != null) return;
            if (_drawing == null && !EnsureDrawing(null, false)) return;
            TickLocalClock(dt);
        }

        protected override void OnEditorInit()
        {
            base.OnEditorInit();
            _dirty = true;
        }

        protected override void OnEditorVariableChanged(string variableName)
        {
            base.OnEditorVariableChanged(variableName);
            _dirty = true;
        }

        protected override void OnEditorTick(float dt)
        {
            base.OnEditorTick(dt);
            if (!GameEntity.IsValid) return;
            // Moving a child handle does not change a script field on the parent.
            _inspectIn -= Math.Max(0f, dt);
            if (_dirty || _inspectIn <= 0f)
            {
                _inspectIn = .06f;
                if (!EnsureDrawing(null, true)) return;
            }
            if (_preview == null || !_preview.WeakEntity.IsValid) return;
            _preview.SetGlobalFrame(GameEntity.GetGlobalFrame());
            TickLocalClock(dt);
        }

        private void TickLocalClock(float dt)
        {
            float phase = ConstellationPulse.Phase(_age, Period);
            Draw(_age, ConstellationPulse.Brightness(phase, float.PositiveInfinity), 1f, phase);
            if (dt > 0f && !float.IsInfinity(dt)) _age += dt;
        }

        private bool EnsureDrawing(Material material, bool editor)
        {
            var layout = ReadLayout();
            if (_drawing != null && layout.Equals(_layout) && !_dirty) return true;
            _dirty = false;
            if (material == null) material = Material.GetFromResource(MaterialName);
            if (material == null || !material.IsValid) return false;
            GameEntity target;
            if (editor)
            {
                // Preview geometry is a separate non-saveable scene entity, outside the authored prefab tree.
                if (_preview == null || !_preview.WeakEntity.IsValid)
                {
                    _preview = TaleWorlds.Engine.GameEntity.CreateEmpty(Scene, false, false, false);
                    _preview.EntityFlags |= EntityFlags.DontSaveToScene | EntityFlags.NonModifiableFromEditor;
                }
                target = _preview;
            }
            else target = TaleWorlds.Engine.GameEntity.CreateFromWeakEntity(GameEntity);
            _drawing?.Release();
            _drawing = null;
            _layout = layout;
            _age = 0f;
            _drawing = HarmonicStars.Create(target, material, layout, !editor);
            return _drawing != null;
        }

        private ConstellationLayout ReadLayout()
        {
            Vec3 first = new Vec3(-.214f, .132f, .083f), second = new Vec3(.177f, .170f, .012f);
            Vec3 third = new Vec3(.058f, .227f, -.139f);
            float s1 = Star1Size, s2 = Star2Size, s3 = Star3Size;
            for (int i = 0; i < GameEntity.ChildCount; i++)
            {
                var child = GameEntity.GetChild(i);
                switch (child.Name)
                {
                    case "Star1": ReadHandle(child, ref first, ref s1); break;
                    case "Star2": ReadHandle(child, ref second, ref s2); break;
                    case "Star3": ReadHandle(child, ref third, ref s3); break;
                }
            }
            return new ConstellationLayout(first, second, third, Size(s1), Size(s2), Size(s3),
                Math.Max(1, Math.Min(3, StarCount)), CoreColor.ToUnsignedInteger(), HaloColor.ToUnsignedInteger(),
                ShowCastTrace, ShowSweep);
        }

        private static void ReadHandle(WeakGameEntity child, ref Vec3 position, ref float scale)
        {
            Vec3 point = child.GetFrame().origin;
            if (point.IsValid) position = point;
            scale *= Math.Abs(child.GetLocalScale().x);
        }

        private static float Size(float value) => float.IsNaN(value) || float.IsInfinity(value)
            ? 1f : Math.Max(.01f, Math.Min(32f, value));

        protected override void OnRemoved(int reason)
        {
            // When just the script is removed, leave the host and its other components intact.
            if (_preview == null && GameEntity.IsValid) _drawing?.Release();
            _drawing = null;
            if (_preview != null && _preview.WeakEntity.IsValid) _preview.Remove(0);
            _preview = null;
            base.OnRemoved(reason);
        }
    }

    // The geometry cache keys on the authored values. A scene copy can have a different layout.
    internal readonly struct ConstellationLayout : IEquatable<ConstellationLayout>
    {
        internal readonly Vec3 First, Second, Third;
        internal readonly float FirstScale, SecondScale, ThirdScale;
        internal readonly int Count;
        internal readonly uint CoreColor, HaloColor;
        internal readonly bool Trace, Sweep;

        internal ConstellationLayout(Vec3 first, Vec3 second, Vec3 third, float firstScale, float secondScale,
            float thirdScale, int count, uint coreColor, uint haloColor, bool trace, bool sweep)
        {
            First = first; Second = second; Third = third;
            FirstScale = firstScale; SecondScale = secondScale; ThirdScale = thirdScale;
            Count = count; CoreColor = coreColor; HaloColor = haloColor; Trace = trace; Sweep = sweep;
        }

        private static bool SamePoint(Vec3 a, Vec3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public bool Equals(ConstellationLayout other) =>
            SamePoint(First, other.First) && SamePoint(Second, other.Second) && SamePoint(Third, other.Third)
            && FirstScale == other.FirstScale && SecondScale == other.SecondScale && ThirdScale == other.ThirdScale
            && Count == other.Count && CoreColor == other.CoreColor && HaloColor == other.HaloColor
            && Trace == other.Trace && Sweep == other.Sweep;
        public override bool Equals(object obj) => obj is ConstellationLayout other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Count;
                hash = hash * 31 + First.x.GetHashCode() + First.y.GetHashCode() + First.z.GetHashCode();
                hash = hash * 31 + Second.x.GetHashCode() + Second.y.GetHashCode() + Second.z.GetHashCode();
                hash = hash * 31 + Third.x.GetHashCode() + Third.y.GetHashCode() + Third.z.GetHashCode();
                hash = hash * 31 + FirstScale.GetHashCode();
                hash = hash * 31 + SecondScale.GetHashCode();
                hash = hash * 31 + ThirdScale.GetHashCode();
                hash = hash * 31 + (int)CoreColor;
                hash = hash * 31 + (int)HaloColor;
                return (hash * 31 + (Trace ? 1 : 0)) * 31 + (Sweep ? 1 : 0);
            }
        }
    }

    internal static class ConstellationPulse
    {
        internal static float Period(float seconds) =>
            float.IsNaN(seconds) || float.IsInfinity(seconds) ? 4f : Math.Max(.2f, Math.Min(120f, seconds));

        internal static float Phase(float age, float period) => Math.Max(0f, age) % period / period;

        internal static float Brightness(float phase, float timeLeft)
        {
            float wave = (1f + (float)Math.Cos(phase * 2f * Math.PI)) * .5f;
            float lastPulse = Math.Max(0f, 1f - Math.Abs(timeLeft - .65f) / .45f);
            return .66f + .34f * Math.Max(wave * wave, lastPulse);
        }
    }
}
