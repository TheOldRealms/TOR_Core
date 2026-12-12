using System.Collections.Generic;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Memoised wrapper around <see cref="ActionIndexCache"/> so repeated
/// lookups of the same action name don't hit the engine's string -&gt;
/// index resolve path each time. Also keeps a reverse index -&gt; name
/// map so callers that have an action cache can get its name cheaply.
/// </summary>
internal static class ActionCache
{
	private static readonly Dictionary<string, ActionIndexCache> _byName = new Dictionary<string, ActionIndexCache>();

	private static readonly Dictionary<int, string> _names = new Dictionary<int, string>();

	private static readonly Dictionary<string, string> _blockedOf = new Dictionary<string, string>();

	/// <summary>
	/// Returns a cached <see cref="ActionIndexCache"/> for an action
	/// name, creating and caching a new one on first ask. Returns
	/// <c>act_none</c> for empty names. Entries whose engine-side
	/// lookup failed (Index &lt; 0) are NOT cached, so a later retry
	/// can succeed after the action-type XML finishes loading.
	/// </summary>
	public static ActionIndexCache Get(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return ActionIndexCache.act_none;
		}
		if (_byName.TryGetValue(name, out var value))
		{
			return value;
		}
		value = ActionIndexCache.Create(name);
		if (value.Index >= 0)
		{
			_byName[name] = value;
			_names[value.Index] = name;
		}
		return value;
	}

	/// <summary>
	/// Reverse lookup: ask the engine for the action's name only once
	/// per action index, caching the result. Returns empty string for
	/// invalid indices.
	/// </summary>
	public static string NameOf(ActionIndexCache act)
	{
		if (act.Index < 0)
		{
			return "";
		}
		if (_names.TryGetValue(act.Index, out var value))
		{
			return value;
		}
		value = act.GetName() ?? "";
		_names[act.Index] = value;
		return value;
	}

	/// <summary>
	/// Memoised wrapper for <see cref="DualWieldRules.BlockedOf"/>:
	/// maps an attack action name (e.g. <c>act_release_slashright_1h</c>)
	/// to its matching defensive-block action
	/// (e.g. <c>act_blocked_slashright_1h</c>). First lookup computes
	/// via DualWieldRules; subsequent asks hit the cache.
	/// </summary>
	public static string BlockedOf(string releaseName)
	{
		if (string.IsNullOrEmpty(releaseName))
		{
			return releaseName;
		}
		if (_blockedOf.TryGetValue(releaseName, out var value))
		{
			return value;
		}
		value = DualWieldRules.BlockedOf(releaseName);
		_blockedOf[releaseName] = value;
		return value;
	}
}
