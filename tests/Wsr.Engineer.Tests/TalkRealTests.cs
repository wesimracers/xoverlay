using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>
/// The real parts together, on real threads and in real time: radio, speaker, microphone, the voice of ears and mouth, the
/// brains, the race picture and the book of costs. Only the internet, the sound card and the game are stand-ins.
/// </summary>
[Collection(FactTests.FactsCollection.Name)]
public sealed class TalkRealTests
{
    [Fact]
    public async Task A_question_goes_all_the_way_and_every_cent_of_it_is_in_the_book()
    {
        await using var car = new RealCar();
        await car.AskAsync("How many positions have I gained compared to where I would like to be?");
        await Tones.Until(() => car.Radio.State == LineState.Thinking || car.Grok.Answers > 0, "he thinks");
        await Tones.Until(() => car.Radio.State == LineState.Silent && car.Radio.Last is not null, "the answer", 8);
        Assert.StartsWith("You are P", car.Radio.Last!.Text, StringComparison.Ordinal);
        Assert.True(car.Radio.Last.Whole);
        Assert.Contains(car.Radio.Last.Facts, fact => fact.Path == "me.place");
        Assert.Equal([car.Radio.Last.Text], car.Grok.Spoken.Where(text => text != "Checking."));
        // The sound went through mixer and speaker.
        Assert.True(Tones.Strength(car.Sound.HeardOn("headset"), 440) > 0.001);
        Assert.Equal(car.Grok.Bill, car.Costs.Session.Usd, 6);
        Assert.True(car.Costs.Session.Usd > 0);
    }

    /// <summary>WSR_REAL_SECONDS=300 goes on for longer, WSR_FIRST chooses another evening.</summary>
    [Fact]
    public async Task On_a_bad_day_of_the_service_nothing_wrong_is_said_nothing_hangs_and_nothing_stays_open()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("WSR_REAL_SECONDS"), out var chosen) ? chosen : 4;
        var random = new Random(int.TryParse(Environment.GetEnvironmentVariable("WSR_FIRST"), out var seed) ? seed : 1);
        var faults = new ConcurrentQueue<string>();
        // Other tests run at the same time and make faults of their own.
        void Read(string line)
        {
            if (line.Contains("engineer: ", StringComparison.Ordinal) && line.Contains(" error ", StringComparison.Ordinal)) faults.Enqueue(line);
        }

        Log.Written += Read;
        try
        {
            var car = new RealCar { Grok = { Trouble = 0.25, Chance = new Random(random.Next()) } };
            for (var (clock, questions) = (Stopwatch.StartNew(), 0); clock.Elapsed.TotalSeconds < seconds;)
            {
                switch (random.Next(8))
                {
                    case < 4: await car.AskAsync($"Is number {++questions} of my questions a good one?", held: random.Next(20, 700)); break;
                    case 4:
                        var line = new Line("fuel.low", random.Next(0, 4), "Fuel is low. Think of it.", [], 2);
                        car.Radio.Say(new Call("fuel.low", new FactSheet(new(true, true), true), Until: car.Race.Clock + 5, Line: line));
                        break;
                    case 5: car.Radio.Stop(); break;
                    case 6 when random.Next(3) == 0: car.Radio.Use(car.Setup(random.Next(3) == 0 ? "windows" : "xai", (Character)random.Next(3))); break;
                    case 7: car.Radio.Tick(); break;
                }
                await Task.Delay(random.Next(5, random.Next(3) == 0 ? 2500 : 400));
            }
            car.Radio.Up();
            await Tones.Until(() => car.Radio.State == LineState.Silent, "he comes to rest", 60);
            await car.DisposeAsync();
            // It was a day with some work in it.
            Assert.True(car.Grok.Answers > seconds / 10 && car.Grok.Spoken.Count + car.Windows.Said.Count > seconds / 10, $"only {car.Grok.Answers} answers");
            Assert.DoesNotContain(car.Grok.Spoken.Concat(car.Windows.Said), text => text.Contains(PretendGrok.Wrong, StringComparison.Ordinal));
            await Tones.Until(() => car.Grok.Ears == 0, "the ears are closed");
            await Tones.Until(() => car.Sound.Open == 0, "speaker and microphone are closed", 8);
            // What was broken off is an estimate, and never one that is too low: the driver's limit rests on it.
            Assert.True(car.Costs.Session.Usd > car.Grok.Bill - 0.000_01m, $"the book has {car.Costs.Session.Usd}, the bill says {car.Grok.Bill}");
            Assert.True(faults.IsEmpty, string.Join('\n', faults));
        }
        finally
        {
            Log.Written -= Read;
        }
    }
}

/// <summary>A car with everything of the engineer in it that is real, and a race that stands still in its tenth minute.</summary>
internal sealed class RealCar : IAsyncDisposable
{
    /// <summary>Nobody has a key for OpenAI here.</summary>
    private static readonly OtherParts Others = new(_ => null!, () => null!, () => null!, () => null!, () => null!);
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-real-").FullName;
    private readonly LocalVoice _voice;

    public RealCar()
    {
        Sound.Plug("headset");
        _voice = new LocalVoice(() => Windows);
        Costs = new CostBook(_folder, () => new EngineerSettings());
        Radio = new Radio(new Audio.Speaker(Sound) { KeepOpen = 0.3 }, new Microphone(Sound), Race, Setup("xai", Character.CalmPro));
    }

    public PretendGrok Grok { get; } = new();
    public FakeSound Sound { get; } = new();
    public FakeEngine Windows { get; } = new(24_000, new VoiceInfo("one", "One", ["en-US"], true));
    public StandingRace Race { get; } = new();
    public CostBook Costs { get; }
    public Radio Radio { get; }

    public RadioSetup Setup(string voice, Character character)
    {
        var settings = new EngineerSettings { Voice = new() { Provider = voice }, Character = character };
        var parts = new AiServices(Grok, new OtherAiKeys("openai", "openai-plan", "anthropic", "google"), Costs, Others with { WindowsMouth = () => _voice }).Make(settings);
        return new RadioSetup(parts, _voice, settings, new PictureRules(new Units(true, true), Names: true, BoughtSetups: false));
    }

    public async Task AskAsync(string question, int held = 400)
    {
        Grok.Saying = question;
        Radio.Down();
        for (var piece = 0; piece < Math.Max(1, held / 40); piece++)
        {
            Sound.Speak(Tones.Sine(300, 0.04, sampleRate: 16_000));
            await Task.Delay(Math.Min(held, 40));
        }
        Radio.Up();
    }

    public async ValueTask DisposeAsync()
    {
        await Radio.DisposeAsync();
        Costs.Dispose();
        Race.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}

/// <summary>One moment of an invented race. Its thread answers questions, one after the other.</summary>
internal sealed class StandingRace : IRaceAccess, IDisposable
{
    private readonly BlockingCollection<Action> _posts = [];
    private readonly RaceState _state = new(NoKnowledge.Instance);
    private readonly RaceSimulator _simulator = new(DemoScript.Dry);
    private readonly Frame _frame = new();

    public StandingRace() => new Thread(Run) { IsBackground = true }.Start();

    public double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Follow(Action<RaceState>? everyFrame)
    {
    }

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posts.TryAdd(() => answer.SetResult(question(_state)));
        return answer.Task.WaitAsync(stop);
    }

    private void Run()
    {
        while (_simulator.Time < 300)
        {
            _simulator.Step(0.2, _frame);
            _frame.Clock = _simulator.Time;
            _state.Update(_frame, _simulator.Info);
        }
        foreach (var post in _posts.GetConsumingEnumerable()) post();
    }

    public void Dispose() => _posts.CompleteAdding();
}

/// <summary>
/// xAI as our parts see it: it hears, speaks and thinks at its real addresses, and writes a bill. On a bad day it is late, falls
/// silent, breaks off, is overloaded or thinks of something that is not true.
/// </summary>
internal sealed class PretendGrok : IWeb
{
    /// <summary>Stands in every sentence that no fact shows.</summary>
    public const string Wrong = "engine trouble";
    private const decimal PerSecondHeard = 0.20m / 3600, PerLetter = 15m / 1_000_000, PerToken = 1.25m / 1_000_000, PerTokenKnown = 0.20m / 1_000_000;
    private readonly Lock _gate = new();
    private int _ears, _answers;
    /// <summary>The conversations it still has in its memory, with their length.</summary>
    private readonly Dictionary<string, int> _known = [];

    public double Trouble { get; set; }
    public Random Chance { get; set; } = new(1);
    public string Saying { get; set; } = "";
    public ConcurrentQueue<string> Spoken { get; } = new();
    public decimal Bill { get; private set; }
    /// <summary>Lines to the recogniser that are open.</summary>
    public int Ears => _ears;
    public int Answers => _answers;

    private void Charge(decimal usd)
    {
        lock (_gate) Bill += usd;
    }

    private (bool Late, bool Silent, bool Breaks) Day()
    {
        lock (_gate) return Chance.NextDouble() >= Trouble ? default : Chance.Next(3) switch { 0 => (true, false, false), 1 => (false, true, false), _ => (false, false, true) };
    }

    // ---- brain ----

    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        if (call.Method == "GET") return Wsr.Tests.FakeWeb.Reply(200, "{}");
        var day = Day();
        await Task.Delay(day.Late ? 2500 : 150, stop);
        if (day.Breaks && Chance.Next(2) == 0) return Wsr.Tests.FakeWeb.Reply(503, """{"error":{"code":"overloaded_error","message":"try later"}}""");
        Interlocked.Increment(ref _answers);
        var read = PriceOf(call.Body);
        var text = Trouble > 0 && Chance.Next(4) == 0 ? $"You have {Wrong}, two of six cylinders." : "You are {me.place}.";
        var body = new StreamedBody(stop);
        _ = WriteAsync();
        return new WebAnswer(200, [], body);

        async Task WriteAsync()
        {
            foreach (var word in text.Split(' '))
            {
                body.Write($$"""{"type":"response.output_text.delta","delta":{{JsonSerializer.Serialize(word + " ")}}}""");
                await Task.Delay(10, CancellationToken.None);
            }
            if (day.Silent || day.Breaks) Charge(read);
            if (day.Silent) return;
            if (!day.Breaks)
            {
                const long ticks = 12_345_678;
                Charge(ticks / 10_000_000_000m);
                body.Write($$$"""{"type":"response.completed","response":{"usage":{"input_tokens":900,"output_tokens":9,"total_tokens":909,"cost_in_usd_ticks":{{{ticks}}}},"output":[]}}""");
            }
            body.End();
        }
    }

    /// <summary>
    /// What it has read it charges for, also when the answer never comes to its end. A token has about four letters, and the
    /// beginning that it still knows from the last question costs less.
    /// </summary>
    private decimal PriceOf(ReadOnlyMemory<byte> question)
    {
        using var json = JsonDocument.Parse(question);
        var name = json.RootElement.GetProperty("prompt_cache_key").GetString()!;
        lock (_gate)
        {
            var known = Math.Min(question.Length, _known.GetValueOrDefault(name));
            _known[name] = question.Length;
            return (known / 4 * PerTokenKnown) + ((question.Length - known) / 4 * PerToken);
        }
    }

    /// <summary>A body that arrives entry by entry.</summary>
    private sealed class StreamedBody(CancellationToken stop) : Stream
    {
        private readonly Channel<byte[]> _pieces = Channel.CreateUnbounded<byte[]>();
        private ReadOnlyMemory<byte> _rest;

        public void Write(string entry) => _pieces.Writer.TryWrite(Encoding.UTF8.GetBytes($"data: {entry}\n\n"));
        public void End() => _pieces.Writer.TryComplete();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop);
            if (_rest.IsEmpty)
            {
                if (!await _pieces.Reader.WaitToReadAsync(both.Token) || !_pieces.Reader.TryRead(out var piece)) return 0;
                _rest = piece;
            }
            var count = Math.Min(buffer.Length, _rest.Length);
            _rest[..count].CopyTo(buffer);
            _rest = _rest[count..];
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // ---- ears and mouth ----

    public async Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        var day = Day();
        await Task.Delay(day.Late ? 1500 : 30, stop);
        if (day.Breaks && Chance.Next(2) == 0) throw new WebFault(WebFaultKind.NoConnection, "test");
        return address.Contains("/stt", StringComparison.Ordinal) ? new EarLine(this, day) : new MouthLine(this, day);
    }

    private abstract class Line : ILiveSocket
    {
        private readonly Channel<LiveMessage> _arriving = Channel.CreateUnbounded<LiveMessage>();
        private int _closed;

        protected bool IsClosed => _closed != 0;
        public int CloseCode => 0;
        public string CloseReason => "";

        protected void Say(string text) => _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Text, Encoding.UTF8.GetBytes(text)));

        protected void Close() => _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Closed, default));

        protected abstract void Take(ReadOnlyMemory<byte> data, bool binary);

        protected virtual void Closed()
        {
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            if (!IsClosed) Take(data, binary);
            return default;
        }

        public ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop) => _arriving.Reader.ReadAsync(stop);

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return default;
            Closed();
            Close();
            return default;
        }
    }

    private sealed class EarLine : Line
    {
        private readonly PretendGrok _grok;
        private readonly (bool Late, bool Silent, bool Breaks) _day;
        private int _bytes;

        public EarLine(PretendGrok grok, (bool, bool, bool) day)
        {
            (_grok, _day) = (grok, day);
            Interlocked.Increment(ref grok._ears);
            Say("""{"type":"transcript.created"}""");
        }

        protected override void Take(ReadOnlyMemory<byte> data, bool binary)
        {
            if (binary)
            {
                _bytes += data.Length;
                if (_day.Breaks && _bytes > 4000) Close();
                return;
            }
            var saying = _grok.Saying;
            _ = Task.Run(async () =>
            {
                await Task.Delay(_day.Late ? 2000 : 80);
                if (!_day.Silent) Say($$"""{"type":"transcript.done","text":{{JsonSerializer.Serialize(saying)}}}""");
            });
        }

        protected override void Closed()
        {
            Interlocked.Decrement(ref _grok._ears);
            _grok.Charge(_bytes / 32_000m * PerSecondHeard);
        }
    }

    private sealed class MouthLine(PretendGrok grok, (bool Late, bool Silent, bool Breaks) day) : Line
    {
        private string _text = "";

        protected override void Take(ReadOnlyMemory<byte> data, bool binary)
        {
            using var message = JsonDocument.Parse(data);
            if (message.RootElement.GetProperty("type").GetString() == "text.delta")
            {
                _text += message.RootElement.GetProperty("delta").GetString();
                return;
            }
            var text = _text;
            _text = "";
            grok.Spoken.Enqueue(text);
            _ = Task.Run(() => SpeakAsync(text));
        }

        private async Task SpeakAsync(string text)
        {
            await Task.Delay(day.Late ? 2000 : 60);
            if (day.Silent || IsClosed) return;
            grok.Charge(text.Length * PerLetter);
            var words = text.Split(' ').Length;
            for (var word = 0; word < words && !IsClosed; word++)
            {
                if (day.Breaks && word == words / 2)
                {
                    Close();
                    return;
                }
                var sound = Tones.Sine(440, 0.3);
                var bytes = new byte[sound.Length * 2];
                for (var i = 0; i < sound.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), sound[i]);
                Say($$"""{"type":"audio.delta","delta":"{{Convert.ToBase64String(bytes)}}"}""");
                await Task.Delay(15);
            }
            Say("""{"type":"audio.done"}""");
        }
    }
}
