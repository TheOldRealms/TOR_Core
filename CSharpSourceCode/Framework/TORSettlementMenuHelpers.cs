using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem.GameMenus;

namespace TOR_Core.Framework
{
    public static class TORSettlementMenuHelpers
    {
        public static void RearrangeTownMenus(GameMenu menu, string entryId, string targetEntryId, bool above = false)
        {
            TOR_Core.Utilities.TORCommon.Log($"[SPIKE] RearrangeTownMenus: enter entryId={entryId} targetEntryId={targetEntryId}", NLog.LogLevel.Info);
            if (menu == null) { TOR_Core.Utilities.TORCommon.Log("[SPIKE] RearrangeTownMenus: menu==null, returning", NLog.LogLevel.Info); return; }

            var field = AccessTools.Field(typeof(GameMenu), "_menuItems");
            TOR_Core.Utilities.TORCommon.Log($"[SPIKE] RearrangeTownMenus: _menuItems field={(field == null ? "NULL" : "found")}", NLog.LogLevel.Info);
            var options = field?.GetValue(menu) as List<GameMenuOption>;
            if (options == null) { TOR_Core.Utilities.TORCommon.Log("[SPIKE] RearrangeTownMenus: options==null, returning", NLog.LogLevel.Info); return; }

            var targetEntry = options.FirstOrDefault(x => x.IdString == targetEntryId);
            var entry = options.FirstOrDefault(x => x.IdString == entryId);

            if (targetEntry != null && entry != null)
            {
                int positionEntryIndex = -1;
                int entryEntryIndex = -1;
                List<GameMenuOption> newOptions = new List<GameMenuOption>();

                for (int i = 0; i < options.Count; i++)
                {
                    var option = options[i];
                    if (option == targetEntry)
                    {
                        positionEntryIndex = i;
                    }
                    else if (option == entry)
                    {
                        entryEntryIndex = i;
                        continue;
                    }

                    var shift = above ? -1 : 1;
                    if (positionEntryIndex > -1 && i == positionEntryIndex + 1)
                    {
                        newOptions.Add(options[entryEntryIndex]);
                    }
                    newOptions.Add(option);
                }

                AccessTools.Field(typeof(GameMenu), "_menuItems").SetValue(menu, newOptions);
            }
        }
    }
}