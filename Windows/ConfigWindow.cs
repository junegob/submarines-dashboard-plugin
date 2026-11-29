using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace SubmarinesDashboard.Windows;

/// <summary>
/// Settings editor. Registering it through UiBuilder.OpenConfigUi also satisfies
/// Dalamud's plugin validation ("does not register a config UI callback").
/// </summary>
public sealed class ConfigWindow : Window
{
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICharacterIdentityProvider _identityProvider;

    private string _baseUrl;
    private string _ingestToken;
    private int _timeoutSeconds;
    private bool _autoReportOnChange;
    private int _watcherIntervalSeconds;
    private string _status = string.Empty;

    public ConfigWindow(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        ICharacterIdentityProvider identityProvider)
        : base("Submarines Dashboard - Settings###submarines-config")
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _identityProvider = identityProvider;

        Size = new Vector2(580, 400);
        SizeCondition = ImGuiCond.FirstUseEver;

        _baseUrl = configuration.BaseUrl;
        _ingestToken = configuration.IngestToken;
        _timeoutSeconds = configuration.EffectiveTimeoutSeconds;
        _autoReportOnChange = configuration.AutoReportOnChange;
        _watcherIntervalSeconds = configuration.EffectiveWatcherIntervalSeconds;
    }

    public override void Draw()
    {
        ImGui.TextUnformatted("Backend");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##baseurl", "https://junegob.eu/submarines", ref _baseUrl, 300);

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ingesttoken", "ingest token", ref _ingestToken, 300, ImGuiInputTextFlags.Password);

        ImGui.SetNextItemWidth(120);
        ImGui.SliderInt("Timeout (s)", ref _timeoutSeconds, 5, 120);

        ImGui.Checkbox("Report when the fleet changes", ref _autoReportOnChange);
        ImGui.SetNextItemWidth(120);
        ImGui.SliderInt("Poll interval (s)", ref _watcherIntervalSeconds, 5, 120);

        ImGui.Separator();
        ImGui.TextUnformatted("Allowed characters (opt-in)");

        if (_configuration.AllowedCharacters.Count == 0)
        {
            ImGui.TextDisabled("None. Reporting is off for every character.");
        }

        for (var index = 0; index < _configuration.AllowedCharacters.Count; index++)
        {
            var allowed = _configuration.AllowedCharacters[index];
            ImGui.TextUnformatted($"{allowed.Name} @ world {allowed.WorldId}");
            ImGui.SameLine();

            if (ImGui.Button($"Remove##{index}"))
            {
                _configuration.AllowedCharacters.RemoveAt(index);
                _status = "Removed. Save to persist.";
                index--;
            }
        }

        var current = _identityProvider.GetCurrentCharacter();
        if (current is null)
        {
            ImGui.TextDisabled("No character logged in; cannot add one.");
        }
        else if (!_configuration.IsAllowed(current.Key))
        {
            if (ImGui.Button($"Add {current.CharacterName} @ {current.WorldName}"))
            {
                _configuration.AllowedCharacters.Add(new CharacterKey(current.Key.WorldId, current.Key.Name));
                _status = "Added. Save to persist.";
            }
        }

        ImGui.Separator();
        if (ImGui.Button("Save"))
        {
            _configuration.BaseUrl = _baseUrl.Trim();
            _configuration.IngestToken = _ingestToken.Trim();
            _configuration.TimeoutSeconds = _timeoutSeconds;
            _configuration.AutoReportOnChange = _autoReportOnChange;
            _configuration.WatcherIntervalSeconds = _watcherIntervalSeconds;
            _pluginInterface.SavePluginConfig(_configuration);
            _status = "Saved.";
        }

        ImGui.SameLine();
        if (ImGui.Button("Close"))
        {
            IsOpen = false;
        }

        if (!string.IsNullOrEmpty(_status))
        {
            ImGui.SameLine();
            ImGui.TextDisabled(_status);
        }
    }
}


