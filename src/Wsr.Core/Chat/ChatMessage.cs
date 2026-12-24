namespace Wsr.Core.Chat;

public enum ChatPlatform : byte
{
    Twitch,
    YouTube,
    Discord,
    /// <summary>No chat: the heart rate. It signs in and stays connected in the same way.</summary>
    Pulsoid,
}

public enum ChatKind : byte
{
    Text,
    /// <summary>Somebody gave money or bits for it.</summary>
    Paid,
    Member,
    Raid,
    /// <summary>A line of our own: "12 s of chat are missing here".</summary>
    System,
}

[Flags]
public enum ChatRole : byte { None = 0, Owner = 1, Moderator = 2, Vip = 4, Member = 8, Bot = 16 }

/// <summary>One message. The services fill in raw text; <see cref="ChatFeed"/> cleans it before anybody else sees it.</summary>
public sealed record ChatMessage(ChatPlatform Platform, string Id, string Channel)
{
    public string AuthorId { get; init; } = "";
    public string Author { get; init; } = "";
    public string Text { get; init; } = "";
    /// <summary>The text for the voice, without emotes. Empty = not worth reading aloud.</summary>
    public string Spoken { get; init; } = "";
    /// <summary>Where it was written, when that is worth a word: "#team", or the other streamer of a shared Twitch chat.</summary>
    public string Room { get; init; } = "";
    /// <summary>"€5.00", "100 bits".</summary>
    public string Paid { get; init; } = "";
    public ChatKind Kind { get; init; }
    public ChatRole Role { get; init; }
    /// <summary>It names the driver or answers him.</summary>
    public bool ToMe { get; init; }
    public bool Mine { get; init; }
    /// <summary>Written before we connected.</summary>
    public bool Earlier { get; init; }
    /// <summary>Was read aloud, or is not going to be.</summary>
    public bool Read { get; init; }
    /// <summary>Our steady clock in seconds when it arrived.</summary>
    public double At { get; init; }
}

/// <summary>Who gets an answer: one person, or everybody in a room.</summary>
/// <param name="Room">"Twitch", "YouTube" or "#team".</param>
/// <param name="MessageId">Empty = to everybody.</param>
public sealed record ChatTarget(ChatPlatform Platform, string Channel, string Room, string MessageId = "", string Author = "")
{
    /// <summary>"Mark on Twitch", "everyone in #team".</summary>
    public string InWords => $"{(Author.Length > 0 ? Author : "everyone")} {(Platform == ChatPlatform.Discord ? "in" : "on")} {Room}";

    /// <summary>Whoever answers his own message speaks to everyone.</summary>
    public static ChatTarget For(ChatMessage message)
    {
        var room = new ChatTarget(message.Platform, message.Channel, message.Platform == ChatPlatform.Discord ? message.Room : message.Platform.ToString());
        return message.Mine ? room : room with { MessageId = message.Id, Author = message.Author };
    }
}

public enum SendOutcome : byte
{
    Sent,
    Refused,
    /// <summary>The line broke after the message had left: it may have arrived. Never sent again without the driver.</summary>
    Unknown,
}

/// <param name="Why">Fits after "Not sent: ".</param>
/// <param name="Id">The number of the new message, so that its echo is not shown twice.</param>
public readonly record struct SendResult(SendOutcome Outcome, string Why = "", string Id = "");
