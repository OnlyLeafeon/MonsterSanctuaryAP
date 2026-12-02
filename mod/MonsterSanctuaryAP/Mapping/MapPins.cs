using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace MonsterSanctuaryAP.Mapping
{
    /// <summary>
    /// Loads the embedded map_pins.json: scene -> "x,y" minimap cell -> AP location ids
    /// in that cell (cells computed from each chest's position in the game's scenes).
    /// </summary>
    public static class MapPins
    {
        private const string EmbeddedFileName = "MonsterSanctuaryAP.data.map_pins.json";
        private static Dictionary<string, Dictionary<string, List<long>>> _pins = new();

        public static bool IsLoaded { get; private set; }

        public static void Load()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedFileName))
                {
                    if (stream == null) { Debug.LogError("[AP] map_pins.json not embedded"); return; }
                    using (var reader = new StreamReader(stream))
                        _pins = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, List<long>>>>(reader.ReadToEnd())
                                ?? new Dictionary<string, Dictionary<string, List<long>>>();
                }
                IsLoaded = true;
            }
            catch (Exception ex) { Debug.LogError($"[AP] Failed to load map pins: {ex}"); }
        }

        public static List<long> InCell(string scene, int x, int y)
        {
            if (scene != null && _pins.TryGetValue(scene, out var cells) && cells.TryGetValue(x + "," + y, out var ids)) return ids;
            return new List<long>();
        }
    }
}
