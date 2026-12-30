using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using VisualControls.Interop;

namespace VisualControls.Bindings;

/// <summary>
/// Valheim rebuilds its controller buttons (non-rebindable) every time the controller layout changes, and only saves
/// keyboard/mouse overrides. Keymaster keeps controller overrides in its own config ("JoyJump=&lt;Gamepad&gt;/buttonNorth; ...")
/// and re-applies them right after Valheim rebuilds the buttons. Nothing runs during play: the postfix only fires on
/// startup and on a layout change.
/// </summary>
[HarmonyPatch(typeof(ZInput), nameof(ZInput.UpdateGamepadInputLayout))]
internal static class ControllerBindings
{
    private static ConfigEntry<string>? _config;
    private static readonly Dictionary<string, string> Overrides = new(StringComparer.Ordinal);

    public static void Bind(ConfigFile config)
    {
        _config = config.Bind("Controller", "Button overrides", string.Empty, new ConfigDescription(
            "Controller buttons changed in Keymaster. Change or reset them in Keymaster's All bindings list.",
            null, new ConfigurationManagerAttributes { Browsable = false }));
        Overrides.Clear();
        foreach (string pair in _config.Value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int split = pair.IndexOf('=');
            if (split > 0 && pair.IndexOf("<Gamepad>/", StringComparison.OrdinalIgnoreCase) > split)
            {
                Overrides[pair.Substring(0, split).Trim()] = pair.Substring(split + 1).Trim();
            }
        }
    }

    public static void Set(string action, ZInput.ButtonDef button, string path)
    {
        button.Rebind(path);
        Overrides[action] = path;
        Save();
    }

    public static void Clear(string action, ZInput.ButtonDef button)
    {
        button.ResetBinding();
        Overrides.Remove(action);
        Save();
    }

    private static void Save()
    {
        if (_config == null)
        {
            return;
        }

        _config.Value = string.Join("; ", Overrides.Select(pair => $"{pair.Key}={pair.Value}"));
        _config.ConfigFile.Save();
    }

    [HarmonyPostfix]
    private static void ReapplyAfterLayoutChange(ZInput __instance)
    {
        if (Overrides.Count == 0)
        {
            return;
        }

        try
        {
            Dictionary<string, ZInput.ButtonDef>? buttons = ValheimPrivateAccess.GetZInputButtons(__instance);
            if (buttons == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> pair in Overrides)
            {
                if (buttons.TryGetValue(pair.Key, out ZInput.ButtonDef button) && button?.ButtonAction != null)
                {
                    button.Rebind(pair.Value);
                }
            }
        }
        catch (Exception exception)
        {
            VisualControls.Log.LogWarning($"Couldn't re-apply controller button changes; Valheim's layout is used: {exception.Message}");
        }
    }
}
