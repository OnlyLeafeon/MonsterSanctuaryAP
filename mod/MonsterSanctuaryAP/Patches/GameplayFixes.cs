using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    public static class GameplayFixes
    {
        private static bool _spectralRewardsFixed;

        // The four spectral familiars have empty reward lists: the game never
        // expects to fight one in the wild. With monster randomization they can
        // appear in normal encounters, and the battle reward then rolled a null
        // item and threw every frame (InventoryManager.AddItemToList). Give them
        // a normal-shaped reward list (2 common, 3 rare with their own egg third,
        // where shifted monsters' eggs are read from).
        public static void EnsureSpectralRewards()
        {
            if (_spectralRewardsFixed) return;
            var worldData = MonsterRandomizer.FindWorldData();
            if (worldData?.Referenceables == null) return;

            var monsters = worldData.Referenceables.Where(r => r != null).Select(r => r.GetComponent<Monster>()).Where(m => m != null).ToList();
            var template = monsters.FirstOrDefault(m => m.Name == "Blob");
            if (template == null || template.RewardsCommon.Count < 2 || template.RewardsRare.Count < 2) return;

            foreach (var monster in monsters)
            {
                bool empty = (monster.RewardsCommon == null || monster.RewardsCommon.Count == 0) &&
                             (monster.RewardsRare == null || monster.RewardsRare.Count == 0);
                if (!empty || monster.EvolutionEgg == null) continue;
                monster.RewardsCommon = new List<GameObject>(template.RewardsCommon.Take(2));
                monster.RewardsRare = new List<GameObject> { template.RewardsRare[0], template.RewardsRare[1], monster.EvolutionEgg };
                MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Gave {monster.Name} battle rewards (egg: {monster.EvolutionEgg.name})");
            }
            _spectralRewardsFixed = true;
        }
    }

    // Never add a null reward (monsters with missing reward data), and never
    // the same egg or catalyst twice in one reward screen.
    [HarmonyPatch(typeof(CombatController), "AddRewardItem")]
    public static class SkipNullRewardItem
    {
        [HarmonyPrefix]
        public static bool Prefix(List<InventoryItem> items, BaseItem item)
        {
            if (item == null)
            {
                MonsterSanctuaryAPPlugin.Log.LogWarning("[AP] Skipped a null battle reward");
                return false;
            }
            if ((item is Egg || item is Catalyst) && items != null && items.Any(i => i.Item == item)) return false;
            return true;
        }
    }

    // "Always drop eggs" option: every defeated monster adds its egg (in its shift).
    [HarmonyPatch(typeof(CombatController), "GrantReward")]
    public static class AlwaysDropEggs
    {
        [HarmonyPrefix]
        public static void Prefix(CombatController __instance, List<InventoryItem> ___rareRewards)
        {
            if (!ApState.Authenticated || !ApState.AlwaysDropEgg || GameModeManager.Instance.BraveryMode) return;
            var encounter = __instance.CurrentEncounter;
            if (encounter == null || encounter.EncounterType == EEncounterType.InfinityArena || encounter.IsChampionChallenge ||
                encounter.EncounterType == EEncounterType.KeeperBattle || encounter.EncounterType == EEncounterType.KeeperBattleChallenge) return;
            foreach (Monster enemy in __instance.Enemies)
            {
                Egg egg = enemy?.GetEggReward();
                if (egg != null) __instance.AddRewardItem(___rareRewards, egg, 1, (int)enemy.Shift);
            }
        }
    }

    // The reward screen fits 7 items plus gold; extra eggs could overflow it.
    [HarmonyPatch(typeof(PopupController), "ShowRewards")]
    public static class TrimRewardScreen
    {
        [HarmonyPrefix]
        public static void Prefix(List<InventoryItem> commonItems, List<InventoryItem> rareItems, ref int gold)
        {
            int extra = (gold > 0 ? 1 : 0) + (commonItems?.Count ?? 0) + (rareItems?.Count ?? 0) - 8;
            while (extra-- > 0)
            {
                if (commonItems != null && commonItems.Count > 0) commonItems.RemoveAt(0);   // still in the inventory, just not listed
                else if (rareItems != null && rareItems.Count > 0) rareItems.RemoveAt(0);
                else gold = 0;
            }
        }
    }

    // DeathLink: losing a battle tells the other players.
    [HarmonyPatch(typeof(CombatController), "LoseCombat")]
    public static class SendDeathLinkOnDefeat
    {
        [HarmonyPostfix]
        public static void Postfix() => ApState.SendDeathLink("lost a battle");
    }

    [HarmonyPatch(typeof(InventoryManager), "AddItem", new[] { typeof(BaseItem), typeof(int), typeof(int) })]
    public static class SkipNullInventoryItem
    {
        [HarmonyPrefix]
        public static bool Prefix(BaseItem item) => item != null;
    }

    // Include Underworld / Include Forgotten World off: those areas' chests are
    // not locations, and they are removed from the game.
    [HarmonyPatch(typeof(Chest), "Start")]
    public static class HideLeftOutAreaChests
    {
        [HarmonyPostfix]
        public static void Postfix(Chest __instance)
        {
            if (__instance == null || !__instance.gameObject.activeSelf) return;
            if (!ApState.Authenticated && !ItemGranter.IsArchipelagoSave) return;
            if (ItemGranter.IsAreaLeftOut(MonsterRandomizer.AreaOf(__instance.gameObject.scene.name)))
                __instance.gameObject.SetActive(false);
        }
    }
    // The Abandoned Tower entrance walls only open when "KeyOfPowerGained" is
    // set. In the base game the Underworld chest holding the Key of Power sets
    // it; with Archipelago that chest is a check and the key arrives as an
    // item, so the flag counts as set whenever the key is in the inventory.
    [HarmonyPatch(typeof(ProgressManager), "GetBool")]
    public static class KeyOfPowerFlag
    {
        public const string Flag = "KeyOfPowerGained";

        [HarmonyPostfix]
        public static void Postfix(ProgressManager __instance, string name, ref bool __result)
        {
            if (__result || name != Flag) return;
            if (!ApState.Authenticated && !ItemGranter.IsArchipelagoSave) return;
            var uniques = PlayerController.Instance?.Inventory?.Uniques;
            if (uniques == null || !uniques.Any(u => u?.Item != null && u.Item.BaseName == "Key of Power")) return;
            __instance.SetBool(Flag, true, false);
            __result = true;
        }
    }
}
