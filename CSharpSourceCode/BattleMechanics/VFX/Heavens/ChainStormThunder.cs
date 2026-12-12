using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    public sealed partial class ChainStormArcs
    {
        // Seconds from the start of heavens_Chainlightning.wav, measured in 10 ms windows.
        internal const float OpeningBeat = 1.015f, SideBeat = 5.525f, FinalBeat = 10.255f;
        private static readonly float[] ThunderCues = { OpeningBeat, SideBeat, FinalBeat };
        private const float Leader = .075f, DirtDelay = .12f, Afterglow = .43f;
        private Wire _thunderTop, _thunderBottom;
        private ChainStormWreath _wreath;
        private int _thunderDirt, _activeBeat = -1;
        private bool _sampledBeat, _validBeat, _thunderLanded, _dirtReleased;
        private MatrixFrame _thunderSurface;
        private Vec3 _skyStart, _lastThunderHead;
        private GroundBranch[] _branches;

        private struct GroundBranch
        {
            internal bool Valid;
            internal Vec3 Knee, Tip;
        }

        private void PrepareThunder()
        {
            _thunderDirt = ParticleSystemManager.GetRuntimeIdByName("tor_hv_chain_thunder_dirt");
            if (_thunderDirt < 0) throw new InvalidOperationException("Missing tor_hv_chain_thunder_dirt");
            int topVariant = ChainStrokeFactory.SelectVariant(_random, 15);
            int bottomVariant = ChainStrokeFactory.SelectVariant(_random, 10);
            _thunderTop = MakeWire(
                ChainStrokeFactory.VariantResource("thunder_top", topVariant, "core"),
                ChainStrokeFactory.VariantResource("thunder_top", topVariant, "halo"));
            _thunderBottom = MakeWire(
                ChainStrokeFactory.VariantResource("thunder_bottom", bottomVariant, "core"),
                ChainStrokeFactory.VariantResource("thunder_bottom", bottomVariant, "halo"));
            _branches = new GroundBranch[_lanes.Length / 2];
            _wreath = new ChainStormWreath(_head);
            _lastThunderHead = _head.GlobalPosition;
        }

        internal static bool BetweenThunderBeats(float t)
        {
            return (t > OpeningBeat + .52f && t < SideBeat - .92f)
                || (t > SideBeat + .52f && t < FinalBeat - .92f);
        }

        private void DrawThunder(Vec3 head, float dt)
        {
            var velocity = (head - _lastThunderHead) * (1f / dt);
            _lastThunderHead = head;
            if (_time >= FinalBeat)
                _wreath.Unravel(Math.Min(1f, (_time - FinalBeat) / (11.944125f - FinalBeat)));

            int beat = -1;
            for (int i = 0; i < ThunderCues.Length; i++)
                if (_time >= ThunderCues[i] - .54f && _time < ThunderCues[i] + Afterglow) { beat = i; break; }
            if (beat != _activeBeat)
            {
                if (_activeBeat >= 0) HideThunder();
                _activeBeat = beat;
                _sampledBeat = _validBeat = _thunderLanded = _dirtReleased = false;
            }
            if (beat < 0) return;
            float age = _time - ThunderCues[beat];
            if (age < -Leader)
            {
                DrawGather(head, age);
                return;
            }
            if (!_sampledBeat)
            {
                _sampledBeat = true;
                HideThunder();
                // A stalled frame may skip a complete stroke. Never replay old thunder to catch up.
                if (age > .10f) return;
                _validBeat = SampleThunder(head, velocity, age, beat);
            }
            if (!_validBeat) return;

            bool side = beat == 1;
            float reach = Math.Min(1f, (age + Leader) / Leader);
            float level = ChainDischarge.StrokeLight(age + Leader, Leader);
            Vec3 junction = side ? _thunderSurface.origin : head;
            float upperReach = side ? reach : Math.Min(1f, reach * 1.6f);
            _thunderTop.Draw(ChainDischarge.Along(_skyStart, junction, .63f * beat, upperReach),
                             upperReach > .001f ? level : 0f);
            if (!side)
            {
                float lowerReach = Math.Max(.001f, Math.Min(1f, (reach-.56f)/.44f));
                _thunderBottom.Draw(ChainDischarge.Along(head, _thunderSurface.origin, .9f, lowerReach),
                                    reach > .56f ? level : 0f);
            }
            if (age < 0f) return;
            if (!_thunderLanded)
            {
                // Reuse a ground streamer for the contact flash. The dust has its own delayed cue.
                Contact mark = _lanes[0].MainContact;
                mark.Surface = _thunderSurface;
                mark.Age = 0f;
                LightContact(_thunderSurface, 62f);
                _thunderLanded = true;
            }
            DrawGroundBranches(age);
            if (!_dirtReleased && age >= DirtDelay)
            {
                var opposite = _thunderSurface;
                opposite.rotation.RotateAboutUp((float)Math.PI);
                Scene.CreateBurstParticle(_thunderDirt, _thunderSurface);
                Scene.CreateBurstParticle(_thunderDirt, opposite);
                _dirtReleased = true;
            }
        }

        private void DrawGather(Vec3 head, float age)
        {
            float spread = Math.Min(1f, Math.Max(0f, (-age - Leader) / (.54f - Leader)));
            for (int i = 0; i < _branches.Length; i++)
            {
                float angle = _azimuth + i * 6.283185f / _branches.Length;
                var radial = new Vec3((float)Math.Cos(angle), (float)Math.Sin(angle), -.55f).NormalizedCopy();
                Vec3 start = head + radial * ChainDischarge.OrbRadius;
                var frame = ChainDischarge.Along(start, start + radial * (.10f + spread * 1.55f), angle, 1f);
                frame.rotation.s *= spread * .6f;
                frame.rotation.f *= spread * .6f;
                _lanes[i].Channel.Draw(frame, .20f + .32f * (1f-spread));
            }
        }

        private bool SampleThunder(Vec3 head, Vec3 velocity, float age, int beat)
        {
            // Latch the ground under the moving orb at contact. The middle bolt falls to its flank.
            Vec3 target = head + velocity * Math.Max(0f, -age);
            var side = new Vec3(-velocity.y, velocity.x, 0f);
            if (side.LengthSquared < .01f) side = Vec3.Side;
            side.Normalize();
            if (beat == 1) target += side * 5.8f;
            float angle = (float)Math.Atan2(side.y, side.x);
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                if (!SampleSurface(Scene, head, target, angle, out _thunderSurface)) return false;
                _skyStart = _thunderSurface.origin + Vec3.Up * (beat == 2 ? 12f : 10f) + side * .65f;
                for (int i = 0; i < _branches.Length; i++)
                {
                    // The last fork splits into two fans of three on the six-arc preset.
                    float bearing = beat == 2
                        ? angle + (i % 2) * (float)Math.PI + (i / 2 - (_branches.Length - 2) / 4f) * .44f
                        : angle + i * 6.283185f / _branches.Length;
                    var radial = new Vec3((float)Math.Cos(bearing), (float)Math.Sin(bearing), 0f);
                    float length = ChainDischarge.Range(_random, 2.3f, 3.6f) * (beat == 1 ? .68f : 1f);
                    MatrixFrame knee, tip;
                    var branch = new GroundBranch();
                    if (SampleSurface(Scene, head, target + radial * (.45f*length), bearing, out knee)
                        && SampleSurface(Scene, head, target + radial * length, bearing, out tip))
                    {
                        branch.Valid = true;
                        branch.Knee = knee.origin + knee.rotation.u * .40f;
                        branch.Tip = tip.origin;
                    }
                    _branches[i] = branch;
                }
            }
            return true;
        }

        private void DrawGroundBranches(float age)
        {
            float reach = Math.Min(1f, age / .105f);
            float level = .89f * ChainDischarge.StrokeLight(age, .105f);
            for (int i = 0; i < _branches.Length; i++)
            {
                var branch = _branches[i];
                if (!branch.Valid) continue;
                DrawGroundSegment(_lanes[i].Channel, _thunderSurface.origin, branch.Knee,
                                  Math.Min(1f, reach * 2f), level);
                DrawGroundSegment(_lanes[i].Fork, branch.Knee, branch.Tip,
                                  Math.Max(0f, reach * 2f - 1f), level);
            }
        }

        private void DrawGroundSegment(Wire wire, Vec3 from, Vec3 to, float reach, float level)
        {
            var axis = to - from;
            var side = Vec3.CrossProduct(_thunderSurface.rotation.u, axis).NormalizedCopy();
            var basis = new Mat3(side * (.65f * reach), _thunderSurface.rotation.u * (.08f * reach),
                                 axis * (reach / ChainDischarge.Span));
            wire.Draw(new MatrixFrame(basis, from), reach > .001f ? level : 0f);
        }

        private void HideThunder()
        {
            _thunderTop.Draw(MatrixFrame.Identity, 0f);
            _thunderBottom.Draw(MatrixFrame.Identity, 0f);
            for (int i = 0; i < _branches.Length; i++)
            {
                _lanes[i].Channel.Draw(MatrixFrame.Identity, 0f);
                _lanes[i].Fork.Draw(MatrixFrame.Identity, 0f);
            }
        }
    }

    /// <summary>
    /// Moves the optional wreath emission sources outward from the moving chain orb
    /// during the final unravel. The caller supplies progress on the shared cast clock.
    /// </summary>
    internal sealed class ChainStormWreath
    {
        private const int SourceCount = 6;
        private const float OutwardTravel = 1.25f;
        private const float Rise = 0.34f;

        private readonly WeakGameEntity _head;
        private readonly WeakGameEntity[] _sources = new WeakGameEntity[SourceCount];
        private readonly MatrixFrame[] _initialFrames = new MatrixFrame[SourceCount];
        private readonly float[] _angles = new float[SourceCount];

        internal ChainStormWreath(WeakGameEntity head)
        {
            _head = head;
            if (!_head.IsValid) return;

            // Capture each optional direct child once; other prefab variants may omit these sources.
            foreach (WeakGameEntity child in _head.GetChildren())
            {
                int index = GetSourceIndex(child.Name);
                if (index < 0 || _sources[index].IsValid) continue;
                _sources[index] = child;
                _initialFrames[index] = child.GetLocalFrame();
                _angles[index] = index * ((float)Math.PI * 2f / SourceCount);
            }
        }

        internal void Unravel(float progress)
        {
            if (!_head.IsValid || float.IsNaN(progress) || float.IsInfinity(progress)) return;
            progress = Math.Max(0f, Math.Min(1f, progress));

            for (int i = 0; i < SourceCount; i++)
            {
                WeakGameEntity source = _sources[i];
                if (!source.IsValid) continue;

                // Each strand peels away in sequence from its original socket around the moving orb.
                float start = i * 0.075f;
                float amount = SmoothStep((progress - start) / 0.62f);
                MatrixFrame frame = _initialFrames[i];
                if (amount > 0f)
                {
                    float originalRadius = (float)Math.Sqrt(frame.origin.x * frame.origin.x + frame.origin.y * frame.origin.y);
                    Vec3 radial = originalRadius > 0.001f
                        ? new Vec3(frame.origin.x / originalRadius, frame.origin.y / originalRadius, 0f)
                        : new Vec3((float)Math.Cos(_angles[i]), (float)Math.Sin(_angles[i]), 0f);
                    frame.origin = _initialFrames[i].origin + radial * (OutwardTravel * amount);
                    frame.origin.z += Rise * amount;
                    source.SetLocalFrame(ref frame, false);
                }

                // Fade only these existing emitters during the last quarter of the unravel.
                float fade = 1f - SmoothStep((progress - 0.72f) / 0.28f);
                source.SetRuntimeEmissionRateMultiplier(fade);
            }
        }

        private static int GetSourceIndex(string name)
        {
            if (name == null || name.Length != 18 || !name.StartsWith("hv_chain_wreath_", StringComparison.Ordinal))
                return -1;
            char tens = name[16];
            char digit = name[17];
            if (tens != '0') return -1;
            return digit >= '0' && digit <= '5' ? digit - '0' : -1;
        }

        private static float SmoothStep(float value)
        {
            value = Math.Max(0f, Math.Min(1f, value));
            return value * value * (3f - 2f * value);
        }
    }
}
