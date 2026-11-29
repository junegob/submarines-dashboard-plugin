namespace SubmarinesDashboard;

/// <summary>
/// Decorates a reader and remembers the last snapshot it managed to read, together
/// with the character that produced it.
/// </summary>
/// <remarks>
/// The cache exists for the logout path: once the client starts tearing down, the
/// workshop pointer is gone, but the last readable snapshot is still the truth the
/// server should end up with. Normal polls never use the cache — a stale snapshot
/// must not be reported as current — so <see cref="Read"/> still calls the inner
/// reader every time and returns <c>null</c> when the game cannot be read.
/// </remarks>
public sealed class CachingSubmarineStateReader : ISubmarineStateReader
{
    private readonly ISubmarineStateReader _inner;
    private CachedSnapshot? _cached;

    public CachingSubmarineStateReader(ISubmarineStateReader inner)
    {
        _inner = inner;
    }

    public CachedSnapshot? Cached => _cached;

    public CharacterWorkshopSnapshot? Read(CharacterKey character)
    {
        ArgumentNullException.ThrowIfNull(character);

        var snapshot = _inner.Read(character);
        if (snapshot is not null)
        {
            _cached = new CachedSnapshot(character, snapshot);
        }

        return snapshot;
    }

    public void Clear() => _cached = null;

    public sealed record CachedSnapshot(CharacterKey Key, CharacterWorkshopSnapshot Snapshot);
}
