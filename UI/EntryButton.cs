using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VisualControls.UI;

/// <summary>The Keymaster button in the top right corner of a Valheim settings page, cloned from a native one.</summary>
internal static class EntryButton
{
    public static void Add(Transform page, Button template, string name, float y, bool controllerOnly)
    {
        Button button = Object.Instantiate(template, page, false);
        button.name = name;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(() => VisualControlsPanel.OpenOrCreate(page, template, controllerOnly));

        RectTransform rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-24f, y);
        rect.sizeDelta = new Vector2(190f, 42f);
        rect.localScale = Vector3.one;

        TMP_Text? label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.text = "Keymaster";
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = 22f;
        }

        button.gameObject.SetActive(true);
    }
}
