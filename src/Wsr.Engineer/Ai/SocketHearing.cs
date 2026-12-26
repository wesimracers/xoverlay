using System.Buffers;
using System.Text.Json;
using System.Threading.Channels;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai;

/// <summary>
/// One question on its way to a recogniser over a live connection: sound goes out while the driver talks, text comes
/// back. All sound leaves through one queue, so the end can never overtake it.
/// </summary>
internal abstract class SocketHearing(AiAccount account, string model, ILiveSocket socket, int sampleRate) : ISpeechToTextSession
{
    private readonly Channel<byte[]> _sound = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _text = new();
    private Task _sending = Task.CompletedTask, _reading = Task.CompletedTask;
    private long _sent;
    private bool _closed;

    /// <summary>How long the last words may take once all sound is sent. Then whatever was understood so far has to do.</summary>
    public required TimeSpan Patience { get; init; }

    /// <summary>From here on "finished" means the whole question and not a pause in the middle of it.</summary>
    protected bool AllSent { get; private set; }

    /// <summary>The best text so far.</summary>
    protected abstract string Heard { get; }

    /// <summary>True = that was the last word.</summary>
    protected abstract bool Hear(JsonElement message);

    /// <summary>Sound as the service wants to have it. Null = as plain bytes.</summary>
    protected virtual ReadOnlyMemory<byte>? Wrap(ReadOnlyMemory<byte> pcm) => null;

    /// <summary>What is sent when the button is up.</summary>
    protected abstract ReadOnlyMemory<byte> End { get; }

    public void Start() => (_sending, _reading) = (SendAsync(), ReadAsync());

    public void Send(ReadOnlySpan<byte> pcm) => _sound.Writer.TryWrite(pcm.ToArray());

    public async Task<string> FinishAsync(CancellationToken stop)
    {
        _sound.Writer.TryComplete();
        try
        {
            await _sending.WaitAsync(TimeSpan.FromSeconds(8), stop);
        }
        catch (TimeoutException)
        {
            throw AiFaults.New(AiErrorKind.Timeout, account.Provider, "send");
        }
        catch (AiException) when (_reading.IsFaulted)
        {
            // The line was closed, and only the other side can say why.
            await _reading;
        }
        // A microphone that gives nothing: there is nothing to wait for.
        if (_sent == 0) return "";
        await Task.WhenAny(_reading, Task.Delay(Patience, stop));
        // While nothing at all is understood, waiting longer is better than asking the driver to repeat himself.
        if (!_reading.IsCompleted && Latest().Length == 0) await Task.WhenAny(_reading, Task.Delay(Patience * 2, stop));
        stop.ThrowIfCancellationRequested();
        if (_reading.IsCompleted) await _reading;
        return Latest();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, true)) return;
        await _stop.CancelAsync();
        await socket.DisposeAsync();
        await Task.WhenAll(_sending, _reading).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
        if (_sent > 0) account.Bill(new AiUsage(account.Provider, model, Seconds: _sent / 2.0 / sampleRate));
    }

    /// <summary>Joins the small pieces from the microphone to a tenth of a second, as the services want it.</summary>
    private async Task SendAsync()
    {
        var joined = new ArrayBufferWriter<byte>(sampleRate / 2);
        await foreach (var piece in _sound.Reader.ReadAllAsync(_stop.Token))
        {
            joined.Write(piece);
            if (joined.WrittenCount >= sampleRate / 5) await FlushAsync();
        }
        if (joined.WrittenCount > 0) await FlushAsync();
        lock (_text) AllSent = true;
        await account.SendAsync(socket, End, _stop.Token);

        async ValueTask FlushAsync()
        {
            var wrapped = Wrap(joined.WrittenMemory);
            await account.SendAsync(socket, wrapped ?? joined.WrittenMemory, _stop.Token, binary: wrapped is null);
            _sent += joined.WrittenCount;
            joined.ResetWrittenCount();
        }
    }

    private async Task ReadAsync()
    {
        for (var over = false; !over;)
        {
            var message = await account.NextAsync(socket, _stop.Token);
            lock (_text) over = Hear(message);
        }
    }

    private string Latest()
    {
        lock (_text) return Heard.Trim();
    }
}
