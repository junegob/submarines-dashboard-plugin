using System.Text.Json.Serialization;

namespace SubmarinesDashboard;

/// <summary>
/// Identifies one character for opt-in purposes: home world id plus character name.
/// The world id is the numeric world row id, not the world name.
/// </summary>
public sealed class CharacterKey : IEquatable<CharacterKey>
{
    [JsonPropertyName("WorldId")]
    public uint WorldId { get; set; }

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    public CharacterKey()
    {
    }

    public CharacterKey(uint worldId, string name)
    {
        WorldId = worldId;
        Name = name;
    }

    public bool Equals(CharacterKey? other)
    {
        return other is not null
            && WorldId == other.WorldId
            && string.Equals(Name, other.Name, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => obj is CharacterKey other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(WorldId, StringComparer.Ordinal.GetHashCode(Name));

    public override string ToString() => $"{Name}@{WorldId}";
}
