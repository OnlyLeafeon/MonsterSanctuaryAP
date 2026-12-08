using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonsterSanctuaryAP.ArchipelagoClient;
using UnityEngine;

namespace MonsterSanctuaryAP
{
    // Ability Lock (yaml option "ability_lock"): a monster can't use its explore
    // ability until the player has received its unlock items. What each monster
    // needs comes from slot data ("ability_requirements"); received unlock items
    // are counted in the save, so they persist and work offline once the slot's
    // data has been loaded this session. Ported from the earlier Monster
    // Sanctuary Archipelago client.
    public static class AbilityLock
    {
        private const string CountPrefix = "AP_Unlock_";

        private static object _namesFor;
        private static HashSet<string> _names = new HashSet<string>();

        public static bool Enabled =>
            ApState.AbilityLockMode != 0 && ApState.AbilityRequirements.Count > 0 && ItemGranter.IsArchipelagoSave;

        public static bool IsUnlockItem(string itemName)
        {
            if (ApState.AbilityLockMode == 0 || itemName == null) return false;
            if (!ReferenceEquals(_namesFor, ApState.AbilityRequirements))
            {
                _namesFor = ApState.AbilityRequirements;
                _names = new HashSet<string>(ApState.AbilityRequirements.Values.SelectMany(r => r).Select(r => r.Key));
            }
            return _names.Contains(itemName);
        }

        public static int Count(string itemName) =>
            ProgressManager.Instance != null ? ProgressManager.Instance.GetInt(CountPrefix + itemName) : 0;

        public static void Add(string itemName) =>
            ProgressManager.Instance.SetInt(CountPrefix + itemName, Count(itemName) + 1);

        public static List<KeyValuePair<string, int>> Requirements(string monsterName) =>
            monsterName != null && ApState.AbilityRequirements.TryGetValue(monsterName, out var needs)
                ? needs : new List<KeyValuePair<string, int>>();

        public static string NameOf(Monster monster)
        {
            if (monster == null) return null;
            try { return monster.OriginalMonsterName; }
            catch { return monster.Name; }
        }

        public static bool IsUnlocked(string monsterName) =>
            !Enabled || Requirements(monsterName).All(need => Count(need.Key) >= need.Value);

        public static bool IsUnlocked(Monster monster) => IsUnlocked(NameOf(monster));

        /// <summary>"0/1 Progressive Mobility" per item, green when held, red when not.</summary>
        public static string RequirementText(string monsterName)
        {
            var parts = Requirements(monsterName).Select(need =>
            {
                string text = $"{Mathf.Min(Count(need.Key), need.Value)}/{need.Value} {need.Key}";
                return Count(need.Key) >= need.Value ? GameDefines.FormatTextAsGreen(text, true) : GameDefines.FormatTextAsRed(text);
            }).ToList();
            if (parts.Count == 0) return "";
            if (parts.Count == 1) return parts[0];
            return string.Join(", ", parts.Take(parts.Count - 1).ToArray()) + " and " + parts.Last();
        }

        /// <summary>Popup text for a received unlock item: which monsters it unlocked.</summary>
        public static string ReceivedText(string itemName)
        {
            // The current follower first, then the player's other monsters, then the rest.
            var owned = new HashSet<string>((PlayerController.Instance?.Monsters?.AllMonster ?? new List<Monster>()).Select(NameOf).Where(n => n != null));
            string follower = NameOf(PlayerController.Instance?.Follower?.Monster);
            var unlocked = ApState.AbilityRequirements
                .Where(r => r.Value.Any(need => need.Key == itemName) && IsUnlocked(r.Key))
                .Select(r => r.Key).OrderBy(n => n == follower ? 0 : owned.Contains(n) ? 1 : 2).ThenBy(n => n).ToList();
            string text = "Received " + GameDefines.FormatTextAsInfo(itemName) + ".";
            if (unlocked.Count == 0) return text + "\nNo monster can use its ability with it yet.";
            string names = unlocked.Count <= 6
                ? string.Join(", ", unlocked.ToArray())
                : string.Join(", ", unlocked.Take(6).ToArray()) + $" and {unlocked.Count - 6} more";
            return text + "\nExplore ability unlocked for: " + names;
        }
    }

    [HarmonyPatch(typeof(PlayerFollower), "CanUseAction")]
    public static class AbilityLockCanUseAction
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerFollower __instance, ref bool __result)
        {
            if (__result && AbilityLock.Enabled && !AbilityLock.IsUnlocked(__instance.Monster)) __result = false;
        }
    }

    // Secret Vision shows invisible platforms just by following; keep them hidden while locked.
    [HarmonyPatch(typeof(InvisiblePlatform), "Update")]
    public static class AbilityLockInvisiblePlatform
    {
        [HarmonyPrefix]
        public static bool Prefix(InvisiblePlatform __instance, ref bool ___IsVisible)
        {
            if (!AbilityLock.Enabled || GameController.Instance == null) return true;
            Monster follower = PlayerController.Instance?.Follower?.Monster;
            if (follower == null) return true;
            bool visible = follower.ExploreAction.GetComponent<ExploreAbility>() is SecretVisionAbility && AbilityLock.IsUnlocked(follower);
            if (visible != ___IsVisible)
            {
                ___IsVisible = visible;
                __instance.PlatformRoot.SetActive(visible);
            }
            return false;
        }
    }

    // Light / Sonar light dark rooms just by following; only the follower's light is suppressed.
    [HarmonyPatch(typeof(DarkRoomLightManager), "LightenArea")]
    public static class AbilityLockDarkRooms
    {
        [HarmonyPrefix]
        public static bool Prefix(Vector3 position)
        {
            if (!AbilityLock.Enabled) return true;
            var follower = PlayerController.Instance?.Follower;
            if (follower == null || position != follower.transform.position) return true;
            return AbilityLock.IsUnlocked(follower.Monster);
        }
    }

    // Follower selection: locked monsters are greyed out and explain what they need.
    [HarmonyPatch(typeof(MonsterSelector), "UpdateDisabledStatus")]
    public static class AbilityLockSelectorDisabled
    {
        [HarmonyPostfix]
        public static void Postfix(MonsterSelector __instance, MonsterSelectorView monsterView)
        {
            if (!AbilityLock.Enabled || __instance.CurrentSelectType != MonsterSelector.MonsterSelectType.SelectFollower) return;
            if (monsterView?.Monster != null && !AbilityLock.IsUnlocked(monsterView.Monster)) monsterView.SetDisabled(true);
        }
    }

    [HarmonyPatch(typeof(MonsterSelector), "OnItemSelected")]
    public static class AbilityLockSelectorPick
    {
        [HarmonyPrefix]
        public static bool Prefix(MonsterSelector __instance, MenuListItem item)
        {
            if (!AbilityLock.Enabled || __instance.CurrentSelectType != MonsterSelector.MonsterSelectType.SelectFollower) return true;
            var view = item?.GetComponent<MonsterSelectorView>();
            if (view?.Monster == null || !view.IsDisabled || AbilityLock.IsUnlocked(view.Monster)) return true;

            SFXController.Instance.PlaySFX(SFXController.Instance.SFXMenuCancel);
            __instance.MenuList.SetLocked(true);
            UIController.Instance.PopupController.ShowMessage(
                "Ability locked",
                $"{view.Monster.GetName()} can't follow you until you have {AbilityLock.RequirementText(AbilityLock.NameOf(view.Monster))}.",
                () => __instance.MenuList.SetLocked(false));
            return false;
        }
    }

    [HarmonyPatch(typeof(FollowerTooltip), "Open")]
    public static class AbilityLockTooltip
    {
        [HarmonyPostfix]
        public static void Postfix(FollowerTooltip __instance, Monster monster)
        {
            if (!AbilityLock.Enabled || monster == null) return;
            string needs = AbilityLock.RequirementText(AbilityLock.NameOf(monster));
            if (needs.Length > 0) __instance.Description.text = $"- Requires: {needs}\n{__instance.Description.text}";
        }
    }
}
