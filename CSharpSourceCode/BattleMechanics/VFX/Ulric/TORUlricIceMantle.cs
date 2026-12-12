using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    /// <summary>
    /// Ulric's Gift VFX:
    ///  - Wreaths the priest's feet in real, volumetric, world-space swirling frost vapor + fine crystal glints
    ///    as he zips across the battlefield (zero 2D rings, zero cartoony moving bands, zero snowballs).
    /// </summary>
    public sealed class TORUlricIceMantle : ScriptComponentBehavior
    {
        private sealed class FootWreathSocket
        {
            internal GameEntity Entity;
            internal ParticleSystem Particle;
            internal float Radius;
            internal float Height;
            internal float AngleOffset;
            internal float SpinSpeed;
        }

        private readonly List<FootWreathSocket> _sockets = new List<FootWreathSocket>();
        private Vec3 _agentPos;
        private bool _hasAgentPos;
        private float _envelope = 1f;
        private float _appliedEnvelope = -1f;
        private float _age;
        private float _nextGroundCheck;
        private float _lastSampleZ;
        private float _groundOffset;
        private bool _placed;
        private bool _stopped;

        public override TickRequirement GetTickRequirement() => _stopped ? TickRequirement.None : TickRequirement.Tick;

        internal void SetEnvelope(float value)
        {
            _envelope = Math.Max(0f, Math.Min(1f, value));
        }

        internal void SetAgentPosition(Vec3 pos)
        {
            _agentPos = pos;
            _hasAgentPos = true;
        }

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt) => Step(dt);

        protected override void OnEditorTick(float dt)
        {
            base.OnEditorTick(dt);
            Step(dt);
        }

        private void EnsureSockets(Vec3 footOrigin)
        {
            if (_sockets.Count > 0) return;
            var scene = Scene;
            if (scene == null) return;

            // 2 opposing orbiting ankle/foot billowing frost-vapor emitters (world-space wake as he runs!)
            AddSocket(scene, "tor_ulric_gift_slipstream", footOrigin, radius: 0.42f, height: 0.12f, angleOffset: 0.0f, spinSpeed: 4.2f);
            AddSocket(scene, "tor_ulric_gift_slipstream", footOrigin, radius: 0.42f, height: 0.16f, angleOffset: (float)Math.PI, spinSpeed: 4.2f);
            // 1 orbiting fine frost-crystal sparkle emitter hugging his boots
            AddSocket(scene, "tor_ulric_gift_powder", footOrigin, radius: 0.36f, height: 0.14f, angleOffset: 1.57f, spinSpeed: -5.4f);
        }

        private void AddSocket(Scene scene, string particleName, Vec3 footOrigin, float radius, float height, float angleOffset, float spinSpeed)
        {
            int runtimeId = ParticleSystemManager.GetRuntimeIdByName(particleName);
            if (runtimeId < 0) return;

            var ent = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
            if (ent == null) return;
            ent.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);

            MatrixFrame local = MatrixFrame.Identity;
            var ps = ParticleSystem.CreateParticleSystemAttachedToEntity(runtimeId, ent.WeakEntity, ref local);
            if (ps == null)
            {
                ent.Remove(0);
                return;
            }
            ps.SetRuntimeEmissionRateMultiplier(0f);

            var initPos = footOrigin + new Vec3(radius * (float)Math.Cos(angleOffset), radius * (float)Math.Sin(angleOffset), height);
            var initFrame = new MatrixFrame(Mat3.Identity, initPos);
            ent.SetGlobalFrame(in initFrame, true);

            _sockets.Add(new FootWreathSocket
            {
                Entity = ent,
                Particle = ps,
                Radius = radius,
                Height = height,
                AngleOffset = angleOffset,
                SpinSpeed = spinSpeed
            });
        }

        private void Step(float dt)
        {
            if (_stopped) return;
            try
            {
                float stepDt = Math.Max(0f, Math.Min(dt, 0.08f));
                _age += stepDt;

                Vec3 basePos = _hasAgentPos ? _agentPos : GameEntity.GetGlobalFrame().origin;
                if (!basePos.IsValid) return;
                // Follow the agent between probes. Retain the measured offset for mounted wearers.
                if (!_hasAgentPos || _age >= _nextGroundCheck || Math.Abs(basePos.z - _lastSampleZ) > 0.35f)
                {
                    _groundOffset = UlricFx.OnGround(basePos).z - basePos.z;
                    _lastSampleZ = basePos.z;
                    _nextGroundCheck = _age + 0.20f;
                }
                float groundZ = basePos.z + _groundOffset;
                Vec3 footOrigin = new Vec3(basePos.x, basePos.y, groundZ);

                EnsureSockets(footOrigin);
                if (_sockets.Count == 0) return;

                var tuning = UlricVfxSettings.Current;
                float rScale = tuning.GiftLengthScale;
                float emitLevel = Math.Max(0f, Math.Min(2.5f, _envelope * tuning.GiftAlphaScale));
                bool teleport = !_placed;

                for (int i = 0; i < _sockets.Count; i++)
                {
                    var s = _sockets[i];
                    if (s.Entity == null || !s.Entity.WeakEntity.IsValid) continue;

                    float ang = s.AngleOffset + _age * s.SpinSpeed;
                    float r = s.Radius * rScale * (0.86f + 0.18f * (float)Math.Sin(_age * 3.7f + i * 2.1f));
                    float z = s.Height + 0.06f * (float)Math.Sin(_age * 5.2f + i * 1.4f);
                    Vec3 worldPos = footOrigin + new Vec3(r * (float)Math.Cos(ang), r * (float)Math.Sin(ang), z);
                    var frame = new MatrixFrame(Mat3.Identity, worldPos);
                    s.Entity.SetGlobalFrame(in frame, teleport);

                    if (Math.Abs(emitLevel - _appliedEnvelope) > 0.005f)
                        s.Particle?.SetRuntimeEmissionRateMultiplier(emitLevel);
                }
                _appliedEnvelope = emitLevel;
                _placed = true;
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

            for (int i = 0; i < _sockets.Count; i++)
            {
                var s = _sockets[i];
                try
                {
                    s.Particle?.SetRuntimeEmissionRateMultiplier(0f);
                    if (!sceneTearingDown && s.Entity != null && s.Entity.WeakEntity.IsValid && s.Entity.Scene != null)
                    {
                        s.Entity.RemoveAllParticleSystems();
                        s.Entity.Remove(0);
                    }
                }
                catch (Exception) { }
            }
            _sockets.Clear();
            base.OnRemoved(removeReason);
        }
    }
}
