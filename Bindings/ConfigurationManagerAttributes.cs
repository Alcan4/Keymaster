namespace VisualControls;

/// <summary>
/// Read by name by the BepInEx Configuration Manager. Keymaster's own storage entries are hidden there, since
/// hardcoded keys and controller buttons are changed in Keymaster's list like any other binding.
/// </summary>
internal sealed class ConfigurationManagerAttributes
{
#pragma warning disable CS0414, CS0649
    public bool? Browsable;
#pragma warning restore CS0414, CS0649
}
