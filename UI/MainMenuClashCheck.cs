using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VisualControls.Bindings;

namespace VisualControls.UI;

/// <summary>
/// Runs one binding scan each time the main menu opens, logs key clashes between different mods (or a mod and
/// Valheim), and shows a small banner. Nothing recurs: the scan happens once per menu visit, the banner is static.
/// </summary>
[HarmonyPatch(typeof(FejdStartup), nameof(FejdStartup.Start))]
internal static class MainMenuClashCheck
{
    [HarmonyPostfix]
    private static void CheckClashes(FejdStartup __instance)
    {
        try
        {
            var registry = new BindingRegistry();
            // Hardcoded keys need an IL scan of every mod; keep that for the editor, not every menu visit.
            registry.Refresh(includeHardcoded: false);
            List<string> clashes = Describe(registry.Bindings);
            if (clashes.Count == 0)
            {
                VisualControls.Log.LogInfo($"Key check: {registry.Bindings.Count} bindings, no clashes between mods.");
                return;
            }

            VisualControls.Log.LogWarning($"Key check: {clashes.Count} key clash(es) between mods:");
            foreach (string clash in clashes)
            {
                VisualControls.Log.LogWarning("  " + clash);
            }

            if (VisualControls.MenuBanner.Value)
            {
                ShowBanner(__instance, clashes.Count);
            }
        }
        catch (Exception exception)
        {
            VisualControls.Log.LogWarning($"Main menu key check failed: {exception.Message}");
        }
    }

    /// <summary>One line per clashing key, e.g. "F5: Toggle map (Mod A), Screenshot (Mod B)".</summary>
    internal static List<string> Describe(IEnumerable<BindingDescriptor> bindings)
    {
        return bindings
            .Where(binding => binding.ConflictCount > 0)
            .GroupBy(binding => binding.Current.Identity, StringComparer.Ordinal)
            .Select(group => $"{group.First().Current.DisplayName}: " +
                             string.Join(", ", group.Select(b => $"{b.DisplayName} ({b.SourceName})")))
            .OrderBy(line => line, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ShowBanner(FejdStartup menu, int count)
    {
        var root = new GameObject("KeymasterClashBanner", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(menu.transform, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        var textObject = new GameObject("Text", typeof(RectTransform));
        textObject.SetActive(false);
        textObject.transform.SetParent(root.transform, false);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        TMP_Text? native = menu.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.font != null);
        if (native != null)
        {
            text.font = native.font;
            text.fontSharedMaterial = native.fontSharedMaterial;
        }

        text.fontSize = 20f;
        text.color = new Color(1f, 0.63f, 0.2f, 1f);
        text.alignment = TextAlignmentOptions.TopRight;
        text.raycastTarget = false;
        text.text = UiText.Format("banner_clashes", count);

        var rect = (RectTransform)textObject.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-24f, -20f);
        rect.sizeDelta = new Vector2(620f, 60f);
        textObject.SetActive(true);
    }
}
