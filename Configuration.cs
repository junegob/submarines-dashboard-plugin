using Dalamud.Configuration;

namespace SubmarinesDashboard;

/// <summary>
/// Dalamud-persisted plugin configuration.
/// The allowlist starts empty: characters must be added explicitly to opt in.
/// </summary>
[Serializable]
public sealed class Configuration : PluginSettings, IPluginConfiguration
{
}
