using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Projectile script backed by a real Havok rigid body on the parent entity.
    /// Position is driven by the physics engine (initial velocity, optional gravity
    /// or manual drift via <see cref="AbilityTemplate.DriftDownAcceleration"/>).
    /// On first physics contact, delegates to the base
    /// <see cref="AbilityScript.HandleCollision"/> pipeline so damage, spell-session
    /// bookkeeping, VFX/SFX, and status effects all run through the same
    /// TriggeredEffect path the rest of the spell system uses.
    /// Used by AbilityEffectType.CollisionObject spells (Shadow Knives, Searing Doom).
    /// </summary>
    public class CollisionObjectScript : AbilityScript
    {
        private int _tickCount;

        /// <summary>
        /// Physics engine owns position; we do not manually advance each tick.
        /// </summary>
        protected override bool ShouldMove() => false;

        public override void Initialize(Ability ability, ref GameEntity entity)
        {
            base.Initialize(ability, ref entity);
            if (entity != null)
            {
                var pos = entity.GetGlobalFrame().origin;
                string name = ability?.Template?.StringID ?? "?";
                TORCommon.Log($"CollisionObjectScript spawn: {name} at ({pos.X:0.0},{pos.Y:0.0},{pos.Z:0.0})", NLog.LogLevel.Info);
            }
        }

        /// <summary>
        /// Periodic sanity log + optional manual-gravity drift. Runs every tick but
        /// only emits a log line on tick 1 and every 30th tick so the log file
        /// doesn't drown in per-frame output.
        /// </summary>
        protected override void OnBeforeTick(float dt)
        {
            if (Ability?.Template == null) return;

            _tickCount++;
            if (_tickCount == 1 || _tickCount % 30 == 0)
            {
                var pos = GameEntity.GetGlobalFrame().origin;
                var vel = GameEntity.GetLinearVelocity();
                TORCommon.Log($"CollisionObjectScript tick {_tickCount}: pos=({pos.X:0.0},{pos.Y:0.0},{pos.Z:0.0}) vel=({vel.X:0.0},{vel.Y:0.0},{vel.Z:0.0}) canCollide={CanCollide}", NLog.LogLevel.Info);
            }

            if (Ability.Template.UseGravity) return;

            float driftAccel = Ability.Template.DriftDownAcceleration;
            if (driftAccel <= 0f) return;

            var velocity = GameEntity.GetLinearVelocity();
            velocity.z -= driftAccel * dt;
            GameEntity.SetLinearVelocity(velocity);
        }

        protected override bool HandlePhysicsContact(ref PhysicsContact contact, WeakGameEntity entity0, WeakGameEntity entity1)
        {
            if (!CanCollide || Ability?.Template == null) return false;

            var contactPos = contact.ContactPair0.Contact0.Position;
            var contactNormal = contact.ContactPair0.Contact0.Normal;
            var mat = contact.ContactPair0.Contact0.PhysicsMaterial1;
            string matName = mat.IsValid ? mat.Name : "none";

            var other = PickOtherEntity(entity0, entity1);
            BodyFlags flags = other.IsValid ? other.PhysicsDescBodyFlag : BodyFlags.None;
            string line = $"ShadowKnives physics contact: {ClassifyBody(flags)} (flags={flags}) at ({contactPos.X:0.0},{contactPos.Y:0.0},{contactPos.Z:0.0}) material={matName}";
            TORCommon.Say(line);
            TORCommon.Log(line, NLog.LogLevel.Info);

            // Delegate to the base pipeline: HandleCollision -> TriggerEffects ->
            // TriggeredEffect.Trigger finds nearby targets in Radius, applies damage via
            // TORMissionHelper.DamageAgents (which respects the shield-flag-false blow
            // synthesis), plays sound + burst particles, applies status effects, and
            // commits the result to the spell session. _hasCollided in the base class
            // guards against double-fire if OnTick's CollidedWithAgent also triggers.
            HandleCollision(contactPos, contactNormal);
            return true;
        }

        /// <summary>
        /// Of the two entities in a physics contact, return the one that isn't us.
        /// Falls back to entity1 if neither pointer matches ours (shouldn't happen).
        /// </summary>
        private WeakGameEntity PickOtherEntity(WeakGameEntity e0, WeakGameEntity e1)
        {
            var self = GameEntity;
            if (self == null) return e1;
            if (e0.IsValid && e0.Pointer == self.Pointer) return e1;
            return e0;
        }

        private static string ClassifyBody(BodyFlags flags)
        {
            if ((flags & BodyFlags.AgentOnly) != 0) return "agent capsule";
            if ((flags & BodyFlags.BodyOwnerTerrain) != 0) return "terrain";
            if ((flags & BodyFlags.BodyOwnerFlora) != 0) return "flora";
            if ((flags & BodyFlags.BodyOwnerEntity) != 0) return "scene prop";
            return "unknown body";
        }
    }
}
