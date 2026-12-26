namespace Wsr.Core.Chat;

/// <summary>
/// The newest messages of all services in one list, oldest first. It is the only way in: every message is cleaned here, and
/// what moderators delete disappears. Belongs to the desk.
/// </summary>
public sealed class ChatFeed(ChatText text)
{
    public const int Most = 300;
    private const int Remembered = 1000;
    private readonly List<ChatMessage> _messages = new(Most + 1);
    private readonly HashSet<(ChatPlatform, string)> _seen = [];
    private readonly Queue<(ChatPlatform, string)> _order = new();

    /// <summary>New rules count for what is already here as well: a driver adds a word because he has just seen it.</summary>
    public ChatText Text
    {
        get;
        set
        {
            field = value;
            for (var i = 0; i < _messages.Count; i++) _messages[i] = value.HideAgain(_messages[i]);
        }
    } = text;

    public IReadOnlyList<ChatMessage> Messages => _messages;

    /// <summary>False when it was here before, or has nothing that anybody could see. A gift that grows comes again under its old number and takes its old place.</summary>
    public bool Add(ChatMessage raw)
    {
        var clean = Text.Clean(raw);
        if (clean.Text.Length + clean.Paid.Length == 0) return false;
        if (!Remember(raw.Platform, raw.Id))
        {
            var known = raw.Kind == ChatKind.Paid ? Find(raw.Platform, raw.Id) : -1;
            if (known >= 0) _messages[known] = clean with { Read = _messages[known].Read };
            return known >= 0;
        }
        _messages.Add(clean);
        if (_messages.Count > Most) _messages.RemoveAt(0);
        return true;
    }

    /// <summary>The author has changed his text. It is not read aloud by itself any more: moderators saw another one.</summary>
    public void Change(ChatPlatform platform, string id, string newText)
    {
        if (Find(platform, id) is not (>= 0 and var at)) return;
        var changed = Text.Clean(_messages[at] with { Text = newText, Spoken = newText });
        if (changed.Text.Length == 0) Remove(platform, id);
        // Discord reports a change also when it only adds the picture of a link.
        else if (changed.Text != _messages[at].Text) _messages[at] = changed with { Read = true };
    }

    public void Remove(ChatPlatform platform, string id)
    {
        // A message that arrives after its own deletion stays away as well.
        Remember(platform, id);
        _messages.RemoveAll(message => message.Platform == platform && message.Id == id);
    }

    public void RemoveAuthor(ChatPlatform platform, string authorId) => _messages.RemoveAll(message => message.Platform == platform && message.AuthorId == authorId);

    public void Clear(ChatPlatform platform) => _messages.RemoveAll(message => message.Platform == platform);

    public void MarkRead(ChatMessage message)
    {
        if (Find(message.Platform, message.Id) is >= 0 and var at) _messages[at] = _messages[at] with { Read = true };
    }

    public bool Has(ChatPlatform platform, string id) => Find(platform, id) >= 0;

    private int Find(ChatPlatform platform, string id) => _messages.FindLastIndex(message => message.Platform == platform && message.Id == id);

    private bool Remember(ChatPlatform platform, string id)
    {
        if (!_seen.Add((platform, id))) return false;
        _order.Enqueue((platform, id));
        if (_order.Count > Remembered) _seen.Remove(_order.Dequeue());
        return true;
    }
}
