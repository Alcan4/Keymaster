using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using VisualControls.Interop;

namespace VisualControls.Bindings;

internal sealed class ZInputBindingProvider
{
    public IReadOnlyList<BindingDescriptor> Discover()
    {
        ZInput? zInput = ZInput.instance;
        Dictionary<string, ZInput.ButtonDef>? buttons = zInput == null
            ? null
            : ValheimPrivateAccess.GetZInputButtons(zInput);
        if (buttons == null)
        {
            return Array.Empty<BindingDescriptor>();
        }

        var discovered = new List<BindingDescriptor>(buttons.Count);
        foreach (KeyValuePair<string, ZInput.ButtonDef> pair in buttons.OrderBy(
                     entry => entry.Key,
                     StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                ZInput.ButtonDef button = pair.Value;
                InputAction? action = button?.ButtonAction;
                if (button == null || action == null || action.bindings.Count == 0)
                {
                    continue;
                }

                InputBinding inputBinding = action.bindings[0];
                BindingValue current = BindingValue.FromInputPath(inputBinding.effectivePath);
                BindingValue defaultValue = BindingValue.FromInputPath(inputBinding.path);
                // Controller layout buttons name themselves with a Valheim token ("$settings_altplace"). Resolve it here so
                // no later step can leave the raw token on screen.
                string? overrideName = button.DisplayNameOverride?.Trim();
                string actionName = string.IsNullOrEmpty(overrideName)
                    ? pair.Key
                    : overrideName!.IndexOf('$') >= 0
                        ? BindingPresentation.LocalizeToken(overrideName.Substring(overrideName.IndexOf('$')))
                        : overrideName;
                string category = current.Device == BindingDevice.Gamepad
                    ? "Controller"
                    : "Keyboard and mouse";

                discovered.Add(new BindingDescriptor(
                    "zinput:" + pair.Key,
                    BindingProviderKind.ZInput,
                    actionName,
                    "Valheim",
                    "valheim.zinput",
                    category,
                    string.Empty,
                    current,
                    defaultValue,
                    new ZInputBindingHandle(pair.Key, button, defaultValue.Device == BindingDevice.Gamepad ? BindingDevice.Gamepad : current.Device)));
            }
            catch (Exception exception)
            {
                VisualControls.Log.LogWarning($"Could not inspect ZInput binding '{pair.Key}': {exception.Message}");
            }
        }

        return discovered;
    }

    private sealed class ZInputBindingHandle : IBindingHandle
    {
        private readonly string _actionName;
        private readonly ZInput.ButtonDef _button;
        private readonly BindingDevice _device;

        public ZInputBindingHandle(string actionName, ZInput.ButtonDef button, BindingDevice device)
        {
            _actionName = actionName;
            _button = button;
            _device = device;
        }

        // Controller buttons are never Rebindable in Valheim; Keymaster stores those changes itself.
        public bool CanRebind =>
            _button.ButtonAction != null &&
            (_device == BindingDevice.Gamepad || _button.Rebindable);

        public string LockedReason => CanRebind ? string.Empty : "Valheim doesn't allow changing this one.";

        public bool UsesNativeCapture => _device != BindingDevice.Gamepad;

        public void BeginNativeCapture()
        {
            if (!CanRebind)
            {
                throw new InvalidOperationException(LockedReason);
            }

            ZInput.instance.StartBindKey(_actionName);
        }

        public void Rebind(BindingValue value)
        {
            if (!CanRebind)
            {
                throw new InvalidOperationException(LockedReason);
            }

            if (string.IsNullOrWhiteSpace(value.Path))
            {
                throw new ArgumentException("ZInput requires an Input System control path.", nameof(value));
            }

            if (_device == BindingDevice.Gamepad)
            {
                ControllerBindings.Set(_actionName, _button, value.Path);
                return;
            }

            _button.Rebind(value.Path);
            ZInput.instance.Save();
        }

        public void Reset()
        {
            if (!CanRebind)
            {
                throw new InvalidOperationException(LockedReason);
            }

            if (_device == BindingDevice.Gamepad)
            {
                ControllerBindings.Clear(_actionName, _button);
                return;
            }

            _button.ResetBinding();
            ZInput.instance.Save();
        }
    }
}
