using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// YouTube gives a Google project 10,000 units a day. Opening the chat costs five of them and lasts about ten seconds, so
/// reading without a break ends after six hours. This spreads what is left over the time that is left: a race of 24 hours
/// has chat to the end, only with short pauses, and nothing is lost in a pause. The count is kept on disk, because the app
/// may start several times a day. Reading, answers and the chat page use it at the same time.
/// </summary>
public sealed class YouTubeBudget
{
    public const int PerDay = 10_000, PerOpening = 5, PerMessage = 20;
    /// <summary>For twenty answers and the look-ups.</summary>
    private const int KeptBack = 600;
    /// <summary>YouTube counts searches on their own: 100 a day.</summary>
    private const int SearchesPerDay = 95;
    private const int WrittenAhead = 50;
    private const double ShortestCycle = 11;
    private static readonly TimeZoneInfo California = Zone();
    /// <summary>One for all, because they share one file.</summary>
    private static readonly Lock Gate = new();
    private readonly string _path, _key, _project;
    private readonly TimeProvider _time;
    private DateOnly _day;
    private int _used, _searches, _written;

    /// <param name="path">File for the count.</param>
    /// <param name="key">Key or client id: another project has its own units.</param>
    public YouTubeBudget(string path, string key, TimeProvider time)
    {
        (_path, _key, _time) = (path, key, time);
        _project = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 4));
        _day = Today;
        if (SafeFile.Read(path, bytes => (object)Json.Parse(bytes)) is not System.Text.Json.JsonElement kept || kept.Text("project") != _project || kept.Text("day") != $"{_day:yyyy-MM-dd}") return;
        _written = _used = (int)Math.Clamp(kept.Number("used"), 0, PerDay);
        _searches = (int)Math.Clamp(kept.Number("searches"), 0, SearchesPerDay);
    }

    public bool IsFor(string key) => key == _key;

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), California).Date);

    /// <summary>Units used since midnight in California.</summary>
    public int Used
    {
        get
        {
            lock (Gate)
            {
                TurnPage();
                return _used;
            }
        }
    }

    public void Spend(int units)
    {
        lock (Gate)
        {
            TurnPage();
            _used = Math.Min(PerDay, _used + units);
            if (_used > _written) Write();
        }
    }

    public bool MaySearch
    {
        get
        {
            lock (Gate)
            {
                TurnPage();
                return _searches < SearchesPerDay;
            }
        }
    }

    /// <param name="wasLast">YouTube says that none is left; somebody else uses the same project.</param>
    public void Searched(bool wasLast = false)
    {
        lock (Gate)
        {
            _searches = wasLast ? SearchesPerDay : _searches + 1;
            Write();
        }
    }

    /// <summary>The same for the units.</summary>
    public void Drain() => Spend(Math.Max(0, PerDay - Used));

    /// <summary>Seconds from one opening of the chat to the next, so that the units last until <paramref name="end"/>, or until YouTube gives new ones.</summary>
    public double Cycle(DateTimeOffset end)
    {
        var now = _time.GetUtcNow();
        var reset = NextReset(now);
        var openings = Math.Max(1, (PerDay - KeptBack - Used) / PerOpening);
        return Math.Max(ShortestCycle, ((end < reset ? end : reset) - now).TotalSeconds / openings);
    }

    /// <summary>Midnight in California, summer time included.</summary>
    public static DateTimeOffset NextReset(DateTimeOffset now)
    {
        var tomorrow = TimeZoneInfo.ConvertTime(now, California).Date.AddDays(1);
        return new DateTimeOffset(tomorrow, California.GetUtcOffset(tomorrow));
    }

    private void TurnPage()
    {
        if (Today is var today && today == _day) return;
        (_day, _used, _searches, _written) = (today, 0, 0, 0);
    }

    /// <summary>Writes a little more than was used: after a crash the count may be too high, never too low.</summary>
    private void Write()
    {
        var ahead = Math.Min(PerDay, _used + WrittenAhead);
        try
        {
            SafeFile.Write(_path, Json.Write(json =>
            {
                json.WriteString("project", _project);
                json.WriteString("day", $"{_day:yyyy-MM-dd}");
                json.WriteNumber("used", ahead);
                json.WriteNumber("searches", _searches);
            }), keepOld: false);
            _written = ahead;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving the YouTube count", error);
        }
    }

    private static TimeZoneInfo Zone() =>
        TimeZoneInfo.TryFindSystemTimeZoneById("Pacific Standard Time", out var zone) || TimeZoneInfo.TryFindSystemTimeZoneById("America/Los_Angeles", out zone) ? zone
            : TimeZoneInfo.CreateCustomTimeZone("California", TimeSpan.FromHours(-8), null, null);
}
