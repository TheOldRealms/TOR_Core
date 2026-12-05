namespace TOR_Core.CampaignMechanics.Crafting;

/// <summary>
/// One bad argument in an enchantment blueprint's XML node. <see cref="Position"/> is the
/// 1-based argument number, or 0 when the argument count itself is wrong (then
/// <see cref="Value"/> is the count).
/// </summary>
public sealed record BlueprintError(string ItemId, string File, int Position, string ArgumentName, string Value, string Expected)
{
    /// <summary>The English log line for this error. The only place that builds one.</summary>
    public string ToMessage() => Position == 0
        ? $"Item '{ItemId}' in {File}: has {Value} arguments. Expected {Expected}."
        : $"Item '{ItemId}' in {File}: argument {Position} '{ArgumentName}' is '{Value}'. Expected {Expected}.";
}
