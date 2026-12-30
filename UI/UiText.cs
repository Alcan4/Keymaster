using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace VisualControls.UI;

/// <summary>
/// Button and label text for the panel. Translations live in translations/*.yml (embedded) and players can drop a
/// Keymaster.&lt;Language&gt;.yml next to the plugin to override them. Nothing is read at startup: the table for the
/// game's current language is parsed the first time a string is needed and cached until the language changes.
/// </summary>
internal static class UiText
{
    private static readonly Dictionary<string, string> English = new()
    {
        ["back"] = "Back to vanilla controls",
        ["keyboard"] = "Keyboard",
        ["visual"] = "Visual Controls",
        ["all"] = "All bindings",
        ["search"] = "Search actions, mods or keys",
        ["search_tips"] = "Words match action, mod or key. @mod:name for one mod, @key:F5 for a key, @key:ctrl+k for an exact combo. Combine them with spaces.",
        ["find"] = "Press a key to find",
        ["listening"] = "Listening...",
        ["clashes"] = "Clashes only",
        ["showall"] = "Show all",
        ["showunbound"] = "Show unbound",
        ["hideunbound"] = "Hide unbound",
        ["showinternal"] = "Show internal inputs",
        ["hideinternal"] = "Hide internal inputs",
        ["combos"] = "Combos:",
        ["change"] = "Change",
        ["reset"] = "Reset to default",
        ["legend_outline"] = "Gold outline: selected",
        ["legend_bright"] = "Bright: in use",
        ["legend_dim"] = "Dim: free",
        ["legend_orange"] = "Orange: clash between owners",
        ["resetall"] = "Reset all shown",
        ["undoreset"] = "Undo reset",
        ["resetconfirm"] = "Click again to confirm",
        ["resetask"] = "Reset {0} changed bindings in this list to their defaults? Click again to confirm.",
        ["resetdone"] = "Reset {0} bindings to their defaults. Undo puts them back.",
        ["resetnone"] = "Everything in this list is already at its default.",
        ["undodone"] = "Put back {0} bindings.",
        ["legend_mod"] = "Blue: used by a mod",
        ["hover_free"] = "nothing bound, free to use",
        ["showpad"] = "Show controller",
        ["hidepad"] = "Hide controller",
        ["banner_clashes"] = "Keymaster: {0} key clash(es) between mods. See Settings > Controls, or the log."
    };

    public static string Format(string key, params object[] args) => string.Format(Get(key), args);

    private static string? _loadedLanguage;
    private static Dictionary<string, string> _translated = new();

    public static string Get(string key)
    {
        string language = CurrentLanguage();
        if (language != _loadedLanguage)
        {
            _translated = language == "English" ? new Dictionary<string, string>() : LoadLanguage(language);
            _loadedLanguage = language;
        }

        return _translated.TryGetValue(key, out string? translated) ? translated
            : English.TryGetValue(key, out string? english) ? english
            : key;
    }

    private static string CurrentLanguage()
    {
        try
        {
            return Localization.instance?.GetSelectedLanguage() ?? "English";
        }
        catch (Exception)
        {
            return "English";
        }
    }

    private static Dictionary<string, string> LoadLanguage(string language)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            Assembly assembly = typeof(UiText).Assembly;
            string? resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith("." + language + ".yml", StringComparison.OrdinalIgnoreCase));
            if (resource != null)
            {
                using Stream? stream = assembly.GetManifestResourceStream(resource);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    Parse(reader.ReadToEnd(), table);
                }
            }

            string? folder = Path.GetDirectoryName(assembly.Location);
            string overrideFile = folder == null ? string.Empty : Path.Combine(folder, "Keymaster." + language + ".yml");
            if (overrideFile.Length > 0 && File.Exists(overrideFile))
            {
                Parse(File.ReadAllText(overrideFile, Encoding.UTF8), table);
            }
        }
        catch (Exception exception)
        {
            VisualControls.Log.LogWarning($"Could not load Keymaster translations for {language}: {exception.Message}");
        }

        return table;
    }

    /// <summary>Reads the flat <c>vc_key: "text"</c> lines these files use.</summary>
    private static void Parse(string yaml, Dictionary<string, string> table)
    {
        foreach (string rawLine in yaml.Split('\n'))
        {
            string line = rawLine.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            string key = line.Substring(0, colon).Trim();
            if (key.StartsWith("vc_", StringComparison.Ordinal))
            {
                key = key.Substring(3);
            }

            string value = line.Substring(colon + 1).Trim();
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                value = value.Substring(1, value.Length - 2).Replace("\\\"", "\"");
            }

            if (value.Length > 0)
            {
                table[key] = value;
            }
        }
    }
}
