using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Utilities;
using MathF = TaleWorlds.Library.MathF;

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
        private const float AgentContactLateralRadius = 1.2f;
        private const float AgentContactVerticalSlack = 1.5f;
        private const float StalledSpeedThreshold = 0.5f;
        private const int StalledTickGrace = 30;
        private const float TerrainBounceDebounceSeconds = 0.3f;
        private const float AgentSweepRayThickness = 0.3f;

        private int _tickCount;
        private int _stalledTicks;
        private int _terrainBounceCount;
        private float _lastTerrainContactTime = -1f;
        private bool _consumed;
        private Vec3 _lastSweepPos;
        private bool _haveLastSweepPos;
        private readonly HashSet<int> _damagedAgentIndices = new HashSet<int>();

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
        /// <summary>
        /// Per-frame tick. Runs motion-dependent logic at render frame rate (typically
        /// 60-120 Hz). An earlier version put this in OnFixedTick (expecting 60 Hz
        /// physics step) but the engine's FixedTick turned out to fire at only ~3 Hz,
        /// which was too slow for reliable swept-raycast collision at 50 m/s.
        /// Drift, sweep, and stall all live here.
        /// </summary>
        protected override void OnBeforeTick(float dt)
        {
            if (_consumed || Ability?.Template == null) return;

            _tickCount++;
            var velocity = GameEntity.GetLinearVelocity();
            var currentPos = GameEntity.GetGlobalFrame().origin;

            if (_tickCount == 1 || _tickCount % 30 == 0)
            {
                TORCommon.Log($"CollisionObjectScript tick {_tickCount}: pos=({currentPos.X:0.0},{currentPos.Y:0.0},{currentPos.Z:0.0}) vel=({velocity.X:0.0},{velocity.Y:0.0},{velocity.Z:0.0}) canCollide={CanCollide}", NLog.LogLevel.Info);
            }

            if (CanCollide && _haveLastSweepPos)
            {
                TryAgentSweep(_lastSweepPos, currentPos);
            }
            _lastSweepPos = currentPos;
            _haveLastSweepPos = true;

            if (_consumed) return;

            if (CanCollide && velocity.Length < StalledSpeedThreshold)
            {
                _stalledTicks++;
                if (_stalledTicks == StalledTickGrace)
                {
                    Consume($"stalled (speed<{StalledSpeedThreshold} for {StalledTickGrace} ticks)");
                    return;
                }
            }
            else
            {
                _stalledTicks = 0;
            }

            if (Ability.Template.UseGravity) return;

            float driftAccel = Ability.Template.DriftDownAcceleration;
            if (driftAccel <= 0f) return;

            velocity.z -= driftAccel * dt;
            GameEntity.SetLinearVelocity(velocity);
        }

        /// <summary>
        /// Cast a thin ray from lastPos to currentPos looking for the closest enemy agent.
        /// If found and not already damaged by this knife, apply damage via the standard
        /// TriggerEffects pipeline and bump the penetration counter.
        /// </summary>
        private void TryAgentSweep(Vec3 lastPos, Vec3 currentPos)
        {
            var mission = Mission.Current;
            if (mission == null || CasterAgent == null) return;

            var movement = currentPos - lastPos;
            if (movement.LengthSquared < 0.0001f) return;

            int casterIdx = CasterAgent.Health <= 0 ? -1 : CasterAgent.Index;
            Agent hit;
            float dist;
            using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
            {
                hit = mission.RayCastForClosestAgent(lastPos, currentPos, casterIdx, AgentSweepRayThickness, out dist);
            }

            if (hit == null) return;
            if (hit == CasterAgent) return;
            if (hit == CasterAgent.MountAgent) return;
            if (!hit.IsHuman || !hit.IsActive() || hit.Health < 1f) return;
            if (!hit.IsEnemyOf(CasterAgent)) return;
            if (_damagedAgentIndices.Contains(hit.Index)) return;

            var hitPos = lastPos + movement.NormalizedCopy() * dist;
            _damagedAgentIndices.Add(hit.Index);
            int max = Ability.Template.PenetrationCount <= 0 ? 1 : Ability.Template.PenetrationCount;

            if (TryBreakShield(hit, out var sweepShieldResult))
            {
                string shieldLine = $"CollisionObject shield-hit (sweep): {hit.Name?.ToString() ?? "enemy"} hp {sweepShieldResult.PreviousHp}->{sweepShieldResult.NewHp} destroyed={sweepShieldResult.Destroyed}";
                TORCommon.Say(shieldLine);
                TORCommon.Log(shieldLine, NLog.LogLevel.Info);
                Consume("shield absorbed the bolt");
                return;
            }

            string hitLine = $"CollisionObject hit (sweep): {hit.Name?.ToString() ?? "enemy"} ({_damagedAgentIndices.Count}/{max})";
            TORCommon.Say(hitLine);
            TORCommon.Log(hitLine, NLog.LogLevel.Info);

            var targets = new MBList<Agent> { hit };
            SetExplicitTargetAgents(targets);
            ApplyEffectsAtPosition(hitPos, movement.NormalizedCopy(), targets);

            if (_damagedAgentIndices.Count >= max)
            {
                Consume($"penetration limit reached via sweep ({_damagedAgentIndices.Count}/{max})");
            }
        }

        /// <summary>
        /// Shield-break branch for CollisionObject spells that opt in via
        /// <see cref="AbilityTemplate.ShieldInteraction"/> = Break. If the victim
        /// has a wielded shield with HP remaining, decrement its HP by the
        /// ability's effective damage (same number the body-damage path would
        /// use, including the caster's skill-effectiveness multiplier). The
        /// shield drops when HP hits 0. Returns true so the caller can consume
        /// the bolt. Returns false if no shield is held, letting the normal
        /// body-damage path run.
        /// </summary>
        private bool TryBreakShield(Agent victim, out ShieldDamageResult result)
        {
            result = default;
            if (Ability.Template.ShieldInteraction != ShieldInteraction.Break || victim == null) return false;

            EquipmentIndex shieldSlot = ResolveShieldSlot(victim);
            if (shieldSlot == EquipmentIndex.None) return false;

            int damage = ComputeShieldDamage();
            if (damage <= 0) return false;

            result = ShieldDamageHelper.ApplyShieldDamage(victim, shieldSlot, damage);
            return true;
        }

        /// <summary>
        /// Off-hand first, then main-hand. Returns None if the victim isn't
        /// currently wielding a shield with HP > 0.
        /// </summary>
        private static EquipmentIndex ResolveShieldSlot(Agent victim)
        {
            var offHandIdx = victim.GetOffhandWieldedItemIndex();
            if (offHandIdx != EquipmentIndex.None)
            {
                var offHand = victim.WieldedOffhandWeapon;
                if (!offHand.IsEmpty && offHand.CurrentUsageItem != null && offHand.CurrentUsageItem.IsShield && offHand.HitPoints > 0)
                    return offHandIdx;
            }
            var mainIdx = victim.GetPrimaryWieldedItemIndex();
            if (mainIdx != EquipmentIndex.None)
            {
                var mainHand = victim.WieldedWeapon;
                if (!mainHand.IsEmpty && mainHand.CurrentUsageItem != null && mainHand.CurrentUsageItem.IsShield && mainHand.HitPoints > 0)
                    return mainIdx;
            }
            return EquipmentIndex.None;
        }

        /// <summary>
        /// Effective damage this ability would deal, used against the shield.
        /// Mirrors the multiplier TriggeredEffect.Trigger applies to agent
        /// damage: base DamageAmount from the first associated TriggeredEffect,
        /// scaled by Campaign.GetAbilityModel().GetSkillEffectivenessForAbility-
        /// Damage. Finally scaled by AbilityTemplate.ShieldDamageMultiplier so
        /// each spell can tune "how good is this at breaking shields" without
        /// changing its body-damage number. Outside a Campaign (custom battle)
        /// the skill multiplier is 1.
        /// </summary>
        private int ComputeShieldDamage()
        {
            var triggeredEffect = Ability?.Template?.AssociatedTriggeredEffectTemplates?.FirstOrDefault();
            int baseDamage = triggeredEffect?.DamageAmount ?? 0;
            if (baseDamage <= 0) return 0;

            float skillMultiplier = 1f;
            if (Game.Current?.GameType is Campaign && Ability?.Template != null && CasterAgent?.Character is CharacterObject character)
            {
                var model = Campaign.Current.Models.GetAbilityModel();
                if (model != null)
                {
                    skillMultiplier = model.GetSkillEffectivenessForAbilityDamage(character, Ability.Template);
                }
            }
            float shieldMultiplier = Ability?.Template?.ShieldDamageMultiplier ?? 1f;
            return (int)(baseDamage * skillMultiplier * shieldMultiplier);
        }

        protected override bool HandlePhysicsContact(ref PhysicsContact contact, WeakGameEntity entity0, WeakGameEntity entity1)
        {
            if (_consumed || !CanCollide || Ability?.Template == null) return false;

            var contactPos = contact.ContactPair0.Contact0.Position;
            var contactNormal = contact.ContactPair0.Contact0.Normal;
            var mat = contact.ContactPair0.Contact0.PhysicsMaterial1;
            string matName = mat.IsValid ? mat.Name : "none";

            var other = PickOtherEntity(entity0, entity1);
            BodyFlags flags = other.IsValid ? other.PhysicsDescBodyFlag : BodyFlags.None;
            var nearbyAgent = ResolveAgentAt(contactPos);
            string descriptor = nearbyAgent != null
                ? $"agent '{nearbyAgent.Name?.ToString() ?? "unknown"}' (physics body: {ClassifyBody(flags)})"
                : $"{ClassifyBody(flags)} (flags={flags})";
            string diagLine = $"ShadowKnives physics contact: {descriptor} at ({contactPos.X:0.0},{contactPos.Y:0.0},{contactPos.Z:0.0}) material={matName}";
            TORCommon.Log(diagLine, NLog.LogLevel.Info);

            if (nearbyAgent == null)
            {
                // Terrain / scene-prop contact. Debounce by time so a sliding knife that
                // fires 5+ contact events per frame counts as one bounce, not five. After
                // MaxTerrainBounces distinct bounces, consume the knife.
                var mission = Mission.Current;
                float now = mission != null ? mission.CurrentTime : -1f;
                if (now >= 0f && (_lastTerrainContactTime < 0f || now - _lastTerrainContactTime > TerrainBounceDebounceSeconds))
                {
                    _terrainBounceCount++;
                    string bounceLine = $"Shadow Knives bounce {_terrainBounceCount}/{Ability.Template.MaxTerrainBounces + 1} (material={matName})";
                    TORCommon.Say(bounceLine);
                    TORCommon.Log(bounceLine, NLog.LogLevel.Info);
                    if (_terrainBounceCount > Ability.Template.MaxTerrainBounces)
                    {
                        Consume("terrain bounce limit");
                    }
                }
                _lastTerrainContactTime = now;
                return true;
            }

            // Agent hit. Skip if we already damaged this one (penetration guard: a single
            // knife should not double-tap the same enemy as it slides through).
            if (_damagedAgentIndices.Contains(nearbyAgent.Index))
            {
                return true;
            }

            _damagedAgentIndices.Add(nearbyAgent.Index);
            int max = Ability.Template.PenetrationCount <= 0 ? 1 : Ability.Template.PenetrationCount;

            if (TryBreakShield(nearbyAgent, out var contactShieldResult))
            {
                string shieldLine = $"CollisionObject shield-hit: {nearbyAgent.Name?.ToString() ?? "enemy"} hp {contactShieldResult.PreviousHp}->{contactShieldResult.NewHp} destroyed={contactShieldResult.Destroyed}";
                TORCommon.Say(shieldLine);
                TORCommon.Log(shieldLine, NLog.LogLevel.Info);
                Consume("shield absorbed the bolt");
                return true;
            }

            string hitLine = $"CollisionObject hit: {nearbyAgent.Name?.ToString() ?? "enemy"} ({_damagedAgentIndices.Count}/{max})";
            TORCommon.Say(hitLine);
            TORCommon.Log(hitLine, NLog.LogLevel.Info);

            // Apply damage via the base pipeline but WITHOUT triggering the HandleCollision
            // Stop() path, so the knife continues flying for further penetrations.
            var targets = new MBList<Agent> { nearbyAgent };
            SetExplicitTargetAgents(targets);
            ApplyEffectsAtPosition(contactPos, contactNormal, targets);

            if (_damagedAgentIndices.Count >= max)
            {
                Consume($"penetration limit reached ({_damagedAgentIndices.Count}/{max})");
            }

            return true;
        }

        private void Consume(string reason)
        {
            if (_consumed) return;
            _consumed = true;
            string line = $"Shadow Knives spent ({reason})";
            TORCommon.Say(line);
            TORCommon.Log(line, NLog.LogLevel.Info);
            Stop();
        }

        /// <summary>
        /// Find the closest enemy agent to the contact point. Projects to 2D for
        /// the scene query (GetNearbyAgents is XY-based), then filters by vertical
        /// slack so a ground hit doesn't claim a kill on an agent on a mezzanine
        /// directly above.
        /// </summary>
        private Agent ResolveAgentAt(Vec3 contactPosition)
        {
            var mission = Mission.Current;
            if (mission == null || CasterAgent == null) return null;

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
                if (!candidate.IsEnemyOf(CasterAgent)) continue;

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
