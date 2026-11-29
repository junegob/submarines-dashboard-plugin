using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SubmarinesDashboard;

/// <summary>
/// Wire contract version v1 for <c>POST {baseUrl}/api/v1/ingest</c>.
/// Field names and nullability mirror the backend validation schema exactly.
/// Optional members are omitted (not serialized as <c>null</c>).
/// </summary>
public sealed class IngestPayload
{
    [JsonPropertyName("batchId")]
    public required string BatchId { get; init; }

    [JsonPropertyName("capturedAt")]
    public required DateTimeOffset CapturedAt { get; init; }

    [JsonPropertyName("fc")]
    public required IngestFreeCompany Fc { get; init; }

    /// <summary>One stock pool for the character, shared by every submarine.</summary>
    [JsonPropertyName("stock")]
    public required IngestStock Stock { get; init; }

    [JsonPropertyName("submarines")]
    public required IReadOnlyList<IngestSubmarine> Submarines { get; init; }
}

public sealed class IngestFreeCompany
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("world")]
    public required string World { get; init; }

    [JsonPropertyName("character")]
    public required string Character { get; init; }
}

public sealed class IngestStock
{
    [JsonPropertyName("ceruleumTanks")]
    public required int CeruleumTanks { get; init; }

    [JsonPropertyName("repairKits")]
    public required int RepairKits { get; init; }
}

public sealed class IngestSubmarine
{
    [JsonPropertyName("slot")]
    public required int Slot { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("rank")]
    public required int Rank { get; init; }

    /// <summary>Omitted when unknown, up to five sector codes.</summary>
    [JsonPropertyName("sectors")]
    public IReadOnlyList<string>? Sectors { get; init; }

    /// <summary>Omitted when not set in game.</summary>
    [JsonPropertyName("routeLabel")]
    public string? RouteLabel { get; init; }


    /// <summary>Always present together with <see cref="ReturnAt"/>.</summary>
    [JsonPropertyName("departedAt")]
    public DateTimeOffset? DepartedAt { get; init; }

    /// <summary>Always present together with <see cref="DepartedAt"/>.</summary>
    [JsonPropertyName("returnAt")]
    public DateTimeOffset? ReturnAt { get; init; }

    /// <summary>
    /// Whole voyage in seconds, derived from the route by the plugin. Omitted when
    /// the route is empty. The server uses it to rebuild a start it did not observe.
    /// </summary>
    [JsonPropertyName("durationSeconds")]
    public int? DurationSeconds { get; init; }
}

/// <summary>Shared serializer settings for the ingest contract.</summary>
public static class IngestJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        return options;
    }
}

/// <summary>
/// Writes timestamps as <c>yyyy-MM-ddTHH:mm:ss.fffZ</c>, matching the fixtures and
/// the backend's ISO 8601 expectation. Reads any ISO 8601 timestamp.
/// </summary>
public sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new JsonException("Expected an ISO 8601 timestamp.");
        }

        return DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
    }
}


