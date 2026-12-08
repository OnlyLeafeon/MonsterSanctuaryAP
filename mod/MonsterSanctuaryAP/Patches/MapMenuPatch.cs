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

        private static List<long> UncheckedIn(string scene, int x, int y) =>
            MapPins.InCell(scene, x, y).Where(id => ApState.IsSlotLocation(id) && !ApState.IsLocationChecked(id)).ToList();

        // Marker colours: something in logic / only "maybe" (rules the game can't
        // read, e.g. from a plugin's code) / nothing in logic yet.
        private static readonly Color InLogicColor = new Color(0.35f, 1f, 0.35f);
        private static readonly Color MaybeColor = new Color(1f, 0.85f, 0.3f);
        private static readonly Color OutOfLogicColor = new Color(0.55f, 0.35f, 0.35f);

        private static void CountLogic(List<long> ids, out int inLogic, out int maybe)
        {
            inLogic = maybe = 0;
            foreach (long id in ids)
            {
                var status = LogicTracker.Get(id);
                if (status == LogicTracker.Status.InLogic) inLogic++;
                else if (status == LogicTracker.Status.Maybe) maybe++;
            }
        }

        public static string Label(List<long> ids)
        {
            string label = ids.Count == 1 ? "1 Check" : $"{ids.Count} Checks";
            if (!LogicTracker.HasData) return label;
            CountLogic(ids, out int inLogic, out int maybe);
            return label + (maybe > 0 ? $" ({inLogic} in logic, {maybe} maybe)" : $" ({inLogic} in logic)");
        }

        private static bool HasPins(string scene, int x, int y) =>
            MapPins.InCell(scene, x, y).Any(ApState.IsSlotLocation);

        private static void UpdateMarker(MinimapEntry entry, MinimapTileView tile, int index, int x, int y)
        {
            if (entry?.MapData == null || index < 0 || !HasPins(entry.MapData.SceneName, x, y)) return;
            var open = UncheckedIn(entry.MapData.SceneName, x, y);
            if (open.Count == 0)
            {
                if (entry.GetMinimapMarker(index) == CheckMarkerIcon) entry.DeleteMinimapMarker(index);
                if (tile != null && entry.GetMinimapMarker(index) == 0) tile.SetMarker(0);
            }
            else
            {
                entry.SetMinimapMarker(index, CheckMarkerIcon, Label(open));
                tile?.SetMarker(CheckMarkerIcon);
            }
        }

        public static string AreaCounter(string area)
        {
            int total = RoomCheckTracker.GetTotalChecks(area);
            if (total <= 0) return "";
            return $"{RoomCheckTracker.GetCompletedChecks(area),2} / {total,-2}";
        }

        // Unchecked locations of an area that are in logic, for the map screen.
        public static string AreaInLogic(string area)
        {
            if (!LogicTracker.HasData) return "";
            var open = Locations.GetRegionLocationIds(area).Where(id => ApState.IsSlotLocation(id) && !ApState.IsLocationChecked(id)).ToList();
            CountLogic(open, out int inLogic, out int maybe);
            return maybe > 0 ? $"{inLogic} in logic, {maybe} maybe" : $"{inLogic} in logic";
        }

        private static readonly AccessTools.FieldRef<MinimapTileView, int> TileX = AccessTools.FieldRefAccess<MinimapTileView, int>("posX");
        private static readonly AccessTools.FieldRef<MinimapTileView, int> TileY = AccessTools.FieldRefAccess<MinimapTileView, int>("posY");

        // Tints the check marker by logic state (runs after the game colours it).
        [HarmonyPatch(typeof(MinimapTileView), "SetMarker")]
        public static class MinimapTileView_SetMarker
        {
            [HarmonyPostfix]
            public static void Postfix(MinimapTileView __instance, int index)
            {
                if (index != CheckMarkerIcon || !Active || !LogicTracker.HasData || __instance.Icon == null) return;
                var entry = __instance.MinimapEntry;
                if (entry?.MapData == null) return;
                var ids = UncheckedIn(entry.MapData.SceneName, TileX(__instance), TileY(__instance));
                if (ids.Count == 0) return;
                CountLogic(ids, out int inLogic, out int maybe);
                __instance.Icon.color = inLogic > 0 ? InLogicColor : maybe > 0 ? MaybeColor : OutOfLogicColor;
            }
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
            string inLogic = AreaInLogic(area);
            if (checks.Length > 0 && inLogic.Length > 0) checks += $" ({inLogic})";
            menu.AreaPercentText.maxChars = 200;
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
