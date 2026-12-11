using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using eradev.monstersanctuary.ModsMenuNS;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    public class MonsterSanctuaryAPPlugin : BaseUnityPlugin
    {
        public const string PluginGUID = "com.slotlock.monstersanctuaryap";
        public const string PluginName = "MonsterSanctuaryAP";
        public const string PluginVersion = "0.3.3";

        internal static ManualLogSource Log;
        private Harmony harmony;

        public static event Action<int> OnChestOpened;

        internal static ConfigEntry<string> CfgHost;
        internal static ConfigEntry<string> CfgSlot;
        internal static ConfigEntry<string> CfgPassword;

        internal static ConfigEntry<int> CfgExpMultiplier;
        internal static ConfigEntry<bool> CfgPopupProgression, CfgPopupUseful, CfgPopupFiller, CfgPopupTrap;

        /// <summary>Whether a received item of this kind gets a popup (it always goes into the item feed).</summary>
        public static bool WantsPopup(Archipelago.MultiClient.Net.Enums.ItemFlags flags)
        {
            if ((flags & Archipelago.MultiClient.Net.Enums.ItemFlags.Trap) != 0) return CfgPopupTrap?.Value ?? true;
            if ((flags & Archipelago.MultiClient.Net.Enums.ItemFlags.Advancement) != 0) return CfgPopupProgression?.Value ?? true;
            if ((flags & Archipelago.MultiClient.Net.Enums.ItemFlags.NeverExclude) != 0) return CfgPopupUseful?.Value ?? false;
            return CfgPopupFiller?.Value ?? false;
        }

        // Read by ExpMultiplierPatch; saved in the BepInEx config file.
        public static int _expmult = 1;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo($"{PluginName} version {PluginVersion} is loading...");

            CfgHost = Config.Bind("Connection", "HostName", "", "Archipelago server address (e.g. archipelago.gg:38281)");
            CfgSlot = Config.Bind("Connection", "SlotName", "", "Your slot name");
            CfgPassword = Config.Bind("Connection", "Password", "", "Server password (leave blank if none)");
            CfgExpMultiplier = Config.Bind("Gameplay", "ExpMultiplier", 1, "Multiplies experience from battles (1 = normal)");
            _expmult = Math.Max(1, CfgExpMultiplier.Value);
            CfgPopupProgression = Config.Bind("Notifications", "PopupProgression", true, "Show a popup for received progression items");
            CfgPopupUseful = Config.Bind("Notifications", "PopupUseful", false, "Show a popup for received useful items");
            CfgPopupFiller = Config.Bind("Notifications", "PopupFiller", false, "Show a popup for received filler items");
            CfgPopupTrap = Config.Bind("Notifications", "PopupTrap", true, "Show a popup for received traps");

            ModsMenu.RegisterOptionsEvt += (_, _) =>
            {
                ModsMenu.TryAddOption(
                    modName: PluginName,
                    optionName: "EXP Multiplication",
                    displayValueFunc: () => _expmult.ToString(),
                    possibleValuesFunc: () => new List<string> { "1", "2", "3", "5", "10", "100", "1000", "10000", "100000" },

                    // Use the string selection callback to parse and set your value safely!
                    onValueSelectFunc: (string selectedValue) =>
                    {
                        if (int.TryParse(selectedValue, out int result))
                        {
                            _expmult = result;
                            CfgExpMultiplier.Value = result;
                            ModsMenu.LogInfo($"Value updated to: {_expmult}");
                        }
                    },

                    // This is safe to leave null now that onValueSelectFunc is defined
                    onValueChangeFunc: null,

                    setDefaultValueFunc: () =>
                    {
                        _expmult = 1;
                        CfgExpMultiplier.Value = 1;
                    }
                );
            };

            try
            {
                harmony = new Harmony(PluginGUID);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                Log.LogInfo("Harmony patches applied successfully!");
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to initialize Harmony patches: {ex.Message}");
            }

            GameController.LevelCap = 100;

            MonsterSanctuaryAP.Mapping.Locations.Load();
            MonsterSanctuaryAP.Mapping.MapPins.Load();
            // Plugins (.mspl in the msplugins folder next to this DLL) after the
            // built-in locations, so they can add to them.
            Plugins.PluginManager.Load();
            RoomCheckTracker.Load();

            CreateUI();
        }

        private void Update()
        {
            MainThread.RunPending();
            GameplayFixes.EnsureSpectralRewards();
            try { ItemGranter.Tick(); }
            catch (Exception ex) { Log.LogError($"[AP] Item delivery failed: {ex}"); }
            Plugins.PluginManager.Tick();
        }

        private void CreateUI()
        {
            if (Patcher.UI != null)
                return;

            var guiObject = new GameObject("Archipelago UI");
            guiObject.AddComponent<ArchipelagoUI>();
            UnityEngine.Object.DontDestroyOnLoad(guiObject);
            Patcher.UI = guiObject.GetComponent<ArchipelagoUI>();

            Log.LogInfo("Archipelago UI created");
        }

        internal static void TriggerChestOpened(int chestId)
        {
            OnChestOpened?.Invoke(chestId);
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
        }
    }

    public static class Patcher
    {
        public static ArchipelagoUI UI { get; set; }
    }
}
