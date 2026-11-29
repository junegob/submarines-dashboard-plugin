using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class PayloadBuilderTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static CharacterWorkshopSnapshot Snapshot(params SubmarineSnapshot[] submarines) =>
        new("Crimson Fleet", "Ragnarok", "Aether Sailor", 10, 2, submarines);

    private static SubmarineSnapshot Sub(
        int slot = 1,
        string name = "Nautilus",
        int rank = 10,
        IReadOnlyList<string>? sectors = null,
        string? routeLabel = null,
        DateTimeOffset? departedAt = null,
        DateTimeOffset? returnAt = null,
        int? durationSeconds = null) =>
        new(slot, name, rank, sectors, routeLabel, departedAt, returnAt, durationSeconds);

    [Fact]
    public void Builds_a_minimal_payload()
    {
        var payload = PayloadBuilder.Build("batch-1", CapturedAt, Snapshot(Sub()));

        Assert.Equal("batch-1", payload.BatchId);
        Assert.Equal("Crimson Fleet", payload.Fc.Name);
        Assert.Equal("Ragnarok", payload.Fc.World);
        Assert.Equal("Aether Sailor", payload.Fc.Character);
        var submarine = Assert.Single(payload.Submarines);
        Assert.Equal(1, submarine.Slot);
        Assert.Null(submarine.Sectors);
        Assert.Null(submarine.RouteLabel);
        Assert.Null(submarine.DepartedAt);
    }

    [Fact]
    public void Keeps_deployed_timers_and_sectors()
    {
        var departed = CapturedAt.AddHours(-6);
        var returned = CapturedAt.AddHours(6);

        var payload = PayloadBuilder.Build(
            "batch-1",
            CapturedAt,
            Snapshot(Sub(sectors: ["A-1", "B-2"], routeLabel: " O-9 loop ", departedAt: departed, returnAt: returned)));

        var submarine = Assert.Single(payload.Submarines);
        Assert.Equal(["A-1", "B-2"], submarine.Sectors);
        Assert.Equal("O-9 loop", submarine.RouteLabel);
        Assert.Equal(departed, submarine.DepartedAt);
        Assert.Equal(returned, submarine.ReturnAt);
    }

    [Fact]
    public void Rejects_duplicate_slots()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(slot: 1), Sub(slot: 1))));

        Assert.Contains(error.Issues, issue => issue.Contains("duplicated", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_out_of_range_slots()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(slot: 5))));

        Assert.Contains(error.Issues, issue => issue.Contains("slot", StringComparison.Ordinal));
    }

    [Fact]
    public void Carries_the_route_duration_when_known()
    {
        var payload = PayloadBuilder.Build(
            "b",
            CapturedAt,
            Snapshot(Sub(returnAt: CapturedAt.AddHours(20), durationSeconds: 72_000)));

        var submarine = Assert.Single(payload.Submarines);
        Assert.Equal(72_000, submarine.DurationSeconds);
    }

    [Fact]
    public void Rejects_an_out_of_range_duration()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(durationSeconds: 10))));

        Assert.Contains(error.Issues, issue => issue.Contains("durationSeconds", StringComparison.Ordinal));
    }

    [Fact]
    public void Accepts_a_return_time_without_a_departure()
    {
        var payload = PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(returnAt: CapturedAt)));

        var submarine = Assert.Single(payload.Submarines);
        Assert.Null(submarine.DepartedAt);
        Assert.Equal(CapturedAt, submarine.ReturnAt);
    }

    [Fact]
    public void Rejects_return_time_before_departure()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build(
                "b",
                CapturedAt,
                Snapshot(Sub(departedAt: CapturedAt, returnAt: CapturedAt.AddMinutes(-1)))));

        Assert.Contains(error.Issues, issue => issue.Contains("returnAt must be after", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_more_than_five_sectors()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(sectors: ["A-1", "A-2", "A-3", "A-4", "A-5", "A-6"]))));

        Assert.Contains(error.Issues, issue => issue.Contains("at most 5", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_invalid_sector_codes()
    {
        var error = Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(sectors: ["not a sector!"]))));

        Assert.Contains(error.Issues, issue => issue.Contains("invalid sector code", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_empty_and_oversized_flotillas()
    {
        Assert.Throws<PayloadValidationException>(() => PayloadBuilder.Build("b", CapturedAt, Snapshot()));

        Assert.Throws<PayloadValidationException>(() => PayloadBuilder.Build(
            "b",
            CapturedAt,
            Snapshot(Sub(slot: 1), Sub(slot: 2), Sub(slot: 3), Sub(slot: 4), Sub(slot: 1))));
    }

    [Fact]
    public void Rejects_negative_stock_and_long_text()
    {
        var negativeStock = new CharacterWorkshopSnapshot(
            "Crimson Fleet", "Ragnarok", "Aether Sailor", -1, 2, [Sub()]);

        Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, negativeStock));

        Assert.Throws<PayloadValidationException>(() =>
            PayloadBuilder.Build("b", CapturedAt, Snapshot(Sub(name: new string('x', 65)))));
    }

    [Fact]
    public void Batch_ids_fit_the_contract_limit()
    {
        var id = PayloadBuilder.NewBatchId(CapturedAt);
        Assert.InRange(id.Length, 1, 64);
    }
}

public sealed class PluginSettingsTests
{
    [Fact]
    public void Allowlist_is_empty_by_default_so_everyone_is_opted_out()
    {
        var settings = new PluginSettings();

        Assert.Empty(settings.AllowedCharacters);
        Assert.False(settings.IsAllowed(new CharacterKey(1, "Aether Sailor")));
    }

    [Fact]
    public void Only_exact_world_and_name_match_is_allowed()
    {
        var settings = new PluginSettings
        {
            AllowedCharacters = [new CharacterKey(1, "Aether Sailor")],
        };

        Assert.True(settings.IsAllowed(new CharacterKey(1, "Aether Sailor")));
        Assert.False(settings.IsAllowed(new CharacterKey(2, "Aether Sailor")));
        Assert.False(settings.IsAllowed(new CharacterKey(1, "Other")));
    }

    [Fact]
    public void Backend_configuration_requires_both_url_and_token()
    {
        var settings = new PluginSettings();
        Assert.False(settings.HasBackendConfiguration);

        settings.BaseUrl = "https://example.test";
        Assert.False(settings.HasBackendConfiguration);

        settings.IngestToken = "token";
        Assert.True(settings.HasBackendConfiguration);
    }
}

