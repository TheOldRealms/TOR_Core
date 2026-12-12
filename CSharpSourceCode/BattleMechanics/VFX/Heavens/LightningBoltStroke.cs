using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    // The mesh is local to the ability's visual entity. The missile owns its position and lifetime.
    public sealed class LightningBoltStroke : ScriptComponentBehavior
    {
        private Mesh _halo;
        private float _phase;
        private bool _stopped;

        public override TickRequirement GetTickRequirement() => _stopped ? TickRequirement.None : TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            if (_stopped) return;
            var mission = Mission.Current;
            if (mission == null || mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding)
            {
                StopDrawing();
                return;
            }
            if (_halo == null)
            {
                var material = Material.GetFromResource("tor_hysh_column_mat");
                if (material == null || !material.IsValid)
                {
                    StopDrawing();
                    return;
                }
                var core = ChainStrokeFactory.Create(material, "tor_hv_lightning_core", uint.MaxValue);
                var fork = ChainStrokeFactory.Create(material, "tor_hv_lightning_fork", uint.MaxValue);
                _halo = ChainStrokeFactory.Create(material, "tor_hv_lightning_halo", uint.MaxValue);
                if (core == null || fork == null || _halo == null)
                {
                    StopDrawing();
                    return;
                }
                core.Color = new Color(.37f, .86f, 1f, 1f).ToUnsignedInteger();
                fork.Color = new Color(.12f, .70f, 1f, 1f).ToUnsignedInteger();
                GameEntity.AddMesh(_halo);
                GameEntity.AddMesh(core);
                GameEntity.AddMesh(fork);
            }
            if (dt > 0f && !float.IsInfinity(dt)) _phase = (_phase + Math.Min(dt, .1f) * 76f) % 6.283185f;
            float pulse = .80f + .20f * (float)Math.Cos(_phase);
            _halo.Color = new Color(.015f, .36f * pulse, .82f * pulse, 1f).ToUnsignedInteger();
        }

        private void StopDrawing()
        {
            _stopped = true;
            SetScriptComponentToTick(TickRequirement.None);
        }

        protected override void OnRemoved(int removeReason)
        {
            _stopped = true;
            _halo = null;
            base.OnRemoved(removeReason);
        }
    }
}
