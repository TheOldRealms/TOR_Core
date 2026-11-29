using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.Extensions;

namespace TOR_Core.AbilitySystem
{
    /// <summary>
    /// Shroud of Invisibility group management. Lives on
    /// AbilityManagerMissionLogic because the ability system already owns the
    /// per-tick hook and end-of-mission cleanup we need. The visual (alpha,
    /// shimmer particle) and self-reveal on attack are driven entirely by the
    /// status effect subsystem via alpha_multiplier + removed_on on the
    /// shroud_of_invisibility template; this partial handles only the
    /// cross-cutting group concerns: group membership tracking, enemy-AI
    /// suppression sweep, formation hold with proximity release, and group
    /// break propagation when any one member's status effect is removed.
    ///
    /// Everything here is driven by status-effect add/remove events, so the
    /// Shroud ability doesn't need its own AbilityScript. Its TriggeredEffect
    /// calls ShroudApplyScript (an ITriggeredScript), which applies the
    /// status effect and installs the formation hold.
    /// </summary>
    public partial class AbilityManagerMissionLogic
    {
        private const float ShroudEnemyScanRadius = 40f;
        private const float ShroudBreakProximity = 5f;
        private const string ShroudStatusEffectId = "shroud_of_invisibility";

        private class ShroudFormationHold
        {
            public FiringOrder PreviousFiringOrder;
            public MovementOrder PreviousMovementOrder;
            public Agent GroupLeader;
        }

        /// <summary>member -> group leader (the caster).</summary>
        private readonly Dictionary<Agent, Agent> _shroudGroup = new Dictionary<Agent, Agent>();
        private readonly Dictionary<Formation, ShroudFormationHold> _shroudFormationHolds = new Dictionary<Formation, ShroudFormationHold>();
        private readonly HashSet<Agent> _shroudSuppressedEnemies = new HashSet<Agent>();
        private readonly MBList<Agent> _shroudScratchEnemies = new MBList<Agent>();
        private bool _shroudSubscribed;
        private bool _shroudPropagatingBreak;

        public bool IsStealthed(Agent agent) => agent != null && _shroudGroup.ContainsKey(agent);

        /// <summary>
        /// Install formation hold: snapshot the current firing + movement orders
        /// and force HoldYourFire + Stop. Called by ShroudApplyScript when the
        /// gate passes. Released by the proximity tick, by the group break
        /// propagation, or by OnEndMissionShroud as a safety net.
        /// </summary>
        public void ApplyShroudFormationHold(Formation formation, Agent caster)
        {
            if (formation == null || caster == null) return;
            if (_shroudFormationHolds.ContainsKey(formation)) return;

            _shroudFormationHolds[formation] = new ShroudFormationHold
            {
                PreviousFiringOrder = formation.FiringOrder,
                PreviousMovementOrder = formation.GetReadonlyMovementOrderReference(),
                GroupLeader = caster,
            };

            formation.SetFiringOrder(FiringOrder.FiringOrderHoldYourFire);
            formation.SetMovementOrder(MovementOrder.MovementOrderStop);
        }

        private void ReleaseShroudFormationHold(Formation formation)
        {
            if (!_shroudFormationHolds.TryGetValue(formation, out var hold)) return;
            if (formation != null)
            {
                formation.SetFiringOrder(hold.PreviousFiringOrder);
                formation.SetMovementOrder(hold.PreviousMovementOrder);
            }
            _shroudFormationHolds.Remove(formation);
        }

        /// <summary>
        /// Subscribe to the global status-effect lifecycle events. Called from
        /// AfterStart in the main partial so the StatusEffectMissionLogic has
        /// been registered first.
        /// </summary>
        internal void InitShroudSubscriptions()
        {
            if (_shroudSubscribed) return;
            StatusEffectComponent.OnEffectAddedGlobal += OnStatusEffectAddedForShroud;
            StatusEffectComponent.OnEffectRemovedGlobal += OnStatusEffectRemovedForShroud;
            _shroudSubscribed = true;
        }

        private void TeardownShroudSubscriptions()
        {
            if (!_shroudSubscribed) return;
            StatusEffectComponent.OnEffectAddedGlobal -= OnStatusEffectAddedForShroud;
            StatusEffectComponent.OnEffectRemovedGlobal -= OnStatusEffectRemovedForShroud;
            _shroudSubscribed = false;
        }

        /// <summary>
        /// shroud_of_invisibility added to an agent: register them under the
        /// applier as the group leader. Caster self-applies so its leader is
        /// itself; formation members applied by the caster share the same leader.
        /// </summary>
        private void OnStatusEffectAddedForShroud(Agent agent, StatusEffect effect)
        {
            if (effect?.Template?.StringID != ShroudStatusEffectId) return;
            if (agent == null) return;
            var leader = effect.ApplierAgent ?? agent;
            _shroudGroup[agent] = leader;
        }

        /// <summary>
        /// shroud_of_invisibility removed from an agent (attack-break via
        /// removed_on, duration expiry, death, or explicit RemoveStatusEffect).
        /// Propagates the break to every other group member and releases any
        /// formation holds owned by the same leader. Guarded so the cascading
        /// removes from propagation don't re-enter and double-process.
        /// </summary>
        private void OnStatusEffectRemovedForShroud(Agent agent, StatusEffect effect)
        {
            if (effect?.Template?.StringID != ShroudStatusEffectId) return;
            if (agent == null) return;
            if (!_shroudGroup.TryGetValue(agent, out var leader)) return;
            _shroudGroup.Remove(agent);

            if (_shroudPropagatingBreak)
            {
                ReleaseShroudSuppressionIfNoLongerNeeded();
                return;
            }

            _shroudPropagatingBreak = true;
            try
            {
                var siblings = new List<Agent>();
                foreach (var pair in _shroudGroup)
                {
                    if (pair.Value == leader) siblings.Add(pair.Key);
                }
                foreach (var sibling in siblings)
                {
                    if (sibling.IsActive()) sibling.RemoveStatusEffect(ShroudStatusEffectId);
                    // The recursive remove event fires for each sibling and the
                    // guard above drops it, but _shroudGroup still needs cleanup.
                    _shroudGroup.Remove(sibling);
                }

                var holdsToRelease = new List<Formation>();
                foreach (var pair in _shroudFormationHolds)
                {
                    if (pair.Value.GroupLeader == leader) holdsToRelease.Add(pair.Key);
                }
                foreach (var formation in holdsToRelease) ReleaseShroudFormationHold(formation);
            }
            finally
            {
                _shroudPropagatingBreak = false;
            }

            ReleaseShroudSuppressionIfNoLongerNeeded();
        }

        /// <summary>
        /// Called every mission tick from OnMissionTick in the main partial.
        /// </summary>
        internal void TickShroud(float dt)
        {
            if (_shroudGroup.Count == 0)
            {
                if (_shroudSuppressedEnemies.Count > 0) ReleaseShroudSuppressionIfNoLongerNeeded();
                return;
            }

            foreach (var stealthedAgent in _shroudGroup.Keys)
            {
                if (stealthedAgent == null || !stealthedAgent.IsActive()) continue;
                SuppressEnemiesTargeting(stealthedAgent);
            }

            ReleaseFormationHoldsOnProximity();
        }

        /// <summary>
        /// Per-tick scan: for every held formation, release the hold if any
        /// member is within ShroudBreakProximity of an enemy. Individual stealth
        /// stays on the members so they can engage from invisibility; their
        /// first attack action self-removes their status effect which propagates
        /// the group break.
        /// </summary>
        private void ReleaseFormationHoldsOnProximity()
        {
            if (_shroudFormationHolds.Count == 0) return;

            List<Formation> toRelease = null;
            foreach (var pair in _shroudFormationHolds)
            {
                var formation = pair.Key;
                if (formation == null || formation.CountOfUnits == 0) { (toRelease ??= new List<Formation>()).Add(formation); continue; }
                bool close = false;
                formation.ApplyActionOnEachUnit(member =>
                {
                    if (close) return;
                    if (member == null || !member.IsActive()) return;
                    _shroudScratchEnemies.Clear();
                    Mission.Current.GetNearbyEnemyAgents(member.Position.AsVec2, ShroudBreakProximity, member.Team, _shroudScratchEnemies);
                    if (_shroudScratchEnemies.Count > 0) close = true;
                });
                if (close) (toRelease ??= new List<Formation>()).Add(formation);
            }
            if (toRelease != null)
            {
                foreach (var f in toRelease) ReleaseShroudFormationHold(f);
            }
        }

        /// <summary>
        /// Scan nearby enemies of a stealthed agent; for every enemy whose
        /// current native target IS this stealthed agent, flip off automatic
        /// target selection and clear the target. The engine stops re-picking
        /// the stealthed agent for them until we restore auto-select.
        /// </summary>
        private void SuppressEnemiesTargeting(Agent stealthedAgent)
        {
            if (stealthedAgent.Team == null) return;

            _shroudScratchEnemies.Clear();
            Mission.Current.GetNearbyEnemyAgents(stealthedAgent.Position.AsVec2, ShroudEnemyScanRadius, stealthedAgent.Team, _shroudScratchEnemies);

            foreach (var enemy in _shroudScratchEnemies)
            {
                if (enemy == null || !enemy.IsActive()) continue;
                var target = enemy.GetTargetAgent();
                if (target == null) continue;
                if (!_shroudGroup.ContainsKey(target)) continue;

                enemy.SetAutomaticTargetSelection(false);
                enemy.SetTargetAgent(null);
                _shroudSuppressedEnemies.Add(enemy);
            }
        }

        /// <summary>
        /// Re-enable automatic target selection for every suppressed enemy and
        /// clear the set. Called when no stealthed agents remain, or at
        /// end-of-mission as a safety net.
        /// </summary>
        private void ReleaseShroudSuppressionIfNoLongerNeeded()
        {
            if (_shroudGroup.Count > 0) return;
            if (_shroudSuppressedEnemies.Count == 0) return;

            foreach (var enemy in _shroudSuppressedEnemies)
            {
                if (enemy != null && enemy.IsActive())
                {
                    enemy.SetAutomaticTargetSelection(true);
                }
            }
            _shroudSuppressedEnemies.Clear();
        }

        /// <summary>
        /// Called from OnAgentRemoved in the main partial. Agent death cleans up
        /// bookkeeping; the StatusEffectComponent fires its own removed event
        /// on the dead agent so group-break propagation runs via the normal path.
        /// </summary>
        internal void OnAgentRemovedShroud(Agent affectedAgent)
        {
            if (affectedAgent == null) return;
            _shroudSuppressedEnemies.Remove(affectedAgent);
        }

        /// <summary>
        /// Called from OnEndMission in the main partial. Clears group state,
        /// re-enables suppressed auto-targets, releases any still-held
        /// formations, and tears down the status-effect event subscriptions as
        /// a safety net. Alpha restoration is handled by StatusEffectComponent.
        /// </summary>
        internal void OnEndMissionShroud()
        {
            TeardownShroudSubscriptions();
            _shroudGroup.Clear();
            foreach (var enemy in _shroudSuppressedEnemies)
            {
                if (enemy != null && enemy.IsActive()) enemy.SetAutomaticTargetSelection(true);
            }
            _shroudSuppressedEnemies.Clear();
            foreach (var pair in _shroudFormationHolds)
            {
                var formation = pair.Key;
                if (formation != null)
                {
                    formation.SetFiringOrder(pair.Value.PreviousFiringOrder);
                    formation.SetMovementOrder(pair.Value.PreviousMovementOrder);
                }
            }
            _shroudFormationHolds.Clear();
        }
    }
}
