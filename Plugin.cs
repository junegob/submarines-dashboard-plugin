using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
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
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly IngestClient _ingestClient;
    private readonly ICharacterIdentityProvider _identityProvider;
    private readonly CachingSubmarineStateReader _reader;
    private readonly ReportCoordinator _coordinator;
    private readonly WindowSystem _windowSystem = new("SubmarinesDashboard");
    private readonly ConfigWindow _configWindow;
    private readonly MainWindow _mainWindow;
    private readonly CancellationTokenSource _disposeCts = new();

    private DateTime _nextWorkshopCheck = DateTime.MinValue;
    private string? _lastWorkshopSignature;
    private bool _workshopUnavailable;
    private int _extraChecks;
    private string? _lastSentSignature;
    private int _reportInFlight;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        ICommandManager commandManager,
        IPlayerState playerState,
        IChatGui chatGui,
        IDataManager dataManager,
        IFramework framework,
        IAddonLifecycle addonLifecycle,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _clientState = clientState;
        _commandManager = commandManager;
        _chatGui = chatGui;
        _framework = framework;
        _log = log;
        _addonLifecycle = addonLifecycle;

        _configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        // Persist defaults on first load so the config file exists and can be edited.
        // The default allowlist is empty, so every character starts opted out.
        pluginInterface.SavePluginConfig(_configuration);

        _ingestClient = new IngestClient(log: message => _log.Debug(message));
        _identityProvider = new DalamudCharacterIdentityProvider(playerState);
        _reader = new CachingSubmarineStateReader(new GameSubmarineStateReader(playerState, dataManager, log));

        _coordinator = new ReportCoordinator(
            CurrentSettings,
            _identityProvider,
            _reader,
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
        _clientState.Logout += OnLogout;
        framework.Update += OnFrameworkUpdate;
        _addonLifecycle.RegisterListener(AddonEvent.PostOpen, OnAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PostClose, OnAddonEvent);
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
        _clientState.Logout -= OnLogout;
        _framework?.Update -= OnFrameworkUpdate;
        _addonLifecycle.UnregisterListener(AddonEvent.PostOpen, OnAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PostClose, OnAddonEvent);
        _commandManager.RemoveHandler(CommandName);
        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi -= _configWindow.Toggle;
        _pluginInterface.UiBuilder.OpenMainUi -= _mainWindow.Toggle;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _ingestClient.Dispose();
    }

    private IFramework? _framework;

    /// <summary>
    /// The workshop uses the generic SelectString menu for the voyage control panel and the
    /// submersible list, so closing it is the moment a dispatch has just been committed.
    /// Rather than reading during teardown, bring the next state check forward to the next
    /// frame: the client is alive and the data is valid.
    /// </summary>
    private void OnAddonEvent(AddonEvent type, AddonArgs args)
    {
        if (type is not (AddonEvent.PostOpen or AddonEvent.PostClose))
        {
            return;
        }

        if (!IsWorkshopAddon(args.AddonName))
        {
            return;
        }

        // A dispatch is acknowledged by the server after the menu closes, so checking on
        // the next frame can read the pre-dispatch state. Schedule a short burst instead:
        // the first check lands after the round trip, the others cover a slower one.
        _log.Debug($"Workshop menu {type} ({args.AddonName}); scheduling fleet checks.");
        _extraChecks = 2;
        _nextWorkshopCheck = DateTime.UtcNow.AddSeconds(1);
    }

    private static bool IsWorkshopAddon(string? name) =>
        name is "SelectString" or "AirShipExploration" or "AirShipExplorationResult";

    private void OnLogin()
    {
        _lastWorkshopSignature = null;
        _workshopUnavailable = false;
        _ = ReportOutcomeAsync("login");
    }

    /// <summary>
    /// Sends the last snapshot that was actually readable, if it differs from what the
    /// server already has. The workshop pointer is usually gone by now, so this is the
    /// only chance to report a dispatch made within the last poll interval.
    /// </summary>
    /// <summary>
    /// Sends the cached snapshot when it differs from what the server already has.
    /// No game read happens here on purpose: during teardown the workshop structures may
    /// already be freed, so the cache is the only safe source.
    /// </summary>
    private void OnLogout(int type, int code)
    {
        _lastWorkshopSignature = null;
        _workshopUnavailable = false;

        var cached = _reader.Cached;
        if (cached is null)
        {
            _log.Debug("Logout: no snapshot was ever readable; nothing to send.");
            return;
        }

        var signature = BuildSignature(cached.Snapshot);
        if (string.Equals(signature, _lastSentSignature, StringComparison.Ordinal))
        {
            _log.Debug("Logout: the fleet state was already reported; nothing to send.");
            return;
        }

        _ = SendCachedOnLogoutAsync(cached, signature);
    }
    private async Task SendCachedOnLogoutAsync(
        CachingSubmarineStateReader.CachedSnapshot cached,
        string signature)
    {
        try
        {
            var outcome = await _coordinator
                .ReportCachedAsync("logout", cached.Key, cached.Snapshot, _disposeCts.Token)
                .ConfigureAwait(false);

            if (outcome.Status == ReportStatus.Sent)
            {
                _lastSentSignature = signature;
                _log.Information("Logout report sent from the last readable snapshot.");
            }
            else
            {
                _log.Debug($"Logout report skipped: {outcome.Message}");
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Logout report failed.");
        }
    }

    /// <summary>
    /// Watches the workshop state and reports whenever it changes — which is what
    /// "dispatch submarines" looks like from the client's point of view: the slot's
    /// departure and return timestamps, sectors and stock all move at once.
    /// Polling is throttled to the configured interval and never blocks the game thread.
    /// </summary>
    private void OnFrameworkUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        if (now < _nextWorkshopCheck)
        {
            return;
        }

        var settings = CurrentSettings();

        // A menu-triggered burst runs at +1 s, +3 s and +5 s, then falls back to the
        // normal interval.
        _nextWorkshopCheck = now.AddSeconds(_extraChecks > 0 ? 2 : settings.EffectiveWatcherIntervalSeconds);
        if (_extraChecks > 0)
        {
            _extraChecks--;
        }

        if (!settings.AutoReportOnChange || !settings.HasBackendConfiguration)
        {
            return;
        }

        if (Volatile.Read(ref _reportInFlight) != 0)
        {
            return;
        }

        var identity = _identityProvider.GetCurrentCharacter();
        if (identity is null || !settings.IsAllowed(identity.Key))
        {
            return;
        }

        CharacterWorkshopSnapshot? snapshot;
        try
        {
            snapshot = _reader.Read(identity.Key);
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Workshop poll failed.");
            return;
        }

        if (snapshot is null)
        {
            _workshopUnavailable = true;
            _log.Debug("[check] workshop state unavailable");
            return;
        }

        // The workshop only loads once the client has seen it. When it becomes readable
        // again (login, zone change, reopening the interface) report even if the fleet
        // is unchanged, because the previous send may have failed while it was null.
        if (_workshopUnavailable)
        {
            _workshopUnavailable = false;
            _lastWorkshopSignature = null;
        }

        var signature = BuildSignature(snapshot);
        if (string.Equals(signature, _lastWorkshopSignature, StringComparison.Ordinal))
        {
            _log.Debug("[check] state unchanged");
            return;
        }

        _lastWorkshopSignature = signature;
        _log.Debug("[check] state changed; sending a report");
        _ = ReportOnChangeAsync();
    }

    private static string BuildSignature(CharacterWorkshopSnapshot snapshot)
    {
        var builder = new StringBuilder(256);
        builder.Append(snapshot.CeruleumTanks).Append(':').Append(snapshot.RepairKits).Append('|');

        foreach (var submarine in snapshot.Submarines)
        {
            builder
                .Append(submarine.Slot).Append(':')
                .Append(submarine.Name).Append(':')
                .Append(submarine.Rank).Append(':')
                .Append(submarine.DepartedAt?.ToUnixTimeSeconds()).Append(':')
                .Append(submarine.ReturnAt?.ToUnixTimeSeconds()).Append(':');

            if (submarine.Sectors is not null)
            {
                builder.Append(string.Join(',', submarine.Sectors));
            }

            builder.Append('|');
        }

        return builder.ToString();
    }

    private async Task ReportOnChangeAsync()
    {
        if (Interlocked.Exchange(ref _reportInFlight, 1) == 1)
        {
            return;
        }

        try
        {
            var outcome = await RunReportAsync("change").ConfigureAwait(false);
            if (outcome is not null && outcome.Status == ReportStatus.Sent)
            {
                _lastSentSignature = _lastWorkshopSignature;
            }
            else
            {
                // Forget the fingerprint so the next poll retries instead of waiting
                // for the fleet to change again after a transient failure.
                _lastWorkshopSignature = null;

                if (outcome is not null)
                {
                    _log.Debug($"Automatic report (change): {outcome.Message}");
                }
            }
        }
        finally
        {
            Volatile.Write(ref _reportInFlight, 0);
        }
    }

    private async Task ReportOutcomeAsync(string trigger)
    {
        var outcome = await RunReportAsync(trigger).ConfigureAwait(false);

        if (outcome is not null && outcome.Status == ReportStatus.Sent)
        {
            var cached = _reader.Cached;
            _lastSentSignature = cached is null ? null : BuildSignature(cached.Snapshot);
            return;
        }

        if (outcome is not null)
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
            _chatGui.Print(ChatPrefix + "Backend URL or token is missing. Open " + CommandName + " config.", CommandName);
        }
    }

    private PluginSettings CurrentSettings()
    {
        // Re-read so a saved config edit is picked up without a full game restart
        // whenever Dalamud returns a fresh instance.
        return _pluginInterface.GetPluginConfig() as Configuration ?? _configuration;
    }
}
















