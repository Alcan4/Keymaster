using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.UI;
using Valheim.SettingsGui;

namespace VisualControls.Interop;

internal static class ValheimPrivateAccess
{
    private static readonly FieldInfo? BottomRightKeyButtonField =
        AccessTools.Field(typeof(KeyboardMouseSettings), "m_bottomRightKeyButton");

    private static readonly FieldInfo? BottomLeftKeyButtonField =
        AccessTools.Field(typeof(KeyboardMouseSettings), "m_bottomLeftKeyButton");

    private static readonly FieldInfo? ZInputButtonsField =
        AccessTools.Field(typeof(ZInput), "m_buttons");

    private static readonly FieldInfo? KeysField =
        AccessTools.Field(typeof(KeyboardMouseSettings), "m_keys");

    private static readonly FieldInfo? MouseSensitivityTextField =
        AccessTools.Field(typeof(KeyboardMouseSettings), "m_mouseSensitivityText");

    private static readonly MethodInfo? UpdateBindingsMethod =
        AccessTools.Method(typeof(KeyboardMouseSettings), "UpdateBindings");

    /// <summary>
    /// Logs once, at startup, any Valheim internal that could not be found (usually after a game update),
    /// so a broken feature shows up in the log instead of failing silently.
    /// </summary>
    public static void LogMissingMembers()
    {
        var missing = new List<string>();
        void Check(object? member, string name)
        {
            if (member == null)
            {
                missing.Add(name);
            }
        }

        Check(BottomRightKeyButtonField, "KeyboardMouseSettings field m_bottomRightKeyButton");
        Check(BottomLeftKeyButtonField, "KeyboardMouseSettings field m_bottomLeftKeyButton");
        Check(ZInputButtonsField, "ZInput field m_buttons");
        Check(KeysField, "KeyboardMouseSettings field m_keys");
        Check(MouseSensitivityTextField, "KeyboardMouseSettings field m_mouseSensitivityText");
        Check(UpdateBindingsMethod, "KeyboardMouseSettings method UpdateBindings");

        if (missing.Count > 0)
        {
            VisualControls.Log.LogWarning("Visual Controls couldn't find these Valheim internals (a game update may have changed them); " +
                                  "the related features are skipped: " + string.Join(", ", missing));
        }
    }

    public static List<KeySetting>? GetKeySettings(KeyboardMouseSettings settings)
    {
        return GetValue<List<KeySetting>>(KeysField, settings);
    }

    public static TMPro.TMP_Text? GetMouseSensitivityText(KeyboardMouseSettings settings)
    {
        return GetValue<TMPro.TMP_Text>(MouseSensitivityTextField, settings);
    }

    /// <summary>Refreshes the vanilla page's key labels after a change made in Visual Controls.</summary>
    public static void UpdateVanillaBindings(KeyboardMouseSettings settings)
    {
        try
        {
            UpdateBindingsMethod?.Invoke(settings, null);
        }
        catch (System.Exception exception)
        {
            VisualControls.Log.LogWarning($"Couldn't refresh Valheim's key labels after a change: {exception.GetBaseException().Message}");
        }
    }

    public static Button? GetNativeKeyButton(KeyboardMouseSettings settings)
    {
        return GetValue<Button>(BottomRightKeyButtonField, settings) ??
               GetValue<Button>(BottomLeftKeyButtonField, settings);
    }

    public static Dictionary<string, ZInput.ButtonDef>? GetZInputButtons(ZInput zInput)
    {
        return GetValue<Dictionary<string, ZInput.ButtonDef>>(ZInputButtonsField, zInput);
    }

    private static T? GetValue<T>(FieldInfo? field, object instance)
        where T : class
    {
        try
        {
            return field?.GetValue(instance) as T;
        }
        catch (System.Exception exception)
        {
            VisualControls.Log.LogWarning($"Couldn't read Valheim field {field?.Name}: {exception.GetBaseException().Message}");
            return null;
        }
    }
}
