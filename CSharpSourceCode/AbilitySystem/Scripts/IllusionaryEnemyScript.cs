using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Lore of Shadow / Illusionary Enemy. Thin specialisation of SummoningScript:
    /// only diverges from the standard summon by (a) overriding the summoned agent's
    /// visuals to mirror the caster so enemies can't tell the fake from the real wizard,
    /// (b) giving the decoy fixed HP instead of the vessel troop default, and (c)
    /// pacifying it so landed swings deal 0 damage. Lifetime, caster-death linkage and
    /// body fade are inherited from the base.
    ///
    /// Attached via AbilityEffectType.IllusionarySummon.
    /// </summary>
    public class IllusionaryEnemyScript : SummoningScript
    {
        private const float DecoyHealth = 1000f;
        private const string HarmlessStatusId = "illusion_harmless";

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

            var duration = Ability?.Template?.Duration ?? 0f;
            if (duration <= 0f) duration = 9999f;
            summon.ApplyStatusEffect(HarmlessStatusId, caster, duration);
        }
    }
}
