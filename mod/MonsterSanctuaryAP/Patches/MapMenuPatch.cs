using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    // Map tracker (same approach as the original Monster Sanctuary client):
    //  - the minimap HUD shows "checked / total" for the current area next to the key count;
    //  - every map cell with unchecked locations gets a marker labelled "N Checks",
    //    removed once the cell is done;
    //  - the map screen adds the area's checks and the goal.
    public static class MapTrackerPatches
    {
        private const int CheckMarkerIcon = 3;

        private static bool Active => ApState.Authenticated && ItemGranter.InGame;

        private static int UncheckedIn(string scene, int x, int y) =>
            MapPins.InCell(scene, x, y).Count(id => ApState.IsSlotLocation(id) && !ApState.IsLocationChecked(id));

        private static bool HasPins(string scene, int x, int y) =>
            MapPins.InCell(scene, x, y).Any(ApState.IsSlotLocation);

        private static void UpdateMarker(MinimapEntry entry, MinimapTileView tile, int index, int x, int y)
        {
            if (entry?.MapData == null || index < 0 || !HasPins(entry.MapData.SceneName, x, y)) return;
            int left = UncheckedIn(entry.MapData.SceneName, x, y);
            if (left == 0)
            {
                if (entry.GetMinimapMarker(index) == CheckMarkerIcon) entry.DeleteMinimapMarker(index);
                if (tile != null && entry.GetMinimapMarker(index) == 0) tile.SetMarker(0);
            }
            else
            {
                entry.SetMinimapMarker(index, CheckMarkerIcon, left == 1 ? "1 Check" : $"{left} Checks");
                tile?.SetMarker(CheckMarkerIcon);
            }
        }

        public static string AreaCounter(string area)
        {
            int total = RoomCheckTracker.GetTotalChecks(area);
            if (total <= 0) return "";
            return $"{RoomCheckTracker.GetCompletedChecks(area),2} / {total,-2}";
        }

        [HarmonyPatch(typeof(MinimapView), "Start")]
        public static class MinimapView_Start
        {
            [HarmonyPrefix]
            public static void Prefix(MinimapView __instance)
            {
                if (__instance.KeyAmount == null || __instance.transform.Find("ChestAmount") != null) return;
                var counter = Object.Instantiate(__instance.KeyAmount.gameObject, __instance.transform);
                counter.name = "ChestAmount";
                counter.transform.localPosition = new Vector3(-13, 21, -0.5f);
            }
        }

        [HarmonyPatch(typeof(MinimapView), "Update")]
        public static class MinimapView_Update
        {
            [HarmonyPostfix]
            public static void Postfix(MinimapView __instance)
            {
                var counter = __instance.transform.Find("ChestAmount");
                if (counter == null) return;
                var mesh = counter.GetComponent<tk2dTextMesh>();
                if (mesh == null) return;
                string text = Active ? AreaCounter(MonsterRandomizer.AreaOf(GameController.Instance.CurrentSceneName)) : "";
                if (mesh.text != text) mesh.text = text;
            }
        }

        [HarmonyPatch(typeof(MinimapTileView), "DisplayTile")]
        public static class MinimapTileView_DisplayTile
        {
            [HarmonyPrefix]
            public static void Prefix(MinimapTileView __instance, MinimapEntry entry, int posX, int posY)
            {
                if (!Active || entry?.MapData == null) return;
                UpdateMarker(entry, null, entry.GetIndex(posX, posY), posX, posY);
            }
        }

        [HarmonyPatch(typeof(MapMenu), "InitMapTiles")]
        public static class MapMenu_InitMapTiles
        {
            [HarmonyPostfix]
            public static void Postfix(MapMenu __instance)
            {
                if (!Active) return;
                var tiles = Traverse.Create(__instance).Field("tiles").GetValue<List<MinimapTileView>>();
                if (tiles == null) return;
                foreach (var tile in tiles)
                {
                    var entry = tile?.MinimapEntry;
                    if (entry?.MapData == null || entry.MapData.IsIndoor) continue;
                    int index = entry.GetTileViewIndex(tile);
                    int width = (int)entry.MapData.Size.x;
                    if (index < 0 || width <= 0) continue;
                    UpdateMarker(entry, tile, index, index % width, index / width);
                }
            }
        }

        private static void AppendSummary(MapMenu menu)
        {
            if (!Active) return;
            string area = MonsterRandomizer.AreaOf(GameController.Instance.CurrentSceneName);
            string goal;
            switch (ItemGranter.GoalType)
            {
                case 1: goal = $"Mad Lord (Key of Power at {ApState.ChampionsRequired} champions: {ItemGranter.ChampionsDefeated()})"; break;
                case 2: goal = $"All champions ({ItemGranter.ChampionsDefeated()} / {ItemGranter.ChampionList.Count})"; break;
                default: goal = "Defeat the Mad Lord"; break;
            }
            string checks = AreaCounter(area).Trim();
            menu.AreaPercentText.maxChars = 150;
            menu.AreaPercentText.text += (checks.Length > 0 ? $"\nChecks: {checks}" : "") + $"\nGoal: {goal}";
        }

        [HarmonyPatch(typeof(MapMenu), "CheckAllAreas")]
        public static class MapMenu_CheckAllAreas
        {
            [HarmonyPostfix]
            public static void Postfix(MapMenu __instance) => AppendSummary(__instance);
        }

        [HarmonyPatch(typeof(MapMenu), "CheckCurrentArea")]
        public static class MapMenu_CheckCurrentArea
        {
            [HarmonyPostfix]
            public static void Postfix(MapMenu __instance) => AppendSummary(__instance);
        }
    }
}
