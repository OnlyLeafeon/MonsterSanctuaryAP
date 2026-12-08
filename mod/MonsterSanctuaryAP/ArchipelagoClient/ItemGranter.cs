using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MonsterSanctuaryAP.Mapping;
using UnityEngine;

namespace MonsterSanctuaryAP.ArchipelagoClient
{
    // Gives received Archipelago items to the player, resends chests opened while
    // offline, and resends the goal. Runs every frame from the plugin's Update().
    public static class ItemGranter
    {
        // ProgressManager values live in the save file, so they survive restarts.
        private const string SaveMarker = "AP_Save";
        private const string GoalKey = "AP_GoalReached";
        private const string AppliedKeyPrefix = "AP_ItemsApplied_";
        private const string VanillaAreaPrefix = "AP_VanillaArea_";
        private const string GiftPrefix = "AP_Gift_";

        // Chest locations checked a moment ago (a scripted chest's gift then needs no second popup).
        public static readonly HashSet<long> RecentChestChecks = new();

        /// <summary>Remembers an NPC gift in the save so it is sent even if it happened offline.</summary>
        public static void RecordGift(long locationId)
        {
            if (InGame) ProgressManager.Instance.SetBool(GiftPrefix + locationId, true, false);
        }
        private const string GoalTypeKey = "AP_GoalType";              // stored as goal + 1 (0 = unknown)
        private const string ChampionsRequiredKey = "AP_ChampionsRequired";
        private const string KeyOfPowerGivenKey = "AP_KeyOfPowerGiven";

        // The 26 counted champion fights (same list as the world's champions.py);
        // slot data overrides it when connected.
        private static readonly string[] DefaultChampions =
        {
            "Raduga", "Goblin King", "Brutus", "King Blob", "Minitaur", "Specter", "Ascendant", "Dracomer",
            "Terradrile", "Elderjel", "Vodinoy", "Asura", "Gryphonix", "Monk", "Steam Golem", "Goblin Pilot",
            "Vertraag", "Akhlut", "Dracozul", "Beetloid", "Aazerach", "Qilin", "Diavola", "Kanko", "Spinner", "Draconoir",
        };
        private static float _nextChampionCheck;

        private static readonly Regex GoldPattern = new(@"^(\d+) G$");
        private static readonly Dictionary<string, string> Aliases = new()
        {
            { "crystalchard", "crystalshard" },   // world item name typo
            { "bluecaveskey", "bluecavekey" },    // game calls it "Blue Cave key"
        };

        private static Dictionary<string, BaseItem> _items;
        private static object _syncedSession;
        private static object _syncedProgress;

        /// <summary>Raised (main thread) when a received item is actually given, once per item per save.</summary>
        public static event Action<Archipelago.MultiClient.Net.Models.ItemInfo> ItemApplied;

        public static bool InGame =>
            GameController.Instance != null && PlayerController.Instance != null &&
            PlayerController.Instance.Inventory != null && ProgressManager.Instance != null;

        /// <summary>True once this save has been played connected to Archipelago.</summary>
        public static bool IsArchipelagoSave => InGame && ProgressManager.Instance.GetBool(SaveMarker);

        private static string AppliedKey => AppliedKeyPrefix + ApState.Seed + "_" + ApState.Slot;

        /// <summary>Goal of this save: from slot data when connected, else as stored in the save (-1 unknown).</summary>
        public static int GoalType => ApState.Authenticated ? ApState.Goal : (InGame ? ProgressManager.Instance.GetInt(GoalTypeKey) - 1 : -1);

        public static IList<string> ChampionList => ApState.Authenticated && ApState.Champions.Count > 0 ? (IList<string>)ApState.Champions : DefaultChampions;

        /// <summary>How many of the counted champions this save has beaten.</summary>
        public static int ChampionsDefeated()
        {
            int count = 0;
            foreach (string name in ChampionList)
            {
                var prefab = MonsterRandomizer.FindPrefab(name);
                var monster = prefab != null ? prefab.GetComponent<Monster>() : null;
                if (monster != null && ProgressManager.Instance.WasChampionKilled(monster)) count++;
            }
            return count;
        }

        // Champion goals work offline too: everything needed is stored in the save.
        private static void CheckChampions()
        {
            if (!IsArchipelagoSave || UnityEngine.Time.unscaledTime < _nextChampionCheck) return;
            _nextChampionCheck = UnityEngine.Time.unscaledTime + 1f;

            int goal = GoalType;
            if (goal != 1 && goal != 2) return;
            int defeated = ChampionsDefeated();

            if (goal == 1 && !ProgressManager.Instance.GetBool(KeyOfPowerGivenKey))
            {
                int required = ApState.Authenticated ? ApState.ChampionsRequired : ProgressManager.Instance.GetInt(ChampionsRequiredKey);
                if (required > 0 && defeated >= required && GameStateManager.Instance != null && GameStateManager.Instance.IsExploring())
                {
                    ProgressManager.Instance.SetBool(KeyOfPowerGivenKey, true, false);
                    GrantWithPopup("Key of Power");
                    MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] {defeated} champions defeated: Key of Power given");
                }
            }
            else if (goal == 2 && defeated >= ChampionList.Count && !ProgressManager.Instance.GetBool(GoalKey))
            {
                MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] All {defeated} champions defeated: goal reached");
                ReachedGoal();
            }
        }

        public static void Tick()
        {
            StoryPatches.Refresh();
            if (InGame) CheckChampions();
            if (!ApState.Authenticated || !InGame) return;

            if (ProgressManager.Instance.GetInt(GoalTypeKey) != ApState.Goal + 1)
                ProgressManager.Instance.SetInt(GoalTypeKey, ApState.Goal + 1);
            if (ProgressManager.Instance.GetInt(ChampionsRequiredKey) != ApState.ChampionsRequired)
                ProgressManager.Instance.SetInt(ChampionsRequiredKey, ApState.ChampionsRequired);

            if (!ProgressManager.Instance.GetBool(SaveMarker))
                ProgressManager.Instance.SetBool(SaveMarker, true, false);
            // Remember Remove Story in the save, so it also applies offline.
            if (ProgressManager.Instance.GetBool(StoryPatches.SaveKey) != ApState.RemoveStory)
                ProgressManager.Instance.SetBool(StoryPatches.SaveKey, ApState.RemoveStory, false);
            // Remember which areas are left out, so chests there stay vanilla offline too.
            foreach (string area in new[] { "Underworld", "ForgottenWorld" })
            {
                bool vanilla = ApState.VanillaAreas.Contains(area);
                if (ProgressManager.Instance.GetBool(VanillaAreaPrefix + area) != vanilla)
                    ProgressManager.Instance.SetBool(VanillaAreaPrefix + area, vanilla, false);
            }

            // Once per connection and loaded save: catch up on offline progress.
            if (!ReferenceEquals(_syncedSession, ApState.Session) || !ReferenceEquals(_syncedProgress, ProgressManager.Instance))
            {
                _syncedSession = ApState.Session;
                _syncedProgress = ProgressManager.Instance;
                SyncOpenedChests();
                if (ProgressManager.Instance.GetBool(GoalKey)) ApState.SendGoal();
            }

            if (GameStateManager.Instance == null || !GameStateManager.Instance.IsExploring()) return;

            // Items go straight into the inventory and the item feed. A popup
            // (if enabled for that kind of item) waits until the player is
            // standing or swimming: a popup freezes input but not gravity, so
            // opening one mid-jump left the player falling.
            var received = ApState.Session.Items.AllItemsReceived;
            int applied = ProgressManager.Instance.GetInt(AppliedKey);
            for (int n = 0; n < 10 && applied < received.Count; n++, applied++)
            {
                ProgressManager.Instance.SetInt(AppliedKey, applied + 1);
                var info = received[applied];
                Grant(info.ItemName, showPopup: false);
                ItemApplied?.Invoke(info);
                Plugins.PluginManager.OnItemApplied(info);
                if (MonsterSanctuaryAPPlugin.WantsPopup(info.Flags)) _pendingPopups.Enqueue(info.ItemName);
            }
            ShowNextPopup();
        }

        private static readonly Queue<string> _pendingPopups = new();

        /// <summary>Gives an item now and shows its popup once it is safe to.</summary>
        public static void GrantWithPopup(string apItemName)
        {
            if (Grant(apItemName, showPopup: false)) _pendingPopups.Enqueue(apItemName);
        }

        /// <summary>Popups only while exploring and standing on the ground or swimming.</summary>
        public static bool CanShowPopup()
        {
            if (!InGame || GameStateManager.Instance == null || !GameStateManager.Instance.IsExploring()) return false;
            var popups = UIController.Instance?.PopupController;
            if (popups == null || popups.IsOpen) return false;
            var physics = PlayerController.Instance.Physics;
            return physics != null && (physics.IsSwimming || physics.PhysObject.Collisions.below);
        }

        private static void ShowNextPopup()
        {
            if (_pendingPopups.Count == 0 || !CanShowPopup()) return;
            ShowItemPopup(_pendingPopups.Dequeue());
        }

        private static void ShowItemPopup(string apItemName)
        {
            var popups = UIController.Instance.PopupController;
            var gold = GoldPattern.Match(apItemName);
            if (gold.Success)
            {
                popups.ShowMessage(Utils.LOCA("Treasure"),
                    string.Format(Utils.LOCA("Obtained {0}"), GameDefines.FormatTextAsGold(gold.Groups[1].Value + " G", forceNormalText: false)));
                return;
            }
            if (AbilityLock.IsUnlockItem(apItemName))
            {
                popups.ShowMessage("Ability Unlock", AbilityLock.ReceivedText(apItemName));
                return;
            }
            BaseItem item = Plugins.PluginManager.IsPluginItem(apItemName) ? null : FindItem(apItemName);
            if (item != null) popups.ShowReceiveItem(item, 1, isChest: false);
            else popups.ShowMessage("Archipelago", "Received " + apItemName);
        }

        /// <summary>True if a chest location is part of this save's seed.</summary>
        /// <summary>True if this save's seed leaves the area's chests out (Include Underworld / Forgotten World off).</summary>
        public static bool IsAreaLeftOut(string area)
        {
            if (ApState.Authenticated) return ApState.VanillaAreas.Contains(area);
            return InGame && ProgressManager.Instance.GetBool(VanillaAreaPrefix + area);
        }

        public static bool IsActiveLocation(long locationId, string sceneName)
        {
            if (ApState.Authenticated) return ApState.IsSlotLocation(locationId);
            string area = MonsterRandomizer.AreaOf(sceneName);
            return !(InGame && ProgressManager.Instance.GetBool(VanillaAreaPrefix + area));
        }

        public static void ReachedGoal()
        {
            if (InGame) ProgressManager.Instance.SetBool(GoalKey, true, false);
            ApState.SendGoal();
        }

        /// <summary>Sends every chest location the save has already opened.</summary>
        public static int SyncOpenedChests()
        {
            var entries = PlayerController.Instance?.Minimap?.Entries;
            if (entries == null) return 0;

            var opened = new List<long>();
            foreach (var entry in entries)
            {
                if (entry?.MapData == null) continue;
                var chests = Locations.GetSceneChests(entry.MapData.SceneName);
                if (chests == null) continue;
                foreach (var chest in chests)
                {
                    if (int.TryParse(chest.Key, out int id) && entry.IsInteractableActivated(id) && ApState.IsSlotLocation(chest.Value))
                        opened.Add(chest.Value);
                }
            }
            foreach (long gift in Locations.GiftLocationIds)
                if (ProgressManager.Instance.GetBool(GiftPrefix + gift) && ApState.IsSlotLocation(gift))
                    opened.Add(gift);
            if (opened.Count > 0) ApState.CheckLocations(opened.ToArray());
            return opened.Count;
        }

        /// <summary>Gives the player the game item for an Archipelago item name.</summary>
        public static bool Grant(string apItemName, bool showPopup)
        {
            if (!InGame || string.IsNullOrEmpty(apItemName)) return false;
            if (Plugins.PluginManager.TryGrant(apItemName, showPopup, out bool pluginGiven)) return pluginGiven;

            // Ability Lock unlock items have no game item: they are counted in the save.
            if (AbilityLock.IsUnlockItem(apItemName))
            {
                AbilityLock.Add(apItemName);
                if (showPopup) UIController.Instance.PopupController.ShowMessage("Ability Unlock", AbilityLock.ReceivedText(apItemName));
                return true;
            }

            var gold = GoldPattern.Match(apItemName);
            if (gold.Success)
            {
                int amount = int.Parse(gold.Groups[1].Value);
                PlayerController.Instance.Gold += amount;
                if (showPopup)
                    UIController.Instance.PopupController.ShowMessage(
                        Utils.LOCA("Treasure"),
                        string.Format(Utils.LOCA("Obtained {0}"), GameDefines.FormatTextAsGold(amount + " G", forceNormalText: false)));
                return true;
            }

            BaseItem item = FindItem(apItemName);
            if (item == null)
            {
                MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] No game item for '{apItemName}'");
                return false;
            }

            PlayerController.Instance.Inventory.AddItem(item, 1, 0);
            if (showPopup) UIController.Instance.PopupController.ShowReceiveItem(item, 1, isChest: false);
            UIController.Instance.Minimap?.UpdateKeys();
            return true;
        }

        public static bool IsGold(string apItemName) => GoldPattern.IsMatch(apItemName ?? "");

        public static BaseItem FindItem(string apItemName)
        {
            BuildItemTable();
            if (_items == null) return null;
            string key = MonsterRandomizer.Normalize(apItemName);
            if (Aliases.TryGetValue(key, out string alias)) key = alias;
            return _items.TryGetValue(key, out var item) ? item : null;
        }

        private static void BuildItemTable()
        {
            if (_items != null && _items.Count > 0) return;
            var worldData = MonsterRandomizer.FindWorldData();
            if (worldData?.Referenceables == null) return;

            // Equipment exists as "Cape", "Cape+1" ... "Cape+5": prefer the base item.
            var candidates = new Dictionary<string, List<BaseItem>>();
            foreach (var referenceable in worldData.Referenceables)
            {
                if (referenceable == null) continue;
                var item = referenceable.gameObject.GetComponent<BaseItem>();
                if (item == null) continue;
                foreach (string name in new[] { item.Name, referenceable.gameObject.name })
                {
                    string key = MonsterRandomizer.Normalize(name);
                    if (key.Length == 0) continue;
                    if (!candidates.TryGetValue(key, out var list)) candidates[key] = list = new List<BaseItem>();
                    if (!list.Contains(item)) list.Add(item);
                }
            }
            _items = candidates.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.OrderBy(i => i.gameObject.name.Contains("+") ? 1 : 0).ThenBy(i => i.gameObject.name.Length).First());
        }
    }
}
