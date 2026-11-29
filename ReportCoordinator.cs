namespace SubmarinesDashboard;

public enum ReportStatus
{
    Sent,
    Skipped,
    Failed,
}

public sealed record ReportOutcome(ReportStatus Status, string Message, IngestSendResult? Result = null);

/// <summary>
/// Orchestrates one report: opt-in check, state read, payload build, send.
/// Holds no payload or character state between calls.
/// </summary>
public sealed class ReportCoordinator
{
    private readonly Func<PluginSettings> _settings;
    private readonly ICharacterIdentityProvider _identityProvider;
    private readonly ISubmarineStateReader _stateReader;
    private readonly IIngestTransport _transport;
    private readonly Action<string> _logInformation;
    private readonly Action<string> _logWarning;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ReportCoordinator(
        Func<PluginSettings> settings,
        ICharacterIdentityProvider identityProvider,
        ISubmarineStateReader stateReader,
        IIngestTransport transport,
        Action<string> logInformation,
        Action<string> logWarning)
    {
        _settings = settings;
        _identityProvider = identityProvider;
        _stateReader = stateReader;
        _transport = transport;
        _logInformation = logInformation;
        _logWarning = logWarning;
    }

    /// <summary>Reads the workshop right now and reports it.</summary>
    public Task<ReportOutcome> ReportAsync(string trigger, CancellationToken cancellationToken) =>
        ExecuteAsync(trigger, null, cancellationToken);

    /// <summary>
    /// Reports a snapshot captured earlier, for the logout path where the client is
    /// already tearing down and a fresh read would return null. Authorization is
    /// checked against the cached character key.
    /// </summary>
    public Task<ReportOutcome> ReportCachedAsync(
        string trigger,
        CharacterKey character,
        CharacterWorkshopSnapshot snapshot,
        CancellationToken cancellationToken) =>
        ExecuteAsync(trigger, (character, snapshot), cancellationToken);

    private async Task<ReportOutcome> ExecuteAsync(
        string trigger,
        (CharacterKey Key, CharacterWorkshopSnapshot Snapshot)? cached,
        CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new ReportOutcome(ReportStatus.Skipped, "another report is already running");
        }

        try
        {
            var identity = _identityProvider.GetCurrentCharacter();
            var key = cached?.Key ?? identity?.Key;

            if (key is null)
            {
                return new ReportOutcome(ReportStatus.Skipped, "no character is logged in");
            }

            var settings = _settings();

            if (!settings.IsAllowed(key))
            {
                var message = $"{key.Name} is not on the opt-in allowlist; nothing was sent";
                _logInformation(message);
                return new ReportOutcome(ReportStatus.Skipped, message);
            }

            if (!settings.HasBackendConfiguration)
            {
                var message = "backend URL or ingest token is not configured; nothing was sent";
                _logWarning(message);
                return new ReportOutcome(ReportStatus.Skipped, message);
            }

            var snapshot = cached?.Snapshot ?? _stateReader.Read(key);
            if (snapshot is null || snapshot.Submarines.Count == 0)
            {
                var message = "workshop submarine state is unavailable; nothing was sent";
                _logWarning(message);
                return new ReportOutcome(ReportStatus.Skipped, message);
            }

            var payload = PayloadBuilder.Build(
                PayloadBuilder.NewBatchId(DateTimeOffset.UtcNow),
                DateTimeOffset.UtcNow,
                snapshot);

            // A character switch between read and send must discard a freshly read
            // payload. A cached logout report is exempt: the character leaving is expected.
            if (cached is null)
            {
                var current = _identityProvider.GetCurrentCharacter();
                if (current is null || !current.Key.Equals(key))
                {
                    var message = "character changed while the report was being built; payload discarded";
                    _logWarning(message);
                    return new ReportOutcome(ReportStatus.Skipped, message);
                }
            }

            var result = await _transport.SendAsync(
                new IngestSendRequest(
                    settings.BaseUrl,
                    settings.IngestToken,
                    payload,
                    TimeSpan.FromSeconds(settings.EffectiveTimeoutSeconds)),
                cancellationToken).ConfigureAwait(false);

            if (result.Success)
            {
                _logInformation(
                    $"Report sent ({trigger}): accepted {result.Accepted}, skipped {result.Skipped}, createdFc {result.CreatedFc}.");
                return new ReportOutcome(ReportStatus.Sent, "report sent", result);
            }

            _logWarning($"Report failed ({trigger}): {result.Error}");
            return new ReportOutcome(ReportStatus.Failed, result.Error ?? "report failed", result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ReportOutcome(ReportStatus.Skipped, "report cancelled");
        }
        catch (PayloadValidationException ex)
        {
            _logWarning("Workshop snapshot was rejected before sending: " + ex.Message);
            return new ReportOutcome(ReportStatus.Failed, ex.Message);
        }
        catch (Exception ex)
        {
            _logWarning($"Unexpected report error ({ex.GetType().Name}): {ex.Message}");
            return new ReportOutcome(ReportStatus.Failed, "unexpected error: " + ex.GetType().Name);
        }
        finally
        {
            _gate.Release();
        }
    }
}
