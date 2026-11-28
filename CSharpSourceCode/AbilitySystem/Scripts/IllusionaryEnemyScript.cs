using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Lore of Shadow / Illusionary Enemy. One script per cast, lifecycle modelled
    /// on SummonChampionScript (Necromancer Greater Harbinger):
    /// first tick spawns the decoy at the ability entity's position, subsequent
    /// ticks watch for caster death + lifetime timeout + decoy death, and the
    /// cleanup path fades the decoy's body so corpses don't pile up.
    ///
    /// Visual copy: the decoy's BodyProperties + Equipment + gender + clothing
    /// colors are all pulled from the caster so enemy AI can't tell the fake
    /// from the real wizard.
    ///
    /// Attached via AbilityEffectType.IllusionarySummon.
    /// </summary>
    public class IllusionaryEnemyScript : AbilityScript
    {
        private const float DecoyHealth = 1000f;

        private Agent _decoy;
        private bool _spawned;
        private bool _consumed;
        private bool _subscribed;
        private bool _fadeOnDeath;

        public override void Initialize(Ability ability, ref GameEntity entity)
        {
            base.Initialize(ability, ref entity);
            if (Mission.Current != null)
            {
                Mission.Current.OnBeforeAgentRemoved += OnAgentRemoved;
                _subscribed = true;
            }
        }

        protected override bool ShouldMove() => false;

        protected override void OnBeforeTick(float dt)
        {
            if (_consumed) return;

            if (!_spawned)
            {
                SpawnDecoy();
                return;
            }

            // Caster death -> decoy follows them down.
            if (CasterAgent == null || !CasterAgent.IsActive() || CasterAgent.Health <= 0f)
            {
                RetireDecoy("caster fell");
                return;
            }

            // Decoy death: fade handled by OnAgentRemoved. Here we just release the
            // script so the spell session closes and the ability entity goes away.
            if (_decoy == null || !_decoy.IsActive() || _decoy.Health <= 0f)
            {
                _consumed = true;
                Stop();
            }
        }

        private void SpawnDecoy()
        {
            _spawned = true; // mark immediately so failures don't retry every tick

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

            var effect = Ability?.Template?.AssociatedTriggeredEffectTemplates?.FirstOrDefault();
            if (effect == null)
            {
                TORCommon.Log("IllusionaryEnemyScript: missing TriggeredEffect carrier on ability template", NLog.LogLevel.Warn);
                Consume("missing effect carrier");
                return;
            }

            var troopCharacter = MBObjectManager.Instance.GetObject<BasicCharacterObject>(effect.TroopIdToSummon);
            if (troopCharacter == null)
            {
                TORCommon.Log($"IllusionaryEnemyScript: missing troop '{effect.TroopIdToSummon}'", NLog.LogLevel.Warn);
                Consume("missing troop");
                return;
            }

            _fadeOnDeath = effect.FadeSummonOnDeath;

            var formation = caster.Team.GetFormation(FormationClass.Infantry);
            if (formation == null) formation = caster.Formation;

            var casterEquipment = caster.Character?.FirstBattleEquipment ?? troopCharacter.FirstBattleEquipment;

            var buildData = new AgentBuildData(troopCharacter)
                .Team(caster.Team)
                .Formation(formation)
                .BodyProperties(caster.BodyPropertiesValue)
                .Equipment(casterEquipment)
                .ClothingColor1(caster.Team.Color)
                .ClothingColor2(caster.Team.Color2)
                .IsFemale(caster.IsFemale)
                .TroopOrigin(new SummonedAgentOrigin(caster, troopCharacter))
                .IsReinforcement(true)
                .InitialDirection(caster.LookDirection.AsVec2);

            var spawnPos = GameEntity.GetGlobalFrame().origin;
            _decoy = TORSummonHelper.SpawnAgent(buildData, spawnPos, false);
            if (_decoy == null)
            {
                Consume("spawn failed");
                return;
            }

            _decoy.Health = DecoyHealth;
            _decoy.HealthLimit = DecoyHealth;

            // Post-spawn status effect from the TriggeredEffect carrier (illusion_shroud
            // on the decoy template). Carries ClearBloodBurst + ghost particle.
            if (!string.IsNullOrEmpty(effect.SummonStatusEffectId))
            {
                float shroudDuration = Ability?.Template?.Duration ?? 20f;
                _decoy.ApplyStatusEffect(effect.SummonStatusEffectId, caster, shroudDuration);
            }
        }

        private void RetireDecoy(string reason)
        {
            if (_decoy != null && _decoy.IsActive())
            {
                var effect = Ability?.Template?.AssociatedTriggeredEffectTemplates?.FirstOrDefault();
                if (effect != null && !string.IsNullOrEmpty(effect.SummonStatusEffectId))
                {
                    _decoy.RemoveStatusEffect(effect.SummonStatusEffectId);
                }
                var blow = new Blow(CasterAgent?.Index ?? -1)
                {
                    DamageType = DamageTypes.Blunt,
                    BaseMagnitude = _decoy.Health + 1f,
                    InflictedDamage = (int)(_decoy.Health + 1f),
                    GlobalPosition = _decoy.Position,
                    Direction = -_decoy.LookDirection,
                    BlowFlag = BlowFlags.NoSound,
                };
                _decoy.Die(blow);
                if (_fadeOnDeath) _decoy.FadeOut(true, true);
            }
            Consume(reason);
        }

        private void OnAgentRemoved(Agent affectedAgent, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_decoy != null && affectedAgent == _decoy)
            {
                // Combat death. Fade the body if the template opted in, otherwise
                // let it drop as a normal corpse.
                if (_fadeOnDeath) affectedAgent.FadeOut(true, true);
                _consumed = true;
                Stop();
            }
        }

        private void Consume(string reason)
        {
            if (_consumed) return;
            _consumed = true;
            TORCommon.Log($"IllusionaryEnemyScript: consumed ({reason})", NLog.LogLevel.Info);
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
