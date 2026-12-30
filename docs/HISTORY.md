# History of Keymaster before 1.0.0

## 0.2.0

- Renamed to Keymaster, with Visual Controls kept as the subtitle.
- Search matches action, mod and bound key; `@mod:` and `@key:` narrow it.
- Mod hotkeys stored as text settings are found too.
- Key clashes between mods are logged and noted on the main menu (can be turned off).
- Keys that mods hardcode can be remapped per mod. Off until you change one; mods that
  can't be patched safely keep their original keys.
- Controller buttons can be changed and reset from All bindings.
- Opens on All bindings; the keyboard view is behind the Visual Controls button.
- Faster list scrolling.
- Optional API for other mods (Register, IsPressed, IsHeld, GetKey) with per-context clash checks.
- Controller tab has its own Keymaster button listing only controller buttons.

## 0.1.0

- Added a native-style Visual Controls entry to Valheim's keyboard and mouse settings.
- Added on-demand discovery of registered ZInput actions, including actions registered
  through Jotunn.
- Added discovery and editing of loaded BepInEx `KeyboardShortcut` and `KeyCode`
  configuration entries.
- Added automatic QWERTY, QWERTZ, and AZERTY keyboard-layout detection with a manual
  override.
- The editor replaces the Keyboard & Mouse page contents inside the normal Settings
  frame, with a Back to vanilla controls button. It uses Valheim's own buttons and text.
- Click a key to see its actions; the action list and details only appear after a
  selection, so nothing overlaps the keyboard.
- An All bindings view lists everything. Raw inputs (MouseLeft, Joy*, and similar) are
  hidden unless Show internal inputs is on.
- Action names come from Valheim's own labels or are written out in plain words.
- Clashes between Valheim and a mod, or between two mods, show a warning. Normal
  sharing inside one owner shows as "Also used by".
- Keyboard and mouse only. Controller bindings are left to Valheim's Controller tab,
  since Valheim can't change single controller buttons.
- All bindings has a Show unbound toggle for actions with no key.
- Full-size keyboard: arrows, the Insert/Delete/Home/End/Page block, Print Screen,
  Scroll Lock, Pause, the numpad and the mouse wheel. Keys resize to fit the page.
- Shift +, Ctrl + and Alt + toggles show which keys have something on that combo.
- Search box for actions, mods, categories and keys.
- Press a key to find: press any key, combo, mouse button or wheel to jump to it.
- In All bindings, Press a key to find stays in the list and filters it to the bindings on
  that key. Press Find again or type in Search to clear the filter.
- Clashes only filter in All bindings.
- A legend under the keyboard explains the key colours.
- Keys bound by a mod show in blue, with their own legend entry.
- Hover a key to see everything bound to it, combos included, in place of the legend.
- Reset all shown in All bindings puts the changed bindings in the current list back to their
  defaults after a second click to confirm. Undo reset puts them back. If the list changed
  between the two clicks, it asks again.
- The plugin ID is now `xyz.alcan.visualcontrols` (was `org.bepinex.plugins.visualcontrols`).
- Menu patches stay active for the whole session instead of being removed if the plugin
  object is destroyed.
- Logs a warning at startup if a Valheim internal it needs is missing after a game update,
  and skips that feature instead of breaking the menu.
- Buttons and labels follow Valheim's language through LocalizationManager (German, French,
  Spanish, Russian, Polish, Brazilian Portuguese built in). Add a `VisualControls.<Language>.yml`
  next to the plugin to translate or override.
- Changes and resets are saved through Valheim or the mod that owns each hotkey.
- Added support for common read-only and server-lock metadata.
- Kept discovery and input capture dormant while the editor is closed.
- Declared an incompatibility with Custom Controls (`aedenthorn.CustomControls`) due
  to its competing ZInput persistence store.
- Kept native Linux Valheim compatibility by avoiding an executable-name filter.
