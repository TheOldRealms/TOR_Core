using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD;
using TOR_Core.BattleMechanics.DualWield;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// Reflects the player's queued left-hand attack direction in the HUD
/// attack-direction crosshair (the four arrows that light up to show
/// which swing the player is about to fire).
///
/// Problem: vanilla <c>CrosshairVM.SetArrowProperties</c> reads the
/// agent's queued main-hand direction and lights the corresponding
/// arrow. When the player is holding a left-hand swing (queued via
/// <see cref="DualWieldMissionBehavior.PlayerLeftArrow"/>) the HUD
/// shows nothing, so the player gets no visual confirmation of which
/// direction the off-hand strike is about to go.
///
/// Why not non-patching: the arrow opacities are plain fields on the
/// VM; there's no GameModel surface, no event, no view-model
/// extension hook for the crosshair. Setting the opacities requires
/// an interposer on the one method that writes them.
///
/// Scope: one prefix on <c>CrosshairVM.SetArrowProperties</c>. Fires
/// only when a left-hand attack is queued AND the DW mission behavior
/// is active AND the player has attack-direction display enabled in
/// vanilla settings. Writes 0.7 opacity to the matching arrow, 0 to
/// the others, mirroring vanilla's single-arrow highlighting.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(CrosshairVM), "SetArrowProperties")]
public static class DualWieldArrowPatch
{
	[HarmonyPrefix]
	public static void Prefix(ref double topArrowOpacity, ref double rightArrowOpacity, ref double bottomArrowOpacity, ref double leftArrowOpacity)
	{
		Agent.UsageDirection playerLeftArrow = DualWieldMissionBehavior.PlayerLeftArrow;
		if ((int)playerLeftArrow != -1 && DualWieldMissionBehavior.IsActive && BannerlordConfig.DisplayAttackDirection)
		{
			topArrowOpacity = (((int)playerLeftArrow == 0) ? 0.7 : 0.0);
			rightArrowOpacity = (((int)playerLeftArrow == 3) ? 0.7 : 0.0);
			bottomArrowOpacity = (((int)playerLeftArrow == 1) ? 0.7 : 0.0);
			leftArrowOpacity = (((int)playerLeftArrow == 2) ? 0.7 : 0.0);
		}
	}
}
