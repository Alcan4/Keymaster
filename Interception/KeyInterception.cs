using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using VisualControls.Bindings;

namespace VisualControls.Interception;

/// <summary>
/// Opt-in, per-mod key remapping for mods whose key is hardcoded or cached (not re-read from config).
/// Each mod has one Keymaster config entry, "OldKey=NewKey, ...". Empty (the default) means the mod is never
/// touched. For a mod with remaps, only that mod's own methods that call Input.GetKey/GetKeyDown/GetKeyUp(KeyCode)
/// or KeyboardShortcut.IsDown/IsPressed/IsUp get a transpiler that routes the call through a lookup for that mod.
/// Other mods and Valheim are never patched. If patching a mod fails, all its patches are removed and it is marked
/// "can't remap"; other mods keep working.
/// </summary>
public static class KeyInterception
{
    private const string Section = "Key interception";

    private static readonly MethodInfo InputGetKey = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
    private static readonly MethodInfo InputGetKeyDown = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
    private static readonly MethodInfo InputGetKeyUp = AccessTools.Method(typeof(Input), nameof(Input.GetKeyUp), new[] { typeof(KeyCode) });
    private static readonly MethodInfo ShortcutIsDown = AccessTools.Method(typeof(KeyboardShortcut), nameof(KeyboardShortcut.IsDown));
    private static readonly MethodInfo ShortcutIsPressed = AccessTools.Method(typeof(KeyboardShortcut), nameof(KeyboardShortcut.IsPressed));
    private static readonly MethodInfo ShortcutIsUp = AccessTools.Method(typeof(KeyboardShortcut), nameof(KeyboardShortcut.IsUp));

    private static readonly Dictionary<MethodInfo, MethodInfo> Replacements = new()
    {
        [InputGetKey] = AccessTools.Method(typeof(KeyInterception), nameof(GetKey)),
        [InputGetKeyDown] = AccessTools.Method(typeof(KeyInterception), nameof(GetKeyDown)),
        [InputGetKeyUp] = AccessTools.Method(typeof(KeyInterception), nameof(GetKeyUp)),
        [ShortcutIsDown] = AccessTools.Method(typeof(KeyInterception), nameof(IsDown)),
        [ShortcutIsPressed] = AccessTools.Method(typeof(KeyInterception), nameof(IsPressed)),
        [ShortcutIsUp] = AccessTools.Method(typeof(KeyInterception), nameof(IsUp)),
    };

    // Indexed by the int baked into each patched call site. Read on every intercepted key check, so keep it a plain list.
    private static readonly List<ModState> Mods = new();
    private static readonly Dictionary<Assembly, ModState> ByAssembly = new();
    private static Harmony? _harmony;
    private static ConfigEntry<string>? _store;
    private static bool _scanned;
    private static readonly Dictionary<string, bool> AvailableAssemblies = new(StringComparer.OrdinalIgnoreCase);

    internal sealed class ModState
    {
        public int Index;
        public PluginInfo Plugin = null!;
        public readonly Dictionary<KeyCode, KeyboardShortcut> Map = new();
        public List<MethodBase>? KeyMethods;
        public List<int>? KeyMethodTokens;
        public readonly SortedDictionary<KeyCode, string> HardcodedKeys = new();
        public bool Patched;
        /// <summary>Set once the scan is complete; until then HardcodedKeys may still be filling on the scan thread.</summary>
        public volatile bool Scanned;
        public string FailReason = string.Empty;
        public string Guid => Plugin.Metadata.GUID;
        public string Name => Plugin.Metadata.Name;
    }

    internal static IReadOnlyList<ModState> AllMods => Mods;

    /// <summary>Called once from the plugin's Start, after every plugin has loaded. Patches only mods with remaps.</summary>
    internal static void Initialize(ConfigFile config, Harmony harmony)
    {
        _harmony = harmony;
        // One hidden entry for all mods ("guid|F8=F9, K=L; guid2|..."). Remaps are made in Keymaster's list, not here.
        _store = config.Bind(Section, "Remaps", string.Empty, new ConfigDescription(
            "Hardcoded keys changed in Keymaster. Change or reset them in Keymaster's All bindings list.",
            null, new ConfigurationManagerAttributes { Browsable = false }));
        var saved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string block in _store.Value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int bar = block.IndexOf('|');
            if (bar > 0)
            {
                saved[block.Substring(0, bar).Trim()] = block.Substring(bar + 1);
            }
        }

        foreach (PluginInfo info in Chainloader.PluginInfos.Values.OrderBy(i => i.Metadata.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (info.Instance == null || info.Metadata.GUID == VisualControls.PluginGuid)
            {
                continue;
            }

            var state = new ModState { Index = Mods.Count, Plugin = info };
            Mods.Add(state);
            ByAssembly[info.Instance.GetType().Assembly] = state;
            if (saved.TryGetValue(info.Metadata.GUID, out string? text))
            {
                LoadMap(state, text);
            }
            if (state.Map.Count > 0)
            {
                EnsurePatched(state);
            }
        }

        ScanAll();
    }

    /// <summary>
    /// Finds which methods of each mod check keys directly, on a background thread started once all mods are loaded.
    /// Cecil only reads the DLL files, so this never touches the game and opening the page never waits for it:
    /// a mod whose scan hasn't finished just isn't listed yet.
    /// </summary>
    internal static void ScanAll()
    {
        if (_scanned)
        {
            return;
        }

        _scanned = true;
        ModState[] mods = Mods.ToArray();
        var thread = new System.Threading.Thread(() =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (ModState state in mods)
            {
                try
                {
                    Scan(state);
                }
                catch (Exception exception)
                {
                    VisualControls.Log.LogWarning($"Key interception: scanning {state.Name} failed ({exception.Message}).");
                }
            }

            VisualControls.Log.LogInfo($"Hardcoded key scan: {mods.Length} mods in {timer.ElapsedMilliseconds} ms (background).");
        })
        {
            IsBackground = true,
            Name = "Keymaster key scan",
            Priority = System.Threading.ThreadPriority.BelowNormal
        };
        thread.Start();
    }

    internal static void SetRemap(ModState state, KeyCode original, KeyboardShortcut? target)
    {
        if (target == null || (target.Value.MainKey == original && !target.Value.Modifiers.Any()))
        {
            state.Map.Remove(original);
        }
        else
        {
            state.Map[original] = target.Value;
        }

        if (_store != null)
        {
            _store.Value = string.Join("; ", Mods.Where(mod => mod.Map.Count > 0).Select(mod =>
                mod.Guid + "|" + string.Join(", ", mod.Map.Select(pair => $"{pair.Key}={Serialize(pair.Value)}"))));
            _store.ConfigFile.Save();
        }
        if (state.Map.Count > 0)
        {
            EnsurePatched(state);
        }
    }

    private static void EnsurePatched(ModState state)
    {
        if (state.Patched || state.FailReason.Length > 0 || _harmony == null)
        {
            return;
        }

        Scan(state);
        ResolveKeyMethods(state);
        if (state.KeyMethods == null || state.KeyMethods.Count == 0)
        {
            state.FailReason = "no direct key checks found (it may use its own input system)";
            VisualControls.Log.LogWarning($"Key interception: {state.Name} can't be remapped: {state.FailReason}.");
            return;
        }

        var transpiler = new HarmonyMethod(AccessTools.Method(typeof(KeyInterception), nameof(Transpiler)));
        var done = new List<MethodBase>();
        try
        {
            foreach (MethodBase method in state.KeyMethods)
            {
                _harmony.Patch(method, transpiler: transpiler);
                done.Add(method);
            }

            state.Patched = true;
            VisualControls.Log.LogInfo($"Key interception on for {state.Name}: {done.Count} method(s), {state.Map.Count} remap(s).");
        }
        catch (Exception exception)
        {
            foreach (MethodBase method in done)
            {
                try
                {
                    _harmony.Unpatch(method, transpiler.method);
                }
                catch (Exception)
                {
                    // Best effort; the mod is marked failed either way.
                }
            }

            state.FailReason = "patching failed, original keys kept";
            VisualControls.Log.LogWarning($"Key interception: {state.Name} can't be remapped ({exception.Message}). Its original keys are kept.");
        }
    }

    private static void Scan(ModState state)
    {
        // The background scan and a remap on the main thread can reach the same mod; one scans, the other waits.
        lock (state)
        {
            ScanLocked(state);
            state.Scanned = true;
        }
    }

    private static void ScanLocked(ModState state)
    {
        if (state.KeyMethods != null)
        {
            return;
        }

        state.KeyMethods = new List<MethodBase>();
        state.KeyMethodTokens = new List<int>();
        string path = state.Plugin.Location;
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
        {
            return;
        }

        // Read the mod's DLL file with Mono.Cecil instead of reflecting over its loaded methods. Asking Mono about
        // every method of a loaded mod (ContainsGenericParameters, GetMethodBody) crashed the whole game once with an
        // access violation that no try/catch can stop. Cecil only reads bytes, so a strange method can't take the game down.
        try
        {
            using var definition = Mono.Cecil.AssemblyDefinition.ReadAssembly(path, new Mono.Cecil.ReaderParameters
            {
                ReadingMode = Mono.Cecil.ReadingMode.Deferred,
                ReadSymbols = false,
                InMemory = true
            });

            lock (AvailableAssemblies)
            {
                if (AvailableAssemblies.Count == 0)
                {
                    foreach (Assembly loadedAssembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        AvailableAssemblies[loadedAssembly.GetName().Name] = true;
                    }
                }
            }

            Dictionary<string, bool> loaded = AvailableAssemblies;
            foreach (Mono.Cecil.TypeDefinition type in definition.MainModule.GetTypes())
            {
                if (type.HasGenericParameters)
                {
                    continue;
                }

                foreach (Mono.Cecil.MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody || method.HasGenericParameters)
                    {
                        continue;
                    }

                    try
                    {
                        var keys = new SortedDictionary<KeyCode, string>();
                        // A method that names a type from a mod that isn't installed can't be loaded; asking Mono about
                        // it (Harmony does, when patching) can crash the game. Such methods are left alone and not listed.
                        if (ScanBody(method, keys, type.Name) && OnlyLoadedAssemblies(method, loaded))
                        {
                            state.KeyMethodTokens.Add(method.MetadataToken.ToInt32());
                            foreach (KeyValuePair<KeyCode, string> pair in keys)
                            {
                                state.HardcodedKeys[pair.Key] = pair.Value;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Unreadable bodies are skipped; that method keeps its original keys.
                    }
                }
            }
        }
        catch (Exception exception)
        {
            VisualControls.Log.LogWarning($"Key interception: couldn't read {state.Name}'s DLL ({exception.Message}). Its keys aren't listed.");
        }
    }

    /// <summary>Turns the scanned method tokens into methods Harmony can patch. Runs only for a mod that gets a remap.</summary>
    private static void ResolveKeyMethods(ModState state)
    {
        if (state.KeyMethods == null || state.KeyMethodTokens == null || state.KeyMethods.Count > 0)
        {
            return;
        }

        Module module = state.Plugin.Instance.GetType().Assembly.ManifestModule;
        foreach (int token in state.KeyMethodTokens)
        {
            try
            {
                if (module.ResolveMethod(token) is MethodBase method)
                {
                    state.KeyMethods.Add(method);
                }
            }
            catch (Exception)
            {
                // Skipped; that method keeps its original keys.
            }
        }
    }

    /// <summary>True when the method's signature, locals and everything its body refers to come from loaded assemblies.</summary>
    private static bool OnlyLoadedAssemblies(Mono.Cecil.MethodDefinition method, Dictionary<string, bool> loaded)
    {
        if (!TypeLoaded(method.ReturnType, loaded) || method.Parameters.Any(parameter => !TypeLoaded(parameter.ParameterType, loaded)) ||
            method.Body.Variables.Any(variable => !TypeLoaded(variable.VariableType, loaded)))
        {
            return false;
        }

        foreach (Mono.Cecil.Cil.Instruction instruction in method.Body.Instructions)
        {
            switch (instruction.Operand)
            {
                case Mono.Cecil.MethodReference called:
                    if (!TypeLoaded(called.DeclaringType, loaded) || !TypeLoaded(called.ReturnType, loaded) ||
                        called.Parameters.Any(parameter => !TypeLoaded(parameter.ParameterType, loaded)))
                    {
                        return false;
                    }

                    break;
                case Mono.Cecil.FieldReference field:
                    if (!TypeLoaded(field.DeclaringType, loaded) || !TypeLoaded(field.FieldType, loaded))
                    {
                        return false;
                    }

                    break;
                case Mono.Cecil.TypeReference typeOperand:
                    if (!TypeLoaded(typeOperand, loaded))
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    private static bool TypeLoaded(Mono.Cecil.TypeReference? type, Dictionary<string, bool> loaded)
    {
        while (type is Mono.Cecil.TypeSpecification specification)
        {
            if (type is Mono.Cecil.GenericInstanceType generic && generic.GenericArguments.Any(argument => !TypeLoaded(argument, loaded)))
            {
                return false;
            }

            type = specification.ElementType;
        }

        if (type == null || type is Mono.Cecil.GenericParameter)
        {
            return true;
        }

        // Types defined in the mod itself have its module as their scope; others name the assembly they live in.
        return type.Scope is not Mono.Cecil.AssemblyNameReference reference || AssemblyAvailable(reference.Name, loaded);
    }

    /// <summary>
    /// Mono loads referenced assemblies lazily, so "not loaded yet" isn't "missing" (netstandard, Unity modules...).
    /// Try to load the name once; only a failed load counts as missing. Results are remembered.
    /// </summary>
    private static bool AssemblyAvailable(string name, Dictionary<string, bool> known)
    {
        lock (known)
        {
            if (known.TryGetValue(name, out bool available))
            {
                return available;
            }

            try
            {
                available = Assembly.Load(new AssemblyName(name)) != null;
            }
            catch (Exception)
            {
                available = false;
            }

            known[name] = available;
            return available;
        }
    }

    private static bool ScanBody(Mono.Cecil.MethodDefinition method, SortedDictionary<KeyCode, string> keys, string typeName)
    {
        bool found = false;
        foreach (Mono.Cecil.Cil.Instruction instruction in method.Body.Instructions)
        {
            if ((instruction.OpCode.Code != Mono.Cecil.Cil.Code.Call && instruction.OpCode.Code != Mono.Cecil.Cil.Code.Callvirt) ||
                instruction.Operand is not Mono.Cecil.MethodReference called)
            {
                continue;
            }

            string declaring = called.DeclaringType?.FullName ?? string.Empty;
            bool inputCall = declaring == "UnityEngine.Input" &&
                             (called.Name == nameof(Input.GetKey) || called.Name == nameof(Input.GetKeyDown) || called.Name == nameof(Input.GetKeyUp)) &&
                             called.Parameters.Count == 1 &&
                             called.Parameters[0].ParameterType.FullName == "UnityEngine.KeyCode";
            bool shortcutCall = declaring == "BepInEx.Configuration.KeyboardShortcut" &&
                                (called.Name == nameof(KeyboardShortcut.IsDown) || called.Name == nameof(KeyboardShortcut.IsPressed) ||
                                 called.Name == nameof(KeyboardShortcut.IsUp)) &&
                                called.Parameters.Count == 0;
            if (!inputCall && !shortcutCall)
            {
                continue;
            }

            found = true;
            if (inputCall)
            {
                int key = ConstantBefore(instruction.Previous);
                if (key > 0 && Enum.IsDefined(typeof(KeyCode), key))
                {
                    keys[(KeyCode)key] = $"{typeName}.{method.Name}";
                }
            }
        }

        return found;
    }

    /// <summary>The int pushed right before a call (ldc.i4.N, ldc.i4.s, ldc.i4), or -1.</summary>
    private static int ConstantBefore(Mono.Cecil.Cil.Instruction? previous)
    {
        if (previous == null)
        {
            return -1;
        }

        switch (previous.OpCode.Code)
        {
            case Mono.Cecil.Cil.Code.Ldc_I4:
                return (int)previous.Operand;
            case Mono.Cecil.Cil.Code.Ldc_I4_S:
                return (sbyte)previous.Operand;
            case Mono.Cecil.Cil.Code.Ldc_I4_0: return 0;
            case Mono.Cecil.Cil.Code.Ldc_I4_1: return 1;
            case Mono.Cecil.Cil.Code.Ldc_I4_2: return 2;
            case Mono.Cecil.Cil.Code.Ldc_I4_3: return 3;
            case Mono.Cecil.Cil.Code.Ldc_I4_4: return 4;
            case Mono.Cecil.Cil.Code.Ldc_I4_5: return 5;
            case Mono.Cecil.Cil.Code.Ldc_I4_6: return 6;
            case Mono.Cecil.Cil.Code.Ldc_I4_7: return 7;
            case Mono.Cecil.Cil.Code.Ldc_I4_8: return 8;
            default: return -1;
        }
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        if (!ByAssembly.TryGetValue(original.DeclaringType!.Assembly, out ModState? state))
        {
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
            }

            yield break;
        }

        foreach (CodeInstruction instruction in instructions)
        {
            if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                instruction.operand is MethodInfo called && Replacements.TryGetValue(called, out MethodInfo? replacement))
            {
                // The mod index goes on the stack after the original argument; labels and blocks move to it
                // so a branch that targeted the call still sees the same stack.
                var index = new CodeInstruction(OpCodes.Ldc_I4, state.Index);
                index.labels.AddRange(instruction.labels);
                index.blocks.AddRange(instruction.blocks);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                yield return index;
                yield return new CodeInstruction(OpCodes.Call, replacement);
                continue;
            }

            yield return instruction;
        }
    }

    // Replacement call sites. Fast path: no remap for this key -> the original Unity call.
    public static bool GetKey(KeyCode key, int mod) =>
        Mods[mod].Map.TryGetValue(key, out KeyboardShortcut target) ? Held(target) && Input.GetKey(target.MainKey) : Input.GetKey(key);

    public static bool GetKeyDown(KeyCode key, int mod) =>
        Mods[mod].Map.TryGetValue(key, out KeyboardShortcut target) ? Held(target) && Input.GetKeyDown(target.MainKey) : Input.GetKeyDown(key);

    public static bool GetKeyUp(KeyCode key, int mod) =>
        Mods[mod].Map.TryGetValue(key, out KeyboardShortcut target) ? Held(target) && Input.GetKeyUp(target.MainKey) : Input.GetKeyUp(key);

    public static bool IsDown(ref KeyboardShortcut shortcut, int mod) => Remapped(ref shortcut, mod).IsDown();

    public static bool IsPressed(ref KeyboardShortcut shortcut, int mod) => Remapped(ref shortcut, mod).IsPressed();

    public static bool IsUp(ref KeyboardShortcut shortcut, int mod) => Remapped(ref shortcut, mod).IsUp();

    /// <summary>A cached shortcut is remapped only when it is a plain key that has a remap.</summary>
    private static KeyboardShortcut Remapped(ref KeyboardShortcut shortcut, int mod)
    {
        Dictionary<KeyCode, KeyboardShortcut> map = Mods[mod].Map;
        return map.Count > 0 && map.TryGetValue(shortcut.MainKey, out KeyboardShortcut target) && !shortcut.Modifiers.Any()
            ? target
            : shortcut;
    }

    private static bool Held(KeyboardShortcut target)
    {
        foreach (KeyCode modifier in target.Modifiers)
        {
            if (!Input.GetKey(modifier))
            {
                return false;
            }
        }

        return true;
    }

    private static void LoadMap(ModState state, string text)
    {
        state.Map.Clear();
        foreach (string pair in text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] sides = pair.Split('=');
            if (sides.Length == 2 &&
                BepInExBindingProvider.TryParseKeyString(sides[0].Trim(), out KeyboardShortcut from) && !from.Modifiers.Any() &&
                BepInExBindingProvider.TryParseKeyString(sides[1].Trim(), out KeyboardShortcut to))
            {
                state.Map[from.MainKey] = to;
            }
            else
            {
                VisualControls.Log.LogWarning($"Key interception: ignored \"{pair.Trim()}\" for {state.Name}. Use OldKey=NewKey, e.g. F8=F9.");
            }
        }
    }

    private static string Serialize(KeyboardShortcut shortcut) =>
        string.Join("+", shortcut.Modifiers.Concat(new[] { shortcut.MainKey }).Select(k => k.ToString()));
}
