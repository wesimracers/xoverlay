using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai;

/// <param name="About">Not all prices in it are known exactly: show it as "about".</param>
public readonly record struct Money(decimal Usd, bool About)
{
    public static Money operator +(Money a, Money b) => new(a.Usd + b.Usd, a.About || b.About);
}

/// <summary>
/// What the engineer costs, per session and per month. Every use is one line at the end of the file of its month,
/// "costs/2026-12.txt", written at once: nothing is lost in a crash. When the app runs twice, both write into the same file
/// and each of them counts what the other has spent.
/// </summary>
public sealed class CostBook : ISpending, IDisposable
{
    private readonly Lock _gate = new(), _file = new();
    private readonly string _folder;
    private readonly Func<EngineerSettings> _settings;
    private readonly TimeProvider _clock;
    private readonly Dictionary<(string Month, string Session), Money> _spent = [];
    private readonly List<(string Month, string Line)> _unwritten = [];
    /// <summary>Up to here the file of a month is in the sums.</summary>
    private readonly Dictionary<string, long> _counted = [];
    private string _session = NameOf(Guid.NewGuid().ToString());
    private bool _queued, _failing;

    /// <summary>Reads what was spent this month and the month before: a race may go on over New Year.</summary>
    public CostBook(string folder, Func<EngineerSettings> settings, TimeProvider? clock = null)
    {
        (_folder, _settings, _clock) = (Path.Combine(folder, "costs"), settings, clock ?? TimeProvider.System);
        Write();
    }

    /// <summary>Day of the price list. Prices change every few months, so show it beside the costs.</summary>
    public static DateOnly PricesOf => PriceList.Day;

    public Money Session
    {
        get
        {
            lock (_gate) return Sum(entry => entry.Session == _session);
        }
    }

    /// <summary>All that is known here. It never gets less while the app runs, whatever race or month begins: for whoever wants to know what something has cost.</summary>
    public Money All
    {
        get
        {
            lock (_gate) return Sum(static _ => true);
        }
    }

    public Money Month
    {
        get
        {
            var month = MonthOf(_clock.GetLocalNow());
            lock (_gate) return Sum(entry => entry.Month == month);
        }
    }

    public bool MaySpend
    {
        get
        {
            var limits = _settings();
            return Below(Session, limits.SessionLimit) && Below(Month, limits.MonthlyLimit);

            static bool Below(Money cost, float limit) => !(limit > 0) || (double)cost.Usd < limit;
        }
    }

    /// <summary>A race, a practice or an evening of testing begins.</summary>
    /// <param name="key">The same for the same session, also after the app was started again: then the sum goes on where it was.</param>
    public void StartSession(string key)
    {
        lock (_gate) _session = NameOf(key);
    }

    /// <summary>Never waits for the disk and never fails: it is called while answers and sound arrive.</summary>
    public void Add(AiUsage usage)
    {
        var now = _clock.GetLocalNow();
        var cost = PriceList.CostOf(usage, DateOnly.FromDateTime(now.DateTime));
        // Rounded here, so that the sum is the same when it is read from the file.
        cost = cost with { Usd = decimal.Round(cost.Usd, 8) };
        if (!IsPossible(cost.Usd)) return;
        lock (_gate)
        {
            Count((MonthOf(now), _session), cost);
            _unwritten.Add((MonthOf(now), string.Create(CultureInfo.InvariantCulture, $"\n{now:yyyy-MM-dd HH:mm:ss};{_session};{usage.Provider};{usage.Model};{cost.Usd:0.########};{(cost.About ? "about" : "exact")}")));
        }
        if (!Interlocked.Exchange(ref _queued, true)) ThreadPool.UnsafeQueueUserWorkItem(static book => book.Write(), this, preferLocal: false);
    }

    /// <summary>Writes what is still waiting.</summary>
    public void Dispose() => Write();

    /// <summary>One use costs cents. A number that makes no sense must not silence the engineer for the rest of the month.</summary>
    private static bool IsPossible(decimal usd) => usd is > 0 and < 1000;

    private static string NameOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..8];

    private static string MonthOf(DateTimeOffset day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private void Count((string Month, string Session) entry, Money cost) => _spent[entry] = _spent.GetValueOrDefault(entry) + cost;

    private Money Sum(Func<(string Month, string Session), bool> belongs) => _spent.Where(entry => belongs(entry.Key)).Aggregate(default(Money), (sum, entry) => sum + entry.Value);

    /// <summary>When the disk is full or the file is locked, the lines wait for the next time. The sums are right all the same.</summary>
    private void Write()
    {
        lock (_file)
        {
            Volatile.Write(ref _queued, false);
            try
            {
                var now = _clock.GetLocalNow();
                string[] months;
                lock (_gate) months = [.. _unwritten.Select(waiting => waiting.Month).Append(MonthOf(now.AddMonths(-1))).Append(MonthOf(now)).Distinct()];
                foreach (var month in months) Write(month);
                _failing = false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (!_failing) Log.Error("writing the costs", error);
                _failing = true;
            }
        }
    }

    /// <summary>First counts what others have written since the last time, then adds our own lines.</summary>
    private void Write(string month)
    {
        var path = Path.Combine(_folder, month + ".txt");
        var counted = _counted.GetValueOrDefault(month);
        string[] lines;
        lock (_gate) lines = [.. _unwritten.Where(waiting => waiting.Month == month).Select(waiting => waiting.Line)];
        if (lines.Length == 0 && (!File.Exists(path) || new FileInfo(path).Length == counted)) return;

        using var file = Open(path);
        var before = file.Length;
        var others = new byte[Math.Max(0, before - counted)];
        file.Seek(-others.Length, SeekOrigin.End);
        file.ReadExactly(others);
        try
        {
            file.Write(Encoding.UTF8.GetBytes((before == 0 ? "time;session;service;model;US dollars;exact or about" : "") + string.Concat(lines)));
        }
        catch (IOException)
        {
            // A full disk may have taken a part of the lines, and later all of them come again.
            file.SetLength(before);
            throw;
        }
        _counted[month] = file.Length;
        lock (_gate)
        {
            var written = lines.Length;
            _unwritten.RemoveAll(waiting => waiting.Month == month && written-- > 0);
            foreach (var line in Encoding.UTF8.GetString(others).Split('\n'))
                if (TryRead(line, out var session, out var cost)) Count((month, session), cost);
        }
    }

    /// <summary>For us alone, or the lines of two would mix. The other one needs it for a moment only.</summary>
    private static FileStream Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        for (var tries = 0; ; tries++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 0);
            }
            catch (IOException) when (tries < 40)
            {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>A line counts only when its last word is there. Without it, somebody was cut off while writing it.</summary>
    private static bool TryRead(string line, out string session, out Money cost)
    {
        (session, cost) = ("", default);
        if (line.Trim().Split(';') is not [_, var of, .., var usd, ("exact" or "about") and var how] || !decimal.TryParse(usd, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || !IsPossible(amount)) return false;
        (session, cost) = (of, new Money(amount, how == "about"));
        return true;
    }
}

/// <summary>What the services charge, in US dollars, from their own price pages.</summary>
internal static class PriceList
{
    public static readonly DateOnly Day = new(2026, 12, 23);

    /// <summary>Per million tokens. A price that comes later stands below the one it replaces.</summary>
    private static readonly Price[] Prices =
    [
        // Claude is told to keep everything in its cache for an hour, so that is the price for writing.
        new("anthropic", "claude-haiku-5-5", In: 0.10m, Cached: 0.01m, Write: 0.20m, Out: 0.50m) { LongFrom = 100_001, LongIn = 5, LongOut = 5 },
        new("anthropic", "claude-sonnet-5-6", In: 2, Cached: 0.10m, Write: 4, Out: 10),
        new("anthropic", "claude-sonnet-5-5", In: 2, Cached: 0.10m, Write: 4, Out: 10),
        new("anthropic", "claude-opus-5-6", In: 4, Cached: 0.20m, Write: 8, Out: 20),
        new("anthropic", "claude-opus-5-5", In: 4, Cached: 0.20m, Write: 8, Out: 20),
        new("anthropic", "claude-opus-5", In: 5, Cached: 0.50m, Write: 10, Out: 25),
        new("anthropic", "claude-opus-4-8", In: 5, Cached: 0.50m, Write: 10, Out: 25),
        new("anthropic", "claude-fable-5-2", In: 8, Cached: 0.20m, Write: 16, Out: 40),
        new("anthropic", "claude-fable-5-1", In: 10, Cached: 0.25m, Write: 20, Out: 50),
        new("anthropic", "claude-fable-5", In: 10, Cached: 1, Write: 20, Out: 50),

        new("google", "gemini-3.5-flash-lite", In: 0.30m, Cached: 0.03m, Out: 2.50m),
        new("google", "gemini-3.8-flash", In: 0.75m, Cached: 0.075m, Out: 3.75m),
        new("google", "gemini-3.8-flash", In: 1.50m, Cached: 0.15m, Out: 7.50m) { From = new(2027, 1, 1) },
        new("google", "gemini-helium", In: 1.50m, Cached: 0.075m, Out: 7.50m),
        new("google", "gemini-4-hydrogen", In: 1.50m, Cached: 0.075m, Out: 7.50m),
        new("google", "gemini-4-neon", In: 3, Cached: 0.15m, Out: 15),
        new("google", "gemini-4-carbon", In: 4, Cached: 0.20m, Out: 20),
        // From this day on writing into the cache costs a quarter more here, and Google does not say how much was written.
        new("google", "gemini-helium", In: 1.875m, Cached: 0.075m, Out: 7.50m) { From = new(2027, 1, 12), About = true },
        new("google", "gemini-4-hydrogen", In: 1.875m, Cached: 0.075m, Out: 7.50m) { From = new(2027, 1, 12), About = true },
        new("google", "gemini-4-neon", In: 3.75m, Cached: 0.15m, Out: 15) { From = new(2027, 1, 12), About = true },
        new("google", "gemini-4-carbon", In: 5, Cached: 0.20m, Out: 20) { From = new(2027, 1, 12), About = true },
        new("google", "gemini-transcribe-live-1") { Minute = 0.0064m },
        new("google", "gemini-3.8-flash-lite-tts", In: 0.50m) { AudioOut = 6 },
        new("google", "gemini-3.8-flash-lite-tts", In: 1) { AudioOut = 12, From = new(2027, 1, 1) },
        new("google", "gemini-3.8-flash-tts", In: 0.50m) { AudioOut = 9 },
        new("google", "gemini-3.8-flash-tts", In: 1) { AudioOut = 18, From = new(2027, 1, 1) },

        // Grok itself says what an answer has cost. These are for answers that were cut off.
        new("xai", "grok-4.3", In: 1.25m, Cached: 0.20m, Out: 2.50m) { LongFrom = 200_000, LongIn = 2, LongOut = 2 },
        new("xai", "grok-4.7", In: 2, Cached: 0.50m, Out: 6) { LongFrom = 200_000, LongIn = 2, LongOut = 2 },
        new("xai", "grok-stt") { Minute = 0.20m / 60 },
        new("xai", "grok-tts") { Letter = 15 },

        new("openai", "gpt-6-luna", In: 0.10m, Cached: 0.01m, Write: 0.125m, Out: 0.50m) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6.1-terra", In: 1, Cached: 0.05m, Write: 1.25m, Out: 5) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6.2-sol", In: 2, Cached: 0.10m, Write: 2.50m, Out: 10) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6.1-sol", In: 2, Cached: 0.10m, Write: 2.50m, Out: 10) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6-sol", In: 2, Cached: 0.20m, Write: 2.50m, Out: 10) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6.3-astra", In: 8, Cached: 0.40m, Write: 10, Out: 40) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6.2-astra", In: 8, Cached: 0.40m, Write: 10, Out: 40) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-6-astra", In: 10, Cached: 1, Write: 12.50m, Out: 50) { LongFrom = 272_001, LongIn = 2, LongOut = 1.5m },
        new("openai", "gpt-realtime-2.1", In: 4, Cached: 0.40m, Out: 24) { AudioIn = 32, AudioCached = 0.40m, AudioOut = 64 },
        new("openai", "gpt-realtime-2.1-mini", In: 0.60m, Cached: 0.06m, Out: 2.40m) { AudioIn = 10, AudioCached = 0.30m, AudioOut = 20 },
        new("openai", "gpt-live-1") { Minute = 0.05m },
        new("openai", "gpt-live-1.1") { Minute = 0.05m },
        new("openai", "gpt-live-1.2") { Minute = 0.05m },
        new("openai", "gpt-transcribe") { Minute = 0.0045m },
        new("openai", "gpt-live-transcribe") { Minute = 0.017m },
    ];

    /// <summary>
    /// A plan and Windows' own voice are not in the list: they cost nothing. An unknown model counts like the dearest one
    /// of its service, so that the driver's limit is reached too early and never too late.
    /// </summary>
    public static Money CostOf(AiUsage usage, DateOnly day)
    {
        if (usage.CostUsd is { } told) return new Money(told, usage.Guessed);
        var prices = Prices.Where(price => price.Provider == usage.Provider && price.From <= day).ToList();
        // On the faster machines everything costs so many times more.
        if (usage.Fast) return CostOf(usage with { Fast = false }, day) is var usual ? usual with { Usd = usual.Usd * (decimal)Math.Max(1, ModelTraits.Of(usage.Provider, usage.Model).FastTimes) } : default;
        return prices.FindLast(price => price.IsFor(usage.Model)) is { } known ? known.Of(usage) : prices.Select(price => price.Of(usage)).DefaultIfEmpty().MaxBy(cost => cost.Usd) with { About = true };
    }

    private sealed record Price(string Provider, string Model, decimal? In = null, decimal? Cached = null, decimal? Write = null, decimal? Out = null)
    {
        public DateOnly From { get; init; }
        public bool About { get; init; }
        /// <summary>From so many tokens in one question on, everything in it costs more.</summary>
        public long LongFrom { get; init; } = long.MaxValue;
        public decimal LongIn { get; init; }
        public decimal LongOut { get; init; }
        public decimal? AudioIn { get; init; }
        public decimal? AudioCached { get; init; }
        public decimal? AudioOut { get; init; }
        /// <summary>For one minute.</summary>
        public decimal? Minute { get; init; }
        /// <summary>For a million of them.</summary>
        public decimal? Letter { get; init; }

        /// <summary>"gpt-6-luna-2026-11-05" is "gpt-6-luna", but "claude-opus-5-7" is not "claude-opus-5".</summary>
        public bool IsFor(string model) => model.StartsWith(Model, StringComparison.Ordinal)
            && model[Model.Length..] is "" or "-latest" or "-preview" or ['-', >= '0' and <= '9', >= '0' and <= '9', >= '0' and <= '9', ..];

        public Money Of(AiUsage usage)
        {
            var about = About || usage.Guessed;
            var input = Part(usage.FreshTokens, In) + Part(usage.CachedTokens, Cached, In) + Part(usage.CacheWriteTokens, Write, In * 2);
            var output = Part(usage.OutputTokens, Out);
            if (usage.FreshTokens + usage.CachedTokens + usage.CacheWriteTokens >= LongFrom) (input, output) = (input * LongIn, output * LongOut);
            var audio = Part(usage.AudioInTokens, AudioIn) + Part(usage.CachedAudioTokens, AudioCached, AudioIn) + Part(usage.AudioOutTokens, AudioOut);
            var minutes = Part(usage.Seconds is > 0 and < 1e6 ? (decimal)usage.Seconds / 60 : 0, Minute);
            return new Money(((input + output + audio + Part(usage.Characters, Letter)) / 1_000_000) + minutes, about);

            // What has no price of its own counts with the dearer one beside it.
            decimal Part(decimal amount, decimal? price, decimal? instead = null)
            {
                if (amount <= 0) return 0;
                about |= price is null;
                return amount * (price ?? instead ?? 0);
            }
        }
    }
}
