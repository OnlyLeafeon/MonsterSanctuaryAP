using System.Collections.Generic;
using System.Linq;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    // Applies the monster placement chosen by the Archipelago world.
    // Slot data "monster_map" is: area key (scene-name prefix, e.g. "MountainPath")
    // -> { vanilla monster name : replacement monster name }. Logic was built on
    // exactly this mapping, so the game must not invent its own.
    public static class MonsterRandomizer
    {
        private static Dictionary<string, GameObject> _prefabsByName;
        private static Dictionary<string, Dictionary<string, string>> _changesByArea;

        public static bool IsActive => _changesByArea != null && _changesByArea.Count > 0;

        public static void Reset()
        {
            _prefabsByName = null;
            _changesByArea = null;
        }

        public static string Normalize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        public static string AreaOf(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return "";
            int split = sceneName.IndexOf('_');
            return split < 0 ? sceneName : sceneName.Substring(0, split);
        }

        public static void Initialize()
        {
            if (_changesByArea == null)
            {
                _changesByArea = new Dictionary<string, Dictionary<string, string>>();
                foreach (var area in ApState.MonsterMap)
                {
                    _changesByArea[area.Key] = area.Value.ToDictionary(
                        change => Normalize(change.Key), change => Normalize(change.Value));
                }
            }

            if (_prefabsByName != null && _prefabsByName.Count > 0) return;
            var worldData = FindWorldData();
            if (worldData?.Referenceables == null) return;

            _prefabsByName = new Dictionary<string, GameObject>();
            foreach (var referenceable in worldData.Referenceables)
            {
                if (referenceable == null || referenceable.gameObject == null) continue;
                Monster monster = referenceable.gameObject.GetComponent<Monster>();
                if (monster == null) continue;

                string key = Normalize(monster.Name);
                if (!_prefabsByName.ContainsKey(key))
                    _prefabsByName[key] = referenceable.gameObject;
            }
        }

        // GameController only exists once a save is running; fall back to the
        // loaded WorldData asset so lookups also work on early screens.
        public static WorldData FindWorldData()
        {
            var worldData = GameController.Instance?.WorldData;
            if (worldData?.Referenceables != null && worldData.Referenceables.Count > 0) return worldData;
            return Resources.FindObjectsOfTypeAll<WorldData>()
                .FirstOrDefault(w => w.Referenceables != null && w.Referenceables.Count > 0);
        }

        public static GameObject FindPrefab(string monsterName)
        {
            Initialize();
            if (_prefabsByName == null) return null;
            if (_prefabsByName.TryGetValue(Normalize(monsterName), out var prefab)) return prefab;
            MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] No monster prefab named '{monsterName}'");
            return null;
        }

        public static GameObject GetReplacementMonster(string area, GameObject original)
        {
            if (original == null) return null;
            Initialize();
            if (!IsActive || !_changesByArea.TryGetValue(area, out var changes)) return null;

            Monster monster = original.GetComponent<Monster>();
            if (monster == null) return null;
            return changes.TryGetValue(Normalize(monster.Name), out var replacement)
                ? FindPrefab(replacement)
                : null;
        }
    }
}
