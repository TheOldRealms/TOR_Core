using System;
using System.Collections.Generic;
using TOR_Core.HarmonyPatches.DualWield;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Owner of all <see cref="RangedHybridRule"/> state machines for
/// NPCs that carry BOTH a two-handed ranged weapon (bow / crossbow)
/// AND dual-wield-eligible melee gear. Ticks once per second; for
/// each tracked NPC, consults their rule and acts on the returned
/// Keep/Release/Pair command.
///
/// Release = drop the off-hand blade so the two-handed ranged can
/// draw. Pair = re-wield the off-hand blade when the enemy is close
/// enough to warrant melee. The agent flips between the two as
/// enemies approach and retreat.
/// </summary>
public sealed class NpcRangedHybrids
{
	private const float Every = 1f;

	private readonly Dictionary<int, RangedHybridRule> _rules = new Dictionary<int, RangedHybridRule>();

	private readonly List<int> _snapshot = new List<int>();

	private float _clock;

	private int _logged;

	/// <summary>
	/// Starts tracking an NPC. Fires only for non-player agents that
	/// actually carry a two-handed ranged weapon; others are silently
	/// ignored. No-op if agent is already tracked.
	/// </summary>
	public void Add(Agent agent)
	{
		if (agent != null && !agent.IsPlayerControlled && HasTwoHandedRanged(agent))
		{
			_rules[agent.Index] = new RangedHybridRule();
			if (_logged++ < 8)
			{
				DualWieldLog.Log($"[Ranged] {agent.Name}: dual wielder with a bow - left blade away while no enemy is within {20f:0} m");
			}
		}
	}

	public void Remove(int agentIndex)
	{
		_rules.Remove(agentIndex);
	}

	public void Clear()
	{
		_rules.Clear();
		_clock = 0f;
		_logged = 0;
	}

	/// <summary>
	/// Accumulates dt; every <see cref="Every"/> second, steps each
	/// tracked NPC's rule with (leftHeld, mainOneHanded, rangedReady,
	/// nearestEnemy) and executes the returned command via
	/// <see cref="DualWieldWieldingPatches.ReleaseLeftForRanged"/> or
	/// <c>ForceOffHandPairing</c>. Prunes dead / missing agents from
	/// the tracker on each tick.
	/// </summary>
	public void Tick(float dt, DualWieldMissionBehavior behavior)
	{
		if (_rules.Count == 0)
		{
			return;
		}
		_clock += dt;
		if (_clock < 1f)
		{
			return;
		}
		float clock = _clock;
		_clock = 0f;
		Mission current = Mission.Current;
		if (current == null)
		{
			return;
		}
		_snapshot.Clear();
		_snapshot.AddRange(_rules.Keys);
		foreach (int item in _snapshot)
		{
			Agent val = current.FindAgentWithIndex(item);
			if (val == null || !val.IsActive())
			{
				_rules.Remove(item);
			}
			else
			{
				if (val.IsPlayerControlled)
				{
					continue;
				}
				EquipmentIndex offhandWieldedItemIndex = val.GetOffhandWieldedItemIndex();
				bool leftHeld = (int)offhandWieldedItemIndex != -1 && DualWieldWieldingPatches.IsOneHandedMeleeWeapon(val.Equipment[offhandWieldedItemIndex]);
				EquipmentIndex primaryWieldedItemIndex = val.GetPrimaryWieldedItemIndex();
				bool mainOneHanded = (int)primaryWieldedItemIndex != -1 && DualWieldWieldingPatches.IsOneHandedMeleeWeapon(val.Equipment[primaryWieldedItemIndex]);
				float num = NearestEnemy(current, val);
				switch (_rules[item].Step(clock, leftHeld, mainOneHanded, RangedReady(val), num))
				{
				case 1:
					DualWieldWieldingPatches.ReleaseLeftForRanged(val, behavior, (num == float.MaxValue) ? "no enemy" : $"nearest enemy {num:0} m");
					break;
				case 2:
					DualWieldWieldingPatches.ForceOffHandPairing(val);
					if (DualWieldLog.Unlimited)
					{
						DualWieldLog.Log($"[Ranged] {val.Name}: left blade back (nearest enemy {num:0} m)");
					}
					break;
				}
			}
		}
	}

	/// <summary>
	/// True iff the agent's loadout contains any non-consumable
	/// two-handed ranged weapon (WeaponFlag 0x10 is TwoHanded). Used
	/// at Add-time to decide whether this NPC needs a hybrid rule
	/// at all, and at tick-time by <see cref="RangedReady"/>.
	/// </summary>
	private static bool HasTwoHandedRanged(Agent agent)
	{
		for (EquipmentIndex val = (EquipmentIndex)0; (int)val < 5; val = (EquipmentIndex)(val + 1))
		{
			MissionWeapon val2 = agent.Equipment[val];
			if (!val2.IsEmpty && val2.CurrentUsageItem != null && val2.CurrentUsageItem.IsRangedWeapon && !val2.CurrentUsageItem.IsConsumable && (val2.CurrentUsageItem.WeaponFlags & (WeaponFlags)0x10) != 0)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// True iff the agent carries a two-handed ranged weapon AND has
	/// at least one matching ammunition stack with amount &gt; 0.
	/// A bow with an empty quiver returns false -- no point dropping
	/// the melee off-hand for a weapon that can't fire.
	/// </summary>
	private static bool RangedReady(Agent agent)
	{
		if (!HasTwoHandedRanged(agent))
		{
			return false;
		}
		for (EquipmentIndex val = (EquipmentIndex)0; (int)val < 5; val = (EquipmentIndex)(val + 1))
		{
			MissionWeapon val2 = agent.Equipment[val];
			if (!val2.IsEmpty && val2.CurrentUsageItem != null && val2.CurrentUsageItem.IsAmmo && val2.Amount > 0)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Distance in metres to the nearest active enemy human agent.
	/// Returns <c>float.MaxValue</c> if the agent has no team or
	/// there are no enemies alive. Uses squared-distance comparison
	/// internally to avoid N sqrt calls, then sqrts once at return.
	/// </summary>
	private static float NearestEnemy(Mission mission, Agent agent)
	{
		if (agent.Team == null)
		{
			return float.MaxValue;
		}
		Vec3 position = agent.Position;
		float num = float.MaxValue;
		foreach (Agent item in (List<Agent>)(object)mission.Agents)
		{
			if (item.IsHuman && item.IsActive() && item.Team != null && item.Team.IsEnemyOf(agent.Team))
			{
				Vec3 val = item.Position - position;
				float lengthSquared = val.LengthSquared;
				if (lengthSquared < num)
				{
					num = lengthSquared;
				}
			}
		}
		if (num != float.MaxValue)
		{
			return (float)Math.Sqrt(num);
		}
		return num;
	}
}
