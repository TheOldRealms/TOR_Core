using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.CharacterDevelopment;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Shared ability script for AbilityEffectType.Summoning (Raise the Dead, Grave Call, ...)
    /// and IllusionarySummon (Illusionary Enemy). Lifecycle mirrors SummonChampionScript:
    /// one script per cast owns its summoned agents from spawn to cleanup.
    ///
    /// Config is read from the first entry of AssociatedTriggeredEffectTemplates:
    ///   - TroopIdToSummon / NumberToSummon   : what and how many to spawn.
    ///   - LinkSummonToCaster                 : if true, summons die with the caster.
    ///   - FadeSummonOnDeath                  : if true, bodies fade out rather than
    ///                                          dropping as corpses.
    ///   - SummonStatusEffectId               : optional status applied to each summon
    ///                                          post-spawn (ClearBloodBurst, ghost particle, ...).
    ///
    /// Subclasses override BuildSummonData to customise AgentBuildData (eg. Illusionary
    /// Enemy copies the caster's BodyProperties + Equipment) and OnSummonSpawned to do
    /// per-summon tweaks (eg. non-standard health).
    /// </summary>
    public class SummoningScript : AbilityScript
    {
        protected List<Agent> SummonedAgents { get; } = new List<Agent>();
        protected TriggeredEffectTemplate SummonEffect { get; private set; }

        private float _life;
        private bool _spawned;
        private bool _consumed;
        private bool _subscribed;

        protected override bool ShouldMove() => false;

        public override void Initialize(Ability ability, ref GameEntity entity)
        {
            base.Initialize(ability, ref entity);
            SummonEffect = ability?.Template?.AssociatedTriggeredEffectTemplates?.FirstOrDefault();
            if (Mission.Current != null)
            {
                Mission.Current.OnBeforeAgentRemoved += OnAgentRemoved;
                _subscribed = true;
            }
        }

        protected override void OnBeforeTick(float dt)
        {
            if (_consumed) return;
            _life += dt;

            if (!_spawned)
            {
                var delay = Ability?.Template?.TickInterval ?? 0f;
                if (delay > 0f && _life < delay) return;
                TrySpawn();
                return;
            }

            if (ShouldRetireOnCasterDeath())
            {
                RetireAllSummons("caster fell");
                return;
            }

            SummonedAgents.RemoveAll(a => a == null || !a.IsActive() || a.Health <= 0f);
            if (SummonedAgents.Count == 0)
            {
                _consumed = true;
                Stop();
            }
        }

        /// <summary>
        /// True when the caster is gone and the template opts into linked lifetime.
        /// </summary>
        private bool ShouldRetireOnCasterDeath()
        {
            if (SummonEffect == null || !SummonEffect.LinkSummonToCaster) return false;
            return CasterAgent == null || !CasterAgent.IsActive() || CasterAgent.Health <= 0f;
        }

        /// <summary>
        /// Spawns the configured troop N times, applies per-summon status, and fires
        /// the OnSummonSpawned / OnAllSummonsSpawned hooks. Marked spawned=true before
        /// returning so a bad config doesn't retry every tick.
        /// </summary>
        private void TrySpawn()
        {
            _spawned = true;

            if (SummonEffect == null || SummonEffect.TroopIdToSummon == "none")
            {
                Consume("no summon template");
                return;
            }

            var caster = CasterAgent;
            if (caster == null || !caster.IsActive())
            {
                Consume("no caster");
                return;
            }

            if (!TORSummonHelper.CanSummon())
            {
                Consume("summon cap reached");
                return;
            }

            var troop = MBObjectManager.Instance.GetObject<BasicCharacterObject>(SummonEffect.TroopIdToSummon);
            if (troop == null)
            {
                TORCommon.Log($"{GetType().Name}: missing troop '{SummonEffect.TroopIdToSummon}'", NLog.LogLevel.Warn);
                Consume("missing troop");
                return;
            }

            var desired = SummonEffect.NumberToSummon + CalculateSummonBonus(caster);
            var total = TORSummonHelper.GetClampedSummonCount(desired);
            if (total <= 0)
            {
                Consume("no slots");
                return;
            }

            var statusDuration = Ability?.Template?.Duration ?? 0f;
            if (statusDuration <= 0f) statusDuration = 9999f;

            var basePos = GameEntity.GetGlobalFrame().origin;
            for (int i = 0; i < total; i++)
            {
                var spawnPos = Mission.Current.GetRandomPositionAroundPoint(basePos, 0.1f, 0.6f);
                var data = BuildSummonData(caster, troop);
                if (data == null) continue;

                var summon = TORSummonHelper.SpawnAgent(data, spawnPos, true);
                if (summon == null) continue;

                SummonedAgents.Add(summon);

                if (!string.IsNullOrEmpty(SummonEffect.SummonStatusEffectId))
                {
                    summon.ApplyStatusEffect(SummonEffect.SummonStatusEffectId, caster, statusDuration);
                }

                OnSummonSpawned(summon, caster);
            }

            OnAllSummonsSpawned(caster, SummonedAgents.Count);
        }

        /// <summary>
        /// Hook for subclasses to shape AgentBuildData before spawn. Default returns
        /// the standard summon build (vessel troop appearance, caster team).
        /// </summary>
        protected virtual AgentBuildData BuildSummonData(Agent caster, BasicCharacterObject troop)
        {
            return TORSummonHelper.GetAgentBuildData(caster, troop.StringId);
        }

        /// <summary>
        /// Called once per spawned summon, after status effects applied. Default is no-op.
        /// </summary>
        protected virtual void OnSummonSpawned(Agent summon, Agent caster) { }

        /// <summary>
        /// Called once after all summons for this cast have been placed. Default handles
        /// the Necromancer career charge payout; subclasses can call base when extending.
        /// </summary>
        protected virtual void OnAllSummonsSpawned(Agent caster, int spawnedCount)
        {
            if (spawnedCount <= 0) return;
            if (!(Game.Current.GameType is Campaign)) return;
            if (caster.GetHero() != Hero.MainHero) return;
            if (!Hero.MainHero.HasCareer(TORCareers.Necromancer)) return;

            const int chargePerUnit = 50;
            CareerHelper.ApplyCareerAbilityCharge(chargePerUnit * spawnedCount, ChargeType.Custom, AttackTypeMask.Spell, caster);
        }

        /// <summary>
        /// Necromancer GrimoireNecrisPassive4: each equipped item carrying a trait adds +1
        /// to the summoned count. Only applies to the main-hero necromancer campaign flow.
        /// </summary>
        private int CalculateSummonBonus(Agent caster)
        {
            if (!(Game.Current.GameType is Campaign)) return 0;
            if (caster.GetHero() != Hero.MainHero) return 0;
            if (!Hero.MainHero.HasCareer(TORCareers.Necromancer)) return 0;
            if (!Hero.MainHero.HasCareerChoice("GrimoireNecrisPassive4")) return 0;

            var bonus = 0;
            foreach (var item in caster.Character.GetCharacterEquipment())
            {
                if (item.GetTraits().Any()) bonus += 1;
            }
            return bonus;
        }

        /// <summary>
        /// Catches combat deaths of our summons. FadeSummonOnDeath keeps corpses from
        /// littering the field; ghost/decoy variants rely on this to disappear cleanly.
        /// </summary>
        private void OnAgentRemoved(Agent affectedAgent, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affectedAgent == null || !SummonedAgents.Contains(affectedAgent)) return;
            if (SummonEffect != null && SummonEffect.FadeSummonOnDeath)
            {
                affectedAgent.FadeOut(true, true);
            }
        }

        /// <summary>
        /// Linked-lifetime cleanup: kill every remaining summon with a silent blow and
        /// fade the body if the template asks for it, then release the script.
        /// </summary>
        private void RetireAllSummons(string reason)
        {
            foreach (var summon in SummonedAgents)
            {
                if (summon == null || !summon.IsActive()) continue;

                if (!string.IsNullOrEmpty(SummonEffect?.SummonStatusEffectId))
                {
                    summon.RemoveStatusEffect(SummonEffect.SummonStatusEffectId);
                }

                var blow = new Blow(CasterAgent?.Index ?? -1)
                {
                    DamageType = DamageTypes.Blunt,
                    BaseMagnitude = summon.Health + 1f,
                    InflictedDamage = (int)(summon.Health + 1f),
                    GlobalPosition = summon.Position,
                    Direction = -summon.LookDirection,
                    BlowFlag = BlowFlags.NoSound,
                };
                summon.Die(blow);

                if (SummonEffect?.FadeSummonOnDeath == true)
                {
                    summon.FadeOut(true, true);
                }
            }
            Consume(reason);
        }

        private void Consume(string reason)
        {
            if (_consumed) return;
            _consumed = true;
            TORCommon.Log($"{GetType().Name}: consumed ({reason})", NLog.LogLevel.Info);
            Stop();
        }

        protected override void OnBeforeRemoved(int removeReason)
        {
            base.OnBeforeRemoved(removeReason);
            if (_subscribed && Mission.Current != null)
            {
                Mission.Current.OnBeforeAgentRemoved -= OnAgentRemoved;
                _subscribed = false;
            }
        }
    }
}
