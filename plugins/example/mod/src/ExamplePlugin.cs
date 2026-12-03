using HarmonyLib;
using MonsterSanctuaryAP.Plugins;

namespace ExamplePlugin
{
    // Tutorial step 4: game code.
    //
    // The mod loads every DLL in the .mspl's mod/ folder, applies its
    // [HarmonyPatch] classes, then creates each class that implements IMsPlugin
    // and calls Load once. data.json already makes the "Example Potion Bundle"
    // item give 3 Small Potions, so this code only does what data can't:
    // sending a check when you enter a room, using an option, and patching the game.
    public class ExamplePlugin : IMsPlugin
    {
        // The id of the location data.json adds.
        public const long WelcomeLocation = 7000101;

        public void Load(MsPluginContext context)
        {
            context.Log.LogInfo($"{context.Name} {context.Version} loaded; greeting in data.json: {context.Data["slot_data"]?["greeting"]}");

            // Our own check: reaching Mountain Path North 2 sends the welcome location.
            context.SceneLoaded += scene =>
            {
                // IsActive: the connected seed (or, offline, the save) uses this plugin.
                if (scene != "MountainPath_North2" || !context.IsActive || context.IsLocationChecked(WelcomeLocation)) return;
                context.CheckLocation(WelcomeLocation);

                // Options holds this player's values of the options data.json defines.
                int gold = (int?)context.Options["example_welcome_gold"] ?? 0;
                if (gold > 0 && PlayerController.Instance != null) PlayerController.Instance.Gold += gold;
                context.Log.LogInfo($"welcome check sent, {gold} gold given");
            };

            // SlotData holds data.json's slot_data plus whatever the world hook added.
            context.Connected += () => context.Log.LogInfo($"connected; plugin data: {context.SlotData}");
        }
    }

    // Harmony patches in a plugin's DLL are applied automatically. This one
    // only counts calls; a real plugin can patch any game method this way.
    [HarmonyPatch(typeof(ProgressManager), "GetBool")]
    public static class ExamplePatch
    {
        public static int Calls;

        [HarmonyPostfix]
        public static void Postfix(string name)
        {
            if (name == "ExamplePluginPatchProbe") Calls++;
        }
    }
}
