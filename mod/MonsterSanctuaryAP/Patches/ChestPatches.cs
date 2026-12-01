using System.Reflection;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;

namespace MonsterSanctuaryAP
{
    // Chests that are Archipelago locations send a check instead of giving their
    // vanilla contents. Mirrors Chest.OpenChest so the chest still shows as open
    // and is saved as opened; chests opened offline are sent on the next connect.
    [HarmonyPatch(typeof(Chest), "OpenChest")]
    public static class ChestPatches
    {
        private static readonly FieldInfo StateField = AccessTools.Field(typeof(Chest), "state");

        [HarmonyPrefix]
        public static bool Prefix(Chest __instance)
        {
            if (__instance == null || __instance.BraveryChest) return true;

            long? locationId = Locations.GetLocationId(__instance.gameObject.scene.name, __instance.ID.ToString());
            if (locationId == null) return true;                                   // not an AP location
            if (!ApState.Authenticated && !ItemGranter.IsArchipelagoSave) return true;  // plain vanilla save
            if (!ItemGranter.IsActiveLocation(locationId.Value, __instance.gameObject.scene.name)) return true;  // area left out of this seed

            (StateField?.GetValue(__instance) as StateMachine<Chest.States>)?.SetState(Chest.States.Open);
            GameStateManager.Instance.EndCinematic(__instance);

            ApState.CheckLocation(locationId.Value);
            ShowFoundMessage(locationId.Value);

            SFXController.Instance.PlaySFX(__instance.SFXGetReward, __instance.GetRewardVolume);
            PlayerController.Instance.Minimap.CurrentEntry.ActivateInteractable(__instance.ID);
            MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Chest {__instance.ID} in {__instance.gameObject.scene.name} -> location {locationId.Value}");
            return false;
        }

        private static void ShowFoundMessage(long locationId)
        {
            var popups = UIController.Instance.PopupController;
            if (!ApState.Authenticated)
            {
                popups.ShowMessage("Archipelago", "Not connected. This chest will be sent when you reconnect.");
                return;
            }

            var scouted = ApState.GetScouted(locationId);
            if (scouted == null || scouted.Player == null)
            {
                popups.ShowMessage("Archipelago", "Sent an item to the multiworld.");
                return;
            }

            // Our own items arrive through the server and get the normal item popup.
            if (scouted.Player.Slot == ApState.Slot) return;

            string receiver = scouted.Player.Alias ?? scouted.Player.Name;
            popups.ShowMessage("Archipelago", $"Found {scouted.ItemDisplayName ?? scouted.ItemName} for {receiver}.");
        }
    }

    [HarmonyPatch(typeof(EndCreditsScene), "Start")]
    public static class GoalPatch
    {
        // The end-credits scene only plays after the Mad Lord is defeated.
        [HarmonyPrefix]
        public static void Prefix()
        {
            if (GameController.Instance == null) return;
            if (!ApState.Authenticated && !ItemGranter.IsArchipelagoSave) return;
            if (ItemGranter.GoalType == 2) return;   // "all champions": the Mad Lord is not the goal
            MonsterSanctuaryAPPlugin.Log.LogInfo("[AP] Mad Lord defeated: goal reached");
            ItemGranter.ReachedGoal();
        }
    }
}
