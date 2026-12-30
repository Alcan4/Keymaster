using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using VisualControls.Interop;
using Valheim.SettingsGui;

namespace VisualControls.UI;

/// <summary>Adds a Keymaster button to Valheim's Controller tab that opens the list with only controller buttons.</summary>
[HarmonyPatch(typeof(GamepadSettings), nameof(GamepadSettings.Initialize))]
internal static class ControllerTabPatch
{
    private const string EntryButtonName = "KeymasterControllerEntryButton";

    [HarmonyPostfix]
    private static void AddEntry(GamepadSettings __instance)
    {
        try
        {
            Transform page = __instance.transform;
            if (page.Find(EntryButtonName) != null)
            {
                return;
            }

            KeyboardMouseSettings? keyboardPage = page.root.GetComponentsInChildren<KeyboardMouseSettings>(true).FirstOrDefault();
            Button? template = keyboardPage != null ? ValheimPrivateAccess.GetNativeKeyButton(keyboardPage) : null;
            if (template == null)
            {
                VisualControls.Log.LogWarning("Keymaster could not find a native button for the Controller tab.");
                return;
            }

            // Below the Glyphs dropdown, in the empty space right of the sliders.
            EntryButton.Add(page, template, EntryButtonName, -112f, controllerOnly: true);
        }
        catch (System.Exception exception)
        {
            VisualControls.Log.LogError($"Keymaster Controller tab integration failed: {exception}");
        }
    }
}
