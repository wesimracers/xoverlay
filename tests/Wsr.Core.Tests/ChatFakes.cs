using System.Collections.Concurrent;
using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>Writes down what a service reports.</summary>
internal sealed class Reports : IChatSink
{
    private readonly ConcurrentQueue<string> _all = new();
    private volatile string _state = "";

    public ConcurrentQueue<ChatMessage> Messages { get; } = new();
    public IReadOnlyList<ChatRoom> Places { get; private set; } = [];
    /// <summary>"Good: Connected to ..."</summary>
    public string State => _state;
    public IReadOnlyCollection<string> All => _all;

    public void Add(ChatMessage raw)
    {
        Messages.Enqueue(raw);
        _all.Enqueue($"{raw.Author}: {raw.Text}");
    }

    public void Change(string id, string newText) => _all.Enqueue($"change {id} {newText}");

    public void Remove(string id) => _all.Enqueue($"remove {id}");

    public void RemoveAuthor(string authorId) => _all.Enqueue($"remove author {authorId}");

    public void Clear() => _all.Enqueue("clear");

    public void Rooms(IReadOnlyList<ChatRoom> rooms) => Places = rooms;

    public void Tell(Health health, string text) => _state = $"{health}: {text}";
}

internal sealed class FakeVoice : IChatVoice
{
    public ConcurrentQueue<string> Said { get; } = new();
    /// <summary>What happens when it speaks. By default it is done at once.</summary>
    public Func<CancellationToken, Task<bool>> Speaks { get; set; } = _ => Task.FromResult(true);

    public Task<bool> SayAsync(string text, Action begins, CancellationToken stop)
    {
        Said.Enqueue(text);
        var speaking = Speaks(stop);
        // Who refuses at once has not begun.
        if (!speaking.IsCompleted || speaking.Result) begins();
        return speaking;
    }
}

/// <summary>Ears that understand what the test tells them.</summary>
internal sealed class FakeEars(string understood) : IChatEars
{
    public int Open { get; private set; }

    public Task<IChatRecording> ListenAsync(CancellationToken stop)
    {
        Open++;
        return Task.FromResult<IChatRecording>(new Recording(this, understood));
    }

    private sealed class Recording(FakeEars ears, string understood) : IChatRecording
    {
        public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult(understood);

        public ValueTask DisposeAsync()
        {
            ears.Open--;
            return default;
        }
    }
}
