using System;
using System.Collections.Generic;

namespace VisualControls.Bindings;

internal sealed class BindingRegistry
{
    private readonly ZInputBindingProvider _zInputProvider = new();
    private readonly BepInExBindingProvider _bepInExProvider = new();
    private readonly List<BindingDescriptor> _bindings = new();

    public IReadOnlyList<BindingDescriptor> Bindings => _bindings;

    public void Refresh(IReadOnlyDictionary<string, string>? nativeLabels = null, bool includeHardcoded = true)
    {
        _bindings.Clear();

        _bindings.AddRange(_zInputProvider.Discover());
        _bindings.AddRange(_bepInExProvider.Discover());
        if (includeHardcoded)
        {
            _bindings.AddRange(Interception.HardcodedKeyProvider.Discover());
        }

        BindingPresentation.Apply(_bindings, nativeLabels ?? new Dictionary<string, string>());
        _bindings.Sort(CompareBindings);

        ConflictDetector.Apply(_bindings);
    }

    private static int CompareBindings(BindingDescriptor left, BindingDescriptor right)
    {
        int source = string.Compare(left.SourceName, right.SourceName, StringComparison.OrdinalIgnoreCase);
        if (source != 0)
        {
            return source;
        }

        int category = string.Compare(left.Category, right.Category, StringComparison.OrdinalIgnoreCase);
        return category != 0
            ? category
            : string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
    }
}
