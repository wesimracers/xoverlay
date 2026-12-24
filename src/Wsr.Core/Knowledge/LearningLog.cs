using System.Globalization;
using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>
/// What of the old telemetry has been read already, in a small file: every car on every track once, and how much on this
/// evening. An evening ends at six in the morning. No names of people or folders are in it.
/// </summary>
internal sealed class LearningLog
{
    private const int EveningEnds = 6;
    private readonly string _file;
    private readonly HashSet<string> _done = [];
    private DateTime _evening;
    private long _bytes;
    private Whole? _whole;

    /// <summary>What there was when all of it had been read.</summary>
    /// <param name="Evening">When that was.</param>
    /// <param name="IsEverything">False: some of it was from cars that nobody knows yet, and is worth another look one day.</param>
    public sealed record Whole(DateTime Evening, int Sessions, int Cars, int Tracks, bool IsEverything);

    /// <param name="now">When there is no file yet, the app is new here: what the games write from now on is learned while it is driven.</param>
    public LearningLog(string file, DateTimeOffset now)
    {
        (_file, Since) = (file, now);
        foreach (var line in SafeFile.Read(file, bytes => Encoding.UTF8.GetString(bytes).Split('\n')) ?? [])
        {
            switch (line.TrimEnd('\r').Split('\t'))
            {
                case ["since", var when] when DateTimeOffset.TryParse(when, CultureInfo.InvariantCulture, out var since): Since = since; break;
                case ["evening", var day, var bytes] when DateTime.TryParse(day, CultureInfo.InvariantCulture, out var evening) && long.TryParse(bytes, out var many): (_evening, _bytes) = (evening, many); break;
                case ["done", var name]: _done.Add(name); break;
                case ["all", var day, var sessions, var cars, var tracks, var known] when DateTime.TryParse(day, CultureInfo.InvariantCulture, out var then) && int.TryParse(sessions, out var a) && int.TryParse(cars, out var b) && int.TryParse(tracks, out var c):
                    _whole = new Whole(then, a, b, c, known == "yes");
                    break;
            }
        }
        if (Since == now) Keep();
    }

    /// <summary>When this app came. Only what is older is old telemetry.</summary>
    public DateTimeOffset Since { get; }

    /// <summary>Null while there is something left.</summary>
    public Whole? All => _whole;

    /// <summary>Nothing is left to do on this evening.</summary>
    public bool IsOver(DateTimeOffset now) => _whole is { } whole && (whole.IsEverything || whole.Evening == EveningOf(now));

    public bool IsDone(string name) => _done.Contains(name);

    public void Finish(DateTimeOffset now, int sessions, int cars, int tracks, bool isEverything)
    {
        _whole = new Whole(EveningOf(now), sessions, cars, tracks, isEverything);
        Keep();
    }

    public void Finish(string name)
    {
        if (_done.Add(name)) Keep();
    }

    /// <summary>Everything may be read once more.</summary>
    public void Forget()
    {
        _done.Clear();
        _whole = null;
        Keep();
    }

    /// <summary>Bytes read on this evening.</summary>
    public long ReadOn(DateTimeOffset now) => _evening == EveningOf(now) ? _bytes : 0;

    public void Note(DateTimeOffset now, long bytes)
    {
        (_evening, _bytes) = (EveningOf(now), ReadOn(now) + bytes);
        Keep();
    }

    private static DateTime EveningOf(DateTimeOffset now) => now.AddHours(-EveningEnds).Date;

    private void Keep()
    {
        var text = new StringBuilder($"since\t{Since:O}\nevening\t{_evening:yyyy-MM-dd}\t{_bytes}\n");
        if (_whole is { } whole) text.Append($"all\t{whole.Evening:yyyy-MM-dd}\t{whole.Sessions}\t{whole.Cars}\t{whole.Tracks}\t{(whole.IsEverything ? "yes" : "no")}\n");
        foreach (var name in _done.Order(StringComparer.Ordinal)) text.Append($"done\t{name}\n");
        try
        {
            SafeFile.Write(_file, Encoding.UTF8.GetBytes(text.ToString()), keepOld: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Then some of it is read twice, and teaches nothing new.
            Log.Error("noting what was read", error);
        }
    }
}
