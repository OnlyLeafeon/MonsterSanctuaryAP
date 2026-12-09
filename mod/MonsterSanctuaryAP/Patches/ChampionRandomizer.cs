using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    /// <summary>
    /// Randomize Champions: the world picks, per champion room, which monster is
    /// fought there (slot data "champion_map"). The choice is copied into the
    /// save, so it also holds offline.
    ///
    /// The game records a champion kill per monster, and story scripts, the
    /// Keeper rank and our champion goals ask "was this champion killed?". With
    /// moved champions those answers are kept per room instead: beating the
    /// fight in a room marks that room, and asking about a vanilla champion
    /// means asking about its vanilla room.
    /// </summary>
    public static class ChampionRandomizer
    {
        // Same rooms as the world's champions.py.
        public static readonly string[] Rooms =
        {
            "AncientWoods_East3", "AncientWoods_North3", "AncientWoods_SouthChampion", "BlobBurg_Champion",
            "BlueCave_ChampionRoom", "BlueCave_ChampionRoom2", "BlueCave_ChampionRoom3",
            "ForgottenWorld_DracomerLair", "ForgottenWorld_TerradrileLair2", "HorizonBeach_Champion",
            "HorizonBeach_EastChampion", "MagmaChamber_Champion", "MagmaChamber_Champion2", "MountainPath_Center7",
            "MountainPath_West6", "MysticalWorkshop_North4", "MysticalWorkshop_Vertraag", "SnowyPeaks_ChampionRoom",
            "SnowyPeaks_ChampionRoom2", "StrongholdDungeon_South2", "StrongholdDungeon_SummonRoom", "SunPalace_East6",
            "SunPalace_EastChampion", "SunPalace_North3", "Underworld_West4", "Underworld_WestCatacomb9",
        };

        private const string FromKey = "AP_Champ_From_";
        private const string ToKey = "AP_Champ_To_";
        private const string KilledKey = "AP_Champ_Killed_";

        private struct Swap { public int From; public int To; }

        /// <summary>Changed rooms of this save: room -> (vanilla, new) monster ids.</summary>
        private static Dictionary<string, Swap> Swaps()
        {
            var result = new Dictionary<string, Swap>();
            var progress = ProgressManager.Instance;
            if (progress == null || !ItemGranter.IsArchipelagoSave) return result;
            StoreSlotData(progress);
            foreach (string room in Rooms)
            {
                int to = progress.GetInt(ToKey + room);
                if (to > 0) result[room] = new Swap { From = progress.GetInt(FromKey + room), To = to };
            }
            return result;
        }

        /// <summary>While connected, the save follows the slot's champion map (rooms it doesn't list are vanilla).</summary>
        private static void StoreSlotData(ProgressManager progress)
        {
            if (!ApState.Authenticated) return;
            foreach (string room in Rooms)
            {
                int from = 0, to = 0;
                if (ApState.ChampionMap.TryGetValue(room, out var names))
                {
                    var vanilla = MonsterRandomizer.FindPrefab(names.Key)?.GetComponent<Monster>();
                    var fought = MonsterRandomizer.FindPrefab(names.Value)?.GetComponent<Monster>();
                    if (vanilla != null && fought != null) { from = vanilla.ID; to = fought.ID; }
                }
                if (progress.GetInt(ToKey + room) == to && progress.GetInt(FromKey + room) == from) continue;
                progress.SetInt(FromKey + room, from);
                progress.SetInt(ToKey + room, to);
            }
        }

        public static bool Active => Swaps().Count > 0;

        private static string Scene => GameController.Instance?.CurrentSceneName;

        private static Monster ById(int id)
        {
            var referenceable = MonsterRandomizer.FindWorldData()?.GetReferenceable(id);
            return referenceable != null ? referenceable.GetComponent<Monster>() : null;
        }

        /// <summary>The champion fought in `scene` instead of the vanilla one, or null.</summary>
        public static Monster ReplacementIn(string scene, Monster vanilla)
        {
            if (vanilla == null || scene == null) return null;
            return Swaps().TryGetValue(scene, out var swap) && swap.From == vanilla.ID ? ById(swap.To) : null;
        }

        /// <summary>The vanilla champion of the current room, if `monster` is fought there instead.</summary>
        public static Monster VanillaHere(Monster monster)
        {
            if (monster == null || Scene == null) return null;
            return Swaps().TryGetValue(Scene, out var swap) && swap.To == monster.ID ? ById(swap.From) : null;
        }

        /// <summary>
        /// Room whose kill answers "was `champion` killed": the current room when
        /// it is fought here, else its vanilla room if that was changed. Null
        /// means the game's own record applies.
        /// </summary>
        public static string RoomFor(Monster champion, bool useCurrentRoom)
        {
            if (champion == null) return null;
            var swaps = Swaps();
            if (useCurrentRoom && Scene != null && swaps.TryGetValue(Scene, out var here) && here.To == champion.ID)
                return Scene;
            foreach (var swap in swaps)
                if (swap.Value.From == champion.ID) return swap.Key;
            return null;
        }

        public static bool RoomKilled(string room) => ProgressManager.Instance.GetBool(KilledKey + room);

        /// <summary>Champion goal count: a vanilla champion counts once its room is beaten.</summary>
        public static bool VanillaChampionBeaten(Monster vanilla)
        {
            string room = RoomFor(vanilla, useCurrentRoom: false);
            return room != null ? RoomKilled(room) : ProgressManager.Instance.WasChampionKilled(vanilla);
        }

        public static void MarkKilled(Monster champion)
        {
            string room = RoomFor(champion, useCurrentRoom: true);
            if (room != null && room == Scene) ProgressManager.Instance.SetBool(KilledKey + room);
        }
    }

    [HarmonyPatch(typeof(MonsterEncounter), "Start")]
    public static class ChampionEncounterStartPatch
    {
        [HarmonyPrefix]
        public static void Prefix(MonsterEncounter __instance)
        {
            if (GameController.Instance == null || __instance.EncounterType != EEncounterType.Champion) return;
            var monsters = __instance.PredefinedMonsters?.Monster;
            if (monsters == null || monsters.Length == 0) return;
            // The champion is the single monster or the middle one (as
            // MonsterEncounter.Start picks it); fall back to any slot holding it.
            int preferred = monsters.Length == 1 ? 0 : 1;
            var order = new[] { preferred }.Concat(Enumerable.Range(0, monsters.Length).Where(i => i != preferred));
            foreach (int index in order)
            {
                var vanilla = monsters[index] != null ? monsters[index].GetComponent<Monster>() : null;
                var replacement = ChampionRandomizer.ReplacementIn(__instance.gameObject.scene.name, vanilla);
                if (replacement == null) continue;
                monsters[index] = replacement.gameObject;
                MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Champion in {__instance.gameObject.scene.name}: {replacement.Name} instead of {vanilla.Name}");
                return;
            }
        }
    }

    /// <summary>A monster that isn't a champion has no champion passive; give it the vanilla champion's.</summary>
    [HarmonyPatch(typeof(SkillManager), nameof(SkillManager.GetChampionPassive))]
    public static class ChampionPassivePatch
    {
        [HarmonyPostfix]
        public static void Postfix(SkillManager __instance, ref PassiveChampion __result, int monsterIndex)
        {
            if (__result != null) return;
            var monster = __instance.GetComponent<Monster>();
            if (monster == null || monster.BelongsToPlayer) return;
            if (GameStateManager.Instance != null && GameStateManager.Instance.IsCombat()
                && CombatController.Instance?.CurrentEncounter != null
                && CombatController.Instance.CurrentEncounter.DeterminedEnemies.Count > 1
                && (monsterIndex == -1 ? monster.Index : monsterIndex) != 1)
                return;
            var vanilla = ChampionRandomizer.VanillaHere(monster);
            if (vanilla == null) return;
            __result = vanilla.GetComponent<SkillManager>()?.GetChampionPassive(recursive: true, monsterIndex: 1);
        }
    }

    [HarmonyPatch(typeof(ProgressManager), nameof(ProgressManager.WasChampionKilled))]
    public static class ChampionKilledCheckPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Monster champion, ref bool __result)
        {
            string room = ChampionRandomizer.RoomFor(champion, useCurrentRoom: true);
            if (room == null) return true;
            __result = ChampionRandomizer.RoomKilled(room);
            return false;
        }
    }

    [HarmonyPatch(typeof(ProgressManager), nameof(ProgressManager.ChampionKilled))]
    public static class ChampionKilledRecordPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Monster champion) => ChampionRandomizer.MarkKilled(champion);
    }
}
