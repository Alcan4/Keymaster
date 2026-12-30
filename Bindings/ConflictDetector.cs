using System;
using System.Collections.Generic;
using System.Linq;

namespace VisualControls.Bindings;

internal static class ConflictDetector
{
    /// <summary>
    /// Actions that share an exact input are split into two groups:
    /// same owner (Valheim's own contextual sharing, e.g. Attack and the raw left mouse alias) is neutral "Also used by",
    /// different owners (Valheim vs. a mod, or two mods) is a real conflict worth a warning.
    /// </summary>
    public static void Apply(IReadOnlyCollection<BindingDescriptor> bindings)
    {
        foreach (BindingDescriptor binding in bindings)
        {
            binding.ConflictCount = 0;
            binding.ConflictSummary = string.Empty;
            binding.SharedSummary = string.Empty;
        }

        IEnumerable<IGrouping<string, BindingDescriptor>> groups = bindings
            .Where(binding => !binding.Current.IsEmpty && !binding.IsInternal)
            .GroupBy(binding => binding.Current.Identity, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);

        foreach (IGrouping<string, BindingDescriptor> group in groups)
        {
            BindingDescriptor[] entries = group.ToArray();
            foreach (BindingDescriptor binding in entries)
            {
                BindingDescriptor[] others = entries.Where(other => !ReferenceEquals(other, binding)).ToArray();
                // Same key in different known contexts (e.g. build mode vs map) is not a clash.
                BindingDescriptor[] crossOwner = others
                    .Where(other => !string.Equals(other.SourceId, binding.SourceId, StringComparison.Ordinal) &&
                                    SameContext(other, binding))
                    .ToArray();
                BindingDescriptor[] sameOwner = others.Except(crossOwner).ToArray();

                binding.ConflictCount = crossOwner.Length;
                binding.ConflictSummary = string.Join(", ", crossOwner.Select(other => $"{other.DisplayName} ({other.SourceName})"));
                binding.SharedSummary = string.Join(", ", sameOwner.Select(other => other.DisplayName));
            }
        }
    }

    private static bool SameContext(BindingDescriptor left, BindingDescriptor right) =>
        left.Context == "any" || right.Context == "any" ||
        string.Equals(left.Context, right.Context, StringComparison.OrdinalIgnoreCase);
}
