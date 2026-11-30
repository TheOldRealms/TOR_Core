using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.Utilities
{
    /// <summary>
    /// Outcome of a single shield-damage pass, returned by
    /// <see cref="ShieldDamageHelper.ApplyShieldDamage"/>.
    /// </summary>
    public struct ShieldDamageResult
    {
        public int PreviousHp;
        public int NewHp;
        public bool Destroyed;
    }

    /// <summary>
    /// Shield-damage pass-through for TOR spells and other systems that bypass
    /// vanilla's collision pipeline and still need the shield to react properly
    /// (HP decrement + drop on break). Mirrors the body of
    /// <c>Agent.OnShieldDamaged</c>, which is <c>internal</c> on TaleWorlds'
    /// side. TOR's CustomBannerMissionLogic notes that
    /// <c>EquipWeaponWithNewEntity</c> (and by extension <c>RemoveEquippedWeapon</c>,
    /// which clears to <c>MissionWeapon.Invalid</c>) already removes older
    /// entities as part of the swap, so we rely on that for the visual detach
    /// instead of routing through <c>DropItem</c> (which spawns a pickup the
    /// AI then collects back up, defeating the "shield destroyed" intent).
    /// </summary>
    public static class ShieldDamageHelper
    {
        /// <summary>
        /// Apply damage to the shield wielded in <paramref name="slot"/>. Clamps
        /// HP at 0, writes the new HP via <c>ChangeWeaponHitPoints</c>, and
        /// clears the slot via <c>RemoveEquippedWeapon</c> if HP reached 0.
        /// Silent no-op if the agent or slot is invalid.
        /// </summary>
        public static ShieldDamageResult ApplyShieldDamage(Agent agent, EquipmentIndex slot, int damage)
        {
            var result = default(ShieldDamageResult);
            if (agent == null || !agent.IsActive()) return result;
            if (slot == EquipmentIndex.None) return result;
            if (damage <= 0) return result;

            result.PreviousHp = agent.Equipment[slot].HitPoints;
            result.NewHp = Math.Max(0, result.PreviousHp - damage);
            agent.ChangeWeaponHitPoints(slot, (short)result.NewHp);
            if (result.NewHp == 0)
            {
                agent.RemoveEquippedWeapon(slot);
                result.Destroyed = true;
            }
            return result;
        }
    }
}
