# Crafting — Module Reference

Per-class lookup for `CampaignMechanics/Crafting/`. "same" = the class's own file name.

| Class | File | What it does |
|---|---|---|
| `CraftingModule` | same | `[TORModule]` — registers behaviors and models. |
| `EnchanterHelper` | same | Enchanter templates, the shared dialog branch each POI registers, manual and freebie grants. |
| `EnchanterDonation` | same | Donation rule, item picker and custom-resource payout. |
| `EnchanterProgressBehavior` | same | Saves the two enchanter progress flags. |
| `PriestBehavior` | same | Culture/cult → priest NPC, opens the blessing shop. |
| `TORArtisanDistrictCampaignBehavior` (+ `TorItemDuplicationData`, `TorItemBeingCraftedData`) | same | Duplication and queued-crafting state; replaces the vanilla smithy menu. |
| `EnchantmentBlueprintBehavior` / `EnchantmentBlueprints` | both | Campaign-wide blueprint store and its query/learn API. |
| `EnchantmentIngredientLootCampaignBehavior` | same | Ingredient drops in post-battle loot. |
| `LootCampaignBehavior` | same | Adds/prunes magical item-trait loot. |
| `TORSmithingModel`, `TOREnchantmentIngredientsModel`, `TOREnchantmentCraftingModel` | `Models/` | Smithing overrides; ingredient economy; enchantment limits and cost. |
| `EnchantmentHelper` | same | Blueprint requirement queries, `CreateEnchantedItem` / `CreateItemCopy`. |
| `EnchantmentShopHelper` | same | "Learn a blueprint" purchase inquiry. |
| `CraftingModelsExtensions` | same | Module-local `GameModels` accessors, so `Framework` never names these models. |
| `EnchantingVM` + item/trait/ingredient VMs, `EnchantingIngredientWidget`, `EnchantingItemTableauVM` | `*VM.cs` | Enchanting screen view-models. |
| `CraftingVMExtension` / `RefinementVMExtension` | same | "Refine All" on the vanilla refinement screen. |
| `EnchantingScreen` / `EnchantingState` | same | Gauntlet screen + `GameState`; enter via `EnchantingScreen.Open()`. |
| `EnchantmentBlueprintScript` | same | Inventory-use script on blueprint items. |
| `CraftingPatches` | same | Filters vanilla crafting categories and orders to TOR templates. |

## Public surface — do not rename without updating every consumer

Anything absent is free to restructure.

| Name | Consumed by |
|---|---|
| `EnchantmentBlueprints.Learn` / `.IsKnown` / `.GetKnown` | `CraftingCareerHookRegistrations`, `RunelordCareerButtonBehavior`, Runelord/Runesmith/OrcShaman quests, `InkStory`, `TORConsoleCommands` |
| `EnchantmentBlueprintBehavior` | `TORConsoleCommands` |
| `EnchantmentHelper.GetBlueprintRequirements` / `.GetUnmetRequirement` / `.CreateEnchantedItem` / `.BlueprintRequirement` | `RunelordCareerButtonBehavior`, `OathGoldBehavior`, `TORCustomSettlementCampaignBehavior`, `TORConsoleCommands` |
| `EnchantmentIngredientLootCampaignBehavior` | `TORCustomSettlementCampaignBehavior` |
| `EnchanterHelper.RegisterEnchanterBranch` | `OathGoldBehavior`, `EonirFavorEnvoyTownBehavior`, five `SettlementPOIs` |
| `EnchanterHelper.IsEnchanter` | `HeroExtensions` |
| `EnchanterHelper.SpokeToEnchanter` / `.LearnedEnchantment` | `EnchanterProgressBehavior` |
| `EnchanterProgressBehavior` (type name) | Save data — keyed by type name |
| `TORArtisanDistrictCampaignBehavior.Instance` | `ItemPatches` |
| `RefinementVMExtension` | `ViewModelPatches` |
| `TorItemDuplicationData` | `SaveableTypeDefiners` (save id 16) |

## See also

`Framework/TorEnchantingIngredients`, `Items/ItemTrait`, `Framework/CraftingCareerHooks`.
Strings: `tor_strings.xml` — *priest blessings*, *Enchantment Shop*, *Enchanting UI Messages*.
