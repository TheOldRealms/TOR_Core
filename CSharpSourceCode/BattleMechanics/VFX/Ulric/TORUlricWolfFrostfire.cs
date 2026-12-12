using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    // Heart of the Wolf: rock-solid weapon-frame frostfire (tor_ulric_heart_blade particles + soft hero blade light)
    // tracking weapon.GetGlobalFrame() every tick. No cloned weapon MetaMesh (avoids Bannerlord running-animation
    // mesh detachment/glitching), no chest burst, and continuous emission while standing or running.
    internal sealed class TORUlricWolfFrostfire : UlricWorn
    {
        internal const string BladePrefab = "tor_ulric_heart_blade";
        private const float FlareSeconds = 0.7f, FlareLevel = 2.2f;
        private const float GripClear = 0.30f, TipInset = 0.04f, MaxSpan = 0.90f;

        private readonly List<ParticleSystem> _particles = new List<ParticleSystem>();
        private readonly List<WeakGameEntity> _points = new List<WeakGameEntity>();
        private GameEntity _blade;
        private Light _bladeLight;
        private EquipmentIndex _slot = EquipmentIndex.None;
        private float _length = 1.0f;
        private float _flareStart = float.MinValue, _emission = -1f;
        private bool _flarePending;
        private bool _isCaster;


        internal override float Tail => 0.4f;

        internal override bool Attach(Agent agent)
        {
            var scene = Mission.Current?.Scene;
            if (scene == null || agent == null || !agent.IsHuman || !GameEntity.PrefabExists(BladePrefab)) return false;
            _blade = GameEntity.Instantiate(scene, BladePrefab, new MatrixFrame(Mat3.Identity, agent.Position), true);
            if (_blade == null) return false;
            var root = _blade.WeakEntity;
            for (int i = 0; i < root.ChildCount; i++) _points.Add(root.GetChild(i));
            UlricFx.CollectParticles(root, _particles);
            Apply(0f);
            return _particles.Count > 0;
        }

        internal override void Rebind(int castId, float castTime, bool isCaster)
        {
            _flareStart = castTime;
            _flarePending = true;
            _isCaster = isCaster;
            EnsureBladeLight();
        }

        private void EnsureBladeLight()
        {
            if (!_isCaster || _blade == null || !_blade.WeakEntity.IsValid || _bladeLight != null) return;
            _bladeLight = Light.CreatePointLight(2.6f);
            if (_bladeLight == null) return;
            _bladeLight.LightColor = new Vec3(0.45f, 0.85f, 1.0f);
            _bladeLight.ShadowEnabled = false;
            _bladeLight.Intensity = 0f;
            _bladeLight.SetVisibility(false);
            _blade.AddLight(_bladeLight);
        }

        internal override void Tick(Agent agent, float now, float timeLeft)
        {
            if (_blade == null || !_blade.WeakEntity.IsValid) return;
            if (timeLeft <= 0f || !TryWeapon(agent, out var frame, out var slot, out float length))
            {

                Apply(0f);
                if (_bladeLight != null) { _bladeLight.Intensity = 0f; _bladeLight.SetVisibility(false); }
                return;
            }
            if (_flarePending)
            {
                _flareStart = now;
                _flarePending = false;
            }
            if (slot != _slot)
            {
                _slot = slot;
                _length = length;
                Lay(length, now, true);
                if (_bladeLight != null)
                {
                    float midZ = 0.5f * (PointHeight(0, _points.Count, length) + PointHeight(_points.Count - 1, _points.Count, length));
                    _bladeLight.Frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, midZ));
                }

            }
            else
            {
                // Animate subtle harmonic shimmer along the steel edge so frostfire crawls and licks dynamically!
                Lay(_length, now, false);
            }
            _blade.SetGlobalFrame(in frame, false);
            float flare = 1f - UlricFx.Clamp01((now - _flareStart) / FlareSeconds);
            float pulseSpeed = UlricVfxSettings.Current.HeartPulseSpeed;
            float emitPulse = 0.90f + 0.14f * (float)System.Math.Sin(now * 7.8f * pulseSpeed);
            float emitScale = UlricVfxSettings.Current.HeartEmissionScale;
            Apply((1f + (FlareLevel - 1f) * flare) * emitScale * emitPulse);

            if (_bladeLight != null)
            {
                float lightFlicker = 0.86f
                    + 0.14f * (float)System.Math.Sin(now * 9.2f * pulseSpeed)
                    + 0.08f * (float)System.Math.Cos(now * 15.7f * pulseSpeed);
                float lightInt = 11.0f * UlricVfxSettings.Current.HeartLightIntensityScale * lightFlicker;
                _bladeLight.Intensity = lightInt;
                _bladeLight.SetVisibility(lightInt > 0.05f);
            }
        }

        internal override void SetEmission(float multiplier)
        {
            if (multiplier <= 0f)
            {
                Apply(0f);
                if (_bladeLight != null) { _bladeLight.Intensity = 0f; _bladeLight.SetVisibility(false); }
            }
        }

        internal override void Release(Agent agent)
        {
            _particles.Clear();
            _points.Clear();
            _bladeLight = null;
            if (_blade != null && _blade.WeakEntity.IsValid) _blade.Remove(0);
            _blade = null;
        }

        private void Apply(float level)
        {
            if (level == _emission) return;
            _emission = level;
            UlricFx.SetEmission(_particles, level);
        }

        // Points run from clear of the hand to just short of the tip, over at most the last 90 cm (a spear burns at its head).
        internal static float PointHeight(int index, int count, float length)
        {
            float end = length - TipInset, start = System.Math.Min(end, System.Math.Max(GripClear, end - MaxSpan));
            return count < 2 ? end : start + (end - start) * index / (count - 1);
        }

        private void Lay(float length, float now, bool teleport)
        {
            float pulseSpeed = UlricVfxSettings.Current.HeartPulseSpeed;
            float end = length - TipInset;
            float start = System.Math.Min(end, System.Math.Max(GripClear, end - MaxSpan));
            for (int i = 0; i < _points.Count; i++)
            {
                if (!_points[i].IsValid) continue;
                float baseZ = PointHeight(i, _points.Count, length);
                // Phase-staggered harmonic crawl along the blade length (clamped strictly inside grip..tip)
                float shimmer = 0.055f * (float)System.Math.Sin(now * 6.4f * pulseSpeed + i * 2.15f);
                float z = System.Math.Max(start, System.Math.Min(end, baseZ + shimmer));
                var frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, z));
                _points[i].SetLocalFrame(ref frame, teleport);
            }
        }

        // The wielded melee weapon's frame: local z runs along the weapon from the grip.
        private static bool TryWeapon(Agent agent, out MatrixFrame frame, out EquipmentIndex slot, out float length)
        {
            frame = MatrixFrame.Identity;
            length = 0f;
            slot = EquipmentIndex.None;
            if (!UlricFx.Alive(agent)) return false;
            slot = agent.GetPrimaryWieldedItemIndex();
            if (slot < EquipmentIndex.WeaponItemBeginSlot) return false;
            var usage = agent.Equipment[slot].CurrentUsageItem;
            if (usage == null || usage.IsRangedWeapon) return false;
            var weapon = agent.GetWeaponEntityFromEquipmentSlot(slot);
            if (!weapon.IsValid) return false;
            MatrixFrame srcMmFrame = weapon.MultiMeshComponentCount > 0 && weapon.GetMetaMesh(0) != null
                ? weapon.GetMetaMesh(0).Frame
                : MatrixFrame.Identity;
            frame = weapon.GetGlobalFrame().TransformToParent(srcMmFrame);
            length = System.Math.Max(0.5f, usage.WeaponLength * 0.01f);
            return true;
        }
    }
}
