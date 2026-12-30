# Keymaster API guide

Keymaster lists every hotkey in Valheim and its mods, lets players rebind them, and warns about
clashes. Mods can register their hotkeys through a small API so they appear under the mod's own name, rebind cleanly
and only clash with keys used in the same context.

The API is optional. Use it as a **soft dependency**: your mod must keep working when Keymaster isn't installed.

- Plugin GUID: `xyz.alcan.keymaster`
- Assembly: `Keymaster.dll`
- Type: `Keymaster.KeymasterApi` (static)

## What you get

| Without the API | With the API |
| --- | --- |
| Keymaster still finds your `KeyboardShortcut`/`KeyCode` config entries and lets players rebind them. | Your actions show under your mod's name with the action name you choose. |
| A clash is any other mod or Valheim using the same key. | Clashes are only reported within the same context (see below). |
| Keys you check in code with `Input.GetKeyDown(KeyCode.X)` can only be remapped by Keymaster's interception. | No interception is needed: you ask Keymaster whether the action was pressed. |

## API reference

```csharp
namespace Keymaster;

public static class KeymasterApi
{
    public const string ContextAny = "any";            // default: clashes with everything
    public const string ContextInGame = "in-game";     // playing, no menu open
    public const string ContextBuild = "build";        // hammer / build mode
    public const string ContextInventory = "inventory"; // inventory or container open
    public const string ContextMap = "map";            // large map open

    // Register once (e.g. in Awake/Start). Safe to call again; the context is updated, the saved key is kept.
    // Returns false if Keymaster isn't ready or guid/actionId is empty.
    public static bool Register(string modGuid, string actionId, KeyboardShortcut defaultKey,
                                string context = ContextAny, string description = "");

    public static bool IsPressed(string modGuid, string actionId); // true on the frame the key goes down
    public static bool IsHeld(string modGuid, string actionId);    // true while held
    public static KeyboardShortcut GetKey(string modGuid, string actionId); // current key, for UI hints
}
```

- `actionId` is shown to players, so use a readable name: `"Toggle overlay"`, not `"toggleOverlay"`.
- The player's key is saved in `BepInEx/config/xyz.alcan.keymaster.cfg`, section `API: <your mod name>`.
- `IsPressed`/`IsHeld` respect modifiers (`Ctrl + K` needs Ctrl held), like `KeyboardShortcut.IsDown()`.
- Unregistered actions return `false` / `KeyboardShortcut.Empty`; nothing throws.

## Contexts and clashes

Keymaster groups bindings by exact key (with modifiers). Two bindings from **different owners** on the same key are a
clash, shown in orange in the list, written to the log, and counted in the main menu note, unless both have known
contexts that differ. For example, a `build` action on `R` and a `map` action on `R` don't clash.

Bindings Keymaster discovers on its own (Valheim's actions, plain config entries) have context `any`, so they clash
with every context. Use `ContextAny` for keys that work everywhere.

Two actions from the same mod on one key are shown as "Also used by", not as a clash.

## Soft dependency (recommended pattern)

Don't reference `Keymaster.dll` at compile time. Call it through reflection, and fall back to your own config entry
when Keymaster is missing. Add a soft dependency so Keymaster loads first when it's present:

```csharp
[BepInPlugin(Guid, Name, Version)]
[BepInDependency("xyz.alcan.keymaster", BepInDependency.DependencyFlags.SoftDependency)]
public class MyMod : BaseUnityPlugin
{
    public const string Guid = "my.name.mymod";
    private ConfigEntry<KeyboardShortcut>? _toggleKey; // only used without Keymaster

    private void Awake()
    {
        if (!KeymasterBridge.Register(Guid, "Toggle overlay", new KeyboardShortcut(KeyCode.F7), "in-game"))
        {
            // Keymaster isn't installed: keep a normal config entry. Keymaster isn't there to show it twice.
            _toggleKey = Config.Bind("Hotkeys", "Toggle overlay", new KeyboardShortcut(KeyCode.F7));
        }
    }

    private void Update()
    {
        bool pressed = _toggleKey != null ? _toggleKey.Value.IsDown() : KeymasterBridge.IsPressed(Guid, "Toggle overlay");
        if (pressed) { /* ... */ }
    }
}
```

Copy this bridge into your mod as is:

```csharp
using System;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

/// <summary>Calls Keymaster's API when it's installed; does nothing otherwise. No compile-time reference.</summary>
internal static class KeymasterBridge
{
    private static bool _resolved;
    private static MethodInfo? _register, _isPressed, _isHeld, _getKey;

    public static bool Available
    {
        get
        {
            Resolve();
            return _register != null;
        }
    }

    public static bool Register(string modGuid, string actionId, KeyboardShortcut defaultKey,
                                string context = "any", string description = "")
    {
        Resolve();
        try
        {
            return _register != null &&
                   (bool)_register.Invoke(null, new object[] { modGuid, actionId, defaultKey, context, description });
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool IsPressed(string modGuid, string actionId) => Call(_isPressed, modGuid, actionId);

    public static bool IsHeld(string modGuid, string actionId) => Call(_isHeld, modGuid, actionId);

    public static KeyboardShortcut GetKey(string modGuid, string actionId)
    {
        Resolve();
        return _getKey?.Invoke(null, new object[] { modGuid, actionId }) as KeyboardShortcut? ?? KeyboardShortcut.Empty;
    }

    private static bool Call(MethodInfo? method, string modGuid, string actionId)
    {
        Resolve();
        return method != null && (bool)method.Invoke(null, new object[] { modGuid, actionId });
    }

    private static void Resolve()
    {
        if (_resolved)
        {
            return;
        }

        _resolved = true;
        if (!Chainloader.PluginInfos.TryGetValue("xyz.alcan.keymaster", out var info) || info.Instance == null)
        {
            return;
        }

        Type? api = info.Instance.GetType().Assembly.GetType("Keymaster.KeymasterApi");
        if (api == null)
        {
            return;
        }

        _register = api.GetMethod("Register", new[] { typeof(string), typeof(string), typeof(KeyboardShortcut), typeof(string), typeof(string) });
        _isPressed = api.GetMethod("IsPressed", new[] { typeof(string), typeof(string) });
        _isHeld = api.GetMethod("IsHeld", new[] { typeof(string), typeof(string) });
        _getKey = api.GetMethod("GetKey", new[] { typeof(string), typeof(string) });
    }
}
```

Notes:

- Reflection costs about a microsecond per call. That's fine for a few checks per frame. If you check many actions
  every frame, cache delegates instead: `(Func<string, string, bool>)Delegate.CreateDelegate(typeof(Func<string, string, bool>), _isPressed)`.
- Register in `Awake` (with the soft dependency above, Keymaster's `Awake` has run by then) or later. Calls before
  Keymaster is ready return `false`, so the fallback keeps your mod working.
- Prefer not binding your own config entry for the key when Keymaster is present. If you do keep one, give it the
  same default key as the registered action: Keymaster then hides it and shows only the API row.

## Hard dependency (simplest, if you require Keymaster anyway)

Reference `Keymaster.dll` with `Private=false`, add `[BepInDependency("xyz.alcan.keymaster")]`, and call
`Keymaster.KeymasterApi.Register(...)` / `IsPressed(...)` directly.

## Versioning

The API above is stable from Keymaster 1.0.0. New members may be added; existing signatures won't change without
a major version bump. Check for a member with reflection before relying on anything newer.
