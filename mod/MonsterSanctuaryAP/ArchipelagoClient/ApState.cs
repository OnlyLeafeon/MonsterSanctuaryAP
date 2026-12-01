using System;
using System.Collections.Generic;
using System.Linq;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MonsterSanctuaryAP.ArchipelagoClient
{
    public static class ApState
    {
        public static ArchipelagoSession Session { get; private set; }
        public static bool Authenticated { get; private set; }
        public static bool IsConnected => Session?.Socket?.Connected ?? false;

        public static string Seed
        {
            get
            {
                if (Session == null || !Authenticated) return null;
                return Session.RoomState?.Seed;
            }
        }

        public static event Action<ItemInfo> ItemReceived;

        public static Dictionary<string, object> SlotData { get; private set; } = new();

        // Area key -> { vanilla monster : replacement }, chosen by the world.
        public static Dictionary<string, Dictionary<string, string>> MonsterMap { get; private set; } = new();

        // Monsters offered instead of the spectral familiars (empty: vanilla).
        public static List<string> Starters { get; private set; } = new();

        public static bool SkillTreeRando { get; private set; }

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
            MonsterRandomizer.Reset();
        }

        public static void Connect(string hostName, string slotName, string password)
        {
            Disconnect();

            try
            {
                string host = hostName;
                int port = 38281;
                if (hostName.Contains(":"))
                {
                    var parts = hostName.Split(':');
                    host = parts[0];
                    int.TryParse(parts[1], out port);
                }

                Session = ArchipelagoSessionFactory.CreateSession(host, port);

                var result = Session.TryConnectAndLogin(
                    "Monster Sanctuary",
                    slotName,
                    ItemsHandlingFlags.AllItems,
                    new Version(0, 5, 1),
                    null,
                    null,
                    password,
                    true
                );

                if (result is LoginSuccessful login)
                {
                    Authenticated = true;
                    ReadSlotData(login.SlotData);
                    Session.Items.ItemReceived += OnItemReceived;
                }
                else if (result is LoginFailure failure)
                {
                    Debug.LogError($"[AP] Login failed: {string.Join(", ", failure.Errors)}");
                    Authenticated = false;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AP] Connection error: {ex.Message}");
                Authenticated = false;
            }
        }

        private static void OnItemReceived(ReceivedItemsHelper helper)
        {
            while (helper.Any())
            {
                var item = helper.DequeueItem();
                ItemReceived?.Invoke(item);
            }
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
            if (!IsConnected) return;

            long[] toCheck = locationIds.Where(id => !IsLocationChecked(id)).ToArray();
            if (toCheck.Length == 0) return;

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
                try { Session.Socket.Disconnect(); } catch { }
                Session = null;
            }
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
