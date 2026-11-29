namespace SubmarinesDashboard;

/// <summary>Freshly read state of one character's free company workshop.</summary>
/// <remarks>
/// Stock is character state: one pool shared by every submarine, reported once per
/// snapshot rather than repeated on each slot.
/// </remarks>
public sealed record CharacterWorkshopSnapshot(
    string FreeCompanyName,
    string WorldName,
    string CharacterName,
    int CeruleumTanks,
    int RepairKits,
    IReadOnlyList<SubmarineSnapshot> Submarines);

/// <summary>Freshly read state of one workshop submarine slot.</summary>
public sealed record SubmarineSnapshot(
    int Slot,
    string Name,
    int Rank,
    IReadOnlyList<string>? Sectors,
    string? RouteLabel,
    DateTimeOffset? DepartedAt,
    DateTimeOffset? ReturnAt,
    int? DurationSeconds = null);
