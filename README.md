# Keymaster

**See and change every hotkey in Valheim and your mods in one place, and find out which ones clash.**

![Keymaster shows every hotkey of Valheim and your mods inside the game's own settings, and lets you change them there.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/title.jpg)

![The visual keyboard. Bright keys are in use, blue ones are used by a mod, dim ones are free, orange ones clash, and a gold outline marks the selected key. QWERTY, QWERTZ and AZERTY.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/keyboard.jpg)

![A key that two mods, or a mod and Valheim, both use turns orange, and a note on the main menu tells you. Hardcoded keys show up too and can be changed for that mod only.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/clash.jpg)

![1. Open Settings, Keyboard & Mouse, and click Keymaster (on the Controller page for controller buttons). 2. Pick an action. 3. Click Change and press the new key, or click Reset to default.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/change.jpg)

![Search with @mod:name, @key:F5 or @key:ctrl+k, or by the name of an action, mod or key. Buttons: Press a key to find, Clashes only, Show unbound, and Reset all shown, which Undo reset takes back.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/find.jpg)

![The list of controller buttons, which can be changed or reset one by one.](https://raw.githubusercontent.com/Alcan4/Keymaster/main/docs/pictures/controller.jpg)

## Installation

1. Install [BepInExPack Valheim](https://valheim.hexium.gg/mods/denikson/BepInExPack_Valheim).
2. Install Keymaster with a mod manager, or put `Keymaster.dll` into `BepInEx/plugins`.

Only you need it. It doesn't have to be on the server or on your friends' PCs.

## Configuration

Set **Main menu banner** to false in `BepInEx/config/xyz.alcan.keymaster.cfg` to turn off the note on the main menu.

## Good to know

- **Custom Controls** by aedenthorn can't run alongside Keymaster, because it keeps its own copy of the keys.
- Some mods can't be changed safely. Their hardcoded keys stay as they are, and Keymaster says why.
- Settings that a server or a read-only file locks can't be changed here either.
- Keymaster looks for keys in each mod's main config file only.
- Actions that mods add through Jotunn are listed under Valheim, because the game doesn't record which mod added them.

<details>
<summary><b>Performance</b></summary>

Keymaster has no per-frame code. It looks for hardcoded keys once, in the background while the game starts, and listens for input only while
you are picking a key. A mod's code is only changed once you change one of its hardcoded keys.

</details>

<details>
<summary><b>Languages</b></summary>

English, French, German, Polish, Portuguese (Brazil), Russian and Spanish. Put a `Keymaster.<Language>.yml` next to the DLL to add or
change one.

</details>

<details>
<summary><b>For mod authors</b></summary>

Register your hotkeys through the optional API, and they show under your mod's name and only clash with keys used in the same situation.
Your mod keeps working without Keymaster. The FAQ page **Keymaster API** has everything, with code to copy.

</details>
