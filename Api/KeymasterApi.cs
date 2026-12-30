using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace Keymaster;

/// <summary>
/// Optional API for other mods (soft dependency: call it only when Chainloader.PluginInfos contains
/// "xyz.alcan.keymaster", or through reflection). Registered actions are saved in Keymaster's config, shown in its
/// list under the calling mod's name, rebind cleanly without interception, and are checked for clashes only against
/// actions in the same context.
/// <code>
/// KeymasterApi.Register("my.mod.guid", "OpenMenu", new KeyboardShortcut(KeyCode.F7), KeymasterApi.ContextInGame);
/// if (KeymasterApi.IsPressed("my.mod.guid", "OpenMenu")) { ... }
/// </code>
/// </summary>
public static class KeymasterApi
{
    public const string ContextAny = "any";
    public const string ContextInGame = "in-game";
    public const string ContextBuild = "build";
    public const string ContextInventory = "inventory";
    public const string ContextMap = "map";

    internal sealed class Action
    {
        public string ModGuid = string.Empty;
        public string ModName = string.Empty;
        public string ActionId = string.Empty;
        public string Context = ContextAny;
        public ConfigEntry<KeyboardShortcut> Entry = null!;
    }

    private static readonly Dictionary<string, Action> Actions = new(StringComparer.Ordinal);
    private static ConfigFile? _config;

    internal static IEnumerable<Action> All => Actions.Values;

    internal static void Initialize(ConfigFile config) => _config = config;

    /// <summary>Registers (or re-registers) an action. Returns false if Keymaster isn't ready or the arguments are empty.</summary>
    public static bool Register(string modGuid, string actionId, KeyboardShortcut defaultKey, string context = ContextAny, string description = "")
    {
        if (_config == null || string.IsNullOrWhiteSpace(modGuid) || string.IsNullOrWhiteSpace(actionId))
        {
            return false;
        }

        string id = Key(modGuid, actionId);
        if (Actions.TryGetValue(id, out Action? existing))
        {
            existing.Context = string.IsNullOrWhiteSpace(context) ? ContextAny : context;
            return true;
        }

        string modName = Chainloader.PluginInfos.TryGetValue(modGuid, out BepInEx.PluginInfo? info) ? info.Metadata.Name : modGuid;
        ConfigEntry<KeyboardShortcut> entry = _config.Bind("API: " + Clean(modName), Clean(actionId), defaultKey,
            string.IsNullOrWhiteSpace(description) ? $"Registered by {modName} through the Keymaster API." : description);
        Actions[id] = new Action
        {
            ModGuid = modGuid,
            ModName = modName,
            ActionId = actionId,
            Context = string.IsNullOrWhiteSpace(context) ? ContextAny : context,
            Entry = entry
        };
        return true;
    }

    /// <summary>True on the frame the action's key (with its modifiers) goes down. False if it isn't registered.</summary>
    public static bool IsPressed(string modGuid, string actionId) =>
        Actions.TryGetValue(Key(modGuid, actionId), out Action? action) && action.Entry.Value.IsDown();

    /// <summary>True while the action's key is held.</summary>
    public static bool IsHeld(string modGuid, string actionId) =>
        Actions.TryGetValue(Key(modGuid, actionId), out Action? action) && action.Entry.Value.IsPressed();

    /// <summary>The current key, e.g. to show it in a hint. Empty if not registered.</summary>
    public static KeyboardShortcut GetKey(string modGuid, string actionId) =>
        Actions.TryGetValue(Key(modGuid, actionId), out Action? action) ? action.Entry.Value : KeyboardShortcut.Empty;

    private static string Key(string modGuid, string actionId) => modGuid + "\n" + actionId;

    private static string Clean(string text)
    {
        char[] bad = { '=', '\n', '\t', '\\', '"', '\'', '[', ']' };
        return new string(text.Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Trim();
    }
}
