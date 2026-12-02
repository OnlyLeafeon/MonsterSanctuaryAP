using System.Collections.Generic;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;

namespace MonsterSanctuaryAP
{
    // Remove Story (the "remlore" option): story events that block or slow down
    // exploration count as already seen. Like the original client, each story
    // flag below reads as set (and is then saved as set), so the scene plays
    // out as if the event had already happened. The world's logic already
    // assumes these paths are open.
    public static class StoryPatches
    {
        public const string SaveKey = "AP_RemoveStory";

        // Story flags from the original client's "Plotless" list.
        private static readonly HashSet<string> StoryFlags = new HashSet<string>
        {
            "enableMonsterJournal",
            "KeeperStrongholdTalkEvent",
            "TriggerOnce3200011",          // familiar talks when you enter the stronghold

            "FirstWillEncounter", "LeonardFightsBlob", "FirstAlchemistEncounter", "MinitaurChampion",
            "TalkedToWillInLibrary", "CongratulationsDuelTraining", "EricToBlueCave",

            "JuliaDungeonEncounter", "JuliaWentToWoods",
            "WillDungeonEvent", "WillDungeonEncounter", "WillDungeonEncounter2", "WillDungeonEvent2",
            "WillDungeonEncounter3", "WillDungeonEvent3", "WillDungeonEncounter4",
            "WillResearch", "DungeonRoomExplanationEvent", "WillResearchInformation", "JailAlchemistInformation",

            "SnowyPeaksOldBuran", "SnowyPeaksLakeWarning",

            "CaretakerEvent1", "CaretakerEvent2", "CaretakerEventTrigger", "CaretakerEventTriggerCompleted", "CaretakerEvent4",

            "OstanesJailed",

            "GoblinKingDefeated",
            "HorizonBeachLeonardEvent", "HorizonBeachTreasureHunt", "HorizonBeachLeonardPitEvent",
            "HorizonBeachHelpLeonard", "HorizonBeachLeonardSaved", "HorizonBeachJuliaMaw",
            "HorizonBeachMawEvent", "HorizonBeachMawOpened",
            "TreasureCaveEntranceActivated", "TreasureCaveEntranceActivatedCompleted",

            "MagmaRunestoneSeen", "MagmaTalkedToWill", "TriggerOnce28600039", "MagmaWillLeft",

            "UnderworldBeginsEvent", "UnderworldJuliaEvent", "UnderworldLeonardLostEvent",

            "MysticalWorkshopAlchemistEvent1", "MysticalWorkshopAlchemistEvent2",
        };

        // Story triggers that start a cutscene when walked into: scene -> trigger ID.
        private static readonly Dictionary<string, int> StoryTriggers = new Dictionary<string, int>
        {
            { "MountainPath_North5", 86 },
            { "KeeperStronghold_KeepersTower", 578 },
        };

        /// <summary>True while a save with Remove Story on is loaded.</summary>
        public static bool Active { get; private set; }

        public static bool IsStoryFlag(string name) => name != null && StoryFlags.Contains(name);

        /// <summary>Called every frame: on while connected to a Remove Story seed,
        /// or offline on a save that was last connected to one.</summary>
        public static void Refresh()
        {
            bool active = false;
            if (ItemGranter.InGame && (GameModeManager.Instance == null || !GameModeManager.Instance.BraveryMode))
                active = ApState.Authenticated ? ApState.RemoveStory : ProgressManager.Instance.GetBool(SaveKey);
            Active = active;
        }

        [HarmonyPatch(typeof(ProgressManager), "GetBool")]
        public static class StoryFlagsRead
        {
            [HarmonyPostfix]
            public static void Postfix(ProgressManager __instance, string name, ref bool __result)
            {
                if (__result || !Active || !IsStoryFlag(name)) return;
                __instance.SetBool(name, true, false);
                __result = true;
            }
        }

        [HarmonyPatch(typeof(PositionByVariable), "UpdatePosition")]
        public static class StoryPositions
        {
            [HarmonyPrefix]
            public static void Prefix(PositionByVariable __instance)
            {
                if (!Active || !IsStoryFlag(__instance.VariableName) || ProgressManager.Instance == null) return;
                if (ProgressManager.Instance.GetInt(__instance.VariableName) == 0)
                    ProgressManager.Instance.SetInt(__instance.VariableName, 1);
            }
        }

        [HarmonyPatch(typeof(TouchTrigger), "Touch")]
        public static class StoryTriggersOff
        {
            [HarmonyPrefix]
            public static bool Prefix(TouchTrigger __instance)
            {
                if (!Active || GameController.Instance == null) return true;
                return !(StoryTriggers.TryGetValue(GameController.Instance.CurrentSceneName ?? "", out int id) && __instance.ID == id);
            }
        }
    }
}
