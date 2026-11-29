namespace SubmarinesDashboard;

public sealed record CharacterIdentity(CharacterKey Key, string CharacterName, string WorldName);

/// <summary>Resolves the currently logged-in character, or <c>null</c>.</summary>
public interface ICharacterIdentityProvider
{
    CharacterIdentity? GetCurrentCharacter();
}
