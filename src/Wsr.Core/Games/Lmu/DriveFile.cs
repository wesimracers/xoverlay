using System.Globalization;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// One recording of LMU: a drive from the garage and back. Its clock is a signal like the others and has holes when the game
/// was too busy, so the time of anything has to be looked up there. A tick is a row of the clock.
/// </summary>
internal sealed class DriveFile : IDisposable
{
    private const string Clock = "GPS Time";
    private readonly FileStream _stream;
    private readonly DuckFile _file;
    private readonly Dictionary<string, string> _about = [];
    private readonly Dictionary<string, (double Rate, string Unit)> _signals = [];
    private readonly DuckColumn _clock;

    private DriveFile(FileStream stream)
    {
        (_stream, _file) = (stream, new DuckFile(stream));
        foreach (var (key, value) in _file.Texts("metadata", "key").Zip(_file.Texts("metadata", "value")))
            if (key is not ("DriverName" or "SteamID")) _about[key] = value;
        var (names, units) = (_file.Texts("channelsList", "channelName"), _file.Texts("channelsList", "unit"));
        if (_file.Column("channelsList", "frequency") is { } rates && rates.Rows == names.Count && units.Count == names.Count)
            for (var i = 0; i < names.Count; i++) _signals[names[i]] = (rates[i], units[i]);
        _clock = _file.Column(Clock) is { Rows: > 0 } clock && RateOf(Clock) > 0 ? clock : throw new InvalidDataException("The recording has no clock.");
        At = DateTimeOffset.TryParseExact(About("RecordingTime"), "yyyy-MM-ddTHH_mm_ssZ", null, DateTimeStyles.AssumeUniversal, out var at) ? at : File.GetLastWriteTimeUtc(stream.Name);
    }

    /// <summary>
    /// Null when the file is not for us: the game still writes it and lets nobody in, it was never finished because the game
    /// crashed (then a second file with the ending ".wal" is left over), or it is damaged. Only the last goes to the log.
    /// </summary>
    public static DriveFile? Open(string path)
    {
        if (new FileInfo(path + ".wal") is { Exists: true, Length: > 0 }) return null;
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            return new DriveFile(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            stream?.Dispose();
            return null;
        }
        catch (InvalidDataException error)
        {
            stream?.Dispose();
            Log.Warn($"an LMU recording cannot be read: {error.Message}");
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();

    public DateTimeOffset At { get; }
    /// <summary>The layout: the only name that tells two versions of a track apart, and the same as in the running game.</summary>
    public string Track => About("TrackLayout");
    /// <summary>Team, season and number, not the car: "Iron Dames 2025 #85:LM".</summary>
    public string Entry => About("CarName");
    public string Setup => About("CarSetup");

    public SessionKind Kind => About("SessionType") switch
    {
        ['P', ..] => SessionKind.Practice, ['Q', ..] => SessionKind.Qualifying, ['R', ..] => SessionKind.Race,
        ['W', ..] => SessionKind.WarmUp, ['T', ..] => SessionKind.Testing, _ => SessionKind.Unknown,
    };

    public long Ticks => _clock.Rows;
    public double TicksPerSecond => RateOf(Clock);
    /// <summary>Session time, the same clock as in the running game.</summary>
    public double Time(long tick) => _clock[tick];

    /// <summary>The first tick at or after this session time, <see cref="Ticks"/> when there is none.</summary>
    public long TickAt(double time)
    {
        var (low, high) = (0L, Ticks);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Time(middle) < time) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    public string UnitOf(string signal) => _signals.TryGetValue(signal, out var found) ? found.Unit : "";

    /// <summary>Null when this recording does not have it: the driver can take signals out, and LMU adds and moves some with its updates.</summary>
    public Signal? Find(string name, string column = "value")
    {
        if (_file.Column(name, column) is not { Rows: > 0 } values) return null;
        if (_file.Column(name, "ts") is { } times) return new Signal(this, values, 0, All(times));
        return RateOf(name) is > 0 and var rate ? new Signal(this, values, rate / TicksPerSecond, []) : null;
    }

    /// <summary>One signal for each wheel, empty when there is none.</summary>
    public Signal[] FindWheels(string name)
    {
        var wheels = Enumerable.Range(1, PlayerSample.Wheels).Select(i => Find(name, $"value{i}")).OfType<Signal>().ToArray();
        return wheels.Length == PlayerSample.Wheels ? wheels : [];
    }

    /// <summary>The changes of something that changes rarely, with their session times.</summary>
    public IReadOnlyList<(double At, double Value)> Changes(string name) =>
        _file.Column(name, "ts") is { } times && _file.Column(name) is { } values && times.Rows == values.Rows ? [.. All(times).Zip(All(values))] : [];

    private static double[] All(DuckColumn column)
    {
        const int most = 1_000_000;
        if (column.Rows > most) throw new InvalidDataException("The recording has too many changes.");
        var values = new double[column.Rows];
        for (var i = 0; i < values.Length; i++) values[i] = column[i];
        return values;
    }

    private string About(string key) => _about.GetValueOrDefault(key, "");

    private double RateOf(string signal) => _signals.TryGetValue(signal, out var found) ? found.Rate : 0;
}

/// <summary>A value over a whole drive, no matter whether the game stored it at a steady rate or only its changes.</summary>
/// <param name="rowsPerTick">0 for changes.</param>
internal sealed class Signal(DriveFile drive, DuckColumn values, double rowsPerTick, double[] changes)
{
    /// <summary>The value that was the newest at this tick.</summary>
    public double this[long tick] => values[rowsPerTick > 0 ? Math.Min((long)(tick * rowsPerTick), values.Rows - 1) : RowOfChange(tick)];

    /// <summary>In between two values.</summary>
    public double Between(double tick)
    {
        var row = tick * rowsPerTick;
        var first = (long)row;
        if (rowsPerTick == 0 || first + 1 >= values.Rows) return this[(long)tick];
        return values[first] + ((values[first + 1] - values[first]) * (row - first));
    }

    private long RowOfChange(long tick)
    {
        var place = Array.BinarySearch(changes, drive.Time(tick));
        return Math.Max(0, place < 0 ? ~place - 1 : place);
    }
}
