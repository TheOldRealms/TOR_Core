using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Core.ImageIdentifiers;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_Core.Framework
{
    /// <summary>
    /// Buy-only shop UI for TOR's special traders (Inquisition kit, Engineer
    /// wares, Scroll stock, Runesmith runes). Vanilla's
    /// <c>InventoryScreenHelper.OpenScreenAsTrade</c> is always two-way, which
    /// lets players dump junk inventory on narrative NPCs who shouldn't be
    /// buying it — the exact complaint on PR #46 ("why would the witch hunters
    /// be buying 23 rusty swords?"). Vanilla ships no <c>OpenScreenAsBuyOnly</c>
    /// alternative, so this helper renders the shop as a
    /// <see cref="MultiSelectionInquiryData"/> pick-list and handles the
    /// gold+item transfer directly.
    ///
    /// <para>Each roster entry is one row. Picking is the commitment — no
    /// confirm screen. Multi-select is on, so the player can cart multiple
    /// different items in one session. Price is flat <see cref="ItemObject.Value"/>
    /// (not routed through <c>Town.GetItemPrice</c>): the Order / the Guild do
    /// not float their prices on local prosperity. Insufficient-gold rows are
    /// disabled against the running running-total so the player cannot
    /// over-draft on a multi-pick.</para>
    /// </summary>
    public static class TORBuyOnlyShop
    {
        /// <summary>
        /// Opens the shop with <paramref name="stock"/> as the merchant's
        /// inventory. On accept, deducts gold via
        /// <see cref="GiveGoldAction.ApplyBetweenCharacters"/> and grants the
        /// picked items to the player's party. Caller supplies the inquiry's
        /// <paramref name="title"/> (e.g. "Order Armaments") and an optional
        /// <paramref name="prompt"/> shown above the list.
        /// </summary>
        public static void Open(ItemRoster stock, TextObject title, TextObject prompt = null)
        {
            if (stock == null || stock.Count == 0 || Hero.MainHero == null) return;

            var elements = new List<InquiryElement>();
            foreach (var row in stock)
            {
                var item = row.EquipmentElement.Item;
                if (item == null) continue;
                var price = item.Value;
                var count = row.Amount;
                var affordable = Hero.MainHero.Gold >= price;
                var label = BuildLabel(item, price, count);
                elements.Add(new InquiryElement(
                    identifier: item,
                    title: label,
                    imageIdentifier: new ItemImageIdentifier(item),
                    isEnabled: affordable,
                    hint: item.Name?.ToString() ?? string.Empty));
            }

            if (elements.Count == 0) return;

            var inquiry = new MultiSelectionInquiryData(
                titleText: title?.ToString() ?? string.Empty,
                descriptionText: (prompt ?? new TextObject("[TODO] Select items to purchase.")).ToString(),
                inquiryElements: elements,
                isExitShown: true,
                maxSelectableOptionCount: elements.Count,
                minSelectableOptionCount: 0,
                affirmativeText: new TextObject("[TODO] Purchase").ToString(),
                negativeText: new TextObject("[TODO] Cancel").ToString(),
                affirmativeAction: picks => Finalize(stock, picks),
                negativeAction: _ => { });
            MBInformationManager.ShowMultiSelectionInquiry(inquiry, true);
        }

        /// <summary>
        /// Computes total cost against a running budget, deducts gold, moves
        /// items to the player's party, and depletes the stock roster. Stops
        /// early once the player's gold would go negative (should not happen
        /// because the row-enable gate pre-filters, but kept as a safety net
        /// for multi-pick where the last pick might take the running total
        /// past the purse).
        /// </summary>
        private static void Finalize(ItemRoster stock, List<InquiryElement> picks)
        {
            if (picks == null || picks.Count == 0) return;

            var playerParty = Hero.MainHero?.PartyBelongedTo;
            if (playerParty == null) return;

            int running = 0;
            int gold = Hero.MainHero.Gold;
            var bought = new List<ItemObject>();
            foreach (var pick in picks)
            {
                if (pick.Identifier is not ItemObject item) continue;
                var price = item.Value;
                if (running + price > gold) break;
                running += price;
                bought.Add(item);
            }

            if (running <= 0 || bought.Count == 0) return;

            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, running);
            foreach (var item in bought)
            {
                playerParty.ItemRoster.AddToCounts(item, 1);
                stock.AddToCounts(item, -1);
            }
        }

        /// <summary>Row label: <c>"Rapier — 450g (x3 available)"</c>.</summary>
        private static string BuildLabel(ItemObject item, int price, int count)
        {
            var name = item.Name?.ToString() ?? item.StringId;
            if (count <= 1) return $"{name} — {price}g";
            return $"{name} — {price}g (x{count} available)";
        }
    }
}
