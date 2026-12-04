using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ImageIdentifiers;
using TaleWorlds.Library;
using TOR_Core.Extensions;
using TOR_Core.Framework;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics.Crafting
{
    /// <summary>
    /// The enchanter's "donate magical items" flow: which items qualify, the picker,
    /// and the custom-resource payout. The dialog branch in <see cref="EnchanterHelper"/>
    /// calls <see cref="ConditionForDonation"/> and <see cref="OpenDonation"/>.
    /// </summary>
    internal static class EnchanterDonation
    {
        /// <summary>
        /// The one rule for what the enchanter accepts. Player-crafted items are excluded so
        /// ingredients can't be turned into custom resource by crafting and donating.
        /// </summary>
        private static bool IsDonatable(ItemObject item) =>
            !item.IsCraftedByPlayer && item.HasAnyTrait() && (item.IsWeapon() || item.IsArmor() || item.IsShield());

        internal static bool ConditionForDonation() =>
            Hero.MainHero.PartyBelongedTo.Party.ItemRoster.Any(x => IsDonatable(x.EquipmentElement.Item));

        /// <summary>
        /// Only reachable after <see cref="ConditionForDonation"/>, so the list is never empty.
        /// </summary>
        internal static void OpenDonation()
        {
            var selectableItems = Hero.MainHero.PartyBelongedTo.Party.ItemRoster
                .Where(x => IsDonatable(x.EquipmentElement.Item))
                .Select(x => new InquiryElement(x.EquipmentElement, x.EquipmentElement.Item.Name.ToString(), new ItemImageIdentifier(x.EquipmentElement.Item)))
                .ToList();

            GameTexts.SetVariable("CUSTOMRESOURCE_ICON", Hero.MainHero.GetCultureSpecificCustomResource().GetCustomResourceIconAsText());

            var title = TORTextHelper.GetText("tor_enchant_prompt_donate_items", "title", "Donate items");
            var text = TORTextHelper.GetText("tor_enchant_prompt_donate_items", "text", "Select the items you want to donate. You will obtain {CUSTOMRESOURCE_ICON} from this action. ");

            var inquirydata = new MultiSelectionInquiryData(title, text, selectableItems, true, 1, 15,
                TORTextHelper.GetText("tor_inquiry_accept_text", "Accept"),
                TORTextHelper.GetText("tor_inquiry_cancel_text", "Cancel"),
                Donate, null);
            MBInformationManager.ShowMultiSelectionInquiry(inquirydata, true);
        }

        private static void Donate(List<InquiryElement> inquiryElements)
        {
            var model = Campaign.Current.Models.GetEnchantmentIngredientModel();
            var customResources = 0;

            foreach (var element in inquiryElements)
            {
                var customResourceElem = 0;
                var customResourceFactor = 1 / 3f;
                var equipmentElement = (EquipmentElement)element.Identifier;
                var item = equipmentElement.Item;

                if (!item.IsCraftedByPlayer)
                {
                    var adjusted = item.Value / 200;
                    customResourceElem += MBMath.ClampIndex(adjusted, 50, 500);
                }

                var traits = item.GetTraits();
                if (!traits.Any()) return;

                Hero.MainHero.PartyBelongedTo.ItemRoster.AddToCounts(equipmentElement, -1);

                foreach (var trait in item.GetTraits())
                    foreach (TorTradeGoodType type in Enum.GetValues(typeof(TorTradeGoodType)))
                    {
                        if (trait.IngredientItem != type) continue;
                        if (trait.IngredientAmount > 0)
                        {
                            customResourceElem += model.GetCustomResourceValueForIngredient(type) * trait.IngredientAmount;
                            customResourceFactor += customResourceFactor;
                        }
                    }

                customResourceElem = (int)(customResourceElem * customResourceFactor);
                customResources += customResourceElem;
            }

            var gainedText = TORTextHelper.GetTextObject("tor_gained_resource_notification_text", "Gained {AMOUNT}{RESOURCE_ICON}");
            gainedText.SetTextVariable("AMOUNT", customResources);
            gainedText.SetTextVariable("RESOURCE_ICON", Hero.MainHero.GetCultureSpecificCustomResource().GetCustomResourceIconAsText());
            MBInformationManager.AddQuickInformation(gainedText, 2000, Hero.MainHero.CharacterObject);
            Hero.MainHero.AddCultureSpecificCustomResource(customResources);
        }
    }
}
