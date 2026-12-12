using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    // Put this on a socket of a moving prefab and choose a one-shot particle.
    public sealed class DistanceParticleTrail : ScriptComponentBehavior
    {
        public string TrailParticle = "";
        public float Spacing = 2f;

        // Per-socket budget. It also limits the distance over which a stalled frame may draw.
        public int MaxBurstsPerTick = 12;
        private int _burstBudget;
        private int _particleId = -1;
        private bool _sampled;
        private Vec3 _last;
        private float _untilNext;

        public override TickRequirement GetTickRequirement() => TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            var mission = Mission.Current;
            if (!(dt > 0f) || mission == null || mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding)
                return;

            Vec3 point = GameEntity.GlobalPosition;
            if (!point.IsValid)
            {
                _sampled = false;
                return;
            }
            if (!_sampled)
            {
                if (!(Spacing >= .1f) || float.IsInfinity(Spacing) || string.IsNullOrWhiteSpace(TrailParticle))
                {
                    SetScriptComponentToTick(TickRequirement.None);
                    return;
                }
                _particleId = ParticleSystemManager.GetRuntimeIdByName(TrailParticle);
                if (_particleId < 0)
                {
                    Debug.Print("[TOR_Core] Missing distance trail particle " + TrailParticle);
                    SetScriptComponentToTick(TickRequirement.None);
                    return;
                }
                _burstBudget = Math.Max(1, Math.Min(24, MaxBurstsPerTick));
                _last = point;
                _untilNext = Spacing;
                _sampled = true;
                return;
            }

            Vec3 start = _last;
            Vec3 delta = point - start;
            float distance = delta.Length;
            _last = point;
            if (!(distance > 0f)) return;
            if (distance > _burstBudget * Spacing)
            {
                // Start a fresh section after a teleport or long stall.
                _untilNext = Spacing;
                return;
            }

            var frame = MatrixFrame.Identity;
            Vec3 direction = delta * (1f / distance);
            float next = _untilNext;
            for (int i = 0; i < _burstBudget && next <= distance; i++)
            {
                frame.origin = start + direction * next;
                Scene.CreateBurstParticle(_particleId, frame);
                next += Spacing;
            }
            _untilNext = next - distance;
        }
    }
}
