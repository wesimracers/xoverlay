using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// The drives that LMU itself records when that is switched on in its settings, one file for each. They hold what the live data
/// leaves out: the whole setup with its limits. Files are opened for a moment and one after the other on the worker, and
/// never changed.
/// </summary>
/// <param name="userData">LMU's folder "UserData", empty while nobody knows it.</param>
/// <param name="isDriving">The driver is on the track: then the newest file is left alone, for the game may want to write to it.</param>
public sealed class LmuRecording(Func<string> userData, CarNames cars, IWorker worker, Func<bool>? isDriving = null) : ITelemetryFiles
{
    /// <summary>Two files belong to one session when its clock began at the same moment.</summary>
    private static readonly TimeSpan SameStart = TimeSpan.FromMinutes(2);

    public async Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop)
    {
        var newest = await worker.RunAsync(() => Newest(files), stop).ConfigureAwait(false);
        var sessions = new List<(RecordedSession Session, Head Newest)>();
        foreach (var path in newest)
        {
            if (await worker.RunAsync(() => HeadOf(path), stop).ConfigureAwait(false) is not { } head) continue;
            var i = sessions.FindIndex(one => one.Newest.IsSameSession(head));
            if (i < 0) sessions.Add((new RecordedSession(head.At, head.Track, head.Car, head.Kind, [path]) { Setup = head.Setup }, head));
            else sessions[i] = (sessions[i].Session with { Files = [.. sessions[i].Session.Files, path], Setup = head.Setup }, head);
        }
        return [.. sessions.Select(one => one.Session).OrderByDescending(session => session.At)];
    }

    public async Task<IReadOnlyList<TelemetryHead>> HeadsAsync(CancellationToken stop)
    {
        var heads = new List<TelemetryHead>();
        foreach (var path in await worker.RunAsync(() => Newest(int.MaxValue), stop).ConfigureAwait(false))
            if (await worker.RunAsync(() => Read(path, drive => ShortHeadOf(path, drive)), stop).ConfigureAwait(false) is { } head) heads.Insert(0, head);
        return heads;
    }

    private TelemetryHead ShortHeadOf(string path, DriveFile drive) =>
        new(Sim.LeMansUltimate, drive.At, drive.At - TimeSpan.FromSeconds(drive.Time(0)), drive.Track, CarOf(drive), cars.Of(drive.Entry) is not null, path, new FileInfo(path).Length);

    public async Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop)
    {
        var laps = new List<RecordedLap>();
        foreach (var path in session.Files)
            laps.AddRange(await worker.RunAsync(() => Read(path, drive => new DriveLaps(drive, stop).Recorded(laps.Count == 0 ? 0 : laps[^1].Stint).ToList()) ?? [], stop).ConfigureAwait(false));
        return laps;
    }

    public async Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop)
    {
        var runs = new List<RecordedRun>();
        foreach (var path in session.Files)
            if (await worker.RunAsync(() => Read(path, drive => RunOf(drive, stop)), stop).ConfigureAwait(false) is { Laps.Count: > 0 } run) runs.Add(run);
        return runs;
    }

    /// <summary>Oldest first.</summary>
    private string[] Newest(int count)
    {
        try
        {
            var folder = userData() is { Length: > 0 } root ? new DirectoryInfo(Path.Combine(root, "Telemetry")) : null;
            if (folder is not { Exists: true }) return [];
            var newest = folder.EnumerateFiles("*.duckdb").Where(CloudFile.IsHere).OrderByDescending(file => file.LastWriteTimeUtc).Skip(isDriving?.Invoke() == true ? 1 : 0);
            return [.. newest.Take(count).Reverse().Select(file => file.FullName)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("LMU's recordings", error);
            return [];
        }
    }

    /// <summary>Whatever is wrong with a file harms nothing but the file: it is left out.</summary>
    private static T? Read<T>(string path, Func<DriveFile, T> read) where T : class
    {
        try
        {
            using var drive = DriveFile.Open(path);
            return drive is null ? null : read(drive);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or JsonException)
        {
            Log.Error("an LMU recording cannot be read", error);
            return null;
        }
    }

    private Head? HeadOf(string path) => Read(path, drive => new Head(drive.At, drive.At - TimeSpan.FromSeconds(drive.Time(0)), drive.Track, CarOf(drive), EngineReader.NameOf(drive.Kind), SetupOf(drive)));

    /// <summary>The car when it was on track in this app once, else the name of the entry.</summary>
    private string CarOf(DriveFile drive) => cars.Of(drive.Entry) ?? drive.Entry;

    private SetupSheet? SetupOf(DriveFile drive) => drive.Setup.Length == 0 ? null : SvmFile.ReadRecorded(drive.Setup, CarOf(drive), "");

    private RecordedRun RunOf(DriveFile drive, CancellationToken stop)
    {
        var (setup, laps) = (SetupOf(drive), new DriveLaps(drive, stop));
        var track = new TrackInfo { Key = EngineReader.KeyOf(Sim.LeMansUltimate, drive.Track), Name = drive.Track, LengthMetres = (float)laps.Length };
        // The file does not say which version of the game wrote it.
        var car = new PlayerCarInfo { Path = cars.Of(drive.Entry) ?? "", Name = CarOf(drive) };
        return new RecordedRun(drive.At, drive.Kind, "", track, car, PrintOf(setup), laps.Driven(WheelRange(setup), setup)) { Class = drive.Class, Setup = setup };
    }

    /// <summary>"524deg (18.5deg)", "584 (20.3) deg": from end to end, and what the front wheels make of it.</summary>
    internal static double WheelRange(SetupSheet? setup)
    {
        var text = setup?.Values.GetValueOrDefault("CONTROLS/SteerLock") ?? "";
        var digits = text.AsSpan().IndexOfAnyExceptInRange('0', '9');
        return int.TryParse(digits < 0 ? text : text.AsSpan(0, digits), out var degrees) && degrees > 0 ? double.DegreesToRadians(degrees) : double.NaN;
    }

    /// <summary>From the positions, not from the texts: those are in the language of the game.</summary>
    internal static long PrintOf(SetupSheet? setup)
    {
        if (setup is null) return 0;
        var text = string.Join('\n', setup.Positions.Where(item => !SvmFile.IsRaceChoice(item.Key)).OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => $"{item.Key}={item.Value.Now}"));
        return Math.Max(1, BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text))) & long.MaxValue);
    }

    private sealed record Head(DateTimeOffset At, DateTimeOffset Began, string Track, string Car, string Kind, SetupSheet? Setup)
    {
        public bool IsSameSession(Head later) => Track == later.Track && Car == later.Car && Kind == later.Kind && (later.Began - Began).Duration() < SameStart;
    }
}
