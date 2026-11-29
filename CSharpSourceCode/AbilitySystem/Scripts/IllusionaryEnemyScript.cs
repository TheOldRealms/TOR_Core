using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Lore of Shadow / Illusionary Enemy. Thin specialisation of SummoningScript:
    /// only diverges from the standard summon by (a) overriding the summoned agent's
    /// visuals to mirror the caster so enemies can't tell the fake from the real wizard,
    /// and (b) giving the decoy fixed HP instead of the vessel troop default. Lifetime,
    /// caster-death linkage and body fade are inherited from the base.
    ///
    /// Attached via AbilityEffectType.IllusionarySummon.
    /// </summary>
    public class IllusionaryEnemyScript : SummoningScript
    {
        private const float DecoyHealth = 1000f;

        protected override AgentBuildData BuildSummonData(Agent caster, BasicCharacterObject troop)
        {
            var baseData = base.BuildSummonData(caster, troop);
            if (baseData == null) return null;

            var casterEquipment = caster.Character?.FirstBattleEquipment ?? troop.FirstBattleEquipment;
            return baseData
                .BodyProperties(caster.BodyPropertiesValue)
                .Equipment(casterEquipment)
                .IsFemale(caster.IsFemale)
                .ClothingColor1(caster.Team.Color)
                .ClothingColor2(caster.Team.Color2)
                .InitialDirection(caster.LookDirection.AsVec2);
        }

        protected override void OnSummonSpawned(Agent summon, Agent caster)
        {
            summon.Health = DecoyHealth;
            summon.HealthLimit = DecoyHealth;
        }
    }
}
