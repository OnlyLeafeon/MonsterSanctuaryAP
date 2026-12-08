using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    // Monster journal: a "Where to find" section at the top of each monster's
    // lore pages, built from the slot's monster placement (slot data
    // "monster_locations"). Areas are listed with how many rooms have the
    // monster and whether one of them is in logic; champion fights, starter
    // choices and egg items are listed too, and with Ability Lock on, what the
    // monster needs to use its explore ability. Monsters not seen yet keep
    // their stats hidden but show their name and this section.
    public static class MonsterJournalPatch
    {
        private static readonly Dictionary<string, string> AreaNames = new Dictionary<string, string>
        {
            ["MountainPath"] = "Mountain Path", ["BlueCave"] = "Blue Caves", ["StrongholdDungeon"] = "Stronghold Dungeon",
            ["SnowyPeaks"] = "Snowy Peaks", ["SunPalace"] = "Sun Palace", ["AncientWoods"] = "Ancient Woods",
            ["HorizonBeach"] = "Horizon Beach", ["MagmaChamber"] = "Magma Chamber", ["MysticalWorkshop"] = "Mystical Workshop",
            ["Underworld"] = "Underworld", ["BlobBurg"] = "Blob Burg", ["ForgottenWorld"] = "Forgotten World",
            ["AbandonedTower"] = "Abandoned Tower", ["KeeperStronghold"] = "Keeper Stronghold", ["EternitysEnd"] = "Eternity's End",
        };

        public static bool HasData => ApState.MonsterLocations.Count > 0;

        private static string AreaName(string area) =>
            AreaNames.TryGetValue(area, out var name) ? name
                : System.Text.RegularExpressions.Regex.Replace(area, "(?<=[a-z])(?=[A-Z])", " ");

        // Green: in logic now. Red: not yet. Plain: the seed has no logic data.
        private static string Mark(string text, bool? inLogic) =>
            inLogic == true ? GameDefines.FormatTextAsGreen(text + " (in logic)", true)
            : inLogic == false ? GameDefines.FormatTextAsRed(text)
            : text;

        private static bool? AnyInLogic(IEnumerable<string> scenes)
        {
            bool? result = null;
            foreach (string scene in scenes)
            {
                bool? room = LogicTracker.IsRoomInLogic(scene);
                if (room == true) return true;
                if (room == false) result = false;
            }
            return result;
        }

        public static string LocationText(Monster monster)
        {
            string name = AbilityLock.NameOf(monster);
            var lines = new List<string>();
            if (name != null && ApState.MonsterLocations.TryGetValue(name, out var kinds))
            {
                if (kinds.TryGetValue("wild", out var wild))
                {
                    foreach (var area in wild.GroupBy(MonsterRandomizer.AreaOf).OrderBy(g => g.Key))
                    {
                        int rooms = area.Count();
                        lines.Add("- " + Mark($"{AreaName(area.Key)}: {rooms} room{(rooms == 1 ? "" : "s")}", AnyInLogic(area)));
                    }
                }
                if (kinds.TryGetValue("champion", out var champion))
                    foreach (var area in champion.GroupBy(MonsterRandomizer.AreaOf).OrderBy(g => g.Key))
                        lines.Add("- " + Mark($"Champion fight in {AreaName(area.Key)}", AnyInLogic(area)));
            }
            if (name != null && ApState.SlotData.TryGetValue("startran", out var startran) && Convert.ToInt32(startran) != 0
                && ApState.Starters.Contains(name))
                lines.Add("- Starting familiar choice");
            if (name != null && ApState.EggItems.TryGetValue(name, out var egg))
                lines.Add("- Archipelago item: " + GameDefines.FormatTextAsInfo(egg, true));
            if (lines.Count == 0) lines.Add("- Not met anywhere in this seed (evolve or hatch it)");

            string text = GameDefines.FormatTextAsInfo("Where to find:") + "\n" + string.Join("\n", lines.ToArray());
            if (AbilityLock.Enabled)
            {
                string needs = AbilityLock.RequirementText(name);
                if (needs.Length > 0) text += "\n\n" + GameDefines.FormatTextAsInfo("Ability Lock:") + GameDefines.GetSpaceChar() + needs;
            }
            return text;
        }

        private static void ShowPages(MonsterJournal journal, string text, List<string> trimmedLore)
        {
            var traverse = Traverse.Create(journal);
            trimmedLore.Clear();
            if (OptionsManager.Instance.IsAsianLanguage()) traverse.Method("ProcessAsianText", text).GetValue();
            else traverse.Method("ProcessTextSegment", text, 350).GetValue();
            journal.Pager.SetActive(trimmedLore.Count > 1);
        }

        [HarmonyPatch(typeof(MonsterJournal), "ProcessLoreText")]
        public static class ProcessLoreTextPatch
        {
            [HarmonyPrefix]
            public static bool Prefix(MonsterJournal __instance, Monster monster, MonsterLore lore, List<string> ___TrimmedLore)
            {
                if (!HasData || monster == null || lore == null) return true;
                string text = LocationText(monster)
                    + "\n\n" + GameDefines.FormatTextAsInfo(Utils.LOCA("Bio:")) + GameDefines.GetSpaceChar() + Utils.LocalizeString(lore.Bio, monster.Name + "_Bio")
                    + "\n\n" + GameDefines.FormatTextAsInfo(Utils.LOCA("History:")) + GameDefines.GetSpaceChar() + Utils.LocalizeString(lore.History, monster.Name + "_Lore");
                ShowPages(__instance, text, ___TrimmedLore);
                return false;
            }
        }

        // Monsters without lore shown (not seen / not hatched yet): put the
        // location section where "???" would be, and show the name.
        [HarmonyPatch(typeof(MonsterJournal), "OnMenuItemHovered")]
        public static class OnMenuItemHoveredPatch
        {
            [HarmonyPostfix]
            public static void Postfix(MonsterJournal __instance, MenuListItem menuItem, List<string> ___TrimmedLore, Vector3 ___originalLorePosition)
            {
                if (!HasData || ___TrimmedLore.Count > 0) return;
                Monster monster = menuItem?.GetComponent<MonsterButton>()?.Monster;
                if (monster == null) return;
                if (__instance.NameText.text.EndsWith("???"))
                    __instance.NameText.text = __instance.NameText.text.Substring(0, __instance.NameText.text.Length - 3) + monster.GetName();
                ShowPages(__instance, LocationText(monster), ___TrimmedLore);
                if (___TrimmedLore.Count == 0) return;
                Traverse.Create(__instance).Method("UpdateLoreText", 0).GetValue();
                __instance.LoreText.transform.localPosition = ___originalLorePosition;
                // TextAnchor.UpperLeft (0); set by reflection to avoid referencing the text module.
                var anchor = AccessTools.Property(__instance.LoreText.GetType(), "anchor");
                anchor?.SetValue(__instance.LoreText, Enum.ToObject(anchor.PropertyType, 0), null);
            }
        }
    }
}
