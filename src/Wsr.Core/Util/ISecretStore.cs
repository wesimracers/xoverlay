namespace Wsr.Core.Util;

/// <summary>Logins and keys, encrypted. Never log or show a value.</summary>
public interface ISecretStore
{
    bool Has(string name);

    string? Read(string name);

    /// <summary>
    /// On disk before it returns: a Twitch refresh key works only once, so losing the new one loses the login. Null forgets it.
    /// Throws when the disk refuses; the new value then counts until the app ends.
    /// </summary>
    void Write(string name, string? value);
}
