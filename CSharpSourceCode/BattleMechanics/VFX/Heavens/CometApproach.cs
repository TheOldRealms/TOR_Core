using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    // On the visible flight group only. The bombardment collider and the landing mark
    // keep their native path. Both flight and wake meet the collider before it hits.
    public sealed class CometApproach : ScriptComponentBehavior
    {
        private const float Slope = .54f;
        private const float CenteredBelow = 4f;
        private const float FallHeight = 100f;
        // At the normal fall speed this leaves about 0.70 s for the WAV's approach.
        private const float SoundCueHeight = 76f;
        private bool _soundCued;
        private bool _ready;
        private float _groundZ;
        private Vec3 _back;
        private Mat3 _flightRotation;

        public override TickRequirement GetTickRequirement() => TickRequirement.Tick;

        protected override void OnInit()
        {
            base.OnInit();
            SetScriptComponentToTick(GetTickRequirement());
        }

        protected override void OnTick(float dt)
        {
            var mission = Mission.Current;
            var parent = GameEntity.Parent;
            if (!(dt > 0f) || mission == null || mission.MissionEnded || mission.IsMissionEnding
                || mission.MissionIsEnding || !parent.IsValid || !parent.Parent.IsValid) return;

            Vec3 center = parent.GlobalPosition;
            if (!_ready)
            {
                // Sample the same landing column used by the spell. Moving bodies (including
                // the projectile) should not set the elevation of the ground mark.
                using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
                    _groundZ = Scene.GetGroundHeightAtPosition(center, BodyFlags.CommonCollisionExcludeFlags | BodyFlags.Moveable);
                float height = center.z - _groundZ;
                if (!(height >= -CenteredBelow && height <= FallHeight + 10f)) return;

                // Choose the approach side at release. An orbiting camera cannot steer the meteor.
                var cameraSide = mission.GetCameraFrame().rotation.s;
                _back = ApproachSide(cameraSide);
                var up = (Vec3.Up + _back * Slope).NormalizedCopy();
                var forward = Vec3.CrossProduct(Vec3.Up, _back);
                _flightRotation = new Mat3(Vec3.CrossProduct(forward, up), forward, up);
                _ready = true;
            }
            if (!_soundCued && center.z - _groundZ <= SoundCueHeight)
            {
                _soundCued = true;
                mission.GetMissionBehavior<AbilityManagerMissionLogic>()?.PlayTimedSpellSound(
                    Scene, new Vec3(center.x, center.y, _groundZ), "tor_heavens/heavens_comet", 616235f / 96000f);
            }
            var frame = new MatrixFrame(_flightRotation, VisualOrigin(center, _groundZ, _back));
            GameEntity.SetGlobalFrame(frame, false);
        }

        internal static Vec3 ApproachSide(Vec3 cameraSide)
        {
            var side = new Vec3(-cameraSide.x, -cameraSide.y, 0f);
            return side.IsValid && side.LengthSquared > .0001f ? side.NormalizedCopy() : -Vec3.Side;
        }

        internal static Vec3 VisualOrigin(Vec3 center, float groundZ, Vec3 back)
        {
            float height = Math.Max(0f, Math.Min(FallHeight, center.z - groundZ) - CenteredBelow);
            return center + back * (Slope * height);
        }
    }

}
