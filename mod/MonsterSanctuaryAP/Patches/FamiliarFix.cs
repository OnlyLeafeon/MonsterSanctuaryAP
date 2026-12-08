using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    // A randomized starter is usually a normal monster with no MonsterFamiliar
    // component, but the game expects the player's familiar to have one. Earlier
    // versions added it to the shared prefab, which turned every copy of that
    // species into a "spectral familiar": keeper battles then dropped it from the
    // enemy team and CombatController.StartCombat crashed on GetRange(3, 3)
    // (seen at the Mad Lord, whose team has Dracogran).
    //
    // Now the prefab only carries the component while the familiar is being
    // created; the player's own monster keeps it, and the type is saved so it can
    // be put back when the save is loaded.
    public static class FamiliarFix
    {
        // Saved as type + 1 so that 0 means "not set".
        public const string TypeKey = "AP_FamiliarType";

        // Randomized starter prefab -> the familiar type of the slot it replaced.
        public static readonly Dictionary<GameObject, EFamiliar> SlotTypes = new Dictionary<GameObject, EFamiliar>();

        public static MonsterFamiliar AddMarker(GameObject target, EFamiliar type)
        {
            var marker = target.AddComponent<MonsterFamiliar>();
            marker.FamiliarType = type;
            // Names come from the vanilla spectral familiar of that type; dialogue and
            // the naming menu read them.
            MonsterFamiliar template = FindTemplate(type);
            if (template != null)
            {
                marker.PredefinedName = template.PredefinedName;
                marker.FamiliarTypeName = template.FamiliarTypeName;
            }
            return marker;
        }

        private static MonsterFamiliar FindTemplate(EFamiliar type)
        {
            var referenceables = MonsterRandomizer.FindWorldData()?.Referenceables;
            if (referenceables == null) return null;
            return referenceables
                .Where(r => r != null && r.gameObject != null)
                .Select(r => r.gameObject.GetComponent<MonsterFamiliar>())
                .FirstOrDefault(f => f != null && f.FamiliarType == type);
        }

        // Gives the player's familiar its marker if it is missing (randomized
        // starter after a restart, or a save made with an older mod version).
        public static void EnsurePlayerFamiliar()
        {
            Monster familiar = PlayerController.Instance?.Monsters?.Familiar;
            if (familiar == null || familiar.GetComponent<MonsterFamiliar>() != null) return;

            int saved = ProgressManager.Instance != null ? ProgressManager.Instance.GetInt(TypeKey) : 0;
            EFamiliar type = saved > 0 ? (EFamiliar)(saved - 1) : EFamiliar.Wolf;
            AddMarker(familiar.gameObject, type);
            if (saved == 0) ProgressManager.Instance?.SetInt(TypeKey, (int)type + 1);
            MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Familiar {familiar.Name} marked as {type}");
        }
    }

    [HarmonyPatch(typeof(KeepersIntro), "ConfirmSelectFamiliar")]
    public static class ConfirmSelectFamiliarPatch
    {
        [HarmonyPrefix]
        public static void Prefix(KeepersIntro __instance, out MonsterFamiliar __state)
        {
            __state = null;
            GameObject prefab = __instance.SelectFamiliarMenu?.CurrentSelected?.GetComponent<SelectFamiliarButton>()?.FamiliarPrefab;
            if (prefab == null || prefab.GetComponent<MonsterFamiliar>() != null) return;
            if (!FamiliarFix.SlotTypes.TryGetValue(prefab, out EFamiliar type)) return;
            // Only for the duration of the call, so the instance the game creates
            // from the prefab gets a copy.
            __state = FamiliarFix.AddMarker(prefab, type);
        }

        [HarmonyPostfix]
        public static void Postfix(MonsterFamiliar __state)
        {
            if (__state == null) return;
            ProgressManager.Instance.SetInt(FamiliarFix.TypeKey, (int)__state.FamiliarType + 1);
            Object.DestroyImmediate(__state, true);
            FamiliarFix.EnsurePlayerFamiliar();
        }
    }

    [HarmonyPatch(typeof(MonsterManager), "LoadGame")]
    public static class MonsterManagerLoadFamiliarPatch
    {
        [HarmonyPostfix]
        public static void Postfix() => FamiliarFix.EnsurePlayerFamiliar();
    }

    [HarmonyPatch(typeof(CombatController), "SetupKeeperBattleEnemies")]
    public static class KeeperTeamPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => FamiliarFix.EnsurePlayerFamiliar();

        // StartCombat takes enemies 3-5 as the keeper's backups and throws if the
        // team came out short. Fill it back up from the monsters the familiar check
        // skipped rather than crash the fight.
        [HarmonyPostfix]
        public static void Postfix(CombatController __instance, MonsterEncounter encounter, List<Monster> __result)
        {
            if (encounter == null || encounter.IsOnlineBattle || __result == null || __result.Count >= 6) return;

            var used = new HashSet<int>(__result.Select(m => m.ID));
            // Non-familiars first; a familiar only if nothing else is left.
            var candidates = encounter.GetComponents<NPCKeeperMonster>()
                .Where(k => !k.MarkedForDestruction)
                .Select(k => new { keeper = k, replacement = GameModeManager.Instance.GetReplacementMonster(encounter, k) })
                .Where(c => c.replacement != null && c.replacement.MonsterPrefab != null)
                .OrderBy(c => c.replacement.MonsterPrefab.GetComponent<MonsterFamiliar>() != null)
                .ToList();
            foreach (var candidate in candidates)
            {
                if (__result.Count >= 6) break;
                NPCKeeperMonster keeperMonster = candidate.keeper, replacement = candidate.replacement;
                Monster prefabMonster = replacement.MonsterPrefab.GetComponent<Monster>();
                if (prefabMonster == null || !used.Add(prefabMonster.ID)) continue;

                Monster added = Object.Instantiate(replacement.MonsterPrefab).GetComponent<Monster>();
                GameController.Instance.EnemiesSpawned.Add(added);
                if (__result.Count >= 3) added.gameObject.SetActive(false);
                __result.Add(added);
                replacement.SetupMonster(added, encounter, keeperMonster);
                MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] Keeper team was short; added back {added.Name}");
            }
        }
    }
}
