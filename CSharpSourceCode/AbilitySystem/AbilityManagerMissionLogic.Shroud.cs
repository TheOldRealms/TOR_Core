using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.AbilitySystem
{
    /// <summary>
    /// Shroud of Invisibility / Walk between Worlds stealth state. Lives on the
    /// existing AbilityManagerMissionLogic rather than a dedicated behavior:
    /// stealth is an ability-system concept and the manager already owns the
    /// relevant mission hooks (OnAgentHit, OnAgentRemoved, OnMissionTick,
    /// OnEndMission, OnCastComplete). Attack-based break triggers live in the
    /// main partial file where those overrides are defined; this file holds
    /// the stealth set, visuals, and enemy-AI suppression sweep.
    /// </summary>
    public partial class AbilityManagerMissionLogic
    {
        /// <summary>
        /// Which spell put an agent into stealth. Lets Walk between Worlds
        /// reuse the same infrastructure without colliding with Shroud.
        /// </summary>
        public enum StealthSource
        {
            ShroudOfInvisibility,
            WalkBetweenWorlds
        }

        private const float ShroudStealthedAlpha = 0.25f;
        private const float ShroudFullAlpha = 1.0f;
        private const float ShroudEnemyScanRadius = 40f;

        private readonly Dictionary<Agent, StealthSource> _shroudStealthed = new Dictionary<Agent, StealthSource>();
        private readonly HashSet<Agent> _shroudSuppressedEnemies = new HashSet<Agent>();
        private readonly MBList<Agent> _shroudScratchEnemies = new MBList<Agent>();

        /// <summary>
        /// Enter stealth for a single agent. Idempotent: calling twice with the
        /// same agent keeps it stealthed under the first source.
        /// </summary>
        public void EnterStealth(Agent agent, StealthSource source)
        {
            if (agent == null || !agent.IsActive()) return;
            if (_shroudStealthed.ContainsKey(agent)) return;

            _shroudStealthed[agent] = source;
            ApplyShroudVisual(agent);
        }

        /// <summary>
        /// Exit stealth cleanly: restore visuals and release any enemy
        /// suppression anchored on this agent.
        /// </summary>
        public void ExitStealth(Agent agent)
        {
            if (agent == null) return;
            if (!_shroudStealthed.Remove(agent)) return;

            RestoreShroudVisual(agent);
            ReleaseShroudSuppressionIfNoLongerNeeded();
        }

        /// <summary>
        /// External break trigger (ability script timed out, caster attacked,
        /// save/load, etc.). Currently equivalent to ExitStealth; separate
        /// method so future side effects (sound, VFX flash) have a home.
        /// </summary>
        public void BreakStealthFor(Agent agent)
        {
            ExitStealth(agent);
        }

        public bool IsStealthed(Agent agent)
        {
            return agent != null && _shroudStealthed.ContainsKey(agent);
        }

        /// <summary>
        /// Apply mesh alpha fade. Shimmer particle is applied by the status
        /// effect subsystem so we only touch alpha here.
        /// </summary>
        private void ApplyShroudVisual(Agent agent)
        {
            var visuals = agent.AgentVisuals;
            if (visuals == null || !visuals.IsValid()) return;
            var entity = visuals.GetEntity();
            if (entity == null) return;
            entity.SetAlpha(ShroudStealthedAlpha);
        }

        /// <summary>
        /// Restore mesh alpha to 1.0. Safe to call if the agent is already gone.
        /// </summary>
        private void RestoreShroudVisual(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return;
            var visuals = agent.AgentVisuals;
            if (visuals == null || !visuals.IsValid()) return;
            var entity = visuals.GetEntity();
            if (entity == null) return;
            entity.SetAlpha(ShroudFullAlpha);
        }

        /// <summary>
        /// Called every mission tick from OnMissionTick in the main partial.
        /// </summary>
        internal void TickShroud(float dt)
        {
            if (_shroudStealthed.Count == 0)
            {
                if (_shroudSuppressedEnemies.Count > 0) ReleaseShroudSuppressionIfNoLongerNeeded();
                return;
            }

            foreach (var stealthedAgent in _shroudStealthed.Keys)
            {
                if (stealthedAgent == null || !stealthedAgent.IsActive()) continue;
                SuppressEnemiesTargeting(stealthedAgent);
            }
        }

        /// <summary>
        /// Scan nearby enemies of the stealthed agent; for every enemy whose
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
                if (!_shroudStealthed.ContainsKey(target)) continue;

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
            if (_shroudStealthed.Count > 0) return;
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
        /// Called from OnAgentRemoved in the main partial to clean up stealth
        /// state for removed agents (dead stealthed caster, dead suppressed
        /// enemy).
        /// </summary>
        internal void OnAgentRemovedShroud(Agent affectedAgent)
        {
            if (affectedAgent == null) return;
            if (_shroudStealthed.ContainsKey(affectedAgent))
            {
                _shroudStealthed.Remove(affectedAgent);
                ReleaseShroudSuppressionIfNoLongerNeeded();
            }
            _shroudSuppressedEnemies.Remove(affectedAgent);
        }

        /// <summary>
        /// Called from OnEndMission in the main partial. Restores all alphas
        /// and re-enables all suppressed auto-targets as a safety net.
        /// </summary>
        internal void OnEndMissionShroud()
        {
            foreach (var agent in _shroudStealthed.Keys)
            {
                RestoreShroudVisual(agent);
            }
            _shroudStealthed.Clear();
            foreach (var enemy in _shroudSuppressedEnemies)
            {
                if (enemy != null && enemy.IsActive()) enemy.SetAutomaticTargetSelection(true);
            }
            _shroudSuppressedEnemies.Clear();
        }
    }
}
