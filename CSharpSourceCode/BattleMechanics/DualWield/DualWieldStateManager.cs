using System.Collections.Generic;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Two-level per-agent membership tracker for DualWield.
///
/// <list type="bullet">
/// <item><description><b>Registered</b> = this agent's loadout is DW-eligible and
///   the DW pipeline treats them as a dual-wielder (equipment state).
///   Queried as <see cref="IsDualWielding"/>.</description></item>
/// <item><description><b>Paired</b> = this agent is currently in the transient
///   synchronous-swing substate where off-hand animation ticks
///   alongside the main hand. Queried as <see cref="IsPaired"/>.</description></item>
/// </list>
///
/// The two are deliberately separate: stat bonuses gate on
/// <see cref="IsDualWielding"/> so they apply continuously with the
/// loadout; animation plumbing gates on <see cref="IsPaired"/> so it
/// only fires during the narrow swing window.
/// </summary>
public static class DualWieldStateManager
{
	private static readonly HashSet<int> _registered = new HashSet<int>();

	private static readonly HashSet<int> _paired = new HashSet<int>();

	public static void Register(Agent agent)
	{
		if (agent != null)
		{
			_registered.Add(agent.Index);
		}
	}

	public static void Unregister(Agent agent)
	{
		if (agent != null)
		{
			_registered.Remove(agent.Index);
			_paired.Remove(agent.Index);
		}
	}

	public static bool IsDualWielding(Agent agent)
	{
		if (agent != null)
		{
			return _registered.Contains(agent.Index);
		}
		return false;
	}

	public static bool IsPaired(Agent agent)
	{
		if (agent != null)
		{
			return _paired.Contains(agent.Index);
		}
		return false;
	}

	public static void SetPaired(Agent agent, bool paired)
	{
		if (agent != null)
		{
			if (paired)
			{
				_paired.Add(agent.Index);
			}
			else
			{
				_paired.Remove(agent.Index);
			}
		}
	}

	public static void Clear()
	{
		_registered.Clear();
		_paired.Clear();
	}
}
