using Wsr.Core.Ui;

namespace Wsr.Core.Chat;

/// <summary>A place to write in: a Discord channel, or the one chat of a stream.</summary>
/// <param name="Name">"#team"; for a stream the name of the service.</param>
/// <param name="Group">The Discord server, else empty.</param>
/// <param name="Read">Its messages are in the feed.</param>
public sealed record ChatRoom(string Id, string Name, string Group = "", bool Read = true);

/// <summary>One chat service.</summary>
internal interface IChatSource
{
    /// <summary>Keeps itself connected until it is stopped, or until only the driver can help.</summary>
    Task RunAsync(CancellationToken stop);

    /// <summary>Most letters of one answer.</summary>
    int LongestFor(ChatTarget target);

    /// <summary>Sends once and never twice, unless the service itself makes a repetition harmless.</summary>
    Task<SendResult> SendAsync(ChatTarget target, string text, CancellationToken stop);
}

/// <summary>Where a service reports to. Any thread.</summary>
internal interface IChatSink
{
    void Add(ChatMessage raw);

    void Change(string id, string newText);

    void Remove(string id);

    void RemoveAuthor(string authorId);

    void Clear();

    /// <summary>Where one can write now. Empty = nowhere.</summary>
    void Rooms(IReadOnlyList<ChatRoom> rooms);

    /// <param name="text">One short sentence for the driver.</param>
    void Tell(Health health, string text);
}
