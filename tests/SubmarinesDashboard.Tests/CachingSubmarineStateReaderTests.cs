using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class CachingSubmarineStateReaderTests
{
    private static readonly CharacterKey Key = new(1, "Aether Sailor");

    private static CharacterWorkshopSnapshot Snapshot() =>
        new("Crimson Fleet", "Ragnarok", "Aether Sailor", 10, 2,
        [
            new SubmarineSnapshot(1, "Nautilus", 10, null, null, null, null),
        ]);

    private sealed class SequenceReader : ISubmarineStateReader
    {
        private readonly Queue<CharacterWorkshopSnapshot?> _results;

        public SequenceReader(params CharacterWorkshopSnapshot?[] results)
        {
            _results = new Queue<CharacterWorkshopSnapshot?>(results);
        }

        public int Calls { get; private set; }

        public CharacterWorkshopSnapshot? Read(CharacterKey character)
        {
            Calls++;
            var next = _results.Count > 0 ? _results.Dequeue() : null;
            return next;
        }
    }

    [Fact]
    public void Caches_the_last_successful_read()
    {
        var snapshot = Snapshot();
        var reader = new CachingSubmarineStateReader(new SequenceReader(snapshot));

        var returned = reader.Read(Key);

        Assert.Same(snapshot, returned);
        Assert.NotNull(reader.Cached);
        Assert.Equal(Key, reader.Cached!.Key);
        Assert.Same(snapshot, reader.Cached.Snapshot);
    }

    [Fact]
    public void A_failed_read_returns_null_but_keeps_the_cache()
    {
        var snapshot = Snapshot();
        var reader = new CachingSubmarineStateReader(new SequenceReader(snapshot, null));

        reader.Read(Key);
        var second = reader.Read(Key);

        Assert.Null(second);
        Assert.Same(snapshot, reader.Cached!.Snapshot);
    }

    [Fact]
    public void A_newer_read_replaces_the_cache()
    {
        var first = Snapshot();
        var second = new CharacterWorkshopSnapshot("Crimson Fleet", "Ragnarok", "Aether Sailor", 20, 4,
        [
            new SubmarineSnapshot(1, "Nautilus", 11, null, null, null, null),
        ]);

        var reader = new CachingSubmarineStateReader(new SequenceReader(first, second));

        reader.Read(Key);
        reader.Read(Key);

        Assert.Same(second, reader.Cached!.Snapshot);
    }

    [Fact]
    public void Clear_drops_the_cache()
    {
        var reader = new CachingSubmarineStateReader(new SequenceReader(Snapshot()));

        reader.Read(Key);
        reader.Clear();

        Assert.Null(reader.Cached);
    }
}
