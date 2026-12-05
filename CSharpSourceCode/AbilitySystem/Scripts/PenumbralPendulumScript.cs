using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Drives the Penumbral Pendulum prefab's child blade through an oscillating
    /// swing on each cast. Uses natural pendulum math (cosine phase) so angular
    /// velocity peaks at the bottom of each pass and reaches zero at the apexes,
    /// reading as a weapon-swing rather than a uniform rotation.
    /// </summary>
    /// <remarks>
    /// Milestone 1: visual swing only. No forward traversal, no agent collision.
    /// The prefab (penumbral_pendulum) is instantiated as a child of the empty
    /// script-bearing parent entity. Our parent is the pivot; the child mesh
    /// hangs at its authored local offset and gets rotated around the pivot's
    /// side axis each tick.
    /// </remarks>
    public class PenumbralPendulumScript : AbilityScript
    {
        private const string BodyEntityName = "pendulum_body";
        private const float PivotHeightAboveSpawn = 7f;
        private const float SwingAmplitudeDegrees = 100f;
        private const float SwingPeriodSeconds = 1.4f;
        private const int SwingCycles = 3;

        // Shaping exponent on |cos(phase)|. Values < 1 pull angular velocity toward
        // zero near the apexes and sharpen the accelerate-decelerate snap through
        // the bottom, giving a more pronounced "real swing" feel than raw cosine.
        private const float SwingShapePower = 0.55f;

        private GameEntity _body;
        private Vec3 _bodyRestLocalPosition;
        private Mat3 _bodyRestLocalRotation;
        private float _elapsed;
        private bool _swingComplete;

        protected override bool ShouldMove() => false;

        public override void Initialize(Ability ability, ref GameEntity entity)
        {
            base.Initialize(ability, ref entity);

            var pivotFrame = entity.GetGlobalFrame();
            pivotFrame.origin.z += PivotHeightAboveSpawn;
            entity.SetGlobalFrame(pivotFrame);

            _body = ResolveBodyEntity(entity);
            if (_body == null) return;

            var restFrame = _body.GetFrame();
            _bodyRestLocalPosition = restFrame.origin;
            _bodyRestLocalRotation = restFrame.rotation;
        }

        protected override void OnBeforeTick(float dt)
        {
            if (_body == null || _swingComplete) return;

            _elapsed += dt;
            float totalDuration = SwingCycles * SwingPeriodSeconds;
            if (_elapsed >= totalDuration)
            {
                _elapsed = totalDuration;
                _swingComplete = true;
            }

            float amplitudeRad = SwingAmplitudeDegrees * MathF.DegToRad;
            float phaseRad = 2f * MathF.PI * _elapsed / SwingPeriodSeconds;
            float rawCos = MathF.Cos(phaseRad);
            float shapedCos = MathF.Sign(rawCos) * MathF.Pow(MathF.Abs(rawCos), SwingShapePower);
            float thetaRad = -amplitudeRad * shapedCos;

            Vec3 sideAxis = new Vec3(1f, 0f, 0f);
            Vec3 swungOffset = _bodyRestLocalPosition.RotateAboutAnArbitraryVector(sideAxis, thetaRad);
            Mat3 swungRotation = _bodyRestLocalRotation;
            swungRotation.RotateAboutSide(thetaRad);

            var newLocalFrame = new MatrixFrame(swungRotation, swungOffset);
            _body.SetFrame(ref newLocalFrame);
        }

        /// <summary>
        /// Recursive search for the authored child carrying the pendulum mesh and
        /// collider. Walks any depth so the prefab tree layout can change without
        /// forcing a rewrite here.
        /// </summary>
        private static GameEntity ResolveBodyEntity(GameEntity root)
        {
            var all = new List<GameEntity>();
            root.GetChildrenRecursive(ref all);
            return all.FirstOrDefault(e => e.Name == BodyEntityName);
        }
    }
}
