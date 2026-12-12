using System;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    // All positions passed to a discharge are world positions. Each ground sample belongs to one
    // strike and stays fixed as the vortex moves. Local stroke paths run from z=0 to z=5 metres.
    internal sealed class ChainDischarge
    {
        internal const float Span = 5f;
        internal const float OrbRadius = 3.8f * .183f;
        internal const float MainContact = 0.058f;
        internal const float ForkDelay = 0.047f;
        internal const float ForkContact = 0.112f;
        internal const float End = 0.335f;
        private static readonly Vec3[] MainJunctions =
        {
            new Vec3(-.348408161f, -.270273683f, 2.05188914f),
            new Vec3(.591030827f, .844948132f, 2.06780993f),
            new Vec3(-.355523589f, -.202076709f, 1.98957071f),
            new Vec3(.604599666f, .826095134f, 1.99206709f)
        };
        internal readonly Vec3 MainJunction;
        internal readonly int MainVariant;
        internal readonly int ForkVariant;
        internal Vec3 MainTip, ForkTip;
        internal bool Forked;
        private float _roll;
        private float _age = End;
        internal bool Active => _age < End;

        internal ChainDischarge(Random random)
        {
            MainVariant = ChainStrokeFactory.SelectVariant(random, 12);
            ForkVariant = ChainStrokeFactory.SelectVariant(random, 8);
            MainJunction = MainJunctions[MainVariant];
        }

        internal static float Range(Random random, float low, float high) =>
            low + (high - low) * (float)random.NextDouble();

        internal void Begin(Vec3 tip, Vec3 forkTip, bool forked, float roll)
        {
            MainTip = tip;
            ForkTip = forkTip;
            Forked = forked;
            _roll = roll;
            _age = 0f;
        }

        internal struct Frame
        {
            internal MatrixFrame Main, Fork, Feeder;
            internal float MainLight, ForkLight, FeederLight;
            internal bool HitMain, HitFork;
        }

        internal Frame Advance(Vec3 head, float dt)
        {
            float previous = _age;
            _age += dt;
            var frame = new Frame();
            Vec3 radial = (MainTip - head).NormalizedCopy();
            Vec3 start = head + radial * (OrbRadius - .02f);
            float reach = Math.Min(1f, _age / MainContact);
            float twist = _roll + .12f * (float)Math.Sin(_age*39f) * reach;
            frame.Main = Along(start, MainTip, twist, reach);
            frame.MainLight = StrokeLight(_age, MainContact);
            frame.HitMain = previous < MainContact && _age >= MainContact;
            if (Forked)
            {
                // The child starts exactly at a rendered main-channel bend, including during leader growth.
                Vec3 junction = frame.Main.TransformToParent(MainJunction);
                float forkAge = _age - ForkDelay;
                float forkReach = Math.Max(0.001f, Math.Min(1f, forkAge / (ForkContact-ForkDelay)));
                frame.Fork = Along(junction, ForkTip, _roll + 1.71f, forkReach);
                frame.ForkLight = _age >= End ? 0f : .73f * StrokeLight(forkAge, ForkContact-ForkDelay);
                frame.HitFork = previous < ForkContact && _age >= ForkContact;
            }
            // A thinner channel draws charge from a second point on the iron and reconnects
            // with the main channel. It arrives on the first return stroke, then dies away.
            Vec3 merge = frame.Main.TransformToParent(MainJunction);
            const float feederClearance = OrbRadius + .50f;
            if (_age >= MainContact && _age < .205f && (merge-head).LengthSquared > feederClearance*feederClearance)
            {
                Vec3 side = frame.Main.rotation.s.NormalizedCopy();
                Vec3 second = head + (radial + side*.66f).NormalizedCopy() * (OrbRadius-.012f);
                frame.Feeder = Along(second, merge, twist-.83f, 1f);
                frame.Feeder.rotation.s *= .45f;
                frame.Feeder.rotation.f *= .45f;
                frame.FeederLight = .59f * frame.MainLight;
            }
            return frame;
        }

        internal static MatrixFrame Along(Vec3 from, Vec3 to, float roll, float reach)
        {
            Vec3 axis = to - from;
            Vec3 up = axis.NormalizedCopy();
            // A horizontal reference stays continuous as a downward strike passes through vertical.
            Vec3 side = Vec3.CrossProduct(Vec3.Forward, up);
            if (side.LengthSquared < .0001f) side = Vec3.CrossProduct(Vec3.Up, up);
            side.Normalize();
            Vec3 forward = Vec3.CrossProduct(up, side);
            float cs = (float)Math.Cos(roll), sn = (float)Math.Sin(roll);
            var basis = new Mat3((side*cs + forward*sn)*reach, (forward*cs - side*sn)*reach, axis*(reach/Span));
            return new MatrixFrame(basis, from);
        }

        internal static float StrokeLight(float t, float contact)
        {
            if (t < 0f || t >= End) return 0f;
            if (t < contact) return .20f + .31f * t/contact;
            float after = t - contact;
            // A hot return stroke, a short dim gap, then a weaker restrike along the same channel.
            float hot = (float)Math.Exp(-after * 23f);
            float restrike = (float)Math.Exp(-Math.Abs(after - .10f) * 43f);
            float tail = Math.Min(1f, (End-t)/.068f);
            return Math.Min(1f, .065f + .94f * hot + .52f * restrike) * tail;
        }
    }
}
