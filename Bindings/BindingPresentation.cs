using System;
using System.Collections.Generic;
using System.Text;

namespace VisualControls.Bindings;

/// <summary>
/// Turns the raw registry into what a player should see: friendly names and
/// which rows are implementation noise (raw passthrough aliases, controller rows).
/// The full registry stays available behind "Show internal inputs".
/// </summary>
internal static class BindingPresentation
{
    // ZInput entries that only restate a physical control, or are internal helpers of other actions.
    private static readonly HashSet<string> RawZInputAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "MouseLeft", "MouseRight", "MouseMiddle", "MouseForward", "MouseBack",
        "Tab", "LShift", "Escape",
        "ScrollChatUp", "ScrollChatDown", "ChatUp", "ChatDown",
        "RadialSecondaryInteract", "HotbarUse", "CamZoomIn", "CamZoomOut"
    };

    // Gamepad entries that only name the physical button or stick direction.
    private static readonly HashSet<string> RawGamepadAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "JoyButtonA", "JoyButtonB", "JoyButtonX", "JoyButtonY", "JoyBack", "JoyStart",
        "JoyLStick", "JoyRStick", "JoyLBumper", "JoyRBumper", "JoyLTrigger", "JoyRTrigger",
        "JoyLStickLeft", "JoyLStickRight", "JoyLStickUp", "JoyLStickDown",
        "JoyRStickLeft", "JoyRStickRight", "JoyRStickUp", "JoyRStickDown",
        "JoyDPadLeft", "JoyDPadRight", "JoyDPadUp", "JoyDPadDown",
        "JoyScrollChatUp", "JoyScrollChatDown"
    };

    private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GP"] = "Forsaken power",
        ["AltPlace"] = "Alternate placement",
        ["SecondaryAttack"] = "Secondary attack",
        ["ToggleWalk"] = "Toggle walk",
        ["AutoRun"] = "Auto-run",
        ["AutoPickup"] = "Toggle auto-pickup",
        ["BuildMenu"] = "Build menu",
        ["Remove"] = "Remove piece",
        ["TabLeft"] = "Previous tab",
        ["TabRight"] = "Next tab",
        ["MapZoomIn"] = "Map zoom in",
        ["MapZoomOut"] = "Map zoom out",
        ["OpenRadial"] = "Radial menu",
        ["OpenEmote"] = "Emote menu",
        ["Use"] = "Use / interact",
        ["Hide"] = "Sheathe weapon",
        ["Backward"] = "Backward",
        ["Forward"] = "Forward",
        ["AltKeys"] = "Alternate actions (hold)",
        ["Menu"] = "Menu",
        ["ToggleHUD"] = "Toggle HUD",
        ["Dodge"] = "Dodge",
        ["Radial"] = "Radial menu",
        ["RadialInteract"] = "Radial menu: select",
        ["RadialBack"] = "Radial menu: back",
        ["RadialClose"] = "Radial menu: close",
        ["RadialSecondaryInteract"] = "Radial menu: secondary",
        ["Place"] = "Place piece",
        ["Rotate"] = "Rotate piece",
        ["NextSnap"] = "Next snap point",
        ["PrevSnap"] = "Previous snap point",
        ["HotbarLeft"] = "Hotbar: previous",
        ["HotbarRight"] = "Hotbar: next",
        ["HotbarUse"] = "Hotbar: use",
        ["MiniMapZoomIn"] = "Minimap zoom in",
        ["MiniMapZoomOut"] = "Minimap zoom out",
        ["MotionSensor"] = "Motion aiming"
    };

    /// <param name="nativeLabels">Localized labels taken from Valheim's own Keyboard and Mouse page, keyed by ZInput name.</param>
    public static void Apply(IEnumerable<BindingDescriptor> bindings, IReadOnlyDictionary<string, string> nativeLabels)
    {
        foreach (BindingDescriptor binding in bindings)
        {
            if (binding.Provider == BindingProviderKind.ZInput)
            {
                // Controller layout names can carry surrounding whitespace (" $settings_altplace"), which made the
                // token check miss and Humanize return the raw text as an "already a sentence" name.
                string key = binding.ActionName.Trim();
                if (key.IndexOf('$') >= 0)
                {
                    // Controller layout buttons carry a Valheim localization token ("$settings_altplace") as their name.
                    binding.FriendlyName = LocalizeToken(key.Substring(key.IndexOf('$')).Trim());
                    binding.IsInternal = false;
                    continue;
                }

                bool gamepadAction = key.StartsWith("Joy", StringComparison.Ordinal);
                // "JoyUse" shares its name and label with the keyboard action "Use".
                string baseKey = gamepadAction ? key.Substring(3) : key;
                binding.FriendlyName = nativeLabels.TryGetValue(baseKey, out string? label) && !string.IsNullOrWhiteSpace(label)
                    ? label.Trim()
                    : KnownNames.TryGetValue(baseKey, out string? known)
                        ? known
                        : Humanize(baseKey);
                binding.IsInternal = RawZInputAliases.Contains(key) || RawGamepadAliases.Contains(key);
            }
            else
            {
                binding.FriendlyName = Humanize(binding.ActionName);
                binding.IsInternal = false;
            }
        }
    }

    /// <summary>Set by the plugin to Valheim's Localization; kept as a delegate so the smoke tests build without the game.</summary>
    internal static Func<string, string?>? TokenLocalizer;

    /// <summary>"$settings_altplace" -> the game's translation, else "Alternate placement". Never returns a raw token.</summary>
    internal static string LocalizeToken(string token)
    {
        try
        {
            // Valheim returns the token unchanged (sometimes padded) when it has no translation, so reject anything
            // that still contains the token marker.
            string localized = (TokenLocalizer?.Invoke(token) ?? string.Empty).Trim();
            if (localized.Length > 0 && localized.IndexOf('$') < 0 && localized.IndexOf('[') < 0 &&
                localized.IndexOf("settings_", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return localized;
            }
        }
        catch (Exception)
        {
            // Fall through to a cleaned-up name.
        }

        string bare = token.Trim().TrimStart('$');
        if (bare.StartsWith("settings_", StringComparison.OrdinalIgnoreCase))
        {
            bare = bare.Substring("settings_".Length);
        }

        return KnownNames.TryGetValue(bare, out string? known) ? known : Humanize(bare);
    }

    /// <summary>"BuildMenu" -> "Build menu", "Hotbar1" -> "Hotbar 1", "toggle_hud" -> "Toggle hud".</summary>
    public static string Humanize(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return identifier;
        }

        // Already a sentence (BepInEx keys are often written for people).
        if (identifier.IndexOf(' ') >= 0)
        {
            return identifier.Trim();
        }

        var builder = new StringBuilder(identifier.Length + 8);
        for (int index = 0; index < identifier.Length; index++)
        {
            char current = identifier[index];
            if (current == '_' || current == '-' || current == '.')
            {
                builder.Append(' ');
                continue;
            }

            if (index > 0)
            {
                char previous = identifier[index - 1];
                bool lowerToUpper = char.IsUpper(current) && char.IsLower(previous);
                bool letterToDigit = char.IsDigit(current) && char.IsLetter(previous);
                bool acronymEnd = char.IsUpper(current) && char.IsUpper(previous) &&
                                  index + 1 < identifier.Length && char.IsLower(identifier[index + 1]);
                if (lowerToUpper || letterToDigit || acronymEnd)
                {
                    builder.Append(' ');
                }
            }

            builder.Append(current);
        }

        string spaced = builder.ToString().Trim();
        string[] words = spaced.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            bool acronym = word.Length > 1 && word.ToUpperInvariant() == word;
            words[index] = index == 0
                ? char.ToUpperInvariant(word[0]) + (acronym ? word.Substring(1) : word.Substring(1).ToLowerInvariant())
                : acronym ? word : word.ToLowerInvariant();
        }

        return string.Join(" ", words);
    }
}
