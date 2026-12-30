using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace VisualControls;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInIncompatibility("aedenthorn.CustomControls")]
public sealed class VisualControls : BaseUnityPlugin
{
    public const string PluginGuid = "xyz.alcan.keymaster";
    public const string PluginName = "Keymaster";
    public const string PluginVersion = "1.0.1";

    internal static ManualLogSource Log { get; private set; } = null!;
    internal static ConfigEntry<bool> MenuBanner { get; private set; } = null!;
    private Harmony _harmony = null!;

    private void Awake()
    {
        Log = Logger;
        // Write the config file once after all binds instead of once per Bind.
        Config.SaveOnConfigSet = false;
        MenuBanner = Config.Bind("Key clashes", "Main menu banner", true,
            "Show a short note on the main menu when two mods (or a mod and Valheim) use the same key. Clashes are always written to the log.");
        Bindings.ControllerBindings.Bind(Config);
        global::Keymaster.KeymasterApi.Initialize(Config);
        Config.Save();
        Config.SaveOnConfigSet = true;
        Bindings.BindingPresentation.TokenLocalizer = token => Localization.instance?.Localize(token);
        // Patches stay for the whole session: no UnpatchSelf in OnDestroy, which would silently drop them
        // if BepInEx's manager object gets destroyed while the game keeps running.
        _harmony = new Harmony(PluginGuid);
        _harmony.PatchAll(Assembly.GetExecutingAssembly());
        Logger.LogInfo("Keymaster (Visual Controls) loaded; binding discovery remains dormant until the editor is opened.");
        Interop.ValheimPrivateAccess.LogMissingMembers();
    }

    // Start runs once after every plugin's Awake, so all mods are loaded. Only mods with remaps are patched.
    private void Start()
    {
        try
        {
            Interception.KeyInterception.Initialize(Config, _harmony);
        }
        catch (System.Exception exception)
        {
            Logger.LogError($"Key interception setup failed; all mods keep their original keys: {exception}");
        }
    }
}
