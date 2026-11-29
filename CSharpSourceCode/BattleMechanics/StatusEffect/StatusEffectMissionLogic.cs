using NLog;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.CharacterDevelopment;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.StatusEffect
{
    public class StatusEffectMissionLogic : MissionLogic
    {
        private Queue<Agent> _unprocessedAgents = new Queue<Agent>();
        private AbilityManagerMissionLogic _abilityManager;
        private bool _abilityCastSubscribed;

        /// <summary>
        /// Subscribe to ability-cast-complete in AfterStart because
        /// AbilityManagerMissionLogic is registered later in the same init pass
        /// and may not be present during OnBehaviorInitialize.
        /// </summary>
        public override void AfterStart()
        {
            base.AfterStart();
            _abilityManager = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
            if (_abilityManager != null)
            {
                _abilityManager.OnAbilityCastComplete += OnAnyAbilityCastComplete;
                _abilityCastSubscribed = true;
            }
        }

        /// <summary>
        /// Data-driven removal trigger. Any active status effect on the attacker
        /// whose template has removed_on including MeleeHit gets removed.
        /// </summary>
        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            affectorAgent?.GetComponent<StatusEffectComponent>()?.OnOwnerAction(StatusEffectTemplate.RemovalTrigger.MeleeHit);
        }

        /// <summary>
        /// Removal trigger on missile release (not impact). "Firing an arrow
        /// unveils even if the shot misses" cases set MissileFire.
        /// </summary>
        public override void OnAgentShootMissile(Agent shooterAgent, EquipmentIndex weaponIndex, Vec3 position, Vec3 velocity, Mat3 orientation, bool hasRigidBody, int forcedMissileIndex)
        {
            shooterAgent?.GetComponent<StatusEffectComponent>()?.OnOwnerAction(StatusEffectTemplate.RemovalTrigger.MissileFire);
        }

        /// <summary>
        /// Removal trigger on ability cast completion. Shroud of Invisibility's
        /// own cast is safe: the status effect is applied to the caster AFTER
        /// OnCastComplete fires, so the shroud doesn't self-break.
        /// </summary>
        private void OnAnyAbilityCastComplete(Ability ability, Agent agent)
        {
            agent?.GetComponent<StatusEffectComponent>()?.OnOwnerAction(StatusEffectTemplate.RemovalTrigger.SpellCast);
        }

        protected override void OnEndMission()
        {
            base.OnEndMission();
            if (_abilityCastSubscribed && _abilityManager != null)
            {
                _abilityManager.OnAbilityCastComplete -= OnAnyAbilityCastComplete;
                _abilityCastSubscribed = false;
            }
        }

        public override void OnAgentCreated(Agent agent)
        {
            if (agent.IsHuman)
            {
                StatusEffectComponent effectComponent = new StatusEffectComponent(agent);
                agent.AddComponent(effectComponent);
            }

            _unprocessedAgents.Enqueue(agent);
        }

        public override void OnAgentMount(Agent agent)
        {
            StatusEffectComponent effectComponent = agent.GetComponent<StatusEffectComponent>();
            effectComponent.SynchronizeBaseValues(true);
        }
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (!IsValidAttributeKill(affectedAgent, affectorAgent, agentState))
            {
                return;
            }

            ApplyTheHungerOnKill(affectorAgent);
            ApplyFrenzyOnKill(affectorAgent);
        }

        private static bool IsValidAttributeKill(Agent killedAgent, Agent killerAgent, AgentState agentState)
        {
            if (killedAgent == null || killerAgent == null)
            {
                return false;
            }

            if (killedAgent == killerAgent)
            {
                return false;
            }

            if (!killedAgent.IsHuman || !killerAgent.IsHuman)
            {
                return false;
            }

            if (!killerAgent.IsActive())
            {
                return false;
            }

            if (killedAgent.Team == killerAgent.Team)
            {
                return false;
            }

            return agentState == AgentState.Killed || agentState == AgentState.Unconscious;
        }

        private static void ApplyTheHungerOnKill(Agent killerAgent)
        {
            if (!killerAgent.HasTheHunger())
            {
                return;
            }

            var healPercent = StatusEffectManager.GetStatusEffectTemplate("the_hunger_heal").BaseEffectValue;
            killerAgent.Heal(killerAgent.HealthLimit * healPercent);
            killerAgent.ApplyStatusEffect("the_hunger_heal", killerAgent, 2f, false);
        }

        private static void ApplyFrenzyOnKill(Agent killerAgent)
        {
            if (!killerAgent.HasFrenzy())
            {
                return;
            }

            var statusEffectComponent = killerAgent.GetComponent<StatusEffectComponent>();
            if (statusEffectComponent == null)
            {
                return;
            }

            var frenzyMovementEffectId = "frenzy_movement_speed";
            var frenzyAttackSpeedEffectId = "frenzy_attack_speed";
            var frenzyActiveEffectId = "frenzy_active";
            var frenzy = StatusEffectManager.GetStatusEffectTemplate(frenzyActiveEffectId);
            if (statusEffectComponent.GetActiveEffectCount(frenzyAttackSpeedEffectId) >= frenzy.MaxStacks)
            {
                return;
            }

            killerAgent.ApplyStatusEffect(frenzyMovementEffectId, killerAgent, frenzy.Duration, false, false, true);
            killerAgent.ApplyStatusEffect(frenzyAttackSpeedEffectId, killerAgent, frenzy.Duration, false, false, true);
            killerAgent.ApplyStatusEffect(frenzyActiveEffectId, killerAgent, frenzy.Duration, false);
        }

        public override void OnMissionTick(float dt)
        {
            foreach (var agent in Mission.Current.AllAgents)//Sly : I tried .Agents (active agents only, ie. ones not knocked out) to reduce the number of agents being checked and it lead to errors from the enumerable source being modified during use - probably because an agent getting killed will immediately remove them from the list which has a relatively high chance of happening, especially during spells.
                                                            //using AllAgents is generally less error prone because it's only modified during reinforcement waves, but if there's still instability here then it may be worth locally storing the agent list before iterating to prevent the enumerable source modified crash.
            {
                if (agent == null)
                {
                    TORCommon.Log("StatusEffectMissionLogic : null agent checked for status - probably dead and removed from the list due to reinforcements.", LogLevel.Warn);
                    continue;
                }

                var statusEffectComponent = agent.GetComponent<StatusEffectComponent>(); // bakilsin
                if (statusEffectComponent?.NeedsStatusEffectTick == true)
                {
                    statusEffectComponent.OnManagerMissionTick(dt);
                }

            }

            while (_unprocessedAgents.Count > 0)
            {
                var queueAgent = _unprocessedAgents.Dequeue();
                CheckUnitForAddingPermanentEffects(queueAgent);
            }
        }


        private void CheckUnitForAddingPermanentEffects(Agent agent)
        {
            if (agent?.Character == null) return;

            switch (agent.GetRegenerationTier())
            {
                case 3:
                    agent.ApplyStatusEffect("regeneration3", agent, 99999);
                    break;
                case 2:
                    agent.ApplyStatusEffect("regeneration2", agent, 99999);
                    break;
                case 1:
                    agent.ApplyStatusEffect("regeneration", agent, 99999);
                    break;
            }

            if (agent.WieldedWeapon.IsEmpty) return;

            if (agent.GetOriginMobileParty()?.HasBlessing("cult_of_loec") == true)
            {
                CareerHelper.AddDefaultPermanentMissionEffect(agent, "loec_blessing_mvs");
                CareerHelper.AddDefaultPermanentMissionEffect(agent, "loec_blessing_ats");
            }

            if (!agent.BelongsToMainParty()) return;

            //a player can only have one career so don't bother checking more once it finds what it needs
            var mainHero = Hero.MainHero;
            if (mainHero.HasCareer(TORCareers.ImperialMagister))
            {
                CareerHelper.PowerstoneEffectAssignment(agent);
                return;
            }

            if (mainHero.HasCareer(TORCareers.KnightOldWorld))
            {
                CareerHelper.PuritySealAssignment(agent);
                return;
            }

            if (mainHero.HasCareer(TORCareers.Runelord))
            {
                CareerHelper.UnitRuneAssignment(agent);
                return;
            }

            if (mainHero.HasCareer(TORCareers.OrcBoss))
            {
                CareerHelper.ExtorsionAssignment(agent);
                return;
            }

            if (mainHero.HasCareer(TORCareers.Waywatcher))
            {
                var partyExtendedInfo = mainHero.PartyBelongedTo.GetPartyInfo();

                var infos = partyExtendedInfo.TroopAttributes.FirstOrDefault(x => x.Key == agent.Character.StringId);
                if (infos.Key != null) //Sly : dictionaries in c# don't take null keys, if you try to fetch null from them it will crash. I think this check is in case FirstOrDefault gave a null default.
                {
                    foreach (var id in infos.Value)
                    {
                        CareerHelper.AddDefaultPermanentMissionEffect(agent, id);
                    }

                    // HailOfArrowsPassive4: Troops with Swiftshiver Shards also get reload speed bonus
                    if (mainHero.HasCareerChoice("HailOfArrowsPassive4") && infos.Value.Contains("apply_swift_shiver_trait"))
                    {
                        CareerHelper.AddDefaultPermanentMissionEffect(agent, "swiftshiver_reload_bonus");
                    }
                }
                return;
            }
        }
    }
}