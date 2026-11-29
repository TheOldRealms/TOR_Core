using TaleWorlds.MountAndBlade;

namespace TOR_Core.AbilitySystem.Scripts
{
    /// <summary>
    /// Lore of Shadow / Shroud of Invisibility. Caster-only stealth. The script
    /// is thin: it hands lifecycle ownership to AbilityManagerMissionLogic,
    /// which manages the stealthed set, visuals, enemy-AI suppression, and
    /// attack-based break triggers. Attached via AbilityEffectType.Shroud.
    ///
    /// Flow:
    /// 1. OnBeforeTick first fire: EnterStealth(caster). Done once per cast.
    /// 2. The mission logic's own override hooks (OnAgentHit /
    ///    OnAgentShootMissile) and its OnCastComplete handle attack-based
    ///    break triggers for any shrouded agent.
    /// 3. Duration expiry fires AbilityScript's lifecycle Stop() -> OnRemoved
    ///    -> OnBeforeRemoved, where we call BreakStealthFor as a safety net.
    /// </summary>
    public class ShroudOfInvisibilityScript : AbilityScript
    {
        private bool _entered;

        protected override bool ShouldMove() => false;

        protected override void OnBeforeTick(float dt)
        {
            if (_entered) return;

            var caster = CasterAgent;
            if (caster == null || !caster.IsActive())
            {
                Stop();
                return;
            }

            var logic = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
            logic?.EnterStealth(caster, AbilityManagerMissionLogic.StealthSource.ShroudOfInvisibility);
            _entered = true;
        }

        protected override void OnBeforeRemoved(int removeReason)
        {
            base.OnBeforeRemoved(removeReason);
            if (_entered && CasterAgent != null)
            {
                var logic = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
                logic?.BreakStealthFor(CasterAgent);
            }
        }
    }
}
