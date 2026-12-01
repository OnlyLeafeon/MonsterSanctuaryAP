using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    [HarmonyPatch(typeof(MonsterEncounter), "Start")]
    public static class MonsterEncounterStartPatch
    {
        [HarmonyPrefix]
        public static void Prefix(MonsterEncounter __instance)
        {
            if (GameController.Instance == null) return;
            if (!ApState.IsConnected) return;
            if (__instance.PredefinedMonsters?.Monster == null || __instance.PredefinedMonsters.Monster.Length == 0) return;
            // Only wild encounters are shuffled (the world's logic assumes the same):
            // champions, keeper battles and scripted story fights stay vanilla.
            if (__instance.EncounterType != EEncounterType.Normal && __instance.EncounterType != EEncounterType.GuaranteedEggDrop) return;
            if (__instance.GetComponent<ScriptOwner>() != null) return;

            MonsterRandomizer.Initialize();
            if (!MonsterRandomizer.IsActive) return;

            string area = MonsterRandomizer.AreaOf(__instance.gameObject.scene.name);
            for (int i = 0; i < __instance.PredefinedMonsters.Monster.Length; i++)
            {
                GameObject replacement = MonsterRandomizer.GetReplacementMonster(area, __instance.PredefinedMonsters.Monster[i]);
                if (replacement == null) continue;
                __instance.PredefinedMonsters.Monster[i] = replacement;
            }
        }
    }
}
