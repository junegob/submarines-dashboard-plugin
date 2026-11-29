using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SubmarinesDashboard.Windows;

namespace SubmarinesDashboard;

public sealed class Plugin : IDalamudPlugin
{
    public const string CommandName = "/sdispatch";

    private const string ChatPrefix = "[Submarines Dashboard] ";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IClientState _clientState;
    private readonly ICommandManager _commandManager;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;
    private readonly Configuration _configuration;
    private readonly IngestClient _ingestClient;
    private readonly ICharacterIdentityProvider _identityProvider;
    private readonly ReportCoordinator _coordinator;
    private readonly WindowSystem _windowSystem = new("SubmarinesDashboard");
    private readonly ConfigWindow _configWindow;
    private readonly MainWindow _mainWindow;
    private readonly CancellationTokenSource _disposeCts = new();

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        ICommandManager commandManager,
        IPlayerState playerState,
        IChatGui chatGui,
        IDataManager dataManager,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _clientState = clientState;
        _commandManager = commandManager;
        _chatGui = chatGui;
        _log = log;

        _configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        // Persist defaults on first load so the config file exists and can be edited.
        // The default allowlist is empty, so every character starts opted out.
        pluginInterface.SavePluginConfig(_configuration);

        _ingestClient = new IngestClient(log: message => _log.Debug(message));
        _identityProvider = new DalamudCharacterIdentityProvider(playerState);

        _coordinator = new ReportCoordinator(
            CurrentSettings,
            _identityProvider,
            new GameSubmarineStateReader(playerState, dataManager, log),
            _ingestClient,
            message => _log.Information(message),
            message => _log.Warning(message));

        _configWindow = new ConfigWindow(_configuration, pluginInterface, _identityProvider);
        _mainWindow = new MainWindow(
            CurrentSettings,
            () => _identityProvider.GetCurrentCharacter(),
            ReportFromCommandAsync,
            () => _configWindow.Toggle());

        _windowSystem.AddWindow(_configWindow);
        _windowSystem.AddWindow(_mainWindow);

        pluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += _configWindow.Toggle;
        pluginInterface.UiBuilder.OpenMainUi += _mainWindow.Toggle;

        _commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Report the free company submarine fleet now. Use '/sdispatch whoami' to check opt-in status.",
            ShowInHelp = true,
        });

        _clientState.Login += OnLogin;
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
        _commandManager.RemoveHandler(CommandName);
        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi -= _configWindow.Toggle;
        _pluginInterface.UiBuilder.OpenMainUi -= _mainWindow.Toggle;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _ingestClient.Dispose();
    }

    private void OnLogin()
    {
        _ = ReportOutcomeAsync("login");
    }

    private async Task ReportOutcomeAsync(string trigger)
    {
        var outcome = await RunReportAsync(trigger).ConfigureAwait(false);
        if (outcome is not null && outcome.Status != ReportStatus.Sent)
        {
            _log.Debug($"Automatic report ({trigger}): {outcome.Message}");
        }
    }

    private async Task<ReportOutcome?> RunReportAsync(string trigger)
    {
        try
        {
            return await _coordinator.ReportAsync(trigger, _disposeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Report failed unexpectedly.");
            return new ReportOutcome(ReportStatus.Failed, ex.GetType().Name);
        }
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "":
            case "report":
                _ = ReportFromCommandAsync();
                break;
            case "whoami":
                PrintWhoAmI();
                break;
            case "config":
            case "settings":
                _configWindow.Toggle();
                break;
            case "help":
            case "?":
                _chatGui.Print(ChatPrefix + CommandName + " - send a report now.", CommandName);
                _chatGui.Print(ChatPrefix + CommandName + " whoami - show the current character and opt-in status.", CommandName);
                _chatGui.Print(ChatPrefix + CommandName + " config - open the settings window.", CommandName);
                _chatGui.Print(ChatPrefix + CommandName + " help - show this help.", CommandName);
                break;
            default:
                _chatGui.PrintError(ChatPrefix + "Unknown argument. Try " + CommandName + " help.", CommandName);
                break;
        }
    }

    private async Task ReportFromCommandAsync()
    {
        _chatGui.Print(ChatPrefix + "Reporting...", CommandName);

        var outcome = await RunReportAsync("command").ConfigureAwait(false);
        if (outcome is null)
        {
            return;
        }

        switch (outcome.Status)
        {
            case ReportStatus.Sent:
                _chatGui.Print(
                    ChatPrefix + $"Report sent (accepted {outcome.Result?.Accepted}, skipped {outcome.Result?.Skipped}).",
                    CommandName);
                break;
            case ReportStatus.Skipped:
                _chatGui.Print(ChatPrefix + outcome.Message, CommandName);
                break;
            default:
                _chatGui.PrintError(ChatPrefix + outcome.Message, CommandName);
                break;
        }
    }

    private void PrintWhoAmI()
    {
        var identity = _identityProvider.GetCurrentCharacter();
        if (identity is null)
        {
            _chatGui.Print(ChatPrefix + "No character is logged in.", CommandName);
            return;
        }

        var settings = CurrentSettings();
        var allowed = settings.IsAllowed(identity.Key) ? "opted IN" : "opted OUT";
        _chatGui.Print(ChatPrefix + $"Character: {identity.CharacterName} @ {identity.WorldName} (world id {identity.Key.WorldId}) - {allowed}.", CommandName);

        if (!settings.HasBackendConfiguration)
        {
            _chatGui.Print(ChatPrefix + "Backend URL or token is missing. Edit " + _pluginInterface.ConfigFile.Name + " and reload the plugin.", CommandName);
        }
    }

    private PluginSettings CurrentSettings()
    {
        // Re-read so a saved config edit is picked up without a full game restart
        // whenever Dalamud returns a fresh instance.
        return _pluginInterface.GetPluginConfig() as Configuration ?? _configuration;
    }
}


