using TOR_Core.BattleMechanics.DualWield;
using HarmonyLib;
using TaleWorlds.InputSystem;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Protects the vanilla hotkey save file from being poisoned with
/// DualWield's in-memory key overrides.
///
/// Problem: <see cref="SeparateKeyOverride"/> temporarily rewrites
/// specific hotkeys at runtime so DualWield can bind the off-hand
/// attack keys. If vanilla's <c>HotKeyManager.SaveAsync</c> fires
/// while the overrides are live, it serialises the overridden
/// keys as if the player had rebound them -- next session they
/// become permanent and the player's real binds are lost.
///
/// Why not non-patching: the hotkey save pipeline is sealed; no
/// pre/post serialisation event, no model to override, no public
/// hook to inject a "about to save" callback. Only a direct
/// prefix on <c>SaveAsync</c> can suspend the override in time.
///
/// Scope: prefix suspends the override and returns a bool state;
/// postfix resumes it only if the prefix actually suspended
/// (idempotent — re-entrant SaveAsync calls don't double-suspend).
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(HotKeyManager), "SaveAsync")]
public static class DualWieldKeySavePatch
{
	[HarmonyPrefix]
	public static void Prefix(out bool __state)
	{
		__state = SeparateKeyOverride.SuspendForSave();
	}

	[HarmonyPostfix]
	public static void Postfix(bool __state)
	{
		if (__state)
		{
			SeparateKeyOverride.ResumeAfterSave();
		}
	}
}
