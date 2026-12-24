namespace Wsr.Core.Chat;

/// <summary>Decides which message is read aloud next, and which never. A driver at speed hears only what is meant for him, and only when it fits.</summary>
internal static class ReadAloud
{
    /// <summary>Moderators and AutoMod get this long to delete a message before it is spoken; after the other time nobody cares any more.</summary>
    public const double Patience = 4, TooOld = 90;
    private const double WordsPerSecond = 2.5, ShareOfStraight = 0.7, Burst = 10;

    /// <param name="room">Seconds the driver can listen from now on: infinity when he does not drive, 0 in corners and fights.</param>
    public static ChatMessage? Next(IReadOnlyList<ChatMessage> messages, double now, double room)
    {
        ChatMessage? best = null;
        var most = double.IsPositiveInfinity(room) ? 4 : 2;
        foreach (var message in messages)
        {
            if (!Waits(message, now) || now - message.At < Patience || Rank(message) > most || Seconds(message.Spoken) > room * ShareOfStraight || IsNoise(messages, message)) continue;
            if (best is null || Rank(message) < Rank(best)) best = message;
        }
        return best;
    }

    /// <summary>Seconds of quiet that the shortest waiting message for a driver at speed needs, infinity when none waits.</summary>
    public static double RoomNeeded(IReadOnlyList<ChatMessage> messages, double now)
    {
        var least = double.PositiveInfinity;
        foreach (var message in messages)
            if (Waits(message, now) && Rank(message) <= 2) least = Math.Min(least, Seconds(message.Spoken) / ShareOfStraight);
        return least;
    }

    public static bool Waits(ChatMessage message, double now) => !message.Read && !message.Earlier && message.Spoken.Length > 0 && now - message.At <= TooOld;

    public static double Seconds(string spoken) => 0.4 + (spoken.AsSpan().Count(' ') + 1) / WordsPerSecond;

    /// <summary>1 paid messages and raids, 2 questions and what is meant for the driver, 3 moderators and members, 4 the rest.</summary>
    public static int Rank(ChatMessage message) => message.Kind is ChatKind.Paid or ChatKind.Raid ? 1 : message.ToMe || message.Text.Contains('?') ? 2
        : message.Kind == ChatKind.Member || (message.Role & ~ChatRole.Bot) != 0 ? 3 : 4;

    /// <summary>One person who writes four times in ten seconds, or the same words from three people: the first is enough.</summary>
    private static bool IsNoise(IReadOnlyList<ChatMessage> messages, ChatMessage message)
    {
        int byAuthor = 0, byText = 0;
        bool firstOfAuthor = false, firstOfText = false;
        foreach (var other in messages)
        {
            if (Math.Abs(other.At - message.At) > Burst || other.Platform != message.Platform) continue;
            if (other.AuthorId == message.AuthorId && byAuthor++ == 0) firstOfAuthor = ReferenceEquals(other, message);
            if (other.Text.Equals(message.Text, StringComparison.OrdinalIgnoreCase) && byText++ == 0) firstOfText = ReferenceEquals(other, message);
        }
        return (byAuthor > 3 && !firstOfAuthor) || (byText > 2 && !firstOfText);
    }
}
