using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TOR_Core.BattleMechanics.DualWield;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Reflection helper that enumerates every concrete subclass of
/// <see cref="AgentStatCalculateModel"/> loaded in the AppDomain and
/// returns the matching method on each one. Consumed by
/// <see cref="DualWieldStatPatches"/> as the <c>TargetMethods()</c>
/// result for a Harmony multi-target patch.
///
/// Problem: DualWield's stat adjustments (off-hand penalty, pair
/// bonuses, free-rein-hand idle) need to apply to WHATEVER concrete
/// <c>AgentStatCalculateModel</c> the active game is running. TOR
/// ships <c>TORAgentStatCalculateModel</c>; other mods bring their
/// own subclasses; the next 1.5.x may rename things. Hard-coding one
/// target class breaks on anybody else's model, and <c>typeof(base)</c>
/// doesn't help because Harmony needs the concrete override to intercept.
///
/// Why not non-patching: <c>AgentStatCalculateModel</c> is a game
/// model, not an extensible pipeline. The only way to modify its
/// output without writing yet another full-blown model override is to
/// Harmony-patch each subclass's instance method directly.
///
/// Scope: static helper -- no patch attribute on this class itself.
/// Finds every concrete type assignable to <c>AgentStatCalculateModel</c>
/// across all non-dynamic assemblies, picks the first method on each
/// with the given name that takes an <see cref="AgentDrivenProperties"/>
/// parameter. Swallows reflection-type-load errors per-assembly so a
/// single bad mod can't break the enumeration.
/// </summary>
internal static class StatModelTargets
{
	/// <summary>
	/// Enumerates every concrete <see cref="AgentStatCalculateModel"/>
	/// subclass across the loaded AppDomain and returns the first
	/// method on each with the given name that takes an
	/// <see cref="AgentDrivenProperties"/> parameter. Swallows per-
	/// assembly <see cref="ReflectionTypeLoadException"/> so one bad
	/// mod doesn't break the enumeration. Logs the resolved target
	/// class names to the DW log for diagnostics.
	/// </summary>
	public static IEnumerable<MethodBase> Find(string method)
	{
		List<MethodBase> list = new List<MethodBase>();
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly assembly in assemblies)
		{
			if (assembly.IsDynamic)
			{
				continue;
			}
			Type[] array;
			try
			{
				array = assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				array = ex.Types.Where((Type t) => t != null).ToArray();
			}
			catch
			{
				continue;
			}
			Type[] array2 = array;
			foreach (Type type in array2)
			{
				try
				{
					if (type == null || type.IsAbstract || !typeof(AgentStatCalculateModel).IsAssignableFrom(type))
					{
						continue;
					}
					MethodInfo methodInfo = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo x) => x.Name == method && !x.IsAbstract && x.GetParameters().Any((ParameterInfo p) => p.ParameterType == typeof(AgentDrivenProperties)));
					if (methodInfo != null)
					{
						list.Add(methodInfo);
					}
				}
				catch
				{
				}
			}
		}
		DualWieldLog.Log("[Stats] " + method + " patched on: " + string.Join(", ", list.Select((MethodBase m) => m.DeclaringType?.Name)));
		return list;
	}
}
