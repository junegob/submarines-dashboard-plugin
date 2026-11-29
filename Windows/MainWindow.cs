using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace SubmarinesDashboard.Windows;

/// <summary>
/// Status window. Registering it through UiBuilder.OpenMainUi satisfies Dalamud's
/// plugin validation ("does not register a main UI callback").
/// </summary>
public sealed class MainWindow : Window
{
    private readonly Func<PluginSettings> _settings;
    private readonly Func<CharacterIdentity?> _currentCharacter;
    private readonly Func<Task> _report;
    private readonly Action _openConfig;

    private string _lastOutcome = "No report sent yet.";
    private bool _reporting;

    public MainWindow(
        Func<PluginSettings> settings,
        Func<CharacterIdentity?> currentCharacter,
        Func<Task> report,
        Action openConfig)
        : base("Submarines Dashboard###submarines-main")
    {
        _settings = settings;
        _currentCharacter = currentCharacter;
        _report = report;
        _openConfig = openConfig;

        Size = new Vector2(420, 240);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var settings = _settings();
        var character = _currentCharacter();

        ImGui.TextUnformatted("Backend: " + (settings.HasBackendConfiguration ? "configured" : "missing URL or token"));

        if (character is null)
        {
            ImGui.TextDisabled("No character logged in.");
        }
        else
        {
            var state = settings.IsAllowed(character.Key) ? "opted in" : "opted out";
            ImGui.TextUnformatted($"Character: {character.CharacterName} @ {character.WorldName} ({state})");
        }

        ImGui.Separator();

        var canReport = character is not null && settings.HasBackendConfiguration;
        if (!canReport)
        {
            ImGui.BeginDisabled();
        }

        if (ImGui.Button(_reporting ? "Reporting..." : "Report now") && !_reporting)
        {
            _reporting = true;
            _ = RunReportAsync();
        }

        if (!canReport)
        {
            ImGui.EndDisabled();
        }

        ImGui.SameLine();
        if (ImGui.Button("Settings"))
        {
            _openConfig();
        }

        ImGui.Separator();
        ImGui.TextWrapped(_lastOutcome);
        ImGui.TextDisabled("The report runs on login and on /sdispatch.");
    }

    private async Task RunReportAsync()
    {
        try
        {
            await _report().ConfigureAwait(false);
            _lastOutcome = "Report finished. See chat for the result.";
        }
        catch (Exception ex)
        {
            _lastOutcome = "Report failed: " + ex.GetType().Name;
        }
        finally
        {
            _reporting = false;
        }
    }
}

