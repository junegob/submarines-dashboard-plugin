using System.Text.Json.Serialization;

namespace SubmarinesDashboard;

/// <summary>
/// Settings shared by the pure reporting layer and the Dalamud plugin.
/// Persisted under <c>pluginConfigs/SubmarinesDashboard.json</c>.
/// </summary>
public class PluginSettings
{
    public int Version { get; set; } = 1;

    /// <summary>
    /// Backend origin, for example <c>https://submarines.example.com</c>.
    /// No other host is ever contacted.
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Bearer token for the ingest endpoint. Never written to logs.</summary>
    public string IngestToken { get; set; } = string.Empty;

    /// <summary>HTTP timeout per attempt, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Report automatically whenever the workshop state changes, which is what
    /// dispatching or collecting submarines looks like to the client.
    /// </summary>
    public bool AutoReportOnChange { get; set; } = true;

    /// <summary>How often the workshop is polled for changes, in seconds.</summary>
    public int WatcherIntervalSeconds { get; set; } = 15;

    /// <summary>
    /// Explicit per-character opt-in allowlist. Empty by default, which means every
    /// character is opted out and no HTTP request is made.
    /// </summary>
    [JsonPropertyName("AllowedCharacters")]
    public List<CharacterKey> AllowedCharacters { get; set; } = new();

    public bool IsAllowed(CharacterKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var allowedCharacters = AllowedCharacters;
        if (allowedCharacters is null)
        {
            return false;
        }

        foreach (var allowed in allowedCharacters)
        {
            if (allowed is not null && allowed.Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    public bool HasBackendConfiguration =>
        !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(IngestToken);

    public int EffectiveTimeoutSeconds => Math.Clamp(TimeoutSeconds, 5, 120);

    public int EffectiveWatcherIntervalSeconds => Math.Clamp(WatcherIntervalSeconds, 5, 120);
}

