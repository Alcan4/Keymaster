using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using VisualControls.Bindings;

namespace VisualControls.Interception;

/// <summary>
/// Lists keys that mods check directly in code (not in their config) as "Hardcoded key" rows. Changing one turns on
/// key interception for that mod only; resetting it puts the original key back.
/// </summary>
internal static class HardcodedKeyProvider
{
    public const string Category = "Hardcoded keys";

    public static IReadOnlyList<BindingDescriptor> Discover()
    {
        KeyInterception.ScanAll();
        var discovered = new List<BindingDescriptor>();
        foreach (KeyInterception.ModState state in KeyInterception.AllMods)
        {
            if (!state.Scanned)
            {
                continue; // Still being scanned in the background; listed on the next refresh.
            }

            foreach (KeyValuePair<KeyCode, string> pair in state.HardcodedKeys)
            {
                BindingValue original = BindingValue.FromKeyCode(pair.Key);
                BindingValue current = state.Map.TryGetValue(pair.Key, out KeyboardShortcut target)
                    ? BindingValue.FromKeyboardShortcut(target)
                    : original;
                discovered.Add(new BindingDescriptor(
                    $"hardcoded:{state.Guid}:{pair.Key}",
                    BindingProviderKind.BepInEx,
                    $"Hardcoded key {pair.Key}",
                    state.Name,
                    state.Guid,
                    Category,
                    $"{state.Name} checks {pair.Key} directly in its code ({pair.Value}), not through its config. " +
                    "Changing it remaps the key for this mod only; reset puts the original back.",
                    current,
                    original,
                    new Handle(state, pair.Key)));
            }
        }

        return discovered;
    }

    private sealed class Handle : IBindingHandle
    {
        private readonly KeyInterception.ModState _state;
        private readonly KeyCode _original;

        public Handle(KeyInterception.ModState state, KeyCode original)
        {
            _state = state;
            _original = original;
        }

        public bool CanRebind => _state.FailReason.Length == 0;

        public string LockedReason => _state.FailReason.Length == 0 ? string.Empty : $"Can't remap {_state.Name}: {_state.FailReason}.";

        public bool UsesNativeCapture => false;

        public void BeginNativeCapture() => throw new NotSupportedException();

        public void Rebind(BindingValue value)
        {
            if (!CanRebind)
            {
                throw new InvalidOperationException(LockedReason);
            }

            KeyInterception.SetRemap(_state, _original, new KeyboardShortcut(value.MainKey, value.Modifiers.ToArray()));
            if (_state.FailReason.Length > 0)
            {
                KeyInterception.SetRemap(_state, _original, null);
                throw new InvalidOperationException(LockedReason);
            }
        }

        public void Reset() => KeyInterception.SetRemap(_state, _original, null);
    }
}
