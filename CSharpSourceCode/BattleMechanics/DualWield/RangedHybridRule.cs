namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Per-agent state machine that decides, on each tick, whether a dual-wielder
/// carrying a ranged weapon should keep the current wield state, release the
/// off-hand blade so the ranged weapon can be fired, or pair a blade into the
/// off-hand so the agent dual-wields instead.
///
/// Consumed by <see cref="NpcRangedHybrids"/>, which asks the question once
/// per agent per tick and acts on the returned command.
///
/// Thresholds (metres and seconds):
///   FarMetres = 20  - "the enemy is too far to melee"
///   NearMetres = 10 - "the enemy is close enough to melee, prefer the off-hand"
///   FarSeconds = 3  - "how long the agent must hold the blade while the enemy
///                     is beyond FarMetres before the blade is dropped for the bow"
/// </summary>
public sealed class RangedHybridRule
{
    public const float FarMetres = 20f;

    public const float NearMetres = 10f;

    public const float FarSeconds = 3f;

    /// <summary>Command: keep the current wield state. No change.</summary>
    public const int Keep = 0;

    /// <summary>Command: release the off-hand blade so the ranged weapon frees up.</summary>
    public const int Release = 1;

    /// <summary>Command: pair a blade into the off-hand (enter dual-wield).</summary>
    public const int Pair = 2;

    /// <summary>
    /// Accumulated time (seconds) the off-hand blade has been held while the
    /// enemy is beyond <see cref="FarMetres"/>. Reset to 0 on every state
    /// transition. Only releases the blade once it exceeds
    /// <see cref="FarSeconds"/>, so a brief gap in melee range doesn't flap
    /// the wield.
    /// </summary>
    private float _far;

    /// <summary>
    /// Evaluates one tick of the hybrid rule.
    /// </summary>
    /// <param name="dt">Tick delta in seconds (added to the far-timer when applicable).</param>
    /// <param name="leftHeld">True if the agent currently holds a blade in the off-hand.</param>
    /// <param name="mainOneHanded">True if the main-hand weapon is a one-handed melee (eligible for a paired off-hand).</param>
    /// <param name="rangedReady">True if the agent has a ranged weapon drawable right now (e.g., a bow with ammunition).</param>
    /// <param name="nearestEnemy">Distance in metres to the nearest hostile agent.</param>
    /// <returns><see cref="Keep"/>, <see cref="Release"/>, or <see cref="Pair"/>.</returns>
    public int Step(float dt, bool leftHeld, bool mainOneHanded, bool rangedReady, float nearestEnemy)
    {
        // No ranged weapon available: the hybrid question doesn't apply.
        // Pair a blade into the off-hand if the main-hand is 1h melee and
        // the off-hand is free; otherwise keep the current wield.
        if (!rangedReady)
        {
            _far = 0f;
            if (!(!leftHeld & mainOneHanded))
            {
                return Keep;
            }
            return Pair;
        }

        // Ranged ready AND off-hand blade held: decide between keeping the
        // blade (enemy still in melee range) or dropping it to free the bow
        // (enemy has been beyond FarMetres for long enough).
        if (leftHeld)
        {
            if (nearestEnemy <= FarMetres)
            {
                _far = 0f;
                return Keep;
            }
            _far += dt;
            if (_far < FarSeconds)
            {
                return Keep;
            }
            _far = 0f;
            return Release;
        }

        // Ranged ready, no off-hand blade. Pair one in only if the main-hand
        // is 1h melee AND the enemy is within NearMetres (close enough that
        // melee is imminent).
        _far = 0f;
        if (!mainOneHanded || !(nearestEnemy < NearMetres))
        {
            return Keep;
        }
        return Pair;
    }
}
