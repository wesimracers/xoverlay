using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>
/// Everything the app remembers, in one folder: what it learned (knowledge), recordings, the list of past sessions
/// (history), numbers for summaries, marked drivers and reports. It follows the race on the race thread and writes on the worker.
/// </summary>
public sealed class RaceMemory : IPastRaces, IDisposable
{
    private const int LeastLapsForNumbers = 11, MostReports = 30;
    private const double MarkSeconds = 30, ReportSeconds = 120;
    private readonly string _folder;
    private readonly IWorker _worker;
    private readonly SessionNotes _notes = new();
    private RaceState? _race;
    private long _seenEvent;
    private RaceInfo _present = RaceInfo.Empty;
    private int _me;
    private long _recorded = -1;
    private volatile bool _numbers = true;

    public RaceMemory(string folder, IWorker worker)
    {
        (_folder, _worker) = (folder, worker);
        Knowledge = new KnowledgeStore(Path.Combine(folder, "knowledge"), worker);
        Recorder = new Recorder(Path.Combine(folder, "recordings"), worker);
        History = new HistoryStore(Path.Combine(folder, "history"), worker);
        Marks = new DriverMarks(folder, worker);
    }

    public KnowledgeStore Knowledge { get; }
    public Recorder Recorder { get; }
    public HistoryStore History { get; }
    public DriverMarks Marks { get; }

    IReadOnlyList<SessionRecord> IPastRaces.Sessions => History.All;
    SessionRecord? IPastRaces.Open(string id) => History.Open(id);
    RecorderStatus IPastRaces.Recording => Recorder.Status;
    public string Recordings => Recorder.Folder;
    public string Reports => Path.Combine(_folder, "reports");

    /// <summary>Bytes of all recordings, 0 until they have been counted.</summary>
    public long Recorded
    {
        get
        {
            if (Interlocked.CompareExchange(ref _recorded, 0, -1) == -1) CountRecorded();
            return Interlocked.Read(ref _recorded);
        }
    }

    /// <summary>Who is there right now. What happened so far comes with the entry at the end. Any thread: the lists are replaced, never changed.</summary>
    public SessionRecord? Running
    {
        get
        {
            var info = _present;
            if (_race is not { } race || info.SessionId == 0 || !race.Live) return null;
            var me = info.Driver(_me);
            var people = SessionNotes.Present(info).Concat(race.Session.IsRace ? race.Entrants.All : []).DistinctBy(entrant => (entrant.DriverId, entrant.Name, entrant.Car)).Where(entrant => entrant.Car != _me);
            return new SessionRecord
            {
                At = DateTimeOffset.Now, Sim = info.Sim, Kind = race.Session.Kind, Track = SessionNotes.TrackName(info.Track), TrackKey = info.Track.Key, Car = info.PlayerCar.Name, CarPath = info.PlayerCar.Path, Class = me?.ClassName ?? "",
                People = [.. people.Select(entrant => new Person(entrant.DriverId, entrant.Name, entrant.TeamName, entrant.CarNumber, entrant.ClassName, 0, [])).OrderByDescending(person => person.Class == me?.ClassName).ThenBy(person => person.Class, StringComparer.Ordinal).ThenBy(person => person.Name, StringComparer.OrdinalIgnoreCase)],
            };
        }
    }

    /// <summary>Forgets a session: its entry, its recordings with the marked moments, and the numbers and texts about it. Marked drivers stay marked.</summary>
    public void Erase(SessionRecord session)
    {
        History.Erase(session.Id);
        _worker.Run(() =>
        {
            foreach (var file in session.Recordings.Concat(session.Marks.Select(mark => mark.Clip))) TryDelete(Path.Combine(Recorder.Folder, Path.GetFileName(file)));
            var summaries = Path.Combine(_folder, "summaries");
            if (session.Numbers.Length > 0 && Path.GetDirectoryName(Path.Combine(summaries, session.Numbers)) is { } place && Directory.Exists(place))
                foreach (var file in Directory.EnumerateFiles(place, Path.GetFileNameWithoutExtension(session.Numbers) + ".*").ToList()) TryDelete(file);
        });
        CountRecorded();
    }

    /// <summary>Forgets all sessions. The recording that is running stays.</summary>
    public void EraseAll()
    {
        History.EraseAll();
        _worker.Run(() =>
        {
            RecordingFolder.MakeRoom(Recorder.Folder, 0, inUse: Path.Combine(Recorder.Folder, Recorder.Status.File));
            var summaries = Path.Combine(_folder, "summaries");
            if (Directory.Exists(summaries)) Directory.Delete(summaries, recursive: true);
        });
        CountRecorded();
    }

    private void CountRecorded() => _worker.Run(() => Interlocked.Exchange(ref _recorded, RecordingFolder.All(Recorder.Folder).Sum(file => file.Length)));

    public void Apply(AppSettings settings)
    {
        Recorder.Set(settings.Recording.On, Math.Max(100, settings.Recording.MaxTotalMb) * 1048576L);
        _numbers = settings.SetupLab.Summaries;
    }

    // ---- race thread ----

    /// <summary>Every frame, just before the race state gets it.</summary>
    public void Before(RaceState race, Frame frame, RaceInfo info)
    {
        if (_race is null)
        {
            _race = race;
            race.Ending += Finish;
            race.Kept += KeepSoFar;
        }
        Recorder.Before(race, frame, info);
    }

    /// <summary>Every frame, when the race state is up to date.</summary>
    public void After(RaceState race)
    {
        _notes.Follow(race);
        (_present, _me) = (race.Info, race.Me);
        while (race.Events.TryNext(ref _seenEvent, out var happened))
            if (happened.Kind == RaceEventKind.DriverMark) Mark(race);
        Recorder.After(race);
    }

    /// <summary>The last half minute goes into a file of its own, so that it is there also when nothing is recorded or the recording is gone one day.</summary>
    private void Mark(RaceState race)
    {
        var clip = $"{DateTime.Now:yyMMdd-HHmmss}_moment_marked{RecordingFile.Ending}";
        _notes.Mark(race, clip);
        Recorder.KeepLonger();
        Recorder.Save(Path.Combine(Recorder.Folder, clip), MarkSeconds, nameless: false);
    }

    /// <summary>The game has closed. Perhaps the session goes on, perhaps this was the last we saw of it: the entry is written now and once more at the end.</summary>
    private void KeepSoFar(RaceState race)
    {
        Recorder.HandOver();
        Store(race, () => Recorder.Status.File);
    }

    private void Finish(RaceState race)
    {
        Recorder.End();
        Store(race, () => Recorder.LastFile);
    }

    private void Store(RaceState race, Func<string> recording)
    {
        if (!_notes.Counts(race)) return;
        var record = _notes.Record(race);
        var numbers = _numbers && race.Laps[_notes.Me].All.Length >= LeastLapsForNumbers ? SessionNumbers.Of(race, _notes.Me, record) : null;
        if (numbers is not null) record = record with { Numbers = Path.Combine(FileName.From(record.Track), FileName.From(record.Car), record.Id + ".json") };
        History.Add(record, entry => recording() is { Length: > 0 } file ? entry with { Recordings = [file] } : entry);
        CountRecorded();
        if (numbers is null) return;
        _worker.Run(() => SafeFile.Write(Path.Combine(_folder, "summaries", record.Numbers), JsonSerializer.SerializeToUtf8Bytes(numbers, SessionNumbersJson.Default.SessionNumbers), keepOld: false));
    }

    /// <summary>
    /// "This looks wrong": the last two minutes and what the overlays said, in a folder that can be given to others. Nothing
    /// in it tells who drove.
    /// </summary>
    /// <param name="what">What looked wrong, "relative:12" for an overlay and a car, or empty.</param>
    /// <param name="shown">The texts on the screen.</param>
    /// <param name="done">On the worker, with the folder, or null when it did not work.</param>
    public void Report(RaceState race, string what, IReadOnlyList<ShownText> shown, Action<string?> done)
    {
        var folder = Path.Combine(Reports, $"{DateTime.Now:yyMMdd-HHmmss}_{FileName.From(what.Length == 0 ? "report" : what)}");
        var (info, facts) = (race.Info, ReportText.Facts(race, what));
        Recorder.Save(Path.Combine(folder, "last-minutes" + RecordingFile.Ending), ReportSeconds, nameless: true);
        _worker.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "report.txt"), ReportText.Write(what, facts, shown, info));
                foreach (var old in Directory.EnumerateDirectories(Reports).OrderDescending(StringComparer.Ordinal).Skip(MostReports)) Directory.Delete(old, recursive: true);
                done(folder);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("saving a report", error);
                done(null);
            }
        });
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("erasing a session", error);
        }
    }

    public void Dispose() => Recorder.Dispose();
}
