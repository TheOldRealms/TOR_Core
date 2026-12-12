using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.AbilitySystem.Scripts
{
    public class MissileScript : AbilityScript
    {
        private const float AGENT_SWEEP_RAY_THICKNESS = 0.05f;
        private const float MINIMUM_SWEEP_DISTANCE_SQUARED = 0.0001f;

        private bool ShouldSweepFireballCollision => Ability?.StringID == "Fireball";

        private static bool IsSceneContactFirst(bool sceneHit, float sceneDistance, bool agentHit, float agentDistance)
        {
            return sceneHit && (!agentHit || sceneDistance < agentDistance);
        }

        protected override void OnAfterTick(float dt)
        {
            bool fireballSweep = ShouldSweepFireballCollision;
            if ((!CanCollide && !fireballSweep) ||
                IsFading ||
                Ability.Template.TriggerType != TriggerType.OnCollision)
            {
                return;
            }

            var movementThisTick = CurrentGlobalPosition - LastFrameGlobalPosition;
            if (movementThisTick.LengthSquared <= MINIMUM_SWEEP_DISTANCE_SQUARED)
            {
                return;
            }

            var casterAgentIndex = CasterAgent.Health <= 0 ? -1 : CasterAgent.Index;

            Agent closestAgent = null;
            float agentCollisionDistance = float.MaxValue;
            bool sceneHit = false;
            float sceneCollisionDistance = float.MaxValue;
            Vec3 sceneCollisionPosition = Vec3.Invalid;

            // Sweep the full movement segment so a fast missile cannot skip a contact between ticks.
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                if (CanCollide)
                {
                    closestAgent = Mission.Current.RayCastForClosestAgent(
                        LastFrameGlobalPosition,
                        CurrentGlobalPosition,
                        casterAgentIndex,
                        AGENT_SWEEP_RAY_THICKNESS,
                        out agentCollisionDistance);
                }

                if (fireballSweep)
                {
                    sceneHit = Scene.RayCastForClosestEntityOrTerrain(
                        LastFrameGlobalPosition,
                        CurrentGlobalPosition,
                        out sceneCollisionDistance,
                        out sceneCollisionPosition,
                        Math.Max(0.01f, Ability.Template.Radius),
                        BodyFlags.CommonCollisionExcludeFlagsForMissile);
                }
            }

            var movementDirection = movementThisTick.NormalizedCopy();
            bool agentHit = closestAgent != null &&
                            closestAgent.Index != CasterAgent.MountAgent?.Index &&
                            agentCollisionDistance >= 0f;
            sceneHit &= sceneCollisionDistance >= 0f && sceneCollisionPosition.IsValid;

            if (!agentHit && !sceneHit)
                return;

            // Fireball resolves the first swept contact so agents behind terrain or scene props do not explode through cover.
            bool sceneContactFirst = IsSceneContactFirst(sceneHit, sceneCollisionDistance, agentHit, agentCollisionDistance);
            var collisionPosition = sceneContactFirst
                ? sceneCollisionPosition
                : LastFrameGlobalPosition + movementDirection * agentCollisionDistance;

            var collisionNormal = sceneContactFirst
                ? movementDirection * -1f
                : movementDirection;
            if (fireballSweep)
            {
                var impactFrame = GameEntity.GetGlobalFrame();
                impactFrame.origin = collisionPosition;
                GameEntity.SetGlobalFrame(impactFrame);
            }

            HandleCollision(collisionPosition, collisionNormal);
        }
    }
}
