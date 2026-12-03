using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Archipelago.MultiClient.Net.Models;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using MonsterSanctuaryAP.Mapping;
using Newtonsoft.Json.Linq;

namespace MonsterSanctuaryAP.Plugins
{
    /// <summary>
    /// Loads .mspl plugins from the "msplugins" folder next to this DLL: their
    /// data.json (locations, item grants, flags) and the assemblies in mod/.
    /// The same .mspl goes in the apworld's msplugins folder.
    /// </summary>
    public static class PluginManager
    {
        public const string FolderName = "msplugins";
        public const string Extension = ".mspl";
        public const int ApiVersion = 1;
        private const string SaveKeyPrefix = "AP_Plugin_";

        private static readonly List<MsPluginContext> _plugins = new List<MsPluginContext>();
        private static readonly Dictionary<string, JObject> _itemGrants = new Dictionary<string, JObject>();
        private static readonly List<string> _errors = new List<string>();
        private static bool _sceneHooked;

        public static IList<MsPluginContext> Plugins => _plugins.AsReadOnly();
        public static IList<string> Errors => _errors.AsReadOnly();

        /// <summary>Plugins the connected slot uses that are missing here or have another version.</summary>
        public static List<string> Mismatches { get; } = new List<string>();

        public static string Folder =>
            Path.Combine(Path.GetDirectoryName(typeof(PluginManager).Assembly.Location) ?? ".", FolderName);

        public static MsPluginContext Get(string id) => _plugins.FirstOrDefault(p => p.Id == id);

        public static void Load()
        {
            _plugins.Clear();
            _itemGrants.Clear();
            _errors.Clear();
            string folder = Folder;
            if (!Directory.Exists(folder))
            {
                try { Directory.CreateDirectory(folder); } catch { }
                return;
            }

            var found = new List<(MsPluginContext context, int priority)>();
            foreach (string path in Directory.GetFileSystemEntries(folder).Where(p => p.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.Ordinal))
            {
                try
                {
                    var archive = new MsplArchive(path);
                    if (!archive.Has("manifest.json")) throw new InvalidDataException("no manifest.json");
                    var manifest = JObject.Parse(archive.ReadText("manifest.json"));
                    var data = archive.Has("data.json") ? JObject.Parse(archive.ReadText("data.json")) : new JObject();
                    var context = new MsPluginContext(archive, manifest, data);
                    if (context.Id.Length == 0) throw new InvalidDataException("manifest has no id");
                    if (((int?)manifest["api_version"] ?? ApiVersion) > ApiVersion)
                        throw new InvalidDataException($"needs plugin API {(int)manifest["api_version"]}; this mod has {ApiVersion}");
                    found.Add((context, (int?)manifest["priority"] ?? 0));
                }
                catch (Exception ex) { Fail(Path.GetFileName(path), ex); }
            }

            foreach (var (context, _) in found.OrderByDescending(f => f.priority).ThenBy(f => f.context.Id, StringComparer.Ordinal))
            {
                string file = Path.GetFileName(context.Archive.Path);
                try
                {
                    if (Get(context.Id) != null) throw new InvalidDataException($"id '{context.Id}' is already used");
                    ApplyData(context);
                    _plugins.Add(context);
                    LoadAssemblies(context);
                    MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Plugin loaded: {context}");
                }
                catch (Exception ex) { Fail(file, ex); }
            }

            if (!_sceneHooked)
            {
                _sceneHooked = true;
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, _) => Each(p => p.RaiseSceneLoaded(scene.name));
            }
            if (_plugins.Count > 0) MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] {_plugins.Count} plugin(s) loaded from {folder}");
        }

        private static void Fail(string file, Exception ex)
        {
            string message = $"{file}: {(ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException.Message : ex.Message)}";
            _errors.Add(message);
            MonsterSanctuaryAPPlugin.Log.LogError($"[AP] Plugin {message}");
        }

        // data.json: the parts the game needs (where locations are, what items give, flags).
        private static void ApplyData(MsPluginContext context)
        {
            var data = context.Data;
            foreach (JObject item in data["items"] as JArray ?? new JArray())
            {
                string name = (string)item["name"];
                if (name != null && item["grant"] is JObject grant) _itemGrants[name] = grant;
            }
            foreach (JObject location in data["locations"] as JArray ?? new JArray())
            {
                long id = (long)location["id"];
                string area = ((string)location["region"] ?? "").Split('_')[0];
                if (location["chest"] is JObject chest)
                    Locations.AddChest((string)chest["scene"], (string)chest["id"], id, area);
                if (location["gift"] is JObject gift)
                    Locations.AddGift((string)gift["scene"], (int)gift["id"], id, area);
                if (location["pin"] is JObject pin)
                {
                    string scene = (string)pin["scene"] ?? (string)(location["chest"] ?? location["gift"])?["scene"];
                    MapPins.Add(scene, (int)pin["x"], (int)pin["y"], id);
                }
            }
            if (data["flags"] is JObject flags)
            {
                foreach (var name in flags["set"] as JArray ?? new JArray()) context.FlagOverrides[(string)name] = true;
                foreach (var name in flags["clear"] as JArray ?? new JArray()) context.FlagOverrides[(string)name] = false;
                if (flags["ints"] is JObject ints)
                    foreach (var pair in ints) context.IntOverrides[pair.Key] = (int)pair.Value;
            }
        }

        private static void LoadAssemblies(MsPluginContext context)
        {
            // Only DLLs directly in mod/ (not a C# project's build output under mod/src).
            foreach (string name in context.Archive.InFolder("mod").Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', 4) < 0))
            {
                var assembly = Assembly.Load(context.Archive.Read(name));
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { throw new InvalidDataException($"{name}: {ex.LoaderExceptions.FirstOrDefault()?.Message}"); }

                context.Harmony.PatchAll(assembly);
                foreach (var type in types.Where(t => typeof(IMsPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface))
                {
                    var plugin = (IMsPlugin)Activator.CreateInstance(type);
                    plugin.Load(context);
                    context.Log.LogInfo($"{type.FullName} loaded from {name}");
                }
            }
        }

        private static void Each(Action<MsPluginContext> action)
        {
            foreach (var plugin in _plugins)
            {
                try { action(plugin); }
                catch (Exception ex) { plugin.Log.LogError(ex); }
            }
        }

        // ---------------------------------------------------------------- state

        private static JObject Slot(string key) =>
            ApState.Authenticated && ApState.SlotData.TryGetValue(key, out var value) && value != null ? JObject.FromObject(value) : new JObject();

        internal static JObject SlotSection(string key, string id) => Slot(key)[id] as JObject ?? new JObject();

        /// <summary>Whether the current save's seed uses a plugin (see MsPluginContext.IsActive).</summary>
        public static bool IsActive(string id)
        {
            if (ApState.Authenticated) return Slot("plugins")[id] != null;
            return ItemGranter.IsArchipelagoSave && ProgressManager.Instance.GetBool(SaveKeyPrefix + id);
        }

        /// <summary>Main thread, right after logging in.</summary>
        internal static void OnConnected()
        {
            Mismatches.Clear();
            foreach (var pair in Slot("plugins"))
            {
                var mine = Get(pair.Key);
                string wanted = (string)pair.Value?["version"] ?? "?";
                string name = (string)pair.Value?["name"] ?? pair.Key;
                if (mine == null) Mismatches.Add($"{name} {wanted} is not installed");
                else if (mine.Version != wanted) Mismatches.Add($"{name}: the seed was made with {wanted}, {mine.Version} is installed");
            }
            foreach (string problem in Mismatches) MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] Plugin mismatch: {problem}");
            Each(p => { if (p.IsActive) p.RaiseConnected(); });
        }

        internal static void Tick()
        {
            if (ApState.Authenticated && ItemGranter.InGame)
                foreach (var plugin in _plugins)
                {
                    bool active = Slot("plugins")[plugin.Id] != null;
                    if (ProgressManager.Instance.GetBool(SaveKeyPrefix + plugin.Id) != active)
                        ProgressManager.Instance.SetBool(SaveKeyPrefix + plugin.Id, active, false);
                }
            Each(p => p.RaiseTick());
        }

        internal static void OnItemApplied(ItemInfo item) => Each(p => { if (p.IsActive) p.RaiseItemApplied(item); });

        internal static void OnLocationsChecked(long[] ids) => Each(p => { if (p.IsActive) p.RaiseLocationsChecked(ids); });

        // ---------------------------------------------------------------- items

        /// <summary>
        /// Gives a plugin item: a handler registered by plugin code, or the
        /// item's "grant" in data.json. False when no plugin knows the item.
        /// </summary>
        internal static bool TryGrant(string apItemName, bool showPopup, out bool given)
        {
            given = false;
            foreach (var plugin in _plugins)
                if (plugin.ItemHandlers.TryGetValue(apItemName, out var handler))
                {
                    try { given = handler(showPopup); }
                    catch (Exception ex) { plugin.Log.LogError(ex); }
                    return true;
                }
            if (!_itemGrants.TryGetValue(apItemName, out var grant)) return false;
            given = ApplyGrant(grant, showPopup);
            return true;
        }

        public static bool IsPluginItem(string apItemName) =>
            _itemGrants.ContainsKey(apItemName) || _plugins.Any(p => p.ItemHandlers.ContainsKey(apItemName));

        // {"item": name, "quantity": n} | {"gold": n} | {"flag": name} | {"items": [ ... ]}
        private static bool ApplyGrant(JObject grant, bool showPopup)
        {
            bool given = false;
            if (grant["items"] is JArray list)
                foreach (JObject part in list) given |= ApplyGrant(part, showPopup);
            if (grant["item"] != null)
                given |= GiveGameItem((string)grant["item"], (int?)grant["quantity"] ?? 1, showPopup);
            if (grant["gold"] != null)
            {
                PlayerController.Instance.Gold += (int)grant["gold"];
                given = true;
            }
            if (grant["flag"] != null)
            {
                ProgressManager.Instance.SetBool((string)grant["flag"], (bool?)grant["value"] ?? true, false);
                given = true;
            }
            return given;
        }

        public static bool GiveGameItem(string gameItemName, int quantity, bool showPopup)
        {
            if (!ItemGranter.InGame) return false;
            var item = ItemGranter.FindItem(gameItemName);
            if (item == null)
            {
                MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] Plugin grant: no game item named '{gameItemName}'");
                return false;
            }
            PlayerController.Instance.Inventory.AddItem(item, quantity, 0);
            if (showPopup) UIController.Instance.PopupController.ShowReceiveItem(item, quantity, isChest: false);
            UIController.Instance.Minimap?.UpdateKeys();
            return true;
        }

        // ---------------------------------------------------------------- flags

        internal static bool? FlagOverride(string name)
        {
            foreach (var plugin in _plugins)
                if (plugin.FlagOverrides.TryGetValue(name, out bool value) && plugin.IsActive) return value;
            return null;
        }

        internal static int? IntOverride(string name)
        {
            foreach (var plugin in _plugins)
                if (plugin.IntOverrides.TryGetValue(name, out int value) && plugin.IsActive) return value;
            return null;
        }

        private static bool _inOverride;

        [HarmonyPatch(typeof(ProgressManager), "GetBool")]
        public static class FlagPatch
        {
            [HarmonyPostfix]
            public static void Postfix(string name, ref bool __result)
            {
                if (_inOverride || _plugins.Count == 0 || name == null || name.StartsWith("AP_")) return;
                _inOverride = true;
                try { var value = FlagOverride(name); if (value.HasValue) __result = value.Value; }
                finally { _inOverride = false; }
            }
        }

        [HarmonyPatch(typeof(ProgressManager), "GetInt")]
        public static class IntPatch
        {
            [HarmonyPostfix]
            public static void Postfix(string name, ref int __result)
            {
                if (_inOverride || _plugins.Count == 0 || name == null || name.StartsWith("AP_")) return;
                _inOverride = true;
                try { var value = IntOverride(name); if (value.HasValue) __result = value.Value; }
                finally { _inOverride = false; }
            }
        }
    }
}
