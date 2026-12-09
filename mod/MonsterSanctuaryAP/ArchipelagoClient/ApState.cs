using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.BounceFeatures.DeathLink;
using Archipelago.MultiClient.Net.Models;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MonsterSanctuaryAP.ArchipelagoClient
{
    public static class ApState
    {
        public const string GameName = "Monster Sanctuary";

        public static ArchipelagoSession Session { get; private set; }
        public static bool Authenticated { get; private set; }
        public static bool IsConnected => Session?.Socket?.Connected ?? false;
        public static bool IsConnecting { get; private set; }
        public static string LastError { get; private set; }

        public static string Seed
        {
            get
            {
                if (Session == null || !Authenticated) return null;
                return Session.RoomState?.Seed;
            }
        }

        public static int Slot => Authenticated ? Session.ConnectionInfo.Slot : -1;

        // Raised on the main thread for every item this slot receives (live only).
        public static event Action<ItemInfo> ItemReceived;

        // Raised on the main thread when this slot finds an item for someone else.
        public static event Action<ItemInfo, string> ItemSent;

        public static Dictionary<string, object> SlotData { get; private set; } = new();

        // Area key -> { vanilla monster : replacement }, chosen by the world.
        public static Dictionary<string, Dictionary<string, string>> MonsterMap { get; private set; } = new();

        // Monsters offered instead of the spectral familiars (empty: vanilla).
        public static List<string> Starters { get; private set; } = new();

        /// <summary>Ability Lock mode (0 = off) and, per monster, the unlock items (item, count) it needs.</summary>
        public static int AbilityLockMode { get; private set; }
        public static Dictionary<string, List<KeyValuePair<string, int>>> AbilityRequirements { get; private set; } = new();

        /// <summary>Monster -> "wild" / "champion" -> rooms (scenes) where it is met; eggs that are AP items.</summary>
        public static Dictionary<string, Dictionary<string, List<string>>> MonsterLocations { get; private set; } = new();
        /// <summary>Randomize Champions: champion room -> (vanilla champion, champion fought there).</summary>
        public static Dictionary<string, KeyValuePair<string, string>> ChampionMap { get; private set; } = new();
        public static Dictionary<string, string> EggItems { get; private set; } = new();

        public static bool SkillTreeRando { get; private set; }

        // Goal from slot data: 0 = Mad Lord, 1 = Mad Lord after N champions
        // (Key of Power given at N), 2 = all champions.
        public static bool AlwaysDropEgg { get; private set; }
        public static bool RemoveStory { get; private set; }
        public static bool DeathLinkEnabled { get; private set; }
        private static Archipelago.MultiClient.Net.BounceFeatures.DeathLink.DeathLinkService _deathLink;

        // Raised on the main thread when another player's death arrives (shown in the feed).
        public static event Action<string, string> DeathReceived;

        public static void SendDeathLink(string cause)
        {
            if (!Authenticated || !DeathLinkEnabled || _deathLink == null) return;
            try
            {
                string me = Session.Players.GetPlayerName(Slot) ?? "Monster Sanctuary";
                _deathLink.SendDeathLink(new Archipelago.MultiClient.Net.BounceFeatures.DeathLink.DeathLink(me, cause));
            }
            catch (Exception ex) { Debug.LogError($"[AP] Failed to send DeathLink: {ex.Message}"); }
        }

        public static int Goal { get; private set; }
        public static int ChampionsRequired { get; private set; }
        public static List<string> Champions { get; private set; } = new();

        // This slot's locations (options can leave whole areas out).
        private static HashSet<long> _slotLocations = new();

        /// <summary>True if the location exists in this slot's seed.</summary>
        public static bool IsSlotLocation(long locationId)
        {
            lock (_slotLocations) return _slotLocations.Contains(locationId);
        }

        /// <summary>Areas whose chests keep vanilla contents in this seed (from slot data).</summary>
        public static List<string> VanillaAreas { get; private set; } = new();

        // Location id -> what is there, from scouting all of this slot's locations.
        private static readonly Dictionary<long, ScoutedItemInfo> _scouted = new();

        public static ScoutedItemInfo GetScouted(long locationId)
        {
            lock (_scouted) return _scouted.TryGetValue(locationId, out var info) ? info : null;
        }

        private static void ReadSlotData(Dictionary<string, object> slotData)
        {
            SlotData = slotData ?? new Dictionary<string, object>();
            MonsterMap = SlotData.TryGetValue("monster_map", out var map) && map != null
                ? JObject.FromObject(map).ToObject<Dictionary<string, Dictionary<string, string>>>()
                : new Dictionary<string, Dictionary<string, string>>();
            Starters = SlotData.TryGetValue("starters", out var starters) && starters != null
                ? JArray.FromObject(starters).ToObject<List<string>>()
                : new List<string>();
            SkillTreeRando = SlotData.TryGetValue("skillran", out var skill) && Convert.ToInt32(skill) != 0;
            Goal = SlotData.TryGetValue("goal", out var goal) ? Convert.ToInt32(goal) : 0;
            AlwaysDropEgg = SlotData.TryGetValue("eggdrop", out var egg) && Convert.ToInt32(egg) != 0;
            RemoveStory = SlotData.TryGetValue("remlore", out var lore) && Convert.ToInt32(lore) != 0;
            DeathLinkEnabled = SlotData.TryGetValue("death_link", out var death) && Convert.ToInt32(death) != 0;
            ChampionsRequired = SlotData.TryGetValue("champreq", out var req) ? Convert.ToInt32(req) : 0;
            Champions = SlotData.TryGetValue("champions", out var champs) && champs != null
                ? JArray.FromObject(champs).ToObject<List<string>>()
                : new List<string>();
            VanillaAreas = new List<string>();
            if (SlotData.TryGetValue("underche", out var under) && Convert.ToInt32(under) == 0) VanillaAreas.Add("Underworld");
            if (SlotData.TryGetValue("forgeche", out var forgotten) && Convert.ToInt32(forgotten) == 0) VanillaAreas.Add("ForgottenWorld");
            Mapping.LogicTracker.Load(SlotData.TryGetValue("logic", out var logic) ? logic : null);
            AbilityLockMode = SlotData.TryGetValue("ability_lock", out var lockMode) && lockMode != null ? Convert.ToInt32(lockMode) : 0;
            AbilityRequirements = new Dictionary<string, List<KeyValuePair<string, int>>>();
            if (SlotData.TryGetValue("ability_requirements", out var reqs) && reqs != null)
                foreach (var monster in JObject.FromObject(reqs))
                    AbilityRequirements[monster.Key] = monster.Value
                        .Select(pair => new KeyValuePair<string, int>((string)pair[0], (int)pair[1])).ToList();
            MonsterLocations = SlotData.TryGetValue("monster_locations", out var locs) && locs != null
                ? JObject.FromObject(locs).ToObject<Dictionary<string, Dictionary<string, List<string>>>>()
                : new Dictionary<string, Dictionary<string, List<string>>>();
            EggItems = SlotData.TryGetValue("egg_items", out var eggs) && eggs != null
                ? JObject.FromObject(eggs).ToObject<Dictionary<string, string>>()
                : new Dictionary<string, string>();
            ChampionMap = new Dictionary<string, KeyValuePair<string, string>>();
            if (SlotData.TryGetValue("champion_map", out var champs2) && champs2 != null)
                foreach (var room in JObject.FromObject(champs2))
                    ChampionMap[room.Key] = new KeyValuePair<string, string>((string)room.Value["from"], (string)room.Value["to"]);
            MonsterRandomizer.Reset();
        }

        /// <summary>Connects and logs in, blocking the calling thread. Returns true on success.</summary>
        public static bool Connect(string hostName, string slotName, string password)
        {
            Disconnect();
            LastError = null;

            try
            {
                string host = (hostName ?? "").Trim();
                int port = 38281;
                int colon = host.LastIndexOf(':');
                if (colon > 0 && int.TryParse(host.Substring(colon + 1), out int parsed))
                {
                    port = parsed;
                    host = host.Substring(0, colon);
                }

                var session = ArchipelagoSessionFactory.CreateSession(host, port);
                var result = session.TryConnectAndLogin(
                    GameName, slotName, ItemsHandlingFlags.AllItems, new Version(0, 6, 7),
                    null, null, string.IsNullOrEmpty(password) ? null : password, true);

                if (result is LoginSuccessful login)
                {
                    Session = session;
                    ReadSlotData(login.SlotData);
                    lock (_slotLocations) _slotLocations = new HashSet<long>(session.Locations.AllLocations);
                    Authenticated = true;
                    session.Items.ItemReceived += OnItemReceived;
                    session.MessageLog.OnMessageReceived += OnMessage;
                    ScoutAllLocations();
                    MainThread.Post(Plugins.PluginManager.OnConnected);
                    if (DeathLinkEnabled)
                    {
                        _deathLink = session.CreateDeathLinkService();
                        _deathLink.OnDeathLinkReceived += link =>
                            MainThread.Post(() => DeathReceived?.Invoke(link.Source, link.Cause));
                        _deathLink.EnableDeathLink();
                    }
                    return true;
                }

                LastError = result is LoginFailure failure ? string.Join(", ", failure.Errors) : "Login failed";
                Debug.LogError($"[AP] Login failed: {LastError}");
                try { session.Socket.Disconnect(); } catch { }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Debug.LogError($"[AP] Connection error: {ex.Message}");
            }

            Authenticated = false;
            return false;
        }

        /// <summary>Connects on a background thread; onDone runs on the main thread.</summary>
        public static void ConnectAsync(string hostName, string slotName, string password, Action<bool> onDone)
        {
            if (IsConnecting) return;
            IsConnecting = true;
            var thread = new Thread(() =>
            {
                bool ok = Connect(hostName, slotName, password);
                MainThread.Post(() =>
                {
                    IsConnecting = false;
                    onDone?.Invoke(ok);
                });
            }) { IsBackground = true, Name = "Archipelago connect" };
            thread.Start();
        }

        private static void ScoutAllLocations()
        {
            var ids = Session.Locations.AllLocations.ToArray();
            if (ids.Length == 0) return;
            Session.Locations.ScoutLocationsAsync(found =>
            {
                lock (_scouted)
                {
                    foreach (var pair in found) _scouted[pair.Key] = pair.Value;
                }
            }, false, ids);
        }

        private static void OnItemReceived(ReceivedItemsHelper helper)
        {
            while (helper.Any())
            {
                var item = helper.DequeueItem();
                MainThread.Post(() => ItemReceived?.Invoke(item));
            }
        }

        private static void OnMessage(LogMessage message)
        {
            if (message is ItemSendLogMessage send && send.IsSenderTheActivePlayer && !send.IsReceiverTheActivePlayer)
            {
                string receiver = send.Receiver?.Alias ?? send.Receiver?.Name ?? "someone";
                MainThread.Post(() => ItemSent?.Invoke(send.Item, receiver));
            }
        }

        public static void SendGoal()
        {
            if (!Authenticated) return;
            try { Session.SetGoalAchieved(); }
            catch (Exception ex) { Debug.LogError($"[AP] Failed to send goal: {ex.Message}"); }
        }

        public static int GetSeedHash()
        {
            string seed = Seed;
            if (string.IsNullOrEmpty(seed)) return 0;
            unchecked
            {
                uint hash = 2166136261;
                for (int i = 0; i < seed.Length; i++)
                {
                    hash ^= seed[i];
                    hash *= 16777619;
                }
                return (int)hash;
            }
        }

        public static bool IsLocationChecked(long locationId)
        {
            return Session != null && Session.Locations.AllLocationsChecked.Contains(locationId);
        }

        public static void CheckLocation(long locationId)
        {
            CheckLocations(locationId);
        }

        public static void CheckLocations(params long[] locationIds)
        {
            if (!IsConnected || !Authenticated) return;

            long[] toCheck = locationIds.Where(id => !IsLocationChecked(id)).ToArray();
            if (toCheck.Length == 0) return;
            Plugins.PluginManager.OnLocationsChecked(toCheck);

            try
            {
                Session.Locations.CompleteLocationChecksAsync(
                    ok => { if (!ok) Debug.LogError("[AP] Server did not accept location checks"); },
                    toCheck);
            }
            catch (Exception ex) { Debug.LogError($"[AP] Failed to send checks: {ex}"); }
        }

        public static void Disconnect()
        {
            if (Session != null)
            {
                try
                {
                    Session.Items.ItemReceived -= OnItemReceived;
                    Session.MessageLog.OnMessageReceived -= OnMessage;
                    Session.Socket.Disconnect();
                }
                catch { }
                Session = null;
            }
            lock (_scouted) _scouted.Clear();
            try { _deathLink?.DisableDeathLink(); } catch { }
            _deathLink = null;
            Authenticated = false;
        }
    }

    public static class ApData
    {
        public static bool HasApDataFile()
        {
            return !string.IsNullOrEmpty(PlayerPrefs.GetString("AP_Host", ""));
        }

        public static ApDataFile CurrentFile { get; } = new();

        public class ApDataFile
        {
            public ConnectionInfo ConnectionInfo { get; } = new();
        }

        public class ConnectionInfo
        {
            public string HostName
            {
                get => PlayerPrefs.GetString("AP_Host", "");
                set => PlayerPrefs.SetString("AP_Host", value);
            }

            public string SlotName
            {
                get => PlayerPrefs.GetString("AP_Slot", "");
                set => PlayerPrefs.SetString("AP_Slot", value);
            }

            public string Password
            {
                get => PlayerPrefs.GetString("AP_Password", "");
                set => PlayerPrefs.SetString("AP_Password", value);
            }
        }

        public static void Save() => PlayerPrefs.Save();
    }
}
