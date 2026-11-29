using System.Collections.Generic;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.TriggeredEffect.Scripts
{
    /// <summary>
    /// Lore of Shadow / Shroud of Invisibility. Wired as the TriggeredEffect
    /// script for shroud_apply. Runs once per cast: decides between solo
    /// stealth and caster-plus-formation based on the distance/size gates,
    /// applies the shroud_of_invisibility status effect to each affected
    /// agent, and tells AbilityManagerMissionLogic to install the formation
    /// hold when the whole formation is covered.
    ///
    /// Group tracking, enemy-AI suppression, formation-hold proximity release
    /// and group-break propagation live in AbilityManagerMissionLogic.Shroud
    /// and are driven by status-effect add/remove events, so this script
    /// stays one-shot.
    /// </summary>
    public class ShroudApplyScript : ITriggeredScript
    {
        private const int MaxFormationSize = 100;
        private const string ShroudStatusEffectId = "shroud_of_invisibility";

        public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
        {
            if (triggeredByAgent == null || !triggeredByAgent.IsActive()) { TORCommon.Log(NLog.LogLevel.Info,"Shroud: no caster, bail"); return; }

            var caster = triggeredByAgent;

            // caster.Formation is the agent's own slot (often NumberOfRegularFormations
            // for a hero), not necessarily the formation they captain. Resolve via
            // Team.FormationsIncludingEmpty filtering on Captain == caster so the
            // player's Infantry/Cavalry/etc. gets covered when they command it.
            Formation commanded = null;
            if (caster.Team != null)
            {
                foreach (var f in caster.Team.FormationsIncludingEmpty)
                {
                    if (f.CountOfUnits > 0 && f.Captain == caster) { commanded = f; break; }
                }
            }
            int count = commanded != null ? commanded.CountOfUnits : -1;
            bool coverFormation = commanded != null && count <= MaxFormationSize;

            caster.ApplyStatusEffect(ShroudStatusEffectId, caster, duration);
            if (!coverFormation) return;

            var logic = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
            logic?.ApplyShroudFormationHold(commanded, caster);

            int applied = 0;
            commanded.ApplyActionOnEachUnit(member =>
            {
                if (member == caster || member == null || !member.IsActive()) return;
                member.ApplyStatusEffect(ShroudStatusEffectId, caster, duration);
                applied++;
            });
            TORCommon.Log(NLog.LogLevel.Info, $"Shroud: caster={caster.Name} commanded={commanded.FormationIndex} count={count} applied={applied}");
        }
    }
}
