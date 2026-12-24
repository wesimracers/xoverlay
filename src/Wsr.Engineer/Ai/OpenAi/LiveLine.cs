using System.Buffers;
using System.Buffers.Text;
using System.Text.Json;
using System.Threading.Channels;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai.OpenAi;

internal enum LineNews : byte
{
    /// <summary>A piece of what the model says. It also arrives while the model is silent.</summary>
    Sound,
    /// <summary>The next words of the driver, as the model understood them.</summary>
    Heard,
    /// <summary>The next words of the model.</summary>
    Said,
    /// <summary>The model hands a question over to us.</summary>
    Delegated,
    /// <summary>One of our commands was refused, or a filter cut off what was being said. The line goes on.</summary>
    Trouble,
    /// <summary>Always the last one.</summary>
    Ended,
}

/// <param name="Text">Words, the id of the delegation, or the id of the refused command.</param>
/// <param name="Sound">Null for pure silence.</param>
/// <param name="Bytes">Length of the sound.</param>
/// <param name="Error">What went wrong; for the end of the line null when we closed it ourselves or its time was up.</param>
internal readonly record struct LineEvent(LineNews Kind, string Text = "", byte[]? Sound = null, int Bytes = 0, AiError? Error = null);

/// <summary>
/// One connection to GPT-Live. It knows the messages and counts what they cost, but nothing about the conversation. Sound
/// is 24 kHz, 16 bit, one channel, both ways.
/// </summary>
internal sealed class LiveLine : IDisposable
{
    public const int BytesPerSecond = 48_000;
    /// <summary>Length of one piece of silence in seconds.</summary>
    public const double Step = 0.04;

    /// <summary>More than this waiting to leave means that the internet stands still; adding silence would only make a pile.</summary>
    private const int MostWaiting = 75;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10), Farewell = TimeSpan.FromSeconds(5);
    private static readonly byte[] Silence = SoundMessage(new byte[(int)(Step * BytesPerSecond)]);

    private readonly ILiveSocket _socket;
    private readonly string _model;
    private readonly ISpending _spending;
    private readonly TimeProvider _clock;
    private readonly long _start;
    private readonly Channel<ReadOnlyMemory<byte>> _outbox = Channel.CreateUnbounded<ReadOnlyMemory<byte>>();
    private readonly CancellationTokenSource _gone;
    private long _lastNews;
    private int _counted;
    /// <summary>Messages put into the outbox, those that have left, and the number of the last one with sound from the microphone.</summary>
    private int _queued, _left, _lastVoice;

    private LiveLine(ILiveSocket socket, string model, ISpending spending, TimeProvider clock, DateTimeOffset? endsAt)
    {
        (_socket, _model, _spending, _clock, EndsAt) = (socket, model, spending, clock, endsAt);
        _start = _lastNews = clock.GetTimestamp();
        _gone = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
    }

    /// <summary>When OpenAI will end the session, null when it did not say.</summary>
    public DateTimeOffset? EndsAt { get; }

    /// <summary>Seconds since anything at all has arrived.</summary>
    public double Quiet => _clock.GetElapsedTime(Volatile.Read(ref _lastNews)).TotalSeconds;

    /// <summary>Whole seconds. Every one of them costs money.</summary>
    private int OpenFor => (int)_clock.GetElapsedTime(_start).TotalSeconds;

    /// <summary>Returns when the session has started. Nothing is lost if <see cref="Listen"/> follows a little later.</summary>
    /// <exception cref="AiException">No connection, a refused key, a wrong voice or model.</exception>
    public static async Task<LiveLine> OpenAsync(IWeb web, WebHeader key, ReadOnlyMemory<byte> start, string model, ISpending spending, TimeProvider clock, CancellationToken stop)
    {
        using var patience = new CancellationTokenSource(Patience, clock);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(patience.Token, stop);
        ILiveSocket? socket = null;
        try
        {
            socket = await web.ConnectAsync("wss://api.openai.com/v1/live/sessions", [key], both.Token);
            await socket.SendAsync(start, binary: false, both.Token);
            while (true)
            {
                var message = await socket.ReceiveAsync(both.Token);
                if (message.Kind == LiveMessageKind.Closed) throw OpenAiCalls.Failed(OpenAiErrors.CutOff);
                if (Parse(message) is not { } answer) continue;
                using (answer)
                {
                    var type = answer.RootElement.Text("type");
                    if (type == "error") throw OpenAiCalls.Failed(OpenAiErrors.From(OpenAiErrors.Read(answer.RootElement), 400));
                    if (type != "session.started") continue;
                    var endsAt = answer.RootElement.Inner("session").Number("expires_at");
                    return new LiveLine(socket, model, spending, clock, endsAt is > 0 and < 100_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(endsAt) : null);
                }
            }
        }
        catch (Exception error)
        {
            if (socket is not null) await socket.DisposeAsync();
            if (error is IOException fault) throw OpenAiCalls.Failed(OpenAiErrors.From(fault));
            if (error is OperationCanceledException && !stop.IsCancellationRequested) throw OpenAiCalls.Failed(OpenAiErrors.TooSlow);
            throw;
        }
    }

    /// <summary>Everything that arrives from now on, on a pool thread, one after the other.</summary>
    public void Listen(Action<LineEvent> onNews)
    {
        _ = ReceiveAsync(onNews);
        _ = SendAsync();
    }

    /// <summary>What the microphone gave us. An even number of bytes.</summary>
    public void Hear(ReadOnlySpan<byte> sound)
    {
        Queue(SoundMessage(sound));
        _lastVoice = _queued;
    }

    /// <summary>Everything from the microphone has left this PC. On a slow connection that takes longer than speaking it.</summary>
    public bool HasSentAll => Volatile.Read(ref _left) >= _lastVoice;

    /// <summary>One <see cref="Step"/> of silence. The model's clock stands still without sound, even in the middle of a word, so something must always flow.</summary>
    public void HearSilence()
    {
        if (_outbox.Reader.Count < MostWaiting) Queue(Silence);
    }

    /// <param name="kind">"instructions" = rules, can interrupt; "thinking" = a silent fact; "commentary" = to be spoken.</param>
    /// <param name="id">Comes back when the command is refused.</param>
    public void Append(string kind, string id, string? delegation, string text) => Send(json =>
    {
        json.WriteString("type", $"session.{kind}.append");
        json.WriteString("event_id", id);
        // Must be there, even when there is none.
        json.WriteString("delegation_id", delegation);
        json.WriteString("content", text);
    });

    /// <summary>Returns at once. The line then waits a few seconds in the background for the final bill.</summary>
    public void Close()
    {
        // If the app ends now, at least this much has been counted.
        Count(OpenFor);
        Send(json => json.WriteString("type", "session.close"));
        _outbox.Writer.TryComplete();
        _gone.CancelAfter(Farewell);
    }

    /// <summary>Hangs up without a goodbye.</summary>
    public void Dispose() => _gone.Cancel();

    private void Send(Action<Utf8JsonWriter> write)
    {
        var bytes = new ArrayBufferWriter<byte>(256);
        using (var json = new Utf8JsonWriter(bytes, Json.Plain))
        {
            json.WriteStartObject();
            write(json);
            json.WriteEndObject();
        }
        Queue(bytes.WrittenMemory);
    }

    private void Queue(ReadOnlyMemory<byte> message)
    {
        if (_outbox.Writer.TryWrite(message)) _queued++;
    }

    private static byte[] SoundMessage(ReadOnlySpan<byte> sound)
    {
        var before = "{\"type\":\"session.input_audio.append\",\"audio\":\""u8;
        var after = "\"}"u8;
        var message = new byte[before.Length + Base64.GetMaxEncodedToUtf8Length(sound.Length) + after.Length];
        before.CopyTo(message);
        Base64.EncodeToUtf8(sound, message.AsSpan(before.Length), out _, out _);
        after.CopyTo(message.AsSpan(message.Length - after.Length));
        return message;
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var message in _outbox.Reader.ReadAllAsync(_gone.Token))
            {
                await _socket.SendAsync(message, binary: false, _gone.Token);
                Interlocked.Increment(ref _left);
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            Dispose();
        }
    }

    private async Task ReceiveAsync(Action<LineEvent> onNews)
    {
        AiError? why = OpenAiErrors.CutOff;
        var billed = false;
        try
        {
            while (await _socket.ReceiveAsync(_gone.Token) is { Kind: not LiveMessageKind.Closed } message)
            {
                Volatile.Write(ref _lastNews, _clock.GetTimestamp());
                if (TrySound(message, out var sound, out var bytes)) onNews(new LineEvent(LineNews.Sound, Sound: sound, Bytes: bytes));
                else if (Parse(message) is { } other)
                {
                    using (other) billed = Read(other.RootElement, onNews, ref why);
                    if (billed) break;
                }
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Lost. The reason is the one set above.
        }
        catch (Exception error)
        {
            Log.Error("live voice", error);
        }
        // Without the final bill the clock has to do.
        if (!billed) Count(OpenFor, guessed: true);
        if (why is not null) Log.Warn($"OpenAI: the live voice ended, {why.Code}");
        _outbox.Writer.TryComplete();
        onNews(new LineEvent(LineNews.Ended, Error: why));
        await _socket.DisposeAsync();
    }

    /// <summary>True when the session is over. Kinds of messages that do not matter to us, or are new, are passed over.</summary>
    private bool Read(JsonElement message, Action<LineEvent> onNews, ref AiError? why)
    {
        switch (message.Text("type"))
        {
            case "session.input_transcript.delta": onNews(new LineEvent(LineNews.Heard, message.Text("delta"))); break;
            case "session.output_transcript.delta": onNews(new LineEvent(LineNews.Said, message.Text("delta"))); break;
            case "session.delegation.created" when message.Inner("delegation").Text("id").Length > 0: onNews(new LineEvent(LineNews.Delegated, message.Inner("delegation").Text("id"))); break;
            case "session.usage.updated": Count(message.Inner("usage").Number("seconds")); break;
            case "error":
                onNews(new LineEvent(LineNews.Trouble, message.Inner("error").Text("client_event_id"), Error: OpenAiCalls.Failed(OpenAiErrors.From(OpenAiErrors.Read(message), 0)).Error));
                break;
            case "session.closed":
                Count(message.Inner("usage").Number("seconds") is > 0 and var seconds ? seconds : OpenFor);
                why = message.Text("reason") switch
                {
                    "close_requested" or "expired" => null,
                    "content" => OpenAiErrors.From(new OpenAiErrors.Said("content", "", ""), 0),
                    _ => OpenAiErrors.CutOff,
                };
                return true;
        }
        return false;
    }

    /// <summary>
    /// OpenAI reports the whole session every time, we pass on what is new. Much more than our own clock says is a mistake,
    /// and it would stay in the driver's books.
    /// </summary>
    private void Count(long reported, bool guessed = false)
    {
        int before, seconds = (int)Math.Min(reported, OpenFor + 30);
        do
        {
            before = Volatile.Read(ref _counted);
            if (seconds <= before) return;
        }
        while (Interlocked.CompareExchange(ref _counted, seconds, before) != before);
        _spending.Add(new AiUsage(OpenAiModels.Key, _model, Seconds: seconds - before, Guessed: guessed));
    }

    /// <summary>Null for everything that is not JSON.</summary>
    private static JsonDocument? Parse(LiveMessage message)
    {
        try
        {
            return message.Kind == LiveMessageKind.Text ? JsonDocument.Parse(message.Data) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sound comes ten times a second, silence included, so it is read without building a document, and pure silence is
    /// recognised by its letters: zeros are nothing but "A".
    /// </summary>
    private static bool TrySound(LiveMessage message, out byte[]? sound, out int bytes)
    {
        (sound, bytes) = (null, 0);
        if (message.Kind != LiveMessageKind.Text) return false;
        try
        {
            var reader = new Utf8JsonReader(message.Data.Span);
            var isSound = false;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var isType = reader.ValueTextEquals("type"u8);
                var isDelta = reader.ValueTextEquals("delta"u8);
                reader.Read();
                if (isType && !(isSound = reader.TokenType == JsonTokenType.String && reader.ValueTextEquals("session.output_audio.delta"u8))) return false;
                if (isDelta && reader.TokenType == JsonTokenType.String)
                {
                    if (reader.ValueSpan.TrimEnd((byte)'=').IndexOfAnyExcept((byte)'A') < 0) bytes = Base64.GetMaxDecodedFromUtf8Length(reader.ValueSpan.Length);
                    else if (reader.TryGetBytesFromBase64(out sound)) bytes = sound.Length;
                }
                else reader.TrySkip();
            }
            return isSound;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
