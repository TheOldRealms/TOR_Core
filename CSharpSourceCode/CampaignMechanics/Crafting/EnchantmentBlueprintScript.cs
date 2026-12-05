using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.SaveSystem;
using TOR_Core.Extensions;
using TOR_Core.Items;
using TOR_Core.Items.InventoryUseScripts;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics.Crafting;

public class EnchantmentBlueprintScript : BaseInventoryUseScript
{
    [SaveableField(1)]
    private string blueprintId;

    [SaveableField(2)]
    private string _requiredSkill;

    [SaveableField(3)]
    private int _requiredSkillValue;

    [SaveableField(4)]
    private List<string> _requiredAttributesOrLores;


    public EnchantmentBlueprintScript(string[] arguments) : base(arguments)
    {
        var read = BlueprintArguments.Read(FindItemTraitId(arguments), arguments);
        if (!read.IsSuccess)
        {
            throw new TORUseScriptArgumentException(string.Join("\n", read.Errors.Select(error => error.ToMessage())));
        }

        var blueprint = read.Value;
        blueprintId = blueprint.BlueprintId;
        _requiredSkill = blueprint.Skill.StringId;
        _requiredSkillValue = blueprint.SkillValue;
        _requiredAttributesOrLores = blueprint.Restriction == null ? [] : [blueprint.Restriction];
    }

    /// <summary>The script gets only its arguments; find the trait they came from, for the error message.</summary>
    private static string FindItemTraitId(string[] arguments) => ItemTrait.All.FirstOrDefault(trait =>
        trait.OnInventoryUseScript?.InventoryScriptArguments?.SequenceEqual(arguments) == true)?.ItemTraitStringId ?? "unknown";

    public override void OnUse(MobileParty userParty, ItemObject item)
    {
        // Blueprints are campaign-wide now, so "already learned" is one question rather than
        // one per hero - if it is known there is nobody left to offer the manuscript to.
        if (EnchantmentBlueprints.IsKnown(blueprintId))
        {
            TORCommon.Say(TORTextHelper.GetText("tor_enchantment_already_learned_text", "You have already learned this enchantment."));
            return;
        }

        if (!CanAnyoneInPartyRead())
        {
            TORCommon.Say(TORTextHelper.GetText("tor_enchantment_manuscript_useless_text", "The manuscript is of no use for you."));
            return;
        }

        EnchantmentBlueprints.Learn(blueprintId, null, true);

        bool CanAnyoneInPartyRead()
        {
            if (_requiredAttributesOrLores.IsEmpty()) return true;

            return Hero.MainHero.PartyBelongedTo.GetMemberHeroes()
                .Any(hero => _requiredAttributesOrLores.Any(attribute => hero.HasAttribute(attribute) || hero.HasKnownLore(attribute))); //use attributes or lores to check.
        }
    }
}