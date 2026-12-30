using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using BepInEx.Configuration;
using UnityEngine;
using VisualControls.Bindings;

namespace VisualControls.BackendSmoke;

internal static class Program
{
    private static int Main()
    {
        AssemblyLoadContext.Default.Resolving += ResolveAliasedAssembly;
        return BackendTests.Run();
    }

    private static Assembly? ResolveAliasedAssembly(AssemblyLoadContext context, AssemblyName name)
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
        return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
    }
}

internal static class BackendTests
{
    public static int Run()
    {
        try
        {
            BindingValue zInputG = BindingValue.FromInputPath("<Keyboard>/g");
            BindingValue keyCodeG = BindingValue.FromKeyCode(KeyCode.G);
            BindingValue controlG = BindingValue.FromKeyboardShortcut(
                new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl));
            BindingValue mousePath = BindingValue.FromInputPath("<Mouse>/leftButton");
            BindingValue mouseCode = BindingValue.FromKeyCode(KeyCode.Mouse0);
            BindingValue controller = BindingValue.FromInputPath("<Gamepad>/buttonSouth");

            Assert(zInputG.Identity == keyCodeG.Identity, "ZInput and KeyCode G must normalize identically.");
            Assert(controlG.PrimaryIdentity == zInputG.PrimaryIdentity, "Ctrl+G must remain selectable from visual G.");
            Assert(controlG.Identity != zInputG.Identity, "Ctrl+G must not conflict exactly with plain G.");
            Assert(mousePath.Identity == mouseCode.Identity, "Mouse left paths must normalize identically.");
            Assert(controller.Device == BindingDevice.Gamepad, "Gamepad paths must be categorized as controller input.");

            var config = new ConfigFile(Path.Combine(AppContext.BaseDirectory, "lock-smoke.cfg"), false)
            {
                SaveOnConfigSet = false
            };
            ConfigEntry<KeyCode> lockedEntry = config.Bind(
                "Test",
                "Locked",
                KeyCode.G,
                new ConfigDescription("Lock smoke test", null, new object[] { new ReadOnlyTag { ReadOnly = true } }));
            Assert(
                ConfigLockInspector.IsLocked(lockedEntry, out string lockReason) && !string.IsNullOrEmpty(lockReason),
                "ReadOnly metadata tags must prevent writes.");

            var bindings = new List<BindingDescriptor>
            {
                Create("zinput:g", "Registered G", zInputG, "valheim.zinput"),
                Create("bepinex:g", "Configured G", keyCodeG, "smoke.mod"),
                Create("bepinex:ctrl-g", "Configured Ctrl+G", controlG, "smoke.mod"),
                Create("zinput:g2", "Second registered G", zInputG, "valheim.zinput")
            };

            ConflictDetector.Apply(bindings);
            Assert(bindings[0].ConflictCount == 1, "Registered G should clash with the mod's G only.");
            Assert(bindings[1].ConflictCount == 2, "The mod's G should clash with both Valheim G actions.");
            Assert(bindings[2].ConflictCount == 0, "Ctrl+G should not conflict exactly with plain G.");
            Assert(bindings[0].SharedSummary == "Second registered G", "Same-owner sharing should be neutral, not a conflict.");

            Assert(BindingValue.FromKeyCode(KeyCode.JoystickButton0).PrimaryIdentity ==
                   BindingValue.FromInputPath("<Gamepad>/buttonSouth").PrimaryIdentity,
                "JoystickButton0 should match the gamepad's bottom face button.");
            foreach ((KeyCode code, string path) in new[]
            {
                (KeyCode.Keypad7, "<Keyboard>/numpad7"), (KeyCode.KeypadEnter, "<Keyboard>/numpadEnter"),
                (KeyCode.KeypadPlus, "<Keyboard>/numpadPlus"), (KeyCode.KeypadPeriod, "<Keyboard>/numpadPeriod"),
                (KeyCode.UpArrow, "<Keyboard>/upArrow"), (KeyCode.PageDown, "<Keyboard>/pageDown"),
                (KeyCode.Insert, "<Keyboard>/insert"), (KeyCode.Print, "<Keyboard>/printScreen"),
                (KeyCode.Numlock, "<Keyboard>/numLock")
            })
            {
                Assert(BindingValue.FromKeyCode(code).PrimaryIdentity == BindingValue.FromInputPath(path).PrimaryIdentity,
                    $"{code} must match {path} so nav and numpad keys light up.");
            }

            Assert(BindingPresentation.Humanize("BuildMenu") == "Build menu", "BuildMenu should read as 'Build menu'.");
            Assert(BindingPresentation.Humanize("Hotbar1") == "Hotbar 1", "Hotbar1 should read as 'Hotbar 1'.");

            System.Console.WriteLine("Backend smoke tests passed: normalization, conflicts vs. sharing, naming, and read-only metadata.");
            return 0;
        }
        catch (Exception exception)
        {
            System.Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static BindingDescriptor Create(string id, string name, BindingValue current, string sourceId)
    {
        return new BindingDescriptor(
            id,
            BindingProviderKind.BepInEx,
            name,
            sourceId,
            sourceId,
            "Test",
            string.Empty,
            current,
            BindingValue.Empty,
            new FakeHandle());
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class FakeHandle : IBindingHandle
    {
        public bool CanRebind => true;
        public string LockedReason => string.Empty;
        public bool UsesNativeCapture => false;
        public void BeginNativeCapture() => throw new NotSupportedException();
        public void Rebind(BindingValue value) => throw new NotSupportedException();
        public void Reset() => throw new NotSupportedException();
    }

    private sealed class ReadOnlyTag
    {
        public bool? ReadOnly;
    }
}
