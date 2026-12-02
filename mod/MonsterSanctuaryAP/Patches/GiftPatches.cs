using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;

namespace MonsterSanctuaryAP
{
    // NPC gifts are Archipelago locations: GrantItemsAction (the script node
    // every NPC gift runs through) sends a check instead of giving its vanilla
    // item. Like the original client, a gift is identified by room + action ID.
    // Gifts received offline are stored in the save and sent on reconnect.
    [HarmonyPatch(typeof(GrantItemsAction), "GrantItem")]
    public static class GiftPatches
    {
        [HarmonyPrefix]
        public static bool Prefix(GrantItemsAction __instance, bool showMessage)
        {
            if (__instance == null || GameController.Instance == null) return true;
            if (GameModeManager.Instance != null && GameModeManager.Instance.BraveryMode) return true;

            string scene = GameController.Instance.CurrentSceneName;
            long? locationId = Locations.GetGiftLocationId(scene, __instance.ID);
            if (locationId == null) return true;                                          // not an AP gift
            if (!ApState.Authenticated && !ItemGranter.IsArchipelagoSave) return true;   // plain vanilla save
            if (!ItemGranter.IsActiveLocation(locationId.Value, scene)) return true;      // area left out of this seed

            long id = locationId.Value;
            bool scriptedChest = !Locations.IsGiftLocation(id);   // a chest whose reward is scripted
            if (!scriptedChest) ItemGranter.RecordGift(id);
            ApState.CheckLocation(id);
            MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Gift {__instance.ID} in {scene} -> location {id}");

            // A scripted chest already showed its message when it was opened.
            bool alreadyShown = scriptedChest && ItemGranter.RecentChestChecks.Remove(id);
            if (showMessage)
            {
                if (alreadyShown) __instance.Finish();
                else PopupController.Instance.ShowMessage("Archipelago", ChestPatches.FoundText(id, "gift"), () => __instance.Finish());
            }
            // showMessage == false: the cutscene is being skipped and the caller finishes the node.
            return false;
        }
    }
}
