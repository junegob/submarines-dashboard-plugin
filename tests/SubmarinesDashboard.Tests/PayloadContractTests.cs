using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class PayloadContractTests
{
    [Theory]
    [InlineData("full.json")]
    [InlineData("minimal.json")]
    public void Fixtures_round_trip_without_losing_fields(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "ingest", "v1", fixture);
        var original = JsonNode.Parse(File.ReadAllText(path));

        var payload = JsonSerializer.Deserialize<IngestPayload>(File.ReadAllText(path), IngestJson.Options);
        Assert.NotNull(payload);

        var serialized = JsonSerializer.Serialize(payload, IngestJson.Options);
        var roundTripped = JsonNode.Parse(serialized);

        Assert.True(JsonNode.DeepEquals(original, roundTripped), serialized);
    }

    [Fact]
    public void Optional_fields_are_omitted_when_null()
    {
        var payload = new IngestPayload
        {
            BatchId = "b1",
            CapturedAt = DateTimeOffset.UnixEpoch,
            Fc = new IngestFreeCompany { Name = "FC", World = "Ragnarok", Character = "Sailor" },
            Submarines =
            [
                new IngestSubmarine
                {
                    Slot = 1,
                    Name = "Nautilus",
                    Rank = 10,
                    CeruleumTanks = 0,
                    RepairKits = 0,
                },
            ],
        };

        var json = JsonSerializer.Serialize(payload, IngestJson.Options);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var sub = root.GetProperty("submarines")[0];

        Assert.False(sub.TryGetProperty("sectors", out _));
        Assert.False(sub.TryGetProperty("routeLabel", out _));
        Assert.False(sub.TryGetProperty("departedAt", out _));
        Assert.False(sub.TryGetProperty("returnAt", out _));

        Assert.True(sub.TryGetProperty("ceruleumTanks", out _));
        Assert.True(sub.TryGetProperty("repairKits", out _));
    }

    [Fact]
    public void Timestamps_are_written_as_utc_milliseconds()
    {
        var payload = new IngestPayload
        {
            BatchId = "b1",
            CapturedAt = new DateTimeOffset(2026, 11, 29, 11, 0, 0, TimeSpan.FromHours(1)),
            Fc = new IngestFreeCompany { Name = "FC", World = "Ragnarok", Character = "Sailor" },
            Submarines =
            [
                new IngestSubmarine
                {
                    Slot = 1,
                    Name = "Nautilus",
                    Rank = 10,
                    CeruleumTanks = 1,
                    RepairKits = 2,
                },
            ],
        };

        var json = JsonSerializer.Serialize(payload, IngestJson.Options);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("2026-11-29T10:00:00.000Z", document.RootElement.GetProperty("capturedAt").GetString());
    }

    [Fact]
    public void Wire_field_names_match_the_v1_contract()
    {
        var payload = new IngestPayload
        {
            BatchId = "b1",
            CapturedAt = DateTimeOffset.UnixEpoch,
            Fc = new IngestFreeCompany { Name = "FC", World = "Ragnarok", Character = "Sailor" },
            Submarines =
            [
                new IngestSubmarine
                {
                    Slot = 1,
                    Name = "Nautilus",
                    Rank = 10,
                    Sectors = ["A-1"],
                    RouteLabel = "loop",
                    CeruleumTanks = 1,
                    RepairKits = 2,
                    DepartedAt = DateTimeOffset.UnixEpoch,
                    ReturnAt = DateTimeOffset.UnixEpoch.AddHours(1),
                },
            ],
        };

        var json = JsonSerializer.Serialize(payload, IngestJson.Options);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var names = root.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["batchId", "capturedAt", "fc", "submarines"], names);

        var fc = root.GetProperty("fc");
        Assert.Equal(["name", "world", "character"], fc.EnumerateObject().Select(p => p.Name).ToArray());

        var sub = root.GetProperty("submarines")[0];
        Assert.Equal(
            ["slot", "name", "rank", "sectors", "routeLabel", "ceruleumTanks", "repairKits", "departedAt", "returnAt"],
            sub.EnumerateObject().Select(p => p.Name).ToArray());
    }
}
