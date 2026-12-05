namespace TOR_Core.AbilitySystem
{
    public enum AbilityType
    {
        Innate,
        Spell,
        Prayer,
        ItemBound,
        CareerAbility
    }

    public enum AbilityEffectType
    {
        Projectile,
        Missile,
        SeekerMissile,
        Wind,
        Vortex,
        Heal,
        Augment,
        Hex,
        Summoning,
        Bombardment,
        Blast,
        ArtilleryPlacement,
        ItemPlacement,
        TimeWarpEffect,
        CareerAbilityEffect,
        TacticalReposition,
        CollisionObject,
        IllusionarySummon,
        Pendulum
    }

    public enum AbilityTargetType
    {
        Self,
        SingleEnemy,
        SingleAlly,
        EnemiesInAOE,
        AlliesInAOE,
        WorldPosition,
        GroundAtPosition
    }

    public enum CastType
    {
        Instant,
        WindUp,
        Channel
    }

    public enum TriggerType
    {
        EveryTick,
        OnCollision,
        TickOnce,
        OnStop,
        None
    }

    //This is for triggeredeffects.
    public enum TargetType
    {
        Friendly,
        Enemy,
        All,
        FriendlyHero,
        EnemyHero,
        Self
    }

    /// <summary>
    /// How a CollisionObject projectile reacts to a hit on an agent's held shield.
    /// </summary>
    public enum ShieldInteraction
    {
        /// <summary>Default. Bolt ignores the shield entirely and passes through to the body.</summary>
        PassThrough,
        /// <summary>Bolt destroys the shield (HP zeroed) and is spent; no body damage on this hit.</summary>
        Break
    }

    /// <summary>
    /// Multi-projectile dispatch pattern for CollisionObject spells at cast time.
    /// Interpreted alongside SplitCount and SplitAngleDegrees on AbilityTemplate.
    /// </summary>
    public enum SplitPattern
    {
        /// <summary>One bolt, no spread. SplitCount/SplitAngleDegrees ignored.</summary>
        Single,
        /// <summary>SplitCount bolts evenly spaced across SplitAngleDegrees yaw arc.</summary>
        Fan,
        /// <summary>SplitCount bolts randomly jittered in both yaw and pitch within a cone of half-angle SplitAngleDegrees/2.</summary>
        Shotgun
    }
}