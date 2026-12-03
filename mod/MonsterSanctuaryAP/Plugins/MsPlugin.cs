using System;
using System.Collections.Generic;
using Archipelago.MultiClient.Net.Models;
using BepInEx.Logging;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;
using Newtonsoft.Json.Linq;

namespace MonsterSanctuaryAP.Plugins
{
    /// <summary>
    /// Entry point of a plugin's code. Put a public class implementing this in
    /// a .NET Framework 4.7.2 assembly under <c>mod/</c> in the .mspl; it is
    /// created once at startup and <see cref="Load"/> is called. The assembly's
    /// [HarmonyPatch] classes are applied automatically before that.
    /// The rest of this mod's public API (ApState, ItemGranter, Locations, ...)
    /// is available too.
    /// </summary>
    public interface IMsPlugin
    {
        void Load(MsPluginContext context);
    }

    /// <summary>A loaded plugin: its files, data and what it can do in the game.</summary>
    public sealed class MsPluginContext
    {
        internal readonly Dictionary<string, Func<bool, bool>> ItemHandlers = new Dictionary<string, Func<bool, bool>>();
        internal readonly Dictionary<string, bool> FlagOverrides = new Dictionary<string, bool>();
        internal readonly Dictionary<string, int> IntOverrides = new Dictionary<string, int>();

        internal MsPluginContext(MsplArchive archive, JObject manifest, JObject data)
        {
            Archive = archive;
            Manifest = manifest;
            Data = data;
            Id = ((string)manifest["id"] ?? "").Trim().ToLowerInvariant();
            Name = (string)manifest["name"] ?? Id;
            Version = (string)manifest["version"] ?? "0";
            Log = Logger.CreateLogSource("MSPlugin:" + Id);
            Harmony = new Harmony("msplugin." + Id);
        }

        public string Id { get; }
        public string Name { get; }
        public string Version { get; }
        public JObject Manifest { get; }
        /// <summary>The plugin's data.json (the same file the apworld reads); empty if it has none.</summary>
        public JObject Data { get; }
        public MsplArchive Archive { get; }
        public ManualLogSource Log { get; }
        /// <summary>A Harmony instance for this plugin, for patches made by hand.</summary>
        public Harmony Harmony { get; }

        /// <summary>
        /// True when the current save's seed uses this plugin: while connected,
        /// the slot lists it; offline, the save remembers it from the last
        /// connection. Plugin features should only act while this is true.
        /// </summary>
        public bool IsActive => PluginManager.IsActive(Id);

        /// <summary>This player's values of the plugin's options (slot data plugin_options[id]); empty offline.</summary>
        public JObject Options => PluginManager.SlotSection("plugin_options", Id);

        /// <summary>The plugin's static slot data (plugin_data[id]); empty offline.</summary>
        public JObject SlotData => PluginManager.SlotSection("plugin_data", Id);

        /// <summary>Logged in to a server (main thread, after slot data is read).</summary>
        public event Action Connected;
        /// <summary>Every frame (main thread).</summary>
        public event Action Tick;
        /// <summary>A room scene finished loading.</summary>
        public event Action<string> SceneLoaded;
        /// <summary>An Archipelago item was given to the player in game.</summary>
        public event Action<ItemInfo> ItemApplied;
        /// <summary>Location checks were sent to the server.</summary>
        public event Action<long[]> LocationsChecked;

        internal void RaiseConnected() => Connected?.Invoke();
        internal void RaiseTick() => Tick?.Invoke();
        internal void RaiseSceneLoaded(string scene) => SceneLoaded?.Invoke(scene);
        internal void RaiseItemApplied(ItemInfo item) => ItemApplied?.Invoke(item);
        internal void RaiseLocationsChecked(long[] ids) => LocationsChecked?.Invoke(ids);

        public bool HasFile(string name) => Archive.Has(name);
        public byte[] ReadFile(string name) => Archive.Read(name);
        public string ReadText(string name) => Archive.ReadText(name);

        /// <summary>
        /// Handles receiving an Archipelago item by name. The handler gets
        /// "show a popup" and returns whether the item was given.
        /// </summary>
        public void RegisterItem(string apItemName, Func<bool, bool> grant) => ItemHandlers[apItemName] = grant;

        /// <summary>Makes a chest (by its interactable ID) send a location check.</summary>
        public void AddChestLocation(string scene, int chestId, long locationId) =>
            Locations.AddChest(scene, chestId.ToString(), locationId);

        /// <summary>Makes an NPC gift (a GrantItemsAction ID) send a location check.</summary>
        public void AddGiftLocation(string scene, int actionId, long locationId) =>
            Locations.AddGift(scene, actionId, locationId);

        /// <summary>Shows a location on the map tracker in a minimap cell.</summary>
        public void AddMapPin(string scene, int x, int y, long locationId) => MapPins.Add(scene, x, y, locationId);

        /// <summary>Sends a location check (for checks your own code detects).</summary>
        public void CheckLocation(long locationId) => ApState.CheckLocation(locationId);

        public bool IsLocationChecked(long locationId) => ApState.IsLocationChecked(locationId);

        /// <summary>Makes a game progress flag read as this value while the plugin is active.</summary>
        public void SetFlag(string name, bool value) => FlagOverrides[name] = value;

        /// <summary>Makes a game progress number read as this value while the plugin is active.</summary>
        public void SetInt(string name, int value) => IntOverrides[name] = value;

        /// <summary>Gives a game item by its in-game name.</summary>
        public bool GiveGameItem(string gameItemName, int quantity = 1, bool showPopup = false) =>
            PluginManager.GiveGameItem(gameItemName, quantity, showPopup);

        public override string ToString() => $"{Name} {Version} ({Id})";
    }
}
