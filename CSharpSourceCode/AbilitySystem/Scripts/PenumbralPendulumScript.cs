using System.Collections.Generic;
using NLog;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Drives every pendulum_body authored under the penumbral_pendulum prefab
    /// through an oscillating swing and damages enemies the blade sweeps through.
    /// Layout (how many blades, how far apart) is data: all bodies named
    /// pendulum_body get picked up recursively. Any body whose rest local X is
    /// non-zero swings with phase offset pi so the sides sit at the opposite apex
    /// while the center is at its apex.
    ///
    /// Angular motion uses natural pendulum math (cosine phase) with a shaping
    /// exponent that pulls angular velocity toward zero near the apexes and
    /// sharpens the accelerate-decelerate snap through the bottom; reads as
    /// weapon-swings rather than uniform rotation.
    ///
    /// Collision is a per-tick swept-segment raycast on each blade's world-space
    /// trajectory (parent MovesEntity + rotation change can teleport the blade,
    /// so physics contacts are unreliable). Each blade keeps its own per-pass
    /// dedupe set that resets every time the swing crosses the bottom of the arc
    /// (cos(phase) sign flip). An enemy standing in the path is hit once per
    /// blade per half-cycle.
    /// </summary>
    public class PenumbralPendulumScript : AbilityScript
    {
        private const string BodyEntityName = "pendulum_body";
        private const float PivotHeightAboveSpawn = 7f;
        private const float LateralEpsilon = 0.1f;
        private const float SwingAmplitudeDegrees = 100f;
        private const float SwingPeriodSeconds = 1.4f;
        private const int SwingCycles = 3;

        // Shaping exponent on |cos(phase)|. Values < 1 pull angular velocity toward
        // zero near the apexes and sharpen the accelerate-decelerate snap through
        // the bottom, giving a more pronounced "real swing" feel than raw cosine.
        private const float SwingShapePower = 0.55f;

        // Swept-segment thickness for per-tick blade-vs-agent raycast. Tuned to the
        // visual width of the pendulum blade so the collision roughly matches the
        // mesh footprint. Increase if agents pass through without being hit.
        private const float BladeSweepRayThickness = 0.8f;

        // Horizontal travel speed. The pivot slides along the caster's forward axis
        // (captured at cast time) for the full swing duration, so the whole three-
        // blade assembly sweeps across the battlefield instead of staying anchored.
        private const float TravelSpeedMetersPerSecond = 4f;

        private sealed class SwingBody
        {
            public GameEntity Entity;
            public Vec3 RestLocalPosition;
            public Mat3 RestLocalRotation;
            public float PhaseOffsetRad;
            public bool HaveLastGlobalPosition;
            public Vec3 LastGlobalPosition;
            public float LastCosSign;
            public readonly HashSet<int> AgentsHitThisPass = new HashSet<int>();
        }

        private readonly List<SwingBody> _bodies = new();
        private float _elapsed;
        private bool _swingComplete;
        private Vec3 _forwardDirection;
        private bool _hasForwardDirection;

        protected override bool ShouldMove() => false;

        public override void Initialize(Ability ability, ref GameEntity entity)
        {
            base.Initialize(ability, ref entity);

            var pivotFrame = entity.GetGlobalFrame();
            pivotFrame.origin.z += PivotHeightAboveSpawn;
            entity.SetGlobalFrame(pivotFrame);

            // Capture the horizontal forward axis for travel. The pivot rotation
            // was set by the Vortex spawn-frame path to match caster facing, so
            // its local forward (.f) is the caster's forward at cast time.
            Vec3 forward = pivotFrame.rotation.f;
            forward.z = 0f;
            if (forward.LengthSquared > 0.0001f)
            {
                forward.Normalize();
                _forwardDirection = forward;
                _hasForwardDirection = true;
            }

            RegisterAllBodies(entity);
        }

        protected override void OnBeforeTick(float dt)
        {
            if (_bodies.Count == 0 || _swingComplete) return;

            _elapsed += dt;
            float totalDuration = SwingCycles * SwingPeriodSeconds;
            if (_elapsed >= totalDuration)
            {
                _elapsed = totalDuration;
                _swingComplete = true;
            }

            AdvancePivot(dt);

            float amplitudeRad = SwingAmplitudeDegrees * MathF.DegToRad;
            float basePhase = 2f * MathF.PI * _elapsed / SwingPeriodSeconds;

            foreach (var body in _bodies)
            {
                UpdateBody(body, amplitudeRad, basePhase);
            }
        }

        /// <summary>
        /// Slides the pivot along the captured forward axis by TravelSpeed * dt,
        /// then re-grounds it by sampling the scene's ground height at the new XY
        /// and setting Z = ground + PivotHeightAboveSpawn. Blades hang from the
        /// pivot's local frame, so they automatically follow the translation and
        /// stay at a constant elevation over uneven terrain.
        /// </summary>
        private void AdvancePivot(float dt)
        {
            if (!_hasForwardDirection) return;

            var pivot = GameEntity.GetGlobalFrame();
            pivot.origin += _forwardDirection * (TravelSpeedMetersPerSecond * dt);

            float groundHeight;
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                groundHeight = Mission.Current.Scene.GetGroundHeightAtPosition(pivot.origin);
            }
            pivot.origin.z = groundHeight + PivotHeightAboveSpawn;
            GameEntity.SetGlobalFrame(pivot);
        }

        /// <summary>
        /// Advances one blade's angle for the current phase, writes the new local
        /// frame, resets the per-pass dedupe set on arc-bottom crossings, then
        /// runs a swept-segment hit check from the blade's previous global
        /// position to its current global position.
        /// </summary>
        private void UpdateBody(SwingBody body, float amplitudeRad, float basePhase)
        {
            float phase = basePhase + body.PhaseOffsetRad;
            float rawCos = MathF.Cos(phase);
            float shapedCos = MathF.Sign(rawCos) * MathF.Pow(MathF.Abs(rawCos), SwingShapePower);
            float thetaRad = -amplitudeRad * shapedCos;

            float currentCosSign = MathF.Sign(rawCos);
            if (body.LastCosSign != 0f && body.LastCosSign != currentCosSign)
            {
                body.AgentsHitThisPass.Clear();
            }
            body.LastCosSign = currentCosSign;

            Vec3 sideAxis = new Vec3(1f, 0f, 0f);
            Vec3 swungOffset = body.RestLocalPosition.RotateAboutAnArbitraryVector(sideAxis, thetaRad);
            Mat3 swungRotation = body.RestLocalRotation;
            swungRotation.RotateAboutSide(thetaRad);

            var newLocalFrame = new MatrixFrame(swungRotation, swungOffset);
            body.Entity.SetFrame(ref newLocalFrame);

            var currentGlobal = body.Entity.GetGlobalFrame().origin;
            if (body.HaveLastGlobalPosition && CasterAgent != null)
            {
                TryBladeSweep(body, body.LastGlobalPosition, currentGlobal);
            }
            body.LastGlobalPosition = currentGlobal;
            body.HaveLastGlobalPosition = true;
        }

        /// <summary>
        /// Walks the pivot's subtree, captures every pendulum_body's rest frame,
        /// and assigns a phase offset based on lateral placement: center blades
        /// (|local X| below LateralEpsilon) stay at phase 0; side blades get
        /// phase pi so they sit at the opposite apex.
        /// </summary>
        private void RegisterAllBodies(GameEntity pivot)
        {
            var all = new List<GameEntity>();
            pivot.GetChildrenRecursive(ref all);

            foreach (var child in all)
            {
                if (child.Name != BodyEntityName) continue;

                var rest = child.GetFrame();
                float phaseOffset = MathF.Abs(rest.origin.x) > LateralEpsilon ? MathF.PI : 0f;

                _bodies.Add(new SwingBody
                {
                    Entity = child,
                    RestLocalPosition = rest.origin,
                    RestLocalRotation = rest.rotation,
                    PhaseOffsetRad = phaseOffset
                });
            }
        }

        /// <summary>
        /// Raycasts from the blade's previous global position to its current one,
        /// finds the closest enemy agent in the segment, and applies the ability's
        /// TriggeredEffect to that agent. Caster, mount, allies, and already-hit
        /// agents in this pass are skipped.
        /// </summary>
        private void TryBladeSweep(SwingBody body, Vec3 fromPos, Vec3 toPos)
        {
            var mission = Mission.Current;
            if (mission == null) return;

            var movement = toPos - fromPos;
            if (movement.LengthSquared < 0.0001f) return;

            int casterIdx = CasterAgent.Health <= 0 ? -1 : CasterAgent.Index;
            Agent hit;
            float dist;
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                hit = mission.RayCastForClosestAgent(fromPos, toPos, casterIdx, BladeSweepRayThickness, out dist);
            }

            if (hit == null) return;
            if (hit == CasterAgent) return;
            if (hit == CasterAgent.MountAgent) return;
            if (!hit.IsHuman || !hit.IsActive() || hit.Health < 1f) return;
            if (!hit.IsEnemyOf(CasterAgent)) return;
            if (body.AgentsHitThisPass.Contains(hit.Index)) return;

            body.AgentsHitThisPass.Add(hit.Index);

            var hitPos = fromPos + movement.NormalizedCopy() * dist;
            var normal = movement.NormalizedCopy();
            var targets = new MBList<Agent> { hit };
            SetExplicitTargetAgents(targets);
            ApplyEffectsAtPosition(hitPos, normal, targets);

            TORCommon.Log($"PenumbralPendulum hit: {hit.Name?.ToString() ?? "enemy"}", LogLevel.Info);
        }
    }
}
