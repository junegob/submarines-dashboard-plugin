using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class ReportCoordinatorTests
{
    private static readonly CharacterIdentity Aether =
        new(new CharacterKey(1, "Aether Sailor"), "Aether Sailor", "Ragnarok");

    private static readonly CharacterIdentity Tide =
        new(new CharacterKey(2, "Tide Watcher"), "Tide Watcher", "Ragnarok");

    private static CharacterWorkshopSnapshot SnapshotFor(CharacterIdentity identity) =>
        new("Crimson Fleet", identity.WorldName, identity.CharacterName, 10, 2,
        [
            new SubmarineSnapshot(1, "Nautilus", 10, null, null, null, null),
        ]);

    private static PluginSettings AllowedSettings(CharacterIdentity identity) => new()
    {
        BaseUrl = "https://backend.test",
        IngestToken = "super-secret-token",
        AllowedCharacters = [identity.Key],
    };

    private static ReportCoordinator CreateCoordinator(
        PluginSettings settings,
        ICharacterIdentityProvider identity,
        ISubmarineStateReader reader,
        FakeTransport transport,
        List<string>? log = null) =>
        new(
            () => settings,
            identity,
            reader,
            transport,
            message => log?.Add(message),
            message => log?.Add(message));

    [Fact]
    public async Task Character_that_is_not_on_the_allowlist_makes_zero_requests()
    {
        var settings = AllowedSettings(Aether);
        var identity = new FakeIdentity(() => Tide);
        var reader = new FakeReader(SnapshotFor(Tide));
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task Default_empty_allowlist_makes_zero_requests()
    {
        var settings = new PluginSettings { BaseUrl = "https://backend.test", IngestToken = "t" };
        var identity = new FakeIdentity(() => Aether);
        var reader = new FakeReader(SnapshotFor(Aether));
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Allowed_character_sends_a_fresh_payload()
    {
        var settings = AllowedSettings(Aether);
        var identity = new FakeIdentity(() => Aether);
        var reader = new FakeReader(SnapshotFor(Aether));
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Sent, outcome.Status);
        var request = Assert.Single(transport.Requests);
        Assert.Equal("Aether Sailor", request.Payload.Fc.Character);
        Assert.Equal("https://backend.test", request.BaseUrl);
        Assert.Equal("super-secret-token", request.Token);
        Assert.Equal(1, reader.Calls);
    }

    [Fact]
    public async Task Stub_reader_produces_no_request()
    {
        var settings = AllowedSettings(Aether);
        var identity = new FakeIdentity(() => Aether);
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, new StubSubmarineStateReader(), transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Payload_is_discarded_if_the_character_changes_before_sending()
    {
        var settings = AllowedSettings(Aether);
        var calls = 0;
        var identity = new FakeIdentity(() => calls++ == 0 ? Aether : Tide);
        var reader = new FakeReader(SnapshotFor(Aether));
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task A_previous_characters_payload_is_never_reused()
    {
        var settings = AllowedSettings(Aether);
        var identity = new FakeIdentity(() => Aether);
        var reader = new FakeReader(SnapshotFor(Aether));
        var transport = new FakeTransport();
        var coordinator = CreateCoordinator(settings, identity, reader, transport);

        var first = await coordinator.ReportAsync("test", CancellationToken.None);

        identity.Current = Tide; // character switched; Tide is not allowed
        settings.AllowedCharacters = [Aether.Key];
        var second = await coordinator.ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Sent, first.Status);
        Assert.Equal(ReportStatus.Skipped, second.Status);
        var request = Assert.Single(transport.Requests);
        Assert.Equal("Aether Sailor", request.Payload.Fc.Character);
    }

    [Fact]
    public async Task Missing_backend_configuration_makes_zero_requests()
    {
        var settings = new PluginSettings { AllowedCharacters = [Aether.Key] };
        var identity = new FakeIdentity(() => Aether);
        var reader = new FakeReader(SnapshotFor(Aether));
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportAsync("test", CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Cached_report_sends_when_no_character_is_logged_in()
    {
        var settings = AllowedSettings(Aether);
        var identity = new FakeIdentity(() => null);
        var reader = new FakeReader(null);
        var transport = new FakeTransport();
        var snapshot = SnapshotFor(Aether);

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportCachedAsync("logout", Aether.Key, snapshot, CancellationToken.None);

        Assert.Equal(ReportStatus.Sent, outcome.Status);
        var request = Assert.Single(transport.Requests);
        Assert.Equal("Aether Sailor", request.Payload.Fc.Character);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task Cached_report_still_respects_the_allowlist()
    {
        var settings = AllowedSettings(Tide);
        var identity = new FakeIdentity(() => null);
        var reader = new FakeReader(null);
        var transport = new FakeTransport();

        var outcome = await CreateCoordinator(settings, identity, reader, transport)
            .ReportCachedAsync("logout", Aether.Key, SnapshotFor(Aether), CancellationToken.None);

        Assert.Equal(ReportStatus.Skipped, outcome.Status);
        Assert.Empty(transport.Requests);
    }

    private sealed class FakeIdentity : ICharacterIdentityProvider
    {
        private readonly Func<CharacterIdentity?> _current;

        public FakeIdentity(Func<CharacterIdentity?> current)
        {
            _current = current;
        }

        public CharacterIdentity? Current { get; set; }

        public CharacterIdentity? GetCurrentCharacter() => Current ?? _current();
    }

    private sealed class FakeReader : ISubmarineStateReader
    {
        private readonly CharacterWorkshopSnapshot? _snapshot;

        public FakeReader(CharacterWorkshopSnapshot? snapshot)
        {
            _snapshot = snapshot;
        }

        public int Calls { get; private set; }

        public CharacterWorkshopSnapshot? Read(CharacterKey character)
        {
            Calls++;
            return _snapshot;
        }
    }

    private sealed class FakeTransport : IIngestTransport
    {
        public List<IngestSendRequest> Requests { get; } = new();

        public IngestSendResult Result { get; set; } = new(true, 1, 200, false, 1, 0, null);

        public Task<IngestSendResult> SendAsync(IngestSendRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Result);
        }
    }
}



