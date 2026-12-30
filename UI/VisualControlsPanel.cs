using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;
using Valheim.SettingsGui;
using VisualControls.Bindings;
using VisualControls.Interop;
using Object = UnityEngine.Object;

namespace VisualControls.UI;

/// <summary>
/// Replaces the contents of Valheim's Keyboard &amp; Mouse settings page while open.
/// The Settings frame, its top tabs and its Back/OK buttons stay vanilla and visible;
/// only the page body is swapped, and "Back to vanilla controls" restores it exactly.
///
/// Layout, top to bottom, never overlapping:
///   header   [Back to vanilla controls]  [Keyboard | All bindings]  [layout]
///   tools    [search]  [Press a key to find]  [Clashes only | Show unbound | Show internal inputs]
///   device   keyboard + nav block + numpad, mouse row with combo toggles, legend  (Keyboard view only)
///   hint     one line of plain guidance
///   lower    action chooser (left)  |  details + Change / Reset (right)
/// The lower area only appears once a key is selected in the Keyboard view.
///
/// Performance: no Update/LateUpdate. Coroutines only run during an explicit rebind or key find.
/// </summary>
internal sealed class VisualControlsPanel : MonoBehaviour
{
    private const string PanelName = "VisualControlsPanel";
    private const float MaxKeyHeight = 32f;
    private const float MaxKeyUnit = 46f;
    private const float RowSpacing = 4f;
    private const float RootPadding = 16f;
    private const string WheelIdentity = "mouse:scroll";

    private static readonly Color Gold = new(0.98f, 0.76f, 0.32f, 1f);
    private static readonly Color Warning = new(0.95f, 0.55f, 0.25f, 1f);
    private static readonly Color Muted = new(1f, 1f, 1f, 0.38f);
    private static readonly Color ModBlue = new(0.55f, 0.8f, 1f, 1f);

    private static readonly KeyCode[] ModifierKeys =
    {
        KeyCode.LeftControl, KeyCode.RightControl,
        KeyCode.LeftShift, KeyCode.RightShift,
        KeyCode.LeftAlt, KeyCode.RightAlt,
        KeyCode.LeftCommand, KeyCode.RightCommand,
        KeyCode.LeftWindows, KeyCode.RightWindows
    };

    private static readonly KeyCode[] CaptureKeys = Enum.GetValues(typeof(KeyCode))
        .Cast<KeyCode>()
        .Where(key => key != KeyCode.None && Array.IndexOf(ModifierKeys, key) < 0)
        .Distinct()
        .ToArray();

    private readonly BindingRegistry _registry = new();
    private readonly List<Button> _actionRows = new();
    private readonly Dictionary<string, List<VisualKey>> _visualKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<GameObject, CanvasGroupState> _hiddenSettingsChildren = new();
    private static readonly Dictionary<string, string> NativeLabels = new(StringComparer.OrdinalIgnoreCase);

    private Transform _page = null!;
    private Button _buttonTemplate = null!;
    private TMP_Text _textTemplate = null!;

    private GameObject _deviceArea = null!;
    private GameObject _keyboardRoot = null!;
    private GameObject _lowerArea = null!;
    private Transform _actionContent = null!;
    private TMP_Text _hintText = null!;
    private TMP_Text _listHeader = null!;
    private TMP_Text _detailsTitle = null!;
    private TMP_Text _detailsText = null!;
    private Button _changeButton = null!;
    private Button _resetButton = null!;
    private Button _deviceViewButton = null!;
    private Button _allViewButton = null!;
    private Button _layoutButton = null!;
    private Button _internalToggle = null!;
    private Button _unboundToggle = null!;

    private BindingDescriptor? _selectedBinding;
    private string _selectedKeyIdentity = string.Empty;
    private string _selectedKeyLabel = string.Empty;
    private View _view = View.All;
    private KeyboardLayout _keyboardLayout = KeyboardLayout.Qwerty;
    private KeyboardLayout? _builtLayout;
    private bool _keyboardDirty = true;
    private bool _layoutChosenManually;
    private bool _showInternal;
    // Opened from the Controller tab: only controller buttons, no keyboard view.
    private bool _controllerOnly;

    private bool _showUnbound;
    private bool _captureActive;
    private bool _showClashesOnly;
    private string _searchText = string.Empty;
    // Press-to-find result while in All bindings: filters the list to this key instead of leaving the view.
    private string _findKeyIdentity = string.Empty;
    private string _findKeyLabel = string.Empty;
    private ComboMods _findMods = ComboMods.None;
    private ComboMods _comboLatch;
    private float _keyUnit = MaxKeyUnit;
    private float _keyHeight = MaxKeyHeight;

    private TMP_InputField _searchInput = null!;
    private Button _findButton = null!;
    private Button _resetAllButton = null!;
    private Button _undoResetButton = null!;
    private TMP_Text _legendText = null!;
    private float _resetArmedUntil;
    private string _resetArmedFor = string.Empty;
    // Bindings changed by the last Reset all, with the value each had before, for Undo.
    private List<KeyValuePair<string, BindingValue>>? _undoSnapshot;
    private Button _clashesToggle = null!;
    private readonly Dictionary<ComboMods, Button> _comboButtons = new();

    /// <summary>Remembers Valheim's localized action labels from the Keyboard &amp; Mouse page (used by both views).</summary>
    public static void CacheNativeLabels(KeyboardMouseSettings settings)
    {
        List<KeySetting>? keys = ValheimPrivateAccess.GetKeySettings(settings);
        if (keys == null)
        {
            return;
        }

        foreach (KeySetting key in keys)
        {
            if (key?.m_keyTransform == null || string.IsNullOrEmpty(key.m_keyName))
            {
                continue;
            }

            Button? button = key.m_keyTransform.GetComponentInChildren<Button>(true);
            TMP_Text? buttonText = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
            TMP_Text? label = key.m_keyTransform.GetComponentsInChildren<TMP_Text>(true)
                .FirstOrDefault(text => text != buttonText && !string.IsNullOrWhiteSpace(text.text));
            if (label != null)
            {
                NativeLabels[key.m_keyName] = label.text;
            }
        }
    }

    public static void OpenOrCreate(Transform page, Button buttonTemplate, bool controllerOnly = false)
    {
        Transform? existing = page.Find(PanelName);
        VisualControlsPanel panel;

        if (existing != null)
        {
            panel = existing.GetComponent<VisualControlsPanel>();
        }
        else
        {
            var panelObject = new GameObject(PanelName, typeof(RectTransform));
            panelObject.SetActive(false);
            panelObject.transform.SetParent(page, false);
            panel = panelObject.AddComponent<VisualControlsPanel>();
            panel._controllerOnly = controllerOnly;
            panel.Initialize(page, buttonTemplate);
        }

        panel.Open();
    }

    private void Initialize(Transform page, Button buttonTemplate)
    {
        _page = page;
        _buttonTemplate = buttonTemplate;
        // A plain settings label (not a button caption) gives the native body text style.
        KeyboardMouseSettings? keyboardPage = page.GetComponent<KeyboardMouseSettings>() ??
                                              page.root.GetComponentsInChildren<KeyboardMouseSettings>(true).FirstOrDefault();
        _textTemplate = (keyboardPage != null ? ValheimPrivateAccess.GetMouseSensitivityText(keyboardPage) : null) ??
                        buttonTemplate.GetComponentInChildren<TMP_Text>(true);
        if (_textTemplate == null)
        {
            throw new InvalidOperationException("No native TMP text was found to copy the settings style from.");
        }

        BuildUi();
    }

    private void Open()
    {
        if (_page.GetComponent<KeyboardMouseSettings>() is { } keyboardPage)
        {
            CacheNativeLabels(keyboardPage);
        }

        if (!_layoutChosenManually)
        {
            _keyboardLayout = DetectKeyboardLayout();
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        UpdateLayoutButtonLabel();
        // The keyboard (~120 native button clones) is only built when the Visual Controls view is first shown,
        // and rebuilt only when the layout changes. Keymaster opens on All bindings.
        if (_builtLayout != _keyboardLayout)
        {
            _keyboardDirty = true;
        }

        HideVanillaPage();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();

        ClearSelection();
        _undoSnapshot = null;
        long beforeScan = timer.ElapsedMilliseconds;
        _registry.Refresh(NativeLabels);
        long scanMs = timer.ElapsedMilliseconds - beforeScan;
        ShowView(View.All);
        VisualControls.Log.LogInfo($"Keymaster opened: {_registry.Bindings.Count(b => !b.IsInternal)} player-facing bindings ({_registry.Bindings.Count} total). " +
                                   $"Took {timer.ElapsedMilliseconds} ms (bindings {scanMs} ms).");
    }

    private void BackToVanilla()
    {
        if (_captureActive)
        {
            SetHint("Press a key to finish the change, or Escape to cancel it first.");
            return;
        }

        gameObject.SetActive(false);
        RestoreVanillaPage();
        // Vanilla labels may be stale after a rebind made here.
        if (_page.GetComponent<KeyboardMouseSettings>() is { } keyboardPage)
        {
            ValheimPrivateAccess.UpdateVanillaBindings(keyboardPage);
        }
    }

    private void OnDestroy()
    {
        RestoreVanillaPage();
    }

    // ---------------------------------------------------------------- building

    private void BuildUi()
    {
        RectTransform root = (RectTransform)transform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;
        root.localScale = Vector3.one;

        // Transparent: the vanilla Settings frame behind the page stays the background.
        VerticalLayoutGroup rootLayout = gameObject.AddComponent<VerticalLayoutGroup>();
        rootLayout.padding = new RectOffset(16, 16, 12, 12);
        rootLayout.spacing = 10f;
        rootLayout.childAlignment = TextAnchor.UpperCenter;
        rootLayout.childControlHeight = true;
        rootLayout.childControlWidth = true;
        rootLayout.childForceExpandHeight = false;
        rootLayout.childForceExpandWidth = true;

        // Header
        GameObject header = CreateHorizontal("Header", transform, 40f, 8f);
        CreateButton(header.transform, UiText.Get("back"), BackToVanilla, 240f, 38f);
        CreateFlexibleSpacer(header.transform);
        // Keymaster opens on All bindings; the visual keyboard is one click away.
        _allViewButton = CreateButton(header.transform, UiText.Get("all"), () => ShowView(View.All), 150f, 38f);
        _deviceViewButton = CreateButton(header.transform, UiText.Get("visual"),
            () => ShowView(View.Device), 170f, 38f);
        _layoutButton = CreateButton(header.transform, "QWERTY", CycleKeyboardLayout, 110f, 38f);
        _resetAllButton = CreateButton(header.transform, UiText.Get("resetall"), ResetAllShown, 190f, 38f);
        _undoResetButton = CreateButton(header.transform, UiText.Get("undoreset"), UndoReset, 150f, 38f);
        _undoResetButton.gameObject.SetActive(false);

        // Tools: search and find work in both views; the filters only apply to All bindings.
        GameObject tools = CreateHorizontal("Tools", transform, 40f, 8f);
        _searchInput = CreateSearchField(tools.transform, 300f, 38f);
        _findButton = CreateButton(tools.transform, UiText.Get("find"), StartFind, 210f, 38f);
        CreateFlexibleSpacer(tools.transform);
        _clashesToggle = CreateButton(tools.transform, UiText.Get("clashes"), ToggleClashes, 150f, 38f);
        _unboundToggle = CreateButton(tools.transform, UiText.Get("showunbound"), ToggleUnbound, 170f, 38f);
        _internalToggle = CreateButton(tools.transform, UiText.Get("showinternal"), ToggleInternal, 210f, 38f);

        // Device view
        _deviceArea = CreateVertical("DeviceArea", transform, 0f, RowSpacing);
        _deviceArea.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;
        _keyboardRoot = CreateVertical("Keyboard", _deviceArea.transform, 0f, RowSpacing);
        _keyboardRoot.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;
        _legendText = CreateText(_deviceArea.transform, BuildLegend(), 15f, TextAlignmentOptions.Center);
        _legendText.GetComponent<LayoutElement>().preferredHeight = 20f;

        // One line of guidance
        _hintText = CreateText(transform, string.Empty, 18f, TextAlignmentOptions.Center);
        _hintText.GetComponent<LayoutElement>().preferredHeight = 26f;

        // Lower area: chooser | details
        _lowerArea = CreateHorizontal("LowerArea", transform, 0f, 14f);
        _lowerArea.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;
        _lowerArea.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;
        LayoutElement lowerLayout = _lowerArea.GetComponent<LayoutElement>();
        lowerLayout.minHeight = 150f;
        lowerLayout.flexibleHeight = 1f;

        GameObject listColumn = CreateVertical("ListColumn", _lowerArea.transform, 0f, 6f);
        LayoutElement listColumnLayout = listColumn.GetComponent<LayoutElement>();
        listColumnLayout.flexibleWidth = 1.4f;
        // Fixed preferred widths: otherwise a long description's preferred width squeezes the list to a sliver.
        listColumnLayout.preferredWidth = 0f;
        listColumnLayout.minWidth = 320f;
        listColumnLayout.flexibleHeight = 1f;
        _listHeader = CreateText(listColumn.transform, string.Empty, 18f, TextAlignmentOptions.Left);
        _listHeader.GetComponent<LayoutElement>().preferredHeight = 24f;
        BuildActionList(listColumn.transform);

        GameObject detailsColumn = CreateVertical("DetailsColumn", _lowerArea.transform, 0f, 8f);
        LayoutElement detailsColumnLayout = detailsColumn.GetComponent<LayoutElement>();
        detailsColumnLayout.flexibleWidth = 1f;
        detailsColumnLayout.preferredWidth = 0f;
        detailsColumnLayout.minWidth = 0f;
        detailsColumnLayout.flexibleHeight = 1f;
        _detailsTitle = CreateText(detailsColumn.transform, string.Empty, 22f, TextAlignmentOptions.Left);
        _detailsTitle.color = Gold;
        _detailsTitle.GetComponent<LayoutElement>().preferredHeight = 30f;
        _detailsText = CreateText(detailsColumn.transform, string.Empty, 17f, TextAlignmentOptions.TopLeft);
        _detailsText.textWrappingMode = TextWrappingModes.Normal;
        LayoutElement detailsTextLayout = _detailsText.GetComponent<LayoutElement>();
        detailsTextLayout.minHeight = 60f;
        detailsTextLayout.flexibleHeight = 1f;

        GameObject actions = CreateHorizontal("DetailActions", detailsColumn.transform, 40f, 8f);
        actions.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        _changeButton = CreateButton(actions.transform, UiText.Get("change"), ChangeSelected, 150f, 38f);
        _resetButton = CreateButton(actions.transform, UiText.Get("reset"), ResetSelected, 190f, 38f);
    }

    private void BuildActionList(Transform parent)
    {
        GameObject scrollObject = new("ActionScroll", typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
        scrollObject.transform.SetParent(parent, false);
        LayoutElement scrollLayout = scrollObject.GetComponent<LayoutElement>();
        scrollLayout.minHeight = 110f;
        scrollLayout.flexibleHeight = 1f;

        GameObject viewport = new("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(scrollObject.transform, false);
        RectTransform viewportRect = (RectTransform)viewport.transform;
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;

        GameObject content = new("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        RectTransform contentRect = (RectTransform)content.transform;
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;
        VerticalLayoutGroup contentLayout = content.GetComponent<VerticalLayoutGroup>();
        contentLayout.spacing = 4f;
        contentLayout.padding = new RectOffset(2, 8, 2, 2);
        contentLayout.childControlHeight = true;
        contentLayout.childControlWidth = true;
        contentLayout.childForceExpandHeight = false;
        contentLayout.childForceExpandWidth = true;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        // 30 moved less than one row per wheel notch. Match Valheim's own settings lists when one is found,
        // otherwise roughly three rows per notch.
        ScrollRect? native = _page.GetComponentsInChildren<ScrollRect>(true).FirstOrDefault(r => r.scrollSensitivity > 1f);
        scroll.scrollSensitivity = Mathf.Max(native != null ? native.scrollSensitivity : 0f, 120f);
        // Own canvas: scrolling then rebuilds only the list, not the whole settings page.
        content.AddComponent<Canvas>();
        content.AddComponent<GraphicRaycaster>();
        _actionContent = content.transform;
    }

    private void BuildKeyboard()
    {
        _keyboardDirty = false;
        _builtLayout = _keyboardLayout;
        ClearChildren(_keyboardRoot.transform);
        _visualKeys.Clear();
        _comboButtons.Clear();
        ComputeKeySizes();

        float blockGap = _keyUnit * 0.4f;
        float mainWidth = BlockWidth(15f, 14);
        float navWidth = BlockWidth(3f, 3);
        float padWidth = BlockWidth(4f, 4);
        KeyCode[][] mainRows = GetKeyboardRows().ToArray();

        for (int rowIndex = 0; rowIndex < mainRows.Length; rowIndex++)
        {
            GameObject rowObject = CreateHorizontal("KeyRow", _keyboardRoot.transform, _keyHeight, blockGap);

            GameObject main = CreateBlock(rowObject.transform, mainWidth);
            if (rowIndex == 0)
            {
                // Esc and the F-keys sit in groups, like on a real keyboard.
                AddKey(main.transform, KeyCode.Escape);
                for (int group = 0; group < 3; group++)
                {
                    CreateFlexibleSpacer(main.transform);
                    for (int f = 0; f < 4; f++)
                    {
                        AddKey(main.transform, KeyCode.F1 + group * 4 + f);
                    }
                }
            }
            else
            {
                foreach (KeyCode key in mainRows[rowIndex])
                {
                    Button button = AddKey(main.transform, key);
                    if (key == KeyCode.Space)
                    {
                        // Space fills the rest of the bottom row so the blocks line up.
                        button.GetComponent<LayoutElement>().flexibleWidth = 1f;
                    }
                }
            }

            GameObject nav = CreateBlock(rowObject.transform, navWidth);
            foreach (KeyCode key in NavRows[rowIndex])
            {
                AddKeyOrGap(nav.transform, key, _keyUnit);
            }

            GameObject pad = CreateBlock(rowObject.transform, padWidth);
            foreach (KeyCode key in NumpadRows[rowIndex])
            {
                AddKeyOrGap(pad.transform, key, key == KeyCode.Keypad0 ? BlockWidth(2f, 2) : _keyUnit);
            }
        }

        GameObject mouseRow = CreateHorizontal("MouseRow", _keyboardRoot.transform, _keyHeight, RowSpacing);
        foreach (KeyCode mouseKey in new[] { KeyCode.Mouse0, KeyCode.Mouse2, KeyCode.Mouse1, KeyCode.Mouse3, KeyCode.Mouse4 })
        {
            AddVisualKey(mouseRow.transform, BindingValue.FromKeyCode(mouseKey).PrimaryIdentity,
                KeyLabel(mouseKey, _keyboardLayout), _keyUnit * 2.2f);
        }

        AddVisualKey(mouseRow.transform, WheelIdentity, "Wheel", _keyUnit * 2f);

        GameObject comboGap = new("ComboGap", typeof(RectTransform), typeof(LayoutElement));
        comboGap.transform.SetParent(mouseRow.transform, false);
        comboGap.GetComponent<LayoutElement>().preferredWidth = _keyUnit;
        TMP_Text comboLabel = CreateText(mouseRow.transform, UiText.Get("combos"), 16f, TextAlignmentOptions.Right);
        comboLabel.GetComponent<LayoutElement>().preferredWidth = 80f;
        foreach (ComboMods mod in new[] { ComboMods.Shift, ComboMods.Ctrl, ComboMods.Alt })
        {
            ComboMods captured = mod;
            Button button = CreateButton(mouseRow.transform, mod + " +", () => ToggleCombo(captured), 84f, _keyHeight);
            AddOutline(button);
            _comboButtons[mod] = button;
        }
    }

    /// <summary>Fits the full-size keyboard to the page: key width from the page width, height from the page height.</summary>
    private void ComputeKeySizes()
    {
        Rect pageRect = ((RectTransform)_page).rect;
        float width = pageRect.width > 1f ? pageRect.width : 1100f;
        float height = pageRect.height > 1f ? pageRect.height : 800f;

        // 22.8 key units across (main 15 + nav 3 + numpad 4 + two 0.4 gaps) plus 18 inner gaps.
        float available = width - RootPadding * 2f - 18f * RowSpacing;
        _keyUnit = Mathf.Clamp(available / 22.8f, 26f, MaxKeyUnit);

        // Header, tools, hint, legend, the chooser's minimum and the spacing between them take ~380px.
        _keyHeight = Mathf.Clamp((height - 380f) / 7f - RowSpacing, 24f, MaxKeyHeight);
    }

    private float BlockWidth(float units, int keys) => units * _keyUnit + (keys - 1) * RowSpacing;

    private GameObject CreateBlock(Transform row, float width)
    {
        GameObject block = CreateHorizontal("KeyBlock", row, _keyHeight, RowSpacing);
        block.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        LayoutElement layout = block.GetComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.minWidth = width;
        return block;
    }

    private Button AddKey(Transform row, KeyCode key)
    {
        return AddVisualKey(row, BindingValue.FromKeyCode(key).PrimaryIdentity, KeyLabel(key, _keyboardLayout), KeyWidth(key));
    }

    private void AddKeyOrGap(Transform row, KeyCode key, float width)
    {
        if (key == KeyCode.None)
        {
            GameObject gap = new("KeyGap", typeof(RectTransform), typeof(LayoutElement));
            gap.transform.SetParent(row, false);
            LayoutElement layout = gap.GetComponent<LayoutElement>();
            layout.preferredWidth = width;
            layout.minWidth = width;
            return;
        }

        AddVisualKey(row, BindingValue.FromKeyCode(key).PrimaryIdentity, KeyLabel(key, _keyboardLayout), width);
    }

    private Button AddVisualKey(Transform row, string identity, string label, float width)
    {
        Button button = CreateButton(row, label, () => SelectKey(identity, label), width, _keyHeight);
        AddHover(button.gameObject, identity, label);
        Outline outline = AddOutline(button);

        if (!_visualKeys.TryGetValue(identity, out List<VisualKey>? keys))
        {
            keys = new List<VisualKey>();
            _visualKeys.Add(identity, keys);
        }

        keys.Add(new VisualKey(button.GetComponentInChildren<TMP_Text>(true), outline));
        return button;
    }

    /// <summary>The gold outline that marks a selected key, row or combo; off until something is selected.</summary>
    private static Outline AddOutline(Button button)
    {
        Outline outline = button.gameObject.AddComponent<Outline>();
        outline.effectColor = Gold;
        outline.effectDistance = new Vector2(2f, -2f);
        outline.enabled = false;
        return outline;
    }

    private static string BuildLegend()
    {
        string gold = ColorUtility.ToHtmlStringRGB(Gold);
        string warning = ColorUtility.ToHtmlStringRGB(Warning);
        string blue = ColorUtility.ToHtmlStringRGB(ModBlue);
        return $"<color=#{gold}>{UiText.Get("legend_outline")}</color>   ·   {UiText.Get("legend_bright")}   ·   " +
               $"<color=#{blue}>{UiText.Get("legend_mod")}</color>   ·   " +
               $"<alpha=#61>{UiText.Get("legend_dim")}<alpha=#FF>   ·   <color=#{warning}>{UiText.Get("legend_orange")}</color>";
    }

    /// <summary>Hovering a key swaps the legend line for everything on that key, every combo included.</summary>
    private void AddHover(GameObject target, string identity, string label)
    {
        void SetLegend(string text)
        {
            if (_legendText != null)
            {
                _legendText.text = text;
            }
        }

        AddPointerEvents(target, () => SetLegend(HoverSummary(identity, label)), () => SetLegend(BuildLegend()));
    }

    private static void AddPointerEvents(GameObject target, Action onEnter, Action onExit)
    {
        EventTrigger trigger = target.AddComponent<EventTrigger>();
        var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => onEnter());
        var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exit.callback.AddListener(_ => onExit());
        trigger.triggers.Add(enter);
        trigger.triggers.Add(exit);
    }

    /// <summary>Tooltip for the search box: hovering or typing in it shows the search syntax on the hint line,
    /// and leaving puts the previous hint back.</summary>
    private void AddSearchTips(GameObject target, TMP_InputField input)
    {
        string? saved = null;
        void Show()
        {
            if (saved == null)
            {
                saved = _hintText != null ? _hintText.text : string.Empty;
            }

            SetHint(UiText.Get("search_tips"));
        }

        void Hide()
        {
            if (saved != null && !input.isFocused && !_captureActive)
            {
                SetHint(saved);
            }

            saved = null;
        }

        AddPointerEvents(target, Show, Hide);
        input.onSelect.AddListener(_ => Show());
        input.onDeselect.AddListener(_ => Hide());
    }

    private string HoverSummary(string identity, string label)
    {
        BindingDescriptor[] onKey = _registry.Bindings
            .Where(binding => !binding.IsInternal && !IsGamepad(binding) && binding.Current.PrimaryIdentity == identity)
            .OrderBy(binding => binding.Current.Modifiers.Count)
            .ThenBy(binding => binding.Current.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (onKey.Length == 0)
        {
            return $"{label}: <alpha=#99>{UiText.Get("hover_free")}<alpha=#FF>";
        }

        string warning = ColorUtility.ToHtmlStringRGB(Warning);
        string blue = ColorUtility.ToHtmlStringRGB(ModBlue);
        IEnumerable<string> parts = onKey.Take(6).Select(binding =>
        {
            string text = binding.Provider == BindingProviderKind.BepInEx
                ? $"{binding.Current.DisplayName}: {binding.DisplayName} <color=#{blue}>({binding.SourceName})</color>"
                : $"{binding.Current.DisplayName}: {binding.DisplayName}";
            return binding.ConflictCount > 0 ? $"<color=#{warning}>{text}</color>" : text;
        });
        string more = onKey.Length > 6 ? $"   ·   +{onKey.Length - 6}" : string.Empty;
        return string.Join("   ·   ", parts) + more;
    }

    // ---------------------------------------------------------------- reset all / undo

    /// <summary>Resets every changeable binding currently listed in All bindings. Needs a second click within 4 seconds.</summary>
    private void ResetAllShown()
    {
        if (_captureActive || _view != View.All)
        {
            return;
        }

        BindingDescriptor[] targets = VisibleBindings()
            .Where(binding => binding.Handle.CanRebind && binding.Current.Identity != binding.Default.Identity)
            .ToArray();
        if (targets.Length == 0)
        {
            DisarmReset();
            SetHint(UiText.Get("resetnone"));
            return;
        }

        // The confirming click must reset the same list that was counted, so a changed filter or search re-asks.
        string targetKey = string.Join("|", targets.Select(binding => binding.Id));
        if (Time.unscaledTime > _resetArmedUntil || targetKey != _resetArmedFor)
        {
            _resetArmedUntil = Time.unscaledTime + 4f;
            _resetArmedFor = targetKey;
            SetButtonLabel(_resetAllButton, UiText.Get("resetconfirm"));
            SetHint(UiText.Format("resetask", targets.Length));
            return;
        }

        DisarmReset();
        var snapshot = new List<KeyValuePair<string, BindingValue>>();
        int failed = 0;
        foreach (BindingDescriptor binding in targets)
        {
            try
            {
                BindingValue before = binding.Current;
                binding.Handle.Reset();
                snapshot.Add(new KeyValuePair<string, BindingValue>(binding.Id, before));
            }
            catch (Exception exception)
            {
                failed++;
                VisualControls.Log.LogWarning($"Reset all: {binding.Id} not reset: {exception.Message}");
            }
        }

        _undoSnapshot = snapshot.Count > 0 ? snapshot : null;
        _undoResetButton.gameObject.SetActive(_undoSnapshot != null);
        _registry.Refresh(NativeLabels);
        _selectedBinding = null;
        RenderAll();
        SetHint(UiText.Format("resetdone", snapshot.Count) +
                (failed > 0 ? $" ({failed} failed, see log)" : string.Empty));
    }

    private void UndoReset()
    {
        if (_captureActive || _undoSnapshot == null)
        {
            return;
        }

        int restored = 0;
        foreach (KeyValuePair<string, BindingValue> pair in _undoSnapshot)
        {
            BindingDescriptor? binding = _registry.Bindings.FirstOrDefault(candidate => candidate.Id == pair.Key);
            if (binding == null)
            {
                continue;
            }

            try
            {
                binding.Handle.Rebind(pair.Value);
                restored++;
            }
            catch (Exception exception)
            {
                VisualControls.Log.LogWarning($"Undo reset: {pair.Key} not restored: {exception.Message}");
            }
        }

        _undoSnapshot = null;
        _undoResetButton.gameObject.SetActive(false);
        _registry.Refresh(NativeLabels);
        RenderAll();
        SetHint(UiText.Format("undodone", restored));
    }

    private void DisarmReset()
    {
        _resetArmedUntil = 0f;
        _resetArmedFor = string.Empty;
        SetButtonLabel(_resetAllButton, UiText.Get("resetall"));
    }

    // ---------------------------------------------------------------- views

    private void ShowView(View view)
    {
        if (_captureActive)
        {
            return;
        }

        _view = view;
        ClearFindFilter();
        if (view == View.Device && _keyboardDirty)
        {
            BuildKeyboard();
        }

        _deviceArea.SetActive(view == View.Device);
        _deviceViewButton.gameObject.SetActive(!_controllerOnly);
        _layoutButton.gameObject.SetActive(view == View.Device);
        _internalToggle.gameObject.SetActive(view == View.All);
        _unboundToggle.gameObject.SetActive(view == View.All);
        _clashesToggle.gameObject.SetActive(view == View.All);
        _resetAllButton.gameObject.SetActive(view == View.All);
        _undoResetButton.gameObject.SetActive(view == View.All && _undoSnapshot != null);
        DisarmReset();
        _deviceViewButton.interactable = view != View.Device;
        _allViewButton.interactable = view != View.All;

        if (view == View.All)
        {
            _selectedKeyIdentity = string.Empty;
            _selectedKeyLabel = string.Empty;
        }
        else
        {
            // Search only filters All bindings; clear it so the Keyboard view isn't silently filtered.
            ClearSearch();
        }

        RenderAll();
    }

    private void ToggleClashes()
    {
        _showClashesOnly = !_showClashesOnly;
        SetButtonLabel(_clashesToggle, _showClashesOnly ? UiText.Get("showall") : UiText.Get("clashes"));
        RenderAll();
    }

    private void ToggleCombo(ComboMods mod)
    {
        if (_captureActive)
        {
            return;
        }

        _comboLatch ^= mod;
        SelectSingleMatch();
        RenderAll();
    }

    private void OnSearchChanged(string value)
    {
        _searchText = value?.Trim() ?? string.Empty;
        if (_captureActive)
        {
            return;
        }

        if (_searchText.Length > 0)
        {
            ClearFindFilter();
        }

        if (_searchText.Length > 0 && _view == View.Device)
        {
            ShowView(View.All);
            return;
        }

        RenderAll();
    }

    private void ClearFindFilter()
    {
        _findKeyIdentity = string.Empty;
        _findKeyLabel = string.Empty;
        _findMods = ComboMods.None;
    }

    private bool FindFiltering => _view == View.All && _findKeyIdentity.Length > 0;

    private void ClearSearch()
    {
        _searchText = string.Empty;
        if (_searchInput != null)
        {
            _searchInput.SetTextWithoutNotify(string.Empty);
        }
    }

    private void ToggleUnbound()
    {
        _showUnbound = !_showUnbound;
        SetButtonLabel(_unboundToggle, _showUnbound ? UiText.Get("hideunbound") : UiText.Get("showunbound"));
        if (_selectedBinding is { Current.IsEmpty: true } && !_showUnbound)
        {
            _selectedBinding = null;
        }

        RenderAll();
    }

    private void ToggleInternal()
    {
        _showInternal = !_showInternal;
        SetButtonLabel(_internalToggle, _showInternal ? UiText.Get("hideinternal") : UiText.Get("showinternal"));
        if (_selectedBinding is { IsInternal: true } && !_showInternal)
        {
            _selectedBinding = null;
        }

        RenderAll();
    }

    private void CycleKeyboardLayout()
    {
        _layoutChosenManually = true;
        _keyboardLayout = _keyboardLayout switch
        {
            KeyboardLayout.Qwerty => KeyboardLayout.Qwertz,
            KeyboardLayout.Qwertz => KeyboardLayout.Azerty,
            _ => KeyboardLayout.Qwerty
        };
        UpdateLayoutButtonLabel();
        BuildKeyboard();
        RenderAll();
    }

    private void UpdateLayoutButtonLabel()
    {
        SetButtonLabel(_layoutButton, _keyboardLayout.ToString().ToUpperInvariant());
    }

    // ---------------------------------------------------------------- selection

    private void ClearSelection()
    {
        _selectedBinding = null;
        _selectedKeyIdentity = string.Empty;
        _selectedKeyLabel = string.Empty;
    }

    private void SelectKey(string identity, string label)
    {
        if (_captureActive)
        {
            return;
        }

        if (_selectedKeyIdentity == identity)
        {
            ClearSelection();
            RenderAll();
            return;
        }

        ShowKey(identity, label);
    }

    private void ShowKey(string identity, string label)
    {
        _selectedKeyIdentity = identity;
        _selectedKeyLabel = label;
        _selectedBinding = null;
        SelectSingleMatch();
        RenderAll();
    }

    private void SelectSingleMatch()
    {
        if (_view != View.Device || string.IsNullOrEmpty(_selectedKeyIdentity))
        {
            return;
        }

        BindingDescriptor[] matches = VisibleBindings().ToArray();
        if (_selectedBinding == null || !matches.Contains(_selectedBinding))
        {
            _selectedBinding = matches.Length == 1 ? matches[0] : null;
        }
    }

    private void SelectBinding(string id)
    {
        if (_captureActive)
        {
            return;
        }

        _selectedBinding = _registry.Bindings.FirstOrDefault(binding => binding.Id == id);
        RenderAll();
    }

    private IEnumerable<BindingDescriptor> VisibleBindings()
    {
        IEnumerable<BindingDescriptor> query = _registry.Bindings.Where(binding => _controllerOnly == IsGamepad(binding));
        if (!(_view == View.All && _showInternal))
        {
            query = query.Where(binding => !binding.IsInternal);
        }

        bool searching = _view == View.All && _searchText.Length > 0;
        if (!(_view == View.All && (_showUnbound || searching)))
        {
            query = query.Where(binding => !binding.Current.IsEmpty);
        }

        if (searching)
        {
            query = query.Where(MatchesSearch);
        }

        if (_view == View.All && _showClashesOnly)
        {
            query = query.Where(binding => binding.ConflictCount > 0);
        }

        if (FindFiltering)
        {
            query = query.Where(binding => binding.Current.PrimaryIdentity == _findKeyIdentity &&
                                           (_findMods == ComboMods.None || ModsOf(binding.Current.Modifiers) == _findMods));
        }

        if (_view == View.Device)
        {
            query = string.IsNullOrEmpty(_selectedKeyIdentity)
                ? Enumerable.Empty<BindingDescriptor>()
                : query.Where(binding => binding.Current.PrimaryIdentity == _selectedKeyIdentity && MatchesCombo(binding));
        }

        return query
            .OrderBy(binding => binding.Provider)
            .ThenBy(binding => binding.SourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(binding => binding.DisplayName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Plain words match action, mod, category or bound key. <c>@mod:</c> narrows to a mod name and
    /// <c>@key:</c> to a bound key (e.g. <c>@key:F5</c>, <c>@key:ctrl+k</c>). Every term must match.
    /// </summary>
    private bool MatchesSearch(BindingDescriptor binding)
    {
        foreach (string term in _searchText.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (term.StartsWith("@mod:", StringComparison.OrdinalIgnoreCase))
            {
                string mod = term.Substring(5);
                if (mod.Length > 0 && !Contains(binding.SourceName, mod) && !Contains(binding.SourceId, mod))
                {
                    return false;
                }
            }
            else if (term.StartsWith("@key:", StringComparison.OrdinalIgnoreCase))
            {
                string key = term.Substring(5);
                if (key.Length > 0 && !KeyMatches(binding.Current, key))
                {
                    return false;
                }
            }
            else if (!Contains(binding.DisplayName, term) && !Contains(binding.ActionName, term) &&
                     !Contains(binding.SourceName, term) && !Contains(binding.Category, term) &&
                     !Contains(binding.Current.DisplayName, term))
            {
                return false;
            }
        }

        return true;

        static bool Contains(string? value, string term) =>
            !string.IsNullOrEmpty(value) && value!.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Exact key match: "F5" finds F5 and Ctrl+F5; "ctrl+f5" finds only that chord.</summary>
    private static bool KeyMatches(BindingValue value, string key)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        string Squash(string s) => s.Replace(" ", string.Empty).ToLowerInvariant();
        string wanted = Squash(key);
        string display = Squash(value.DisplayName);
        if (display == wanted)
        {
            return true;
        }

        if (wanted.Contains("+"))
        {
            return false;
        }

        int plus = display.LastIndexOf('+');
        string main = plus >= 0 ? display.Substring(plus + 1) : display;
        int colon = value.PrimaryIdentity.IndexOf(':');
        string token = colon >= 0 ? value.PrimaryIdentity.Substring(colon + 1) : value.PrimaryIdentity;
        return main == wanted || Squash(token) == wanted ||
               (value.MainKey != KeyCode.None && Squash(value.MainKey.ToString()) == wanted);
    }

    /// <summary>With no combo toggle on, a key shows everything on it; with Shift/Ctrl/Alt on, only that exact combo.</summary>
    private bool MatchesCombo(BindingDescriptor binding)
    {
        return _comboLatch == ComboMods.None || ModsOf(binding.Current.Modifiers) == _comboLatch;
    }

    private static ComboMods ModsOf(IEnumerable<KeyCode> modifiers)
    {
        ComboMods result = ComboMods.None;
        foreach (KeyCode key in modifiers)
        {
            result |= key switch
            {
                KeyCode.LeftShift or KeyCode.RightShift => ComboMods.Shift,
                KeyCode.LeftControl or KeyCode.RightControl => ComboMods.Ctrl,
                KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.AltGr => ComboMods.Alt,
                _ => ComboMods.Other
            };
        }

        return result;
    }

    /// <summary>"Ctrl + Shift + " for the given modifiers, empty for none.</summary>
    private static string ComboPrefix(ComboMods mods)
    {
        string prefix = string.Empty;
        if ((mods & ComboMods.Ctrl) != 0) prefix += "Ctrl + ";
        if ((mods & ComboMods.Shift) != 0) prefix += "Shift + ";
        if ((mods & ComboMods.Alt) != 0) prefix += "Alt + ";
        return prefix;
    }

    /// <summary>Controller bindings are only listed when Keymaster is opened from Valheim's Controller tab.</summary>
    private static bool IsGamepad(BindingDescriptor binding)
    {
        return binding.Current.Device == BindingDevice.Gamepad ||
                       (binding.Current.IsEmpty &&
                        (binding.Default.Device == BindingDevice.Gamepad ||
                         (binding.Provider == BindingProviderKind.ZInput &&
                          binding.ActionName.StartsWith("Joy", StringComparison.Ordinal))));
    }

    // ---------------------------------------------------------------- rendering

    private void RenderAll()
    {
        if (_resetArmedUntil > 0f && Time.unscaledTime > _resetArmedUntil)
        {
            DisarmReset();
        }

        BindingDescriptor[] visible = VisibleBindings().ToArray();
        if (_selectedBinding != null && !visible.Contains(_selectedBinding))
        {
            _selectedBinding = null;
        }

        bool deviceIdle = _view == View.Device && string.IsNullOrEmpty(_selectedKeyIdentity);
        _lowerArea.SetActive(!deviceIdle);

        string combo = ComboPrefix(_comboLatch);
        if (deviceIdle)
        {
            SetHint(combo.Length == 0
                ? "Pick a key or mouse button to see what it does. Use the Shift +, Ctrl + and Alt + buttons to see combos."
                : $"Showing {combo.TrimEnd(' ', '+')} combos. Pick a key to see what {combo}that key does.");
        }
        else if (_view == View.Device && visible.Length == 0 && _selectedKeyIdentity == WheelIdentity && combo.Length == 0)
        {
            SetHint("Valheim reads the mouse wheel directly (camera zoom, rotating build pieces), so it has no bindings to change.");
        }
        else if (_view == View.Device && visible.Length == 0)
        {
            SetHint($"Nothing is bound to {combo}{_selectedKeyLabel}. It's free to use.");
        }
        else if (FindFiltering)
        {
            SetHint(visible.Length == 0
                ? $"Nothing is bound to {FindLabel()}. It's free to use. Press Find again or type in Search to clear."
                : "Press Find again or type in Search to clear this filter.");
        }
        else if (_view == View.All && visible.Length == 0)
        {
            SetHint(_searchText.Length > 0
                ? $"Nothing matches \"{_searchText}\"."
                : _showClashesOnly
                    ? "No clashes. No two owners share a key."
                    : string.Empty);
        }
        else
        {
            SetHint(string.Empty);
        }

        string allLabel = _showClashesOnly ? "Clashes" : _showInternal ? "All inputs" : "All bindings";
        _listHeader.text = _view == View.Device
            ? $"{combo}{_selectedKeyLabel}: {Plural(visible.Length, "action")}"
            : FindFiltering
                ? $"{allLabel} on {FindLabel()}: {visible.Length}"
                : _searchText.Length > 0
                    ? $"{allLabel} matching \"{_searchText}\": {visible.Length}"
                    : $"{allLabel}: {visible.Length}";

        RenderRows(visible);
        RenderDetails();
        RenderKeys();
    }

    private void RenderRows(IReadOnlyList<BindingDescriptor> visible)
    {
        while (_actionRows.Count < visible.Count)
        {
            Button row = CreateButton(_actionContent, string.Empty, () => { }, 0f, 34f);
            LayoutElement layout = row.GetComponent<LayoutElement>();
            layout.preferredWidth = -1f;
            layout.flexibleWidth = 1f;
            TMP_Text? label = row.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                // Auto-sizing re-measures text on every layout pass; rows use a fixed size.
                label.enableAutoSizing = false;
                label.fontSize = 17f;
                label.alignment = TextAlignmentOptions.Left;
                label.richText = true;
                label.margin = new Vector4(10f, 0f, 10f, 0f);
            }

            AddOutline(row);
            _actionRows.Add(row);
        }

        for (int index = 0; index < _actionRows.Count; index++)
        {
            Button row = _actionRows[index];
            if (index >= visible.Count)
            {
                row.gameObject.SetActive(false);
                continue;
            }

            BindingDescriptor binding = visible[index];
            row.gameObject.SetActive(true);
            row.onClick.RemoveAllListeners();
            string bindingId = binding.Id;
            row.onClick.AddListener(() => SelectBinding(bindingId));
            row.GetComponent<Outline>().enabled = ReferenceEquals(binding, _selectedBinding);

            var text = new StringBuilder();
            if (binding.ConflictCount > 0)
            {
                text.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(Warning)).Append(">! </color>");
            }

            text.Append(binding.DisplayName);
            if (_view == View.All || binding.Current.Modifiers.Count > 0)
            {
                text.Append("  <alpha=#99>").Append(binding.Current.DisplayName).Append("<alpha=#FF>");
            }

            if (binding.Provider != BindingProviderKind.ZInput)
            {
                text.Append("  <alpha=#77>").Append(binding.SourceName).Append("<alpha=#FF>");
            }

            if (!binding.Handle.CanRebind)
            {
                text.Append("  <alpha=#77>(fixed)<alpha=#FF>");
            }

            TMP_Text? label = row.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = text.ToString();
            }
        }
    }

    private void RenderDetails()
    {
        _findButton.interactable = !_captureActive;
        BindingDescriptor? binding = _selectedBinding;
        if (binding == null)
        {
            _detailsTitle.text = string.Empty;
            _detailsText.text = _view == View.Device && !string.IsNullOrEmpty(_selectedKeyIdentity)
                ? "Choose one of the actions on the left."
                : "Choose an action to see or change its binding.";
            _changeButton.gameObject.SetActive(false);
            _resetButton.gameObject.SetActive(false);
            return;
        }

        var details = new StringBuilder();
        details.Append("Bound to: ").Append(binding.Current.DisplayName);
        if (binding.Default.Identity != binding.Current.Identity)
        {
            details.Append("  <alpha=#99>(default ").Append(binding.Default.DisplayName).Append(")<alpha=#FF>");
        }

        details.Append("\nFrom: ").Append(binding.SourceName);
        if (binding.Provider == BindingProviderKind.BepInEx && !string.IsNullOrWhiteSpace(binding.Category))
        {
            details.Append(" · ").Append(binding.Category);
        }

        if (!string.IsNullOrWhiteSpace(binding.Description))
        {
            details.Append("\n<alpha=#AA>").Append(binding.Description.Trim()).Append("<alpha=#FF>");
        }

        if (!string.IsNullOrEmpty(binding.SharedSummary))
        {
            details.Append("\nAlso used by: ").Append(binding.SharedSummary);
        }

        if (binding.ConflictCount > 0)
        {
            details.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(Warning)).Append(">Clashes with ")
                .Append(binding.ConflictSummary).Append(". Both will react to this key.</color>");
        }

        if (!binding.Handle.CanRebind)
        {
            details.Append("\n<alpha=#AA>").Append(binding.Handle.LockedReason).Append("<alpha=#FF>");
        }

        _detailsTitle.text = binding.DisplayName;
        _detailsText.text = details.ToString();

        bool editable = binding.Handle.CanRebind;
        _changeButton.gameObject.SetActive(editable);
        _resetButton.gameObject.SetActive(editable);
        _changeButton.interactable = editable && !_captureActive;
        _resetButton.interactable = editable && !_captureActive &&
                                    binding.Default.Identity != binding.Current.Identity;
    }

    private void RenderKeys()
    {
        foreach (KeyValuePair<string, List<VisualKey>> pair in _visualKeys)
        {
            bool assigned = false;
            bool conflict = false;
            bool byMod = false;
            foreach (BindingDescriptor binding in _registry.Bindings)
            {
                if (binding.IsInternal || binding.Current.PrimaryIdentity != pair.Key || !MatchesCombo(binding))
                {
                    continue;
                }

                assigned = true;
                conflict |= binding.ConflictCount > 0;
                byMod |= binding.Provider == BindingProviderKind.BepInEx;
            }

            bool selected = pair.Key == _selectedKeyIdentity;
            foreach (VisualKey key in pair.Value)
            {
                key.Outline.enabled = selected;
                if (key.Label != null)
                {
                    key.Label.color = conflict ? Warning : byMod ? ModBlue : assigned ? key.DefaultColor : key.DefaultColor * Muted;
                }
            }
        }

        foreach (KeyValuePair<ComboMods, Button> pair in _comboButtons)
        {
            pair.Value.GetComponent<Outline>().enabled = (_comboLatch & pair.Key) != 0;
        }
    }

    // ---------------------------------------------------------------- change / reset

    private void ChangeSelected()
    {
        BindingDescriptor? binding = _selectedBinding;
        if (binding == null || !binding.Handle.CanRebind || _captureActive)
        {
            return;
        }

        StartCoroutine(IsGamepad(binding) ? RunPadCapture(binding)
            : binding.Handle.UsesNativeCapture ? RunNativeCapture(binding) : RunConfigCapture(binding));
    }

    private IEnumerator RunNativeCapture(BindingDescriptor binding)
    {
        _captureActive = true;
        RenderDetails();
        SetHint($"Press the new key or mouse button for {binding.DisplayName}. Escape cancels.");

        try
        {
            binding.Handle.BeginNativeCapture();
        }
        catch (Exception exception)
        {
            _captureActive = false;
            SetHint("Couldn't start the change: " + exception.Message);
            RenderDetails();
            yield break;
        }

        yield return null;
        while (ZInput.s_IsRebindActive)
        {
            yield return null;
        }

        ZInput.instance.Save();
        _captureActive = false;
        RefreshAfterChange(binding.Id, $"{binding.DisplayName} saved.");
    }

    /// <summary>Waits for one controller button (or stick direction / trigger). Escape cancels. Ends on that input.</summary>
    private IEnumerator RunPadCapture(BindingDescriptor binding)
    {
        _captureActive = true;
        RenderDetails();
        SetHint($"Press the new controller button for {binding.DisplayName}. Escape cancels.");
        float acceptAfter = Time.unscaledTime + 0.3f;

        while (true)
        {
            yield return null;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                _captureActive = false;
                RefreshAfterChange(binding.Id, "Change cancelled.");
                yield break;
            }

            Gamepad? pad = Gamepad.current;
            if (pad == null || Time.unscaledTime < acceptAfter)
            {
                continue;
            }

            ButtonControl? pressed = pad.allControls
                .OfType<ButtonControl>()
                .FirstOrDefault(control => control.wasPressedThisFrame && !control.synthetic);
            if (pressed == null)
            {
                continue;
            }

            // "/XInputControllerWindows/dpad/up" -> "<Gamepad>/dpad/up", the form Valheim's own layout uses.
            string relative = pressed.path.Substring(pad.path.Length).TrimStart('/');
            string result;
            try
            {
                binding.Handle.Rebind(BindingValue.FromInputPath("<Gamepad>/" + relative));
                result = $"{binding.DisplayName} saved.";
            }
            catch (Exception exception)
            {
                result = "Not changed: " + exception.Message;
            }

            _captureActive = false;
            RefreshAfterChange(binding.Id, result);
            yield break;
        }
    }

    private IEnumerator RunConfigCapture(BindingDescriptor binding)
    {
        _captureActive = true;
        RenderDetails();
        SetHint($"Press the new key for {binding.DisplayName}. Hold Ctrl, Shift or Alt to add them. Escape cancels.");
        float acceptAfter = Time.unscaledTime + 0.2f;

        while (true)
        {
            yield return null;
            if (Time.unscaledTime < acceptAfter || !Input.anyKeyDown)
            {
                continue;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                _captureActive = false;
                RefreshAfterChange(binding.Id, "Change cancelled.");
                yield break;
            }

            KeyCode mainKey = FindPressedMainKey();
            if (mainKey == KeyCode.None)
            {
                continue;
            }

            KeyCode[] modifiers = ModifierKeys.Where(Input.GetKey).ToArray();
            string result;
            try
            {
                binding.Handle.Rebind(BindingValue.FromCaptured(mainKey, modifiers));
                result = $"{binding.DisplayName} saved.";
            }
            catch (Exception exception)
            {
                result = "Not changed: " + exception.Message;
            }

            _captureActive = false;
            RefreshAfterChange(binding.Id, result);
            yield break;
        }
    }

    private void StartFind()
    {
        if (_captureActive)
        {
            return;
        }

        if (FindFiltering)
        {
            // A second press while filtered clears the filter instead of listening again.
            ClearFindFilter();
            RenderAll();
            return;
        }

        StartCoroutine(RunFindCapture());
    }

    private string FindLabel() => ComboPrefix(_findMods) + _findKeyLabel;

    /// <summary>Waits for one key, mouse button or wheel turn. On the keyboard view it jumps to that key;
    /// in All bindings it filters the list to that key. Ends on that input.</summary>
    private IEnumerator RunFindCapture()
    {
        _captureActive = true;
        SetButtonLabel(_findButton, UiText.Get("listening"));
        SetHint("Press any key, combo, mouse button or wheel to find it. Escape cancels.");
        RenderDetails();
        float acceptAfter = Time.unscaledTime + 0.25f;

        while (true)
        {
            yield return null;
            if (Time.unscaledTime < acceptAfter)
            {
                continue;
            }

            bool wheel = Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f;
            if (!wheel && !Input.anyKeyDown)
            {
                continue;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                EndFind();
                RenderAll();
                SetHint("Find cancelled.");
                yield break;
            }

            KeyCode key = FindPressedMainKey();
            bool modifierOnly = false;
            if (key == KeyCode.None)
            {
                key = ModifierKeys.FirstOrDefault(Input.GetKeyDown);
                modifierOnly = key != KeyCode.None;
            }

            if (key == KeyCode.None && !wheel)
            {
                continue;
            }

            ComboMods held = modifierOnly ? ComboMods.None : ModsOf(ModifierKeys.Where(Input.GetKey));
            string identity = key == KeyCode.None ? WheelIdentity : BindingValue.FromKeyCode(key).PrimaryIdentity;
            string label = key == KeyCode.None ? "Wheel" : KeyLabel(key, _keyboardLayout);

            EndFind();
            if (_view == View.All)
            {
                ClearSearch();
                _findKeyIdentity = identity;
                _findKeyLabel = label;
                _findMods = held & ~ComboMods.Other;
                RenderAll();
                yield break;
            }

            _comboLatch = held & ~ComboMods.Other;
            ShowView(View.Device);
            ShowKey(identity, label);
            yield break;
        }
    }

    private void EndFind()
    {
        _captureActive = false;
        SetButtonLabel(_findButton, UiText.Get("find"));
    }

    private void ResetSelected()
    {
        BindingDescriptor? binding = _selectedBinding;
        if (binding == null || !binding.Handle.CanRebind || _captureActive)
        {
            return;
        }

        string result;
        try
        {
            binding.Handle.Reset();
            result = $"{binding.DisplayName} reset to {binding.Default.DisplayName}.";
        }
        catch (Exception exception)
        {
            result = "Not reset: " + exception.Message;
        }

        RefreshAfterChange(binding.Id, result);
    }

    /// <summary>Re-reads bindings after a write and keeps the same action selected.</summary>
    private void RefreshAfterChange(string selectedId, string message)
    {
        _registry.Refresh(NativeLabels);
        _selectedBinding = _registry.Bindings.FirstOrDefault(binding => binding.Id == selectedId);
        if (_view == View.Device && _selectedBinding != null)
        {
            // Follow the action to its new key so the player sees where it went.
            _selectedKeyIdentity = _selectedBinding.Current.PrimaryIdentity;
            _selectedKeyLabel = _selectedBinding.Current.DisplayName;
        }

        RenderAll();
        SetHint(message);
    }

    private static KeyCode FindPressedMainKey()
    {
        foreach (KeyCode key in CaptureKeys)
        {
            try
            {
                if (Input.GetKeyDown(key))
                {
                    return key;
                }
            }
            catch (ArgumentException)
            {
                // Some enum values are not accepted by every Unity backend.
            }
        }

        return KeyCode.None;
    }

    // ---------------------------------------------------------------- vanilla page swap

    private void HideVanillaPage()
    {
        if (_hiddenSettingsChildren.Count > 0)
        {
            return;
        }

        foreach (Transform child in _page)
        {
            if (child == transform)
            {
                continue;
            }

            CanvasGroup? canvasGroup = child.GetComponent<CanvasGroup>();
            bool added = canvasGroup == null;
            canvasGroup ??= child.gameObject.AddComponent<CanvasGroup>();
            _hiddenSettingsChildren[child.gameObject] = new CanvasGroupState(canvasGroup, added);
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
    }

    private void RestoreVanillaPage()
    {
        foreach (KeyValuePair<GameObject, CanvasGroupState> entry in _hiddenSettingsChildren)
        {
            if (entry.Key == null || entry.Value.Group == null)
            {
                continue;
            }

            CanvasGroupState state = entry.Value;
            if (state.WasAdded)
            {
                Object.Destroy(state.Group);
                continue;
            }

            state.Group.alpha = state.Alpha;
            state.Group.interactable = state.Interactable;
            state.Group.blocksRaycasts = state.BlocksRaycasts;
            state.Group.ignoreParentGroups = state.IgnoreParentGroups;
        }

        _hiddenSettingsChildren.Clear();
    }

    // ---------------------------------------------------------------- keyboard layout

    private static KeyboardLayout DetectKeyboardLayout()
    {
        string inputSystemLayout = Keyboard.current?.keyboardLayout?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(inputSystemLayout))
        {
            return ClassifyKeyboardLayout(inputSystemLayout);
        }

        return ClassifyKeyboardLayout(CultureInfo.CurrentCulture.Name);
    }

    private static KeyboardLayout ClassifyKeyboardLayout(string value)
    {
        string normalized = value.ToLowerInvariant();
        if (normalized.Contains("german") || normalized.Contains("qwertz") || normalized.Contains("swiss") ||
            normalized.Contains("austria") || normalized.Contains("czech") || normalized.Contains("hungarian") ||
            normalized.StartsWith("de", StringComparison.Ordinal) || normalized.Contains("00000407") ||
            normalized.Contains("00000807"))
        {
            return KeyboardLayout.Qwertz;
        }

        if (normalized.Contains("french") || normalized.Contains("belgian") || normalized.Contains("azerty") ||
            normalized.StartsWith("fr", StringComparison.Ordinal) || normalized.Contains("0000040c") ||
            normalized.Contains("0000080c"))
        {
            return KeyboardLayout.Azerty;
        }

        return KeyboardLayout.Qwerty;
    }

    /// <summary>
    /// Rows use physical (US position) KeyCodes, which is what Unity and Valheim bind to.
    /// Only the printed labels change with the layout.
    /// </summary>
    private static IEnumerable<KeyCode[]> GetKeyboardRows()
    {
        // Row 0 (Esc and F-keys) is laid out in groups by BuildKeyboard.
        yield return Array.Empty<KeyCode>();
        yield return new[]
        {
            KeyCode.BackQuote, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
            KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0, KeyCode.Minus,
            KeyCode.Equals, KeyCode.Backspace
        };
        yield return new[]
        {
            KeyCode.Tab, KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R, KeyCode.T, KeyCode.Y, KeyCode.U, KeyCode.I,
            KeyCode.O, KeyCode.P, KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Backslash
        };
        yield return new[]
        {
            KeyCode.CapsLock, KeyCode.A, KeyCode.S, KeyCode.D, KeyCode.F, KeyCode.G, KeyCode.H, KeyCode.J,
            KeyCode.K, KeyCode.L, KeyCode.Semicolon, KeyCode.Quote, KeyCode.Return
        };
        yield return new[]
        {
            KeyCode.LeftShift, KeyCode.Z, KeyCode.X, KeyCode.C, KeyCode.V, KeyCode.B, KeyCode.N, KeyCode.M,
            KeyCode.Comma, KeyCode.Period, KeyCode.Slash, KeyCode.RightShift
        };
        yield return new[]
        {
            KeyCode.LeftControl, KeyCode.LeftAlt, KeyCode.Space, KeyCode.RightAlt, KeyCode.RightControl
        };
    }

    // Nav block and numpad, row by row alongside the main block. KeyCode.None leaves a gap.
    private static readonly KeyCode[][] NavRows =
    {
        new[] { KeyCode.Print, KeyCode.ScrollLock, KeyCode.Pause },
        new[] { KeyCode.Insert, KeyCode.Home, KeyCode.PageUp },
        new[] { KeyCode.Delete, KeyCode.End, KeyCode.PageDown },
        new[] { KeyCode.None, KeyCode.None, KeyCode.None },
        new[] { KeyCode.None, KeyCode.UpArrow, KeyCode.None },
        new[] { KeyCode.LeftArrow, KeyCode.DownArrow, KeyCode.RightArrow }
    };

    private static readonly KeyCode[][] NumpadRows =
    {
        new[] { KeyCode.None, KeyCode.None, KeyCode.None, KeyCode.None },
        new[] { KeyCode.Numlock, KeyCode.KeypadDivide, KeyCode.KeypadMultiply, KeyCode.KeypadMinus },
        new[] { KeyCode.Keypad7, KeyCode.Keypad8, KeyCode.Keypad9, KeyCode.KeypadPlus },
        new[] { KeyCode.Keypad4, KeyCode.Keypad5, KeyCode.Keypad6, KeyCode.None },
        new[] { KeyCode.Keypad1, KeyCode.Keypad2, KeyCode.Keypad3, KeyCode.KeypadEnter },
        new[] { KeyCode.Keypad0, KeyCode.KeypadPeriod, KeyCode.None }
    };

    private static string KeyLabel(KeyCode key, KeyboardLayout layout)
    {
        // Printed legend for the physical key on the given layout.
        if (layout == KeyboardLayout.Qwertz)
        {
            switch (key)
            {
                case KeyCode.Y: return "Z";
                case KeyCode.Z: return "Y";
                case KeyCode.Minus: return "ß";
                case KeyCode.Equals: return "´";
                case KeyCode.LeftBracket: return "Ü";
                case KeyCode.RightBracket: return "+";
                case KeyCode.Backslash: return "#";
                case KeyCode.Semicolon: return "Ö";
                case KeyCode.Quote: return "Ä";
                case KeyCode.Slash: return "-";
                case KeyCode.BackQuote: return "^";
            }
        }
        else if (layout == KeyboardLayout.Azerty)
        {
            switch (key)
            {
                case KeyCode.Q: return "A";
                case KeyCode.A: return "Q";
                case KeyCode.W: return "Z";
                case KeyCode.Z: return "W";
                case KeyCode.Semicolon: return "M";
                case KeyCode.M: return ",";
                case KeyCode.Comma: return ";";
                case KeyCode.Period: return ":";
                case KeyCode.Slash: return "!";
                case KeyCode.Minus: return ")";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "^";
                case KeyCode.RightBracket: return "$";
                case KeyCode.Quote: return "ù";
                case KeyCode.Backslash: return "*";
                case KeyCode.BackQuote: return "²";
            }
        }

        string name = key.ToString();
        if (name.StartsWith("Alpha", StringComparison.Ordinal))
        {
            return name.Substring(5);
        }

        if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9)
        {
            return name.Substring("Keypad".Length);
        }

        return key switch
        {
            KeyCode.Escape => "Esc",
            KeyCode.BackQuote => "`",
            KeyCode.Minus => "-",
            KeyCode.Equals => "=",
            KeyCode.LeftBracket => "[",
            KeyCode.RightBracket => "]",
            KeyCode.Backslash => "\\",
            KeyCode.Backspace => "Backspace",
            KeyCode.CapsLock => "Caps",
            KeyCode.LeftControl => "Ctrl",
            KeyCode.RightControl => "Ctrl",
            KeyCode.LeftShift => "Shift",
            KeyCode.RightShift => "Shift",
            KeyCode.LeftAlt => "Alt",
            KeyCode.RightAlt => "AltGr",
            KeyCode.Return => "Enter",
            KeyCode.Comma => ",",
            KeyCode.Period => ".",
            KeyCode.Semicolon => ";",
            KeyCode.Quote => "'",
            KeyCode.Slash => "/",
            KeyCode.Space => "Space",
            KeyCode.Mouse0 => "Left click",
            KeyCode.Mouse1 => "Right click",
            KeyCode.Mouse2 => "Middle click",
            KeyCode.Mouse3 => "Mouse 4",
            KeyCode.Mouse4 => "Mouse 5",
            KeyCode.Print => "PrtSc",
            KeyCode.ScrollLock => "ScrLk",
            KeyCode.Pause => "Pause",
            KeyCode.Insert => "Ins",
            KeyCode.Delete => "Del",
            KeyCode.PageUp => "PgUp",
            KeyCode.PageDown => "PgDn",
            KeyCode.UpArrow => "Up",
            KeyCode.DownArrow => "Down",
            KeyCode.LeftArrow => "Left",
            KeyCode.RightArrow => "Right",
            KeyCode.Numlock => "Num",
            KeyCode.KeypadDivide => "/",
            KeyCode.KeypadMultiply => "*",
            KeyCode.KeypadMinus => "-",
            KeyCode.KeypadPlus => "+",
            KeyCode.KeypadEnter => "Enter",
            KeyCode.KeypadPeriod => ".",
            _ => name
        };
    }

    private float KeyWidth(KeyCode key)
    {
        float unit = _keyUnit;
        return key switch
        {
            KeyCode.Space => unit * 6f,
            KeyCode.Backspace => unit * 2f,
            KeyCode.Tab => unit * 1.5f,
            KeyCode.Backslash => unit * 1.5f,
            KeyCode.CapsLock => unit * 1.75f,
            KeyCode.Return => unit * 2.25f,
            KeyCode.LeftShift => unit * 2.25f,
            KeyCode.RightShift => unit * 2.75f,
            KeyCode.LeftControl => unit * 1.5f,
            KeyCode.RightControl => unit * 1.5f,
            KeyCode.LeftAlt => unit * 1.25f,
            KeyCode.RightAlt => unit * 1.25f,
            _ => unit
        };
    }

    // ---------------------------------------------------------------- helpers

    private void SetHint(string text)
    {
        _hintText.text = text;
        _hintText.gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static void SetButtonLabel(Button button, string text)
    {
        TMP_Text? label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.text = text;
        }
    }

    /// <summary>
    /// Native button clones bring Valheim's per-button controller hint and tooltip scripts, which run every frame and
    /// aren't needed here. The Animator stays: it is what gives the native buttons their colour and text.
    /// </summary>
    private static void StripHeavyComponents(Button button)
    {
        foreach (Behaviour behaviour in button.GetComponentsInChildren<Behaviour>(true))
        {
            string type = behaviour.GetType().Name;
            if (type == "UIGamePad" || type == "UITooltip" || type == "UIInputHint")
            {
                Object.DestroyImmediate(behaviour);
            }
        }
    }

    private Button CreateButton(Transform parent, string text, UnityAction action, float width, float height)
    {
        Button button = Object.Instantiate(_buttonTemplate, parent, false);
        button.name = "Button_" + text.Replace(' ', '_');
        button.transform.localScale = Vector3.one;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        button.gameObject.SetActive(true);

        StripHeavyComponents(button);
        TMP_Text? label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.text = text;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10f;
            label.fontSizeMax = 18f;
            label.textWrappingMode = TextWrappingModes.NoWrap;
        }

        LayoutElement layout = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.minWidth = width > 0f ? Mathf.Min(width, 40f) : -1f;
        layout.preferredHeight = height;
        layout.minHeight = height;
        layout.flexibleWidth = 0f;
        return button;
    }

    /// <summary>Single-line search box styled from the native button background and body text.</summary>
    private TMP_InputField CreateSearchField(Transform parent, float width, float height)
    {
        var root = new GameObject("SearchField", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        root.SetActive(false);
        root.transform.SetParent(parent, false);

        Image background = root.GetComponent<Image>();
        Image? templateImage = _buttonTemplate.targetGraphic as Image ?? _buttonTemplate.GetComponent<Image>();
        if (templateImage != null)
        {
            background.sprite = templateImage.sprite;
            background.type = templateImage.type;
            background.material = templateImage.material;
            background.pixelsPerUnitMultiplier = templateImage.pixelsPerUnitMultiplier;
            background.color = templateImage.color * new Color(0.7f, 0.7f, 0.7f, 1f);
        }
        else
        {
            background.color = new Color(0f, 0f, 0f, 0.55f);
        }

        LayoutElement layout = root.GetComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.minWidth = Mathf.Min(width, 120f);
        layout.preferredHeight = height;
        layout.minHeight = height;

        var area = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(root.transform, false);
        RectTransform areaRect = (RectTransform)area.transform;
        Stretch(areaRect, 12f, 4f);

        TMP_Text placeholder = CreateText(area.transform, UiText.Get("search"), 17f, TextAlignmentOptions.MidlineLeft);
        Stretch(placeholder.rectTransform, 0f, 0f);
        placeholder.fontStyle = FontStyles.Italic;
        placeholder.color = new Color(placeholder.color.r, placeholder.color.g, placeholder.color.b, 0.45f);

        TMP_Text text = CreateText(area.transform, string.Empty, 17f, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform, 0f, 0f);
        text.overflowMode = TextOverflowModes.Overflow;
        text.richText = false;

        TMP_InputField input = root.AddComponent<TMP_InputField>();
        input.textViewport = areaRect;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.fontAsset = text.font;
        input.pointSize = 17f;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 40;
        input.richText = false;
        input.targetGraphic = background;
        input.caretColor = Gold;
        input.customCaretColor = true;
        input.onValueChanged.AddListener(OnSearchChanged);
        AddSearchTips(root, input);

        root.SetActive(true);
        return input;
    }

    private static void Stretch(RectTransform rect, float horizontalInset, float verticalInset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = new Vector2(horizontalInset, verticalInset);
        rect.offsetMax = new Vector2(-horizontalInset, -verticalInset);
    }

    private TMP_Text CreateText(Transform parent, string text, float size, TextAlignmentOptions alignment)
    {
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(LayoutElement));
        textObject.SetActive(false);
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.font = _textTemplate.font;
        label.fontSharedMaterial = _textTemplate.fontSharedMaterial;
        label.color = _textTemplate.color;
        label.fontSize = size;
        label.alignment = alignment;
        label.richText = true;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.text = text;
        label.raycastTarget = false;
        textObject.SetActive(true);
        return label;
    }

    private static GameObject CreateHorizontal(string name, Transform parent, float height, float spacing) =>
        CreateGroup<HorizontalLayoutGroup>(name, parent, height, spacing, TextAnchor.MiddleCenter, expandWidth: false);

    private static GameObject CreateVertical(string name, Transform parent, float height, float spacing) =>
        CreateGroup<VerticalLayoutGroup>(name, parent, height, spacing, TextAnchor.UpperLeft, expandWidth: true);

    private static GameObject CreateGroup<T>(string name, Transform parent, float height, float spacing,
        TextAnchor alignment, bool expandWidth) where T : HorizontalOrVerticalLayoutGroup
    {
        var container = new GameObject(name, typeof(RectTransform), typeof(T), typeof(LayoutElement));
        container.transform.SetParent(parent, false);
        T layout = container.GetComponent<T>();
        layout.spacing = spacing;
        layout.childAlignment = alignment;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = expandWidth;
        if (height > 0f)
        {
            LayoutElement element = container.GetComponent<LayoutElement>();
            element.preferredHeight = height;
            element.minHeight = height;
        }

        return container;
    }

    private static void CreateFlexibleSpacer(Transform parent)
    {
        var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        spacer.transform.SetParent(parent, false);
        spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;
    }

    private static void ClearChildren(Transform parent)
    {
        for (int index = parent.childCount - 1; index >= 0; index--)
        {
            GameObject child = parent.GetChild(index).gameObject;
            child.SetActive(false);
            Object.Destroy(child);
        }
    }

    private enum View
    {
        Device,
        All
    }

    [Flags]
    private enum ComboMods
    {
        None = 0,
        Shift = 1,
        Ctrl = 2,
        Alt = 4,
        Other = 8
    }

    private enum KeyboardLayout
    {
        Qwerty,
        Qwertz,
        Azerty
    }

    private sealed class VisualKey
    {
        public VisualKey(TMP_Text? label, Outline outline)
        {
            Label = label;
            Outline = outline;
            DefaultColor = label != null ? label.color : Color.white;
        }

        public TMP_Text? Label { get; }
        public Outline Outline { get; }
        public Color DefaultColor { get; }
    }

    private readonly struct CanvasGroupState
    {
        public CanvasGroupState(CanvasGroup group, bool wasAdded)
        {
            Group = group;
            WasAdded = wasAdded;
            Alpha = group.alpha;
            Interactable = group.interactable;
            BlocksRaycasts = group.blocksRaycasts;
            IgnoreParentGroups = group.ignoreParentGroups;
        }

        public CanvasGroup Group { get; }
        public bool WasAdded { get; }
        public float Alpha { get; }
        public bool Interactable { get; }
        public bool BlocksRaycasts { get; }
        public bool IgnoreParentGroups { get; }
    }
}
