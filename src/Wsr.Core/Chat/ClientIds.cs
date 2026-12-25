namespace Wsr.Core.Chat;

/// <summary>
/// The names under which chat services know this app. They are public, not secrets; a fork must register its own. Empty =
/// not registered yet: the chat page then says so and offers no sign-in there.
/// </summary>
public static class ClientIds
{
    /// <summary>
    /// dev.twitch.tv/console/apps, "Register Your Application": client type Public, category Application Integration, redirect
    /// address http://localhost:18765 (asked for, never used).
    /// </summary>
    public const string Twitch = "";

    /// <summary>pulsoid.net/ui/api-clients. Only the client id: the secret shown beside it is not needed and must not be in here.</summary>
    public const string Pulsoid = "";
}
