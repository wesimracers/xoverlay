namespace Wsr.Core.Chat;

/// <summary>
/// The name under which Twitch knows this app. It is public, not a secret; a fork must register its own. Empty = not registered
/// yet: then the page Chat asks the driver for an id of his own.
/// </summary>
public static class ClientIds
{
    /// <summary>
    /// dev.twitch.tv/console/apps, "Register Your Application": client type Public, category Application Integration, redirect
    /// address http://localhost:18765 (asked for, never used).
    /// </summary>
    public const string Twitch = "";
}
