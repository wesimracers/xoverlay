namespace Wsr.Core.Chat;

/// <summary>Decides which message is read aloud next, and which never. A driver at speed hears only what is meant for him, and only when it fits.</summary>
internal static class ReadAloud
{
    /// <summary>Moderators and AutoMod get the first time to delete a message before it is spoken. After the second nobody cares any more.</summary>
    private const double Patience = 4, TooOld = 90;
    private const double WordsPerSecond = 2.5, ShareOfStraight = 0.7, Burst = 10;

    /// <param name="Next">Can be read now.</param>
    /// <param name="Needs">Seconds of quiet with which one of the others could be read; infinity = only when he does not drive; NaN = none waits.</param>
    /// <param name="LookAgain">When the next message has waited long enough, or infinity.</param>
    public readonly record struct Choice(ChatMessage? Next, double Needs, double LookAgain);

    /// <param name="room">Seconds the driver can listen from now on: infinity when he does not drive, 0 in corners and fights.</param>
    public static Choice Look(IReadOnlyList<ChatMessage> messages, double now, double room)
    {
        ChatMessage? next = null;
        double needs = double.NaN, again = double.PositiveInfinity;
        foreach (var message in messages)
        {
            if (message.Read || message.Earlier || message.Spoken.Length == 0 || now - message.At > TooOld) continue;
            if (now - message.At < Patience)
            {
                again = Math.Min(again, message.At + Patience);
                continue;
            }
            var wants = Rank(message) <= 2 ? Seconds(message.Spoken) / ShareOfStraight : double.PositiveInfinity;
            if (room < wants) needs = double.IsNaN(needs) ? wants : Math.Min(needs, wants);
            else if ((next is null || Rank(message) < Rank(next)) && !IsNoise(messages, message)) next = message;
        }
        return new Choice(next, needs, again);
    }

    private static double Seconds(string spoken) => 0.4 + ((spoken.AsSpan().Count(' ') + 1) / WordsPerSecond);

    /// <summary>1 paid messages and raids, 2 questions and what is meant for the driver, 3 moderators and members, 4 the rest.</summary>
    private static int Rank(ChatMessage message) => message.Kind is ChatKind.Paid or ChatKind.Raid ? 1 : message.ToMe || message.Text.Contains('?') ? 2 : message.Kind == ChatKind.Member || message.Role != ChatRole.None ? 3 : 4;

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
