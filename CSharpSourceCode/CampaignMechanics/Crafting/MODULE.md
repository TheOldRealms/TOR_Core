# Crafting — Module Reference

"same" = the class's own file.

| Class | File | What it does |
|---|---|---|
| `CraftingModule` | same | `[TORModule]` — registers behaviors and models. |
| `EnchanterHelper` | same | Enchanter templates, shared dialog branch, grants. |
| `EnchanterDonation` | same | Donation rule, item picker, custom-resource payout. |
| `EnchanterProgressBehavior` | same | Saves enchanter progress flags. |
| `PriestBehavior` | same | Priest NPC; opens the blessing shop. |
| `TORArtisanDistrictCampaignBehavior` | same | Duplication and queued crafting; replaces the smithy menu. |
| `EnchantmentBlueprintBehavior` / `EnchantmentBlueprints` | both | Campaign-wide blueprint store and API. |
| `BlueprintArguments` / `BlueprintError` | both | Reads a blueprint node's arguments, or returns its errors. |
| `EnchantmentBlueprintScript` | same | Inventory-use script on blueprint items. |
| `EnchantmentHelper` | same | Blueprint requirement queries, `CreateEnchantedItem`. |
| `EnchantmentShopHelper` | same | "Learn a blueprint" purchase inquiry. |
| `EnchantmentIngredientLootCampaignBehavior` / `LootCampaignBehavior` | both | Ingredient drops; magical item-trait loot. |
| `TORSmithingModel`, `TOREnchantment*Model` | `Models/` | Smithing, ingredient-economy and enchanting-cost models. |
| `CraftingModelsExtensions` | same | Module-local `GameModels` accessors. |
| `EnchantingVM` + item/trait/ingredient VMs, widget, tableau | `*VM.cs` | Enchanting screen view-models. |
| `CraftingVMExtension` / `RefinementVMExtension` | same | "Refine All" on the refinement screen. |
| `EnchantingScreen` / `EnchantingState` | same | Gauntlet screen + `GameState`; `EnchantingScreen.Open()`. |
| `CraftingPatches` | same | Filters vanilla crafting categories, orders. |

## Patterns

- **Blueprint argument reader.** The argument order lives only in `BlueprintArguments.Read`,
  which returns `Framework/Result<T, TError>`. All callers use it. Bad nodes are logged at
  session launch and skipped; `tor.check_blueprint_xml` lists them.
- **Not a pattern:** a town-service NPC base class. One class left (`PriestBehavior`).

## Public surface

| Name | Consumed by |
|---|---|
| `EnchantmentBlueprints.Learn` / `.IsKnown` / `.GetKnown` | Careers hooks, Runelord button, career quests, `InkStory`, `TORConsoleCommands` |
| `EnchantmentBlueprintBehavior` | `TORConsoleCommands` |
| `EnchantmentHelper.GetBlueprintRequirements` / `.GetUnmetRequirement` / `.CreateEnchantedItem` / `.BlueprintRequirement` | Runelord button, `OathGoldBehavior`, `TORCustomSettlementCampaignBehavior`, `TORConsoleCommands` |
| `BlueprintArguments` / `BlueprintError` | Submods reading blueprint items |
| `EnchantmentIngredientLootCampaignBehavior` | `TORCustomSettlementCampaignBehavior` |
| `EnchanterHelper.RegisterEnchanterBranch` / `.IsEnchanter` | `OathGoldBehavior`, `EonirFavorEnvoyTownBehavior`, five POIs; `HeroExtensions` |
| `EnchanterHelper.SpokeToEnchanter` / `.LearnedEnchantment` | `EnchanterProgressBehavior` |
| `EnchanterProgressBehavior`, `EnchantmentBlueprintScript` | Save data |
| `TORArtisanDistrictCampaignBehavior.Instance` | `ItemPatches` |
| `RefinementVMExtension` | `ViewModelPatches` |
| `TorItemDuplicationData` | `SaveableTypeDefiners` (save id 16) |

Strings: `tor_strings.xml` — *priest blessings*, *Enchantment Shop*, *Enchanting UI Messages*.
