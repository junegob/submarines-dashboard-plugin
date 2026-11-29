namespace SubmarinesDashboard;

/// <summary>Freshly read state of one character's free company workshop.</summary>
public sealed record CharacterWorkshopSnapshot(
    string FreeCompanyName,
    string WorldName,
    string CharacterName,
    IReadOnlyList<SubmarineSnapshot> Submarines);

/// <summary>Freshly read state of one workshop submarine slot.</summary>
public sealed record SubmarineSnapshot(
    int Slot,
    string Name,
    int Rank,
    IReadOnlyList<string>? Sectors,
    string? RouteLabel,
    int CeruleumTanks,
    int RepairKits,
    DateTimeOffset? DepartedAt,
    DateTimeOffset? ReturnAt);
