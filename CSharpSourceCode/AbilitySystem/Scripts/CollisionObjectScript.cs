using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Projectile script backed by a real Havok rigid body on the parent entity.
    /// Position is driven by the physics engine (gravity, initial velocity, bounce).
    /// Agent hits land through OnPhysicsContact; damage is applied directly via
    /// TORMissionHelper.DamageAgents with doBlow:false so shields, armor, and
    /// arrow/weapon traits are structurally bypassed.
    /// Used by AbilityEffectType.CollisionObject spells (Shadow Knives, Searing Doom).
    /// </summary>
    public class CollisionObjectScript : AbilityScript
    {
        private const float AgentContactLateralRadius = 1.2f;
        private const float AgentContactVerticalSlack = 1.5f;

        private bool _consumed;

        /// <summary>
        /// Physics engine owns position; we do not manually advance each tick.
        /// </summary>
        protected override bool ShouldMove() => false;

        protected override bool HandlePhysicsContact(ref PhysicsContact contact, WeakGameEntity entity0, WeakGameEntity entity1)
        {
            if (_consumed || !CanCollide || CasterAgent == null || Ability == null) return false;

            var contactPosition = contact.ContactPair0.Contact0.Position;
            var hitAgent = ResolveAgentAt(contactPosition);
            if (hitAgent == null) return false;

            ApplyDamage(hitAgent, contactPosition);
            _consumed = true;
            Stop();
            return true;
        }

        /// <summary>
        /// Find the closest enemy agent to the contact point. Projects to 2D for the
        /// scene query (Bannerlord's GetNearbyAgents is XY-based), then filters by
        /// vertical slack so a knife that hits an agent's torso height doesn't claim
        /// a kill on someone standing on a mezzanine directly above.
        /// </summary>
        private Agent ResolveAgentAt(Vec3 contactPosition)
        {
            var mission = Mission.Current;
            if (mission == null) return null;

            MBList<Agent> buffer = new MBList<Agent>();
            buffer = mission.GetNearbyAgents(contactPosition.AsVec2, AgentContactLateralRadius, buffer);
            if (buffer.Count == 0) return null;

            Agent best = null;
            float bestSqr = float.MaxValue;
            foreach (var candidate in buffer)
            {
                if (candidate == null) continue;
                if (candidate == CasterAgent) continue;
                if (candidate == CasterAgent.MountAgent) continue;
                if (!candidate.IsHuman) continue;
                if (!candidate.IsActive()) continue;
                if (candidate.Health < 1f) continue;
                if (candidate.IsEnemyOf(CasterAgent) == false) continue;

                var delta = candidate.Position - contactPosition;
                if (MathF.Abs(delta.z) > AgentContactVerticalSlack) continue;

                float sqr = delta.LengthSquared;
                if (sqr < bestSqr)
                {
                    best = candidate;
                    bestSqr = sqr;
                }
            }

            return best;
        }

        private void ApplyDamage(Agent hitAgent, Vec3 contactPosition)
        {
            var effect = Ability.Template.AssociatedTriggeredEffectTemplates.FirstOrDefault();
            if (effect == null)
            {
                TORCommon.Log($"CollisionObjectScript: ability '{Ability.Template.StringID}' has no TriggeredEffect; skipping damage.", NLog.LogLevel.Warn);
                return;
            }

            int baseAmount = effect.DamageAmount;
            float variance = effect.DamageVariance;
            int minDamage = (int)(baseAmount * (1f - variance));
            int maxDamage = (int)(baseAmount * (1f + variance));
            if (maxDamage < minDamage) maxDamage = minDamage;

            TORMissionHelper.DamageAgents(
                new[] { hitAgent },
                minDamage,
                maxDamage,
                CasterAgent,
                TargetType.Enemy,
                effect,
                effect.DamageType,
                hasShockWave: false,
                impactPosition: contactPosition,
                originSpellTemplate: Ability.Template,
                castId: CastID,
                doBlow: false);
        }
    }
}
