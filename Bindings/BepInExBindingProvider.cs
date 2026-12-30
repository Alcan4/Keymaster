using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace VisualControls.Bindings;

internal sealed class BepInExBindingProvider
{
    public IReadOnlyList<BindingDescriptor> Discover()
    {
        var discovered = new List<BindingDescriptor>();

        // A mod that registers a key through the API may also keep its own config entry for it (as a fallback for
        // players without Keymaster). Show only the API row: skip that mod's config entries with the same default key.
        var apiKeys = new HashSet<string>(global::Keymaster.KeymasterApi.All.Select(action =>
            action.ModGuid + "|" + ReadValue(action.Entry.DefaultValue, action.Entry.SettingType).Identity));

        foreach (PluginInfo pluginInfo in Chainloader.PluginInfos.Values.OrderBy(
                     info => info.Metadata.Name,
                     StringComparer.OrdinalIgnoreCase))
        {
            BaseUnityPlugin? plugin = pluginInfo.Instance;
            if (plugin == null)
            {
                continue;
            }

            // Keymaster's own config only holds API actions (listed under their mod below) and hidden storage.
            if (pluginInfo.Metadata.GUID == VisualControls.PluginGuid)
            {
                continue;
            }

            var entries = (IDictionary<ConfigDefinition, ConfigEntryBase>)plugin.Config;
            foreach (ConfigEntryBase entry in entries.Values)
            {
                if (entry.SettingType != typeof(KeyboardShortcut) && entry.SettingType != typeof(KeyCode) &&
                    !IsKeyString(entry))
                {
                    continue;
                }

                try
                {
                    BindingValue current = ReadValue(entry.BoxedValue, entry.SettingType);
                    BindingValue defaultValue = ReadValue(entry.DefaultValue, entry.SettingType);
                    string guid = pluginInfo.Metadata.GUID;
                    if (!defaultValue.IsEmpty && apiKeys.Contains(guid + "|" + defaultValue.Identity))
                    {
                        continue;
                    }

                    string section = entry.Definition.Section;
                    string key = entry.Definition.Key;
                    string description = entry.Description?.Description ?? string.Empty;

                    discovered.Add(new BindingDescriptor(
                        $"bepinex:{guid}:{section}:{key}",
                        BindingProviderKind.BepInEx,
                        key,
                        pluginInfo.Metadata.Name,
                        guid,
                        section,
                        description,
                        current,
                        defaultValue,
                        new BepInExBindingHandle(entry)));
                }
                catch (Exception exception)
                {
                    VisualControls.Log.LogWarning(
                        $"Could not inspect BepInEx binding '{pluginInfo.Metadata.GUID}:{entry.Definition}': {exception.Message}");
                }
            }
        }

        foreach (global::Keymaster.KeymasterApi.Action action in global::Keymaster.KeymasterApi.All)
        {
            ConfigEntryBase entry = action.Entry;
            discovered.Add(new BindingDescriptor(
                $"api:{action.ModGuid}:{action.ActionId}",
                BindingProviderKind.BepInEx,
                action.ActionId,
                action.ModName,
                action.ModGuid,
                action.Context,
                entry.Description?.Description ?? string.Empty,
                ReadValue(entry.BoxedValue, entry.SettingType),
                ReadValue(entry.DefaultValue, entry.SettingType),
                new BepInExBindingHandle(entry)) { Context = action.Context });
        }

        return discovered;
    }

    /// <summary>
    /// Some mods store hotkeys as plain strings ("F5", "LeftControl + K"). Only accept a string entry when its
    /// name or description says it's a key and its value parses as one, so ordinary text settings are left alone.
    /// </summary>
    private static bool IsKeyString(ConfigEntryBase entry)
    {
        if (entry.SettingType != typeof(string))
        {
            return false;
        }

        string hint = (entry.Definition.Key + " " + (entry.Description?.Description ?? string.Empty)).ToLowerInvariant();
        if (hint.IndexOf("key", StringComparison.Ordinal) < 0 && hint.IndexOf("shortcut", StringComparison.Ordinal) < 0 &&
            hint.IndexOf("bind", StringComparison.Ordinal) < 0 && hint.IndexOf("button", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        return TryParseKeyString(entry.BoxedValue as string, out _) || TryParseKeyString(entry.DefaultValue as string, out _);
    }

    internal static bool TryParseKeyString(string? text, out KeyboardShortcut shortcut)
    {
        shortcut = KeyboardShortcut.Empty;
        if (string.IsNullOrWhiteSpace(text) || text!.Length > 64)
        {
            return false;
        }

        // Parse ourselves: KeyboardShortcut.Deserialize logs an error for every string that isn't a key.
        var keys = new List<KeyCode>();
        foreach (string part in text.Split(new[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out _))
            {
                return false;
            }

            try
            {
                keys.Add((KeyCode)Enum.Parse(typeof(KeyCode), part, true));
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        if (keys.Count == 0 || keys[0] == KeyCode.None)
        {
            return false;
        }

        // Modifier-first text ("LeftControl + K", and what Keymaster saves for intercepted keys) puts the main key
        // last. Use the first key that isn't a modifier as the main key; a modifier alone stays as it is.
        int main = 0;
        if (IsModifier(keys[0]))
        {
            int firstPlain = keys.FindIndex(key => !IsModifier(key));
            if (firstPlain > 0)
            {
                main = firstPlain;
            }
        }

        KeyCode mainKey = keys[main];
        keys.RemoveAt(main);
        shortcut = new KeyboardShortcut(mainKey, keys.ToArray());
        return true;
    }

    private static bool IsModifier(KeyCode key) => key is
        KeyCode.LeftShift or KeyCode.RightShift or
        KeyCode.LeftControl or KeyCode.RightControl or
        KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.AltGr or
        KeyCode.LeftCommand or KeyCode.RightCommand or
        KeyCode.LeftWindows or KeyCode.RightWindows;

    private static BindingValue ReadValue(object? value, Type settingType)
    {
        if (settingType == typeof(string))
        {
            return TryParseKeyString(value as string, out KeyboardShortcut parsed)
                ? BindingValue.FromKeyboardShortcut(parsed)
                : BindingValue.Empty;
        }

        if (settingType == typeof(KeyboardShortcut) && value is KeyboardShortcut shortcut)
        {
            return BindingValue.FromKeyboardShortcut(shortcut);
        }

        if (settingType == typeof(KeyCode) && value is KeyCode keyCode)
        {
            return BindingValue.FromKeyCode(keyCode);
        }

        return BindingValue.Empty;
    }

    private sealed class BepInExBindingHandle : IBindingHandle
    {
        private readonly ConfigEntryBase _entry;

        public BepInExBindingHandle(ConfigEntryBase entry)
        {
            _entry = entry;
        }

        public bool CanRebind => !ConfigLockInspector.IsLocked(_entry, out _);

        public string LockedReason
        {
            get
            {
                ConfigLockInspector.IsLocked(_entry, out string reason);
                return reason;
            }
        }

        public bool UsesNativeCapture => false;

        public void BeginNativeCapture()
        {
            throw new NotSupportedException("BepInEx config bindings use the temporary VisualControls capture session.");
        }

        public void Rebind(BindingValue value)
        {
            EnsureWritable();

            if (_entry.SettingType == typeof(KeyboardShortcut))
            {
                _entry.BoxedValue = new KeyboardShortcut(value.MainKey, value.Modifiers.ToArray());
            }
            else if (_entry.SettingType == typeof(KeyCode))
            {
                _entry.BoxedValue = value.MainKey;
            }
            else if (_entry.SettingType == typeof(string))
            {
                // Keep the mod's own format: a single key stays a bare KeyCode name.
                _entry.BoxedValue = value.Modifiers.Count == 0
                    ? value.MainKey.ToString()
                    : new KeyboardShortcut(value.MainKey, value.Modifiers.ToArray()).Serialize();
            }
            else
            {
                throw new NotSupportedException($"Unsupported config binding type: {_entry.SettingType.FullName}");
            }

            _entry.ConfigFile.Save();
        }

        public void Reset()
        {
            EnsureWritable();
            _entry.BoxedValue = _entry.DefaultValue;
            _entry.ConfigFile.Save();
        }

        private void EnsureWritable()
        {
            if (ConfigLockInspector.IsLocked(_entry, out string reason))
            {
                throw new InvalidOperationException(reason);
            }
        }
    }
}
