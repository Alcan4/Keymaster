using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;

namespace VisualControls.Bindings;

internal static class ConfigLockInspector
{
    private static readonly object CacheLock = new();
    private static readonly Dictionary<Type, Func<object, bool?>> Accessors = new();
    private static readonly string[] ReadOnlyMemberNames =
    {
        "ReadOnly",
        "IsReadOnly",
        "IsAdminOnly"
    };

    public static bool IsLocked(ConfigEntryBase entry, out string reason)
    {
        if (entry.ConfigFile.IsReadOnly)
        {
            reason = "The owning BepInEx config file is read-only.";
            return true;
        }

        object[] tags = entry.Description?.Tags ?? Array.Empty<object>();
        foreach (object tag in tags)
        {
            if (tag == null)
            {
                continue;
            }

            Func<object, bool?> accessor = GetAccessor(tag.GetType());
            if (accessor(tag) == true)
            {
                reason = $"The owning mod marked this setting read-only ({tag.GetType().FullName}).";
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    private static Func<object, bool?> GetAccessor(Type type)
    {
        lock (CacheLock)
        {
            if (!Accessors.TryGetValue(type, out Func<object, bool?>? accessor))
            {
                accessor = BuildAccessor(type);
                Accessors.Add(type, accessor);
            }

            return accessor;
        }
    }

    private static Func<object, bool?> BuildAccessor(Type type)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (string name in ReadOnlyMemberNames)
        {
            FieldInfo? field = type.GetField(name, Flags);
            if (field != null && (field.FieldType == typeof(bool) || field.FieldType == typeof(bool?)))
            {
                return value => ToNullableBool(field.GetValue(value));
            }

            PropertyInfo? property = type.GetProperty(name, Flags);
            if (property?.CanRead == true &&
                (property.PropertyType == typeof(bool) || property.PropertyType == typeof(bool?)))
            {
                return value => ToNullableBool(property.GetValue(value, null));
            }
        }

        return _ => null;
    }

    private static bool? ToNullableBool(object? value)
    {
        return value as bool?;
    }
}
