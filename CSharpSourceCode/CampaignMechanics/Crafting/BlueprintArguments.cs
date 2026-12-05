using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TOR_Core.Extensions;
using TOR_Core.Framework;

namespace TOR_Core.CampaignMechanics.Crafting;

/// <summary>
/// The arguments of an <see cref="EnchantmentBlueprintScript"/> node in tor_itemtraits.xml.
/// The only place that knows their order: blueprint id, skill id, skill value, and an
/// optional lore or attribute restriction.
/// </summary>
public readonly record struct BlueprintArguments(string BlueprintId, string SkillId, int SkillValue, string Restriction)
{
    public const string File = ItemTraitManager.FileName;

    public const string ExpectedCount = "3 or 4: blueprint id, skill id, skill value, lore or attribute (optional)";

    /// <summary>Reads the blueprint arguments of the item's first trait.</summary>
    public static Result<BlueprintArguments, BlueprintError> Read(ItemObject item)
    {
        var trait = item.GetTraits().FirstOrDefault();
        var itemId = trait?.ItemTraitStringId ?? item.StringId;
        return Read(itemId, trait?.OnInventoryUseScript?.InventoryScriptArguments);
    }

    public static Result<BlueprintArguments, BlueprintError> Read(string itemId, IReadOnlyList<string> arguments)
    {
        var count = arguments?.Count ?? 0;
        if (count < 3)
        {
            return Fail(new BlueprintError(itemId, File, 0, "argument count", count.ToString(), ExpectedCount));
        }

        if (!int.TryParse(arguments[2], out var skillValue))
        {
            return Fail(new BlueprintError(itemId, File, 3, "skill value", arguments[2], "a whole number from 0 to 300"));
        }

        var restriction = count > 3 ? arguments[3] : null;
        return Result<BlueprintArguments, BlueprintError>.Ok(new BlueprintArguments(arguments[0], arguments[1], skillValue, restriction));
    }

    private static Result<BlueprintArguments, BlueprintError> Fail(BlueprintError error) =>
        Result<BlueprintArguments, BlueprintError>.Fail([error]);
}
