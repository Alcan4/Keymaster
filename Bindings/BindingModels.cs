using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace VisualControls.Bindings;

internal enum BindingProviderKind
{
    ZInput,
    BepInEx
}

internal enum BindingDevice
{
    Unknown,
    KeyboardMouse,
    Gamepad
}

internal sealed class BindingValue
{
    private static readonly KeyCode[] EmptyModifiers = Array.Empty<KeyCode>();

    private BindingValue(
        BindingDevice device,
        string path,
        KeyCode mainKey,
        IReadOnlyList<KeyCode> modifiers,
        string displayName,
        string primaryIdentity,
        string identity)
    {
        Device = device;
        Path = path;
        MainKey = mainKey;
        Modifiers = modifiers;
        DisplayName = displayName;
        PrimaryIdentity = primaryIdentity;
        Identity = identity;
    }

    public BindingDevice Device { get; }
    public string Path { get; }
    public KeyCode MainKey { get; }
    public IReadOnlyList<KeyCode> Modifiers { get; }
    public string DisplayName { get; }
    public string PrimaryIdentity { get; }
    public string Identity { get; }
    public bool IsEmpty => string.IsNullOrEmpty(Identity);

    public static BindingValue Empty { get; } = new(
        BindingDevice.Unknown,
        string.Empty,
        KeyCode.None,
        EmptyModifiers,
        "Unassigned",
        string.Empty,
        string.Empty);

    public static BindingValue FromInputPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Empty;
        }

        string normalizedPath = path!.Trim().Replace('\\', '/');
        string lower = normalizedPath.ToLowerInvariant();
        BindingDevice device = BindingDevice.Unknown;
        string prefix = "path:";
        string token = lower;

        if (TrySplitControlPath(lower, "<keyboard>/", out string keyboardToken))
        {
            device = BindingDevice.KeyboardMouse;
            prefix = "kb:";
            token = NormalizeKeyboardToken(keyboardToken);
        }
        else if (TrySplitControlPath(lower, "<mouse>/", out string mouseToken))
        {
            device = BindingDevice.KeyboardMouse;
            prefix = "mouse:";
            token = mouseToken;
        }
        else if (TrySplitControlPath(lower, "<gamepad>/", out string gamepadToken))
        {
            device = BindingDevice.Gamepad;
            prefix = "pad:";
            token = gamepadToken;
        }

        string primary = prefix + token;
        return new BindingValue(
            device,
            normalizedPath,
            KeyCode.None,
            EmptyModifiers,
            HumanizePath(normalizedPath),
            primary,
            primary);
    }

    public static BindingValue FromKeyCode(KeyCode key)
    {
        return FromCaptured(key, EmptyModifiers);
    }

    public static BindingValue FromKeyboardShortcut(KeyboardShortcut shortcut)
    {
        KeyCode[] modifiers = shortcut.Modifiers?.ToArray() ?? Array.Empty<KeyCode>();
        return CreateKeyCodeValue(shortcut.MainKey, modifiers, shortcut.ToString());
    }

    public static BindingValue FromCaptured(KeyCode mainKey, IReadOnlyList<KeyCode> modifiers)
    {
        string display = mainKey == KeyCode.None
            ? "Unassigned"
            : modifiers.Count == 0
                ? mainKey.ToString()
                : string.Join(" + ", modifiers.Select(value => value.ToString()).Concat(new[] { mainKey.ToString() }));

        return CreateKeyCodeValue(mainKey, modifiers, display);
    }

    private static BindingValue CreateKeyCodeValue(
        KeyCode mainKey,
        IReadOnlyList<KeyCode> modifiers,
        string displayName)
    {
        if (mainKey == KeyCode.None)
        {
            return Empty;
        }

        string token = NormalizeKeyCode(mainKey);
        BindingDevice device = BindingDevice.KeyboardMouse;
        string prefix = "kb:";

        if (token.StartsWith("mouse:", StringComparison.Ordinal))
        {
            prefix = string.Empty;
        }
        else if (token.StartsWith("joystick:", StringComparison.Ordinal) ||
                 token.StartsWith("pad:", StringComparison.Ordinal))
        {
            device = BindingDevice.Gamepad;
            prefix = string.Empty;
        }

        string primary = prefix + token;
        string modifierIdentity = modifiers.Count == 0
            ? string.Empty
            : "|mods:" + string.Join(",", modifiers.Select(NormalizeKeyCode).OrderBy(value => value, StringComparer.Ordinal));

        return new BindingValue(
            device,
            string.Empty,
            mainKey,
            modifiers.ToArray(),
            displayName,
            primary,
            primary + modifierIdentity);
    }

    private static bool TrySplitControlPath(string path, string prefix, out string token)
    {
        if (path.StartsWith(prefix, StringComparison.Ordinal))
        {
            token = path.Substring(prefix.Length);
            return true;
        }

        token = string.Empty;
        return false;
    }

    /// <summary>"digit5" -> "5"; every other control name is used as it is.</summary>
    private static string NormalizeKeyboardToken(string token)
    {
        if (token.StartsWith("digit", StringComparison.Ordinal) && token.Length == 6)
        {
            return token.Substring(5);
        }

        return token;
    }

    private static string NormalizeKeyCode(KeyCode key)
    {
        string name = key.ToString();

        if (name.StartsWith("Alpha", StringComparison.Ordinal) && name.Length == 6)
        {
            return name.Substring(5);
        }

        if (name.StartsWith("Keypad", StringComparison.Ordinal))
        {
            return "numpad" + name.Substring("Keypad".Length).ToLowerInvariant();
        }

        if (name.StartsWith("Mouse", StringComparison.Ordinal) &&
            int.TryParse(name.Substring("Mouse".Length), out int mouseIndex))
        {
            string mouseToken = mouseIndex switch
            {
                0 => "leftbutton",
                1 => "rightbutton",
                2 => "middlebutton",
                3 => "backbutton",
                4 => "forwardbutton",
                _ => "button" + mouseIndex
            };
            return "mouse:" + mouseToken;
        }

        int joystickMarker = name.LastIndexOf("Button", StringComparison.Ordinal);
        if (name.StartsWith("Joystick", StringComparison.Ordinal) && joystickMarker >= 0)
        {
            string index = name.Substring(joystickMarker + "Button".Length).ToLowerInvariant();
            // Unity's legacy joystick numbering (XInput order) mapped onto Input System gamepad controls,
            // so mod hotkeys like JoystickButton0 line up with Valheim's own controller bindings.
            string? pad = index switch
            {
                "0" => "buttonsouth",
                "1" => "buttoneast",
                "2" => "buttonwest",
                "3" => "buttonnorth",
                "4" => "leftshoulder",
                "5" => "rightshoulder",
                "6" => "select",
                "7" => "start",
                "8" => "leftstickpress",
                "9" => "rightstickpress",
                _ => null
            };
            return pad != null ? "pad:" + pad : "joystick:" + index;
        }

        return key switch
        {
            KeyCode.Return => "enter",
            KeyCode.Print => "printscreen",
            KeyCode.LeftControl => "leftctrl",
            KeyCode.RightControl => "rightctrl",
            KeyCode.LeftShift => "leftshift",
            KeyCode.RightShift => "rightshift",
            KeyCode.LeftAlt => "leftalt",
            KeyCode.RightAlt => "rightalt",
            KeyCode.LeftWindows => "leftmeta",
            KeyCode.RightWindows => "rightmeta",
            KeyCode.LeftCommand => "leftmeta",
            KeyCode.RightCommand => "rightmeta",
            _ => name.ToLowerInvariant()
        };
    }

    private static string HumanizePath(string path)
    {
        int separator = path.IndexOf("/", StringComparison.Ordinal);
        string control = separator >= 0 ? path.Substring(separator + 1) : path;
        if (control.StartsWith("dpad/", StringComparison.OrdinalIgnoreCase))
        {
            control = "D-pad " + control.Substring("dpad/".Length);
        }

        return control
            .Replace("button", string.Empty)
            .Replace("left", "Left ")
            .Replace("right", "Right ")
            .Trim();
    }
}

internal interface IBindingHandle
{
    bool CanRebind { get; }
    string LockedReason { get; }
    bool UsesNativeCapture { get; }
    void BeginNativeCapture();
    void Rebind(BindingValue value);
    void Reset();
}

internal sealed class BindingDescriptor
{
    public BindingDescriptor(
        string id,
        BindingProviderKind provider,
        string actionName,
        string sourceName,
        string sourceId,
        string category,
        string description,
        BindingValue current,
        BindingValue defaultValue,
        IBindingHandle handle)
    {
        Id = id;
        Provider = provider;
        ActionName = actionName;
        SourceName = sourceName;
        SourceId = sourceId;
        Category = category;
        Description = description;
        Current = current;
        Default = defaultValue;
        Handle = handle;
    }

    public string Id { get; }
    public BindingProviderKind Provider { get; }
    public string ActionName { get; }
    public string SourceName { get; }
    public string SourceId { get; }
    public string Category { get; }
    public string Description { get; }
    public BindingValue Current { get; }
    public BindingValue Default { get; }
    public IBindingHandle Handle { get; }
    public int ConflictCount { get; set; }
    public string ConflictSummary { get; set; } = string.Empty;

    /// <summary>Other actions on the same input that belong to the same owner (normal contextual sharing).</summary>
    public string SharedSummary { get; set; } = string.Empty;

    /// <summary>Player-facing action name, e.g. "Build menu" instead of "BuildMenu".</summary>
    public string FriendlyName { get; set; } = string.Empty;

    /// <summary>Raw aliases and controller rows that only restate the hardware; hidden unless "Show internal inputs" is on.</summary>
    public bool IsInternal { get; set; }

    /// <summary>Where the key works ("any" unless a mod registered a context through the API). Keys only clash within a context.</summary>
    public string Context { get; set; } = "any";

    public string DisplayName
    {
        get
        {
            string name = string.IsNullOrEmpty(FriendlyName) ? ActionName : FriendlyName;
            // Last line of defence: never show a raw localization token such as "$settings_attack".
            return name.IndexOf('$') >= 0 ? BindingPresentation.LocalizeToken(name.Substring(name.IndexOf('$'))) : name;
        }
    }
}
