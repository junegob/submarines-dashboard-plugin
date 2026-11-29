using Dalamud.Plugin.Services;

namespace SubmarinesDashboard;

/// <summary>
/// Reads the local character name and home world through documented Dalamud services.
/// The world id is used for the opt-in key; the world name is sent in the payload.
/// </summary>
public sealed class DalamudCharacterIdentityProvider : ICharacterIdentityProvider
{
    private readonly IPlayerState _playerState;

    public DalamudCharacterIdentityProvider(IPlayerState playerState)
    {
        _playerState = playerState;
    }

    public CharacterIdentity? GetCurrentCharacter()
    {
        if (!_playerState.IsLoaded)
        {
            return null;
        }

        var name = _playerState.CharacterName;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var homeWorld = _playerState.HomeWorld;
        if (!homeWorld.IsValid)
        {
            return null;
        }

        var worldId = homeWorld.RowId;
        var worldName = homeWorld.Value.Name.ToString();
        if (worldId == 0 || string.IsNullOrWhiteSpace(worldName))
        {
            return null;
        }

        return new CharacterIdentity(
            new CharacterKey(worldId, name),
            name,
            worldName);
    }
}
