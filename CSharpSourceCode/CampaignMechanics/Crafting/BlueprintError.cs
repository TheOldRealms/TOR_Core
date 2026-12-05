namespace TOR_Core.CampaignMechanics.Crafting;

/// <summary>
/// One bad argument in an enchantment blueprint's XML node. <see cref="Position"/> is the
/// 1-based argument number, or 0 when the argument count itself is wrong.
/// </summary>
public sealed record BlueprintError(string ItemId, string File, int Position, string ArgumentName, string Value, string Expected);
