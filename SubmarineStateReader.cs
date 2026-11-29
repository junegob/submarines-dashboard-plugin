namespace SubmarinesDashboard;

/// <summary>
/// Reads the current character's free company workshop submarine state.
/// Implementations must return a fresh snapshot on every call; nothing may be cached,
/// because the payload is tied to the character that is logged in right now.
/// </summary>
public interface ISubmarineStateReader
{
    /// <summary>
    /// Returns <c>null</c> when the state cannot be read (not in a workshop, no free
    /// company, unsupported client version). Never returns stale data for another character.
    /// </summary>
    CharacterWorkshopSnapshot? Read(CharacterKey character);
}

/// <summary>
/// Placeholder reader. Game-state reading is deliberately not implemented yet.
/// </summary>
/// <remarks>
/// TODO: implement game-state reading. The following values are required and none of
/// them are currently read from the game client:
///
/// 1. Free company workshop submarine slots: which of the four slots are unlocked and
///    which submarine occupies each slot.
/// 2. Per-submarine name and rank.
/// 3. Per-submarine current sector list (up to five sector codes, as shown in the
///    voyage UI), plus an optional player-defined route label if one exists.
/// 4. Per-submarine voyage timers: departure time and return time as UTC instants.
///    These come from the in-game voyage state and must be paired (both or neither).
/// 5. The character's ceruleum tank and repair kit counts in workshop inventory.
/// 6. The free company name, for the payload's <c>fc.name</c>.
///
/// No Dalamud or FFXIVClientStructs type names are assumed here on purpose: the
/// current game structures have not been verified for this repository. Whoever
/// implements this must inspect the installed Dalamud/FFXIVClientStructs version and
/// validate against a live client before filling these fields.
///
/// Until this is implemented the plugin makes no ingest request, because the reader
/// returns <c>null</c> and the coordinator aborts.
/// </remarks>
public sealed class StubSubmarineStateReader : ISubmarineStateReader
{
    private readonly Action<string>? _warn;

    public StubSubmarineStateReader(Action<string>? warn = null)
    {
        _warn = warn;
    }

    public CharacterWorkshopSnapshot? Read(CharacterKey character)
    {
        _warn?.Invoke(
            "Submarine state reader is not implemented; no workshop data was read and no report was sent.");
        return null;
    }
}
