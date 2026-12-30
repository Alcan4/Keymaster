using HarmonyLib;
using UnityEngine.UI;
using VisualControls.Interop;
using Valheim.SettingsGui;

namespace VisualControls.UI;

/// <summary>Adds the Keymaster button once, when Valheim builds the Keyboard &amp; Mouse page.</summary>
[HarmonyPatch(typeof(KeyboardMouseSettings), nameof(KeyboardMouseSettings.Initialize))]
internal static class SettingsIntegrationPatch
{
    private const string EntryButtonName = "VisualControlsEntryButton";

    [HarmonyPostfix]
    private static void AddVisualControlsEntry(KeyboardMouseSettings __instance)
    {
        try
        {
            VisualControlsPanel.CacheNativeLabels(__instance);
            if (__instance.transform.Find(EntryButtonName) != null)
            {
                return;
            }

            Button? template = ValheimPrivateAccess.GetNativeKeyButton(__instance);
            if (template == null)
            {
                VisualControls.Log.LogWarning("VisualControls could not find a native settings button to clone.");
                return;
            }

            EntryButton.Add(__instance.transform, template, EntryButtonName, -24f, controllerOnly: false);
            VisualControls.Log.LogInfo("Keymaster entry added to keyboard and mouse settings.");
        }
        catch (System.Exception exception)
        {
            VisualControls.Log.LogError($"VisualControls settings integration failed: {exception}");
        }
    }
}
