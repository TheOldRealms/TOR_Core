using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Framework;
using TOR_Core.Items;

namespace TOR_Core.CampaignMechanics.Crafting;

/// <summary>
/// The arguments of an <see cref="EnchantmentBlueprintScript"/> node in tor_itemtraits.xml.
/// The only place that knows their order: blueprint id, skill id, skill value, and an
/// optional lore or attribute restriction. Needs a running game: skills and lores do not
/// exist at module load.
/// </summary>
public readonly record struct BlueprintArguments(string BlueprintId, SkillObject Skill, int SkillValue, string Restriction)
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

    /// <summary>Checks every argument and returns all errors, except a wrong count, which stops the read.</summary>
    public static Result<BlueprintArguments, BlueprintError> Read(string itemId, IReadOnlyList<string> arguments)
    {
        var count = arguments?.Count ?? 0;
        if (count < 3 || count > 4)
        {
            return Result<BlueprintArguments, BlueprintError>.Fail([new BlueprintError(itemId, File, 0, "argument count", count.ToString(), ExpectedCount)]);
        }

        var errors = new List<BlueprintError>();
        void Check(bool valid, int position, string name, string expected)
        {
            if (!valid) errors.Add(new BlueprintError(itemId, File, position, name, arguments[position - 1], expected));
        }

        var blueprintId = arguments[0];
        Check(ItemTrait.All.Any(trait => trait.ItemTraitStringId == blueprintId), 1, "blueprint id", "the id of an item trait in " + File);

        var skill = FindSkill(arguments[1]);
        Check(skill != null, 2, "skill id", "a skill id, for example Spellcraft, Crafting or Faith");

        var isNumber = int.TryParse(arguments[2], out var skillValue);
        Check(isNumber && skillValue >= 0 && skillValue <= 300, 3, "skill value", "a whole number from 0 to 300");

        var restriction = count > 3 ? arguments[3] : null;

        return errors.Count > 0
            ? Result<BlueprintArguments, BlueprintError>.Fail(errors)
            : Result<BlueprintArguments, BlueprintError>.Ok(new BlueprintArguments(blueprintId, skill, skillValue, restriction));
    }

    private static SkillObject FindSkill(string skillId)
    {
        var skills = Game.Current.DefaultSkills.GetDefaultSkills();
        skills.AddRange(TORSkills.Instance.GetTorSkills());
        return skills.FirstOrDefault(x => x.StringId == skillId);
    }
}
