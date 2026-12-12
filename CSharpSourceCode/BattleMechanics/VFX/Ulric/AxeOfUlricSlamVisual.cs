using System;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem.Scripts;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{public sealed class AxeOfUlricSlamVisual : ScriptComponentBehavior
    {
        public float ContactSeconds = 0.59f;
        public float HeadFraction = 0.9f;
        public float FallbackForward = 1.15f;
        public float WaveForwardOffset = 1.85f;
        public string ContactParticle = "tor_ulric_axe_contact";
        public string WaveParticle = "tor_ulric_axe_wave";

        public string ShardParticle = "tor_ulric_axe_shards";

        private AbilityScript _ability;
        private Agent _caster;
        private float _age = -1f, _waveAt;
        private bool _contact, _wave;
        private Vec3 _point, _wavePoint;
        private Mat3 _facing = Mat3.Identity;

        public override TickRequirement GetTickRequirement() => TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            if (_wave) return;
            if (_age < 0f)
            {

                var parent = GameEntity.Parent;
                _ability = parent.IsValid ? parent.GetFirstScriptOfType<AbilityScript>() : null;
                _caster = _ability?.CasterAgent;
                if (_caster == null || _ability.Ability?.Template == null) { _wave = true; return; }
                _waveAt = Math.Max(ContactSeconds, _ability.Ability.Template.Duration);
                _age = 0f;
                return;
            }
            _age += dt;
            if (!_contact && _age >= ContactSeconds)
            {
                if (!UlricFx.Alive(_caster)) { _wave = true; return; }
                Vec3 forward = UlricFx.FlatForward(_caster);
                _facing = Mat3.CreateMat3WithForward(forward);
                _point = ContactPoint();
                _wavePoint = UlricFx.OnGround(_point + forward * WaveForwardOffset, 0.02f);
                UlricFx.Burst(ContactParticle, new MatrixFrame(_facing, _point));
                UlricFx.Burst(ShardParticle, new MatrixFrame(Mat3.Identity, _point));
                _contact = true;
            }
            if (_contact && _age >= _waveAt) SpawnWave();
        }

        private void SpawnWave()
        {
            if (_wave) return;
            _wave = true;
            UlricFx.Burst(WaveParticle, new MatrixFrame(_facing, _wavePoint));
        }

        protected override void OnRemoved(int removeReason)
        {
            if (_contact) SpawnWave();
            base.OnRemoved(removeReason);
        }

        private Vec3 ContactPoint()
        {
            Vec3 forward = UlricFx.FlatForward(_caster);
            Vec3 fallback = UlricFx.OnGround(_caster.Position + forward * FallbackForward, 0.02f);
            var slot = _caster.GetPrimaryWieldedItemIndex();
            if (slot < EquipmentIndex.WeaponItemBeginSlot) return fallback;
            var weaponEntity = _caster.GetWeaponEntityFromEquipmentSlot(slot);
            if (!weaponEntity.IsValid) return fallback;
            var weapon = _caster.Equipment[slot];
            float length = Math.Max(0.5f, (weapon.CurrentUsageItem?.WeaponLength ?? 100) * 0.01f);
            var frame = weaponEntity.GetGlobalFrame();
            Vec3 grip = frame.origin;
            Vec3 head = grip + frame.rotation.u.NormalizedCopy() * (length * HeadFraction);
            Vec3 flat = head - _caster.Position;
            flat.z = 0f;
            bool plausible = head.IsValid && Vec3.DotProduct(flat, forward) > 0.2f && head.z <= grip.z + 0.25f && flat.Length < length + 1.2f;
            return plausible ? UlricFx.OnGround(head, 0.02f) : UlricFx.OnGround(grip + forward * (length * 0.75f), 0.02f);
        }
    }
}
