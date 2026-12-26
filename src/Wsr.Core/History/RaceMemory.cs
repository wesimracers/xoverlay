using System.Collections.Concurrent;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>What the engineer needs of the sessions that are over. All of it reads or writes files: only on the worker.</summary>
public interface IRaceArchive
{
    /// <summary>Goes up whenever a session is written down. Any thread.</summary>
    int Version { get; }

    /// <summary>With everything in them, the newest first, without the one that still goes on.</summary>
    IReadOnlyList<SessionRecord> Newest(int count);

    /// <summary>Its entry stays as it is. After a flag the others still come home, and that changes places and gaps.</summary>
    bool IsSettled(SessionRecord session);

    /// <summary>Its numbers as they stand in the file, null when there are none.</summary>
    string? NumbersOf(SessionRecord session);

    /// <summary>Its recording, null when there is none any more.</summary>
    string? RecordingOf(SessionRecord session);

    bool HasSummary(SessionRecord session);

    /// <summary>Puts a text beside the numbers, for people: the same name with another ending.</summary>
    void KeepSummary(SessionRecord session, string text);

    /// <summary>The small file of a race with its numbers and words, null when there is none.</summary>
    string? RaceOf(SessionRecord session);

    /// <summary>Somebody has written the words in it, or there is no such file.</summary>
    bool HasRaceText(SessionRecord session);

    void KeepRaceText(SessionRecord session, RaceText text);

    /// <summary>The files of the races on this track, those with this car first, then the newest first.</summary>
    IReadOnlyList<string> EarlierRaces(Sim sim, string trackKey, string carPath, int most);
}

/// <summary>
/// Everything the app remembers, in one folder: what it learned (knowledge), recordings, the list of past sessions
/// (history), numbers for summaries, marked drivers and reports. It follows the race on the race thread and writes on the worker.
/// </summary>
public sealed class RaceMemory : IPastRaces, IRaceArchive, IDisposable
{
    private const int LeastLapsForNumbers = 11, MostReports = 30;
    /// <summary>Seconds. After the driver's own flag the others come home one after the other, so the entry is brought up to date more often for a while.</summary>
    private const double ReportSeconds = 120, EntryEvery = 300, EntryAfterFlag = 10, FlagFor = 180;
    private readonly string _folder;
    private readonly IWorker _worker;
    private readonly SessionNotes _notes;
    private readonly SectionNotes _sections = new();
    private RaceState? _race;
    private long _seenEvent;
    private RaceInfo _present = RaceInfo.Empty;
    private int _me;
    private double _nextEntry, _homeSince = double.NaN;
    /// <summary>The entry of the running race was written after the driver had finished it.</summary>
    private volatile bool _hasResult;
    private volatile IReadOnlyDictionary<string, long>? _files;
    private volatile bool _keep = true, _numbers = true, _hasReports;

    /// <param name="time">For the tests.</param>
    public RaceMemory(string folder, IWorker worker, TimeProvider? time = null)
    {
        (_folder, _worker) = (folder, worker);
        Knowledge = new KnowledgeStore(Path.Combine(folder, "knowledge"), worker);
        Recorder = new Recorder(Path.Combine(folder, "recordings"), worker, time);
        _notes = new SessionNotes(() => Recorder.Now);
        History = new HistoryStore(Path.Combine(folder, "history"), worker);
        Marks = new DriverMarks(folder, worker);
        Comeback = new Comeback(Recorder, worker, time) { Each = Note, Done = GoOn };
    }

    public KnowledgeStore Knowledge { get; }
    public Recorder Recorder { get; }
    public HistoryStore History { get; }
    public DriverMarks Marks { get; }
    /// <summary>Brings the running session back after a restart of the app.</summary>
    public Comeback Comeback { get; }

    /// <summary>What the engineer has said in the running session, and how smooth it was. Asked on the race thread for every entry; whoever knows it puts it here at the start.</summary>
    public Func<IReadOnlyList<CallNote>>? Calls { get; set; }
    public Func<SmoothnessReport?>? Smoothness { get; set; }

    /// <summary>What to call a setup in a file that others may read: its label on the shelf, which says nothing about a bought one. Whoever keeps the setups puts it here at the start. On the worker.</summary>
    public Func<SetupSheet, string>? NameOfSetup { get; set; }

    /// <summary>The driver wants the data of his races kept.</summary>
    public bool Keeps => _keep;

    /// <summary>Without the one that is running: it has an entry too, but until the driver has finished only for the case that the PC fails.</summary>
    IReadOnlyList<SessionRecord> IPastRaces.Sessions => _race is { Live: true } && !_hasResult ? [.. History.All.Where(session => !IsRunning(session))] : History.All;
    bool IPastRaces.IsComplete => History.IsComplete;
    SessionRecord? IPastRaces.Open(string id) => History.Open(id) is { } found ? WithNames(found) : null;
    RecorderStatus IPastRaces.Recording => Recorder.Status;
    public string Recordings => Recorder.Folder;
    public string Reports => Path.Combine(_folder, "reports");
    public bool HasReports => _hasReports;

    /// <summary>A corner that he has named since is called by its name here too, on the pages and by the engineer.</summary>
    private SessionRecord WithNames(SessionRecord race) => CornerNames.Load(Knowledge, race.Sim, race.TrackKey) is not { Count: > 0 } names ? race : race with
    {
        Marks = [.. race.Marks.Select(mark => mark with { Place = CornerNames.Today(mark.Place, names) })],
        Bills = [.. race.Bills.Select(bill => bill with { Places = [.. bill.Places.Select(place => CornerNames.Today(place, names))] })],
    };

    /// <summary>Bytes of all recordings, 0 until they have been counted.</summary>
    public long Recorded => Files.Values.Sum();

    public bool IsRecorded(SessionRecord session) => FilesOf(session).Any(Files.ContainsKey);

    /// <summary>Names and sizes of all recordings.</summary>
    private IReadOnlyDictionary<string, long> Files
    {
        get
        {
            if (_files is not null) return _files;
            _files = new Dictionary<string, long>();
            CountFiles();
            return _files;
        }
    }

    /// <summary>The recordings of a session and the moments marked in it.</summary>
    private static IEnumerable<string> FilesOf(SessionRecord session) => session.Recordings.Concat(session.Marks.Select(mark => mark.Clip)).Select(name => Path.GetFileName(name));

    /// <summary>Every file is asked by itself: in the list of a folder, Windows gives no size to one that is still being written.</summary>
    private void CountFiles() => _worker.Run(() => (_files, _hasReports) =
        (RecordingFolder.All(Recorder.Folder).ToDictionary(file => file.Name, file => new FileInfo(file.FullName) is { Exists: true } now ? now.Length : 0), Directory.Exists(Reports)));

    /// <summary>Who is there right now. What happened so far comes with the entry at the end. Any thread: the lists are replaced, never changed.</summary>
    public SessionRecord? Running
    {
        get
        {
            var info = _present;
            if (_race is not { Live: true } race || info.SessionId == 0) return null;
            var mine = info.Driver(_me)?.ClassName ?? "";
            return new SessionRecord
            {
                At = DateTimeOffset.Now, Sim = info.Sim, Kind = race.Session.Kind, Track = SessionNotes.TrackName(info.Track), TrackKey = info.Track.Key, Car = info.PlayerCar.Name, CarPath = info.PlayerCar.Path, Class = mine,
                People = [.. SessionNotes.Here(race, info).Where(entrant => entrant.Car != _me).Select(entrant => new Person(entrant.DriverId, entrant.Name, entrant.TeamName, entrant.CarNumber, entrant.ClassName, 0, []))
                    .OrderByDescending(person => person.Class == mine).ThenBy(person => person.Class, StringComparer.Ordinal).ThenBy(person => person.Name, StringComparer.OrdinalIgnoreCase)],
            };
        }
    }

    /// <summary>Forgets a session: its entry, its recordings with the marked moments, and the numbers and texts about it. Marked drivers stay marked.</summary>
    public void Erase(SessionRecord session)
    {
        if (session.IsAbout(_notes.Id, _present.EventKey, _notes.SessionIndex)) ForgetPresent();
        History.Erase(session.Id);
        _texts.TryRemove(session.Id, out _);
        _worker.Run(() =>
        {
            foreach (var name in FilesOf(session)) RecordingFolder.TryDelete(Path.Combine(Recorder.Folder, name));
            if (FileOfRace(session) is { } race) RecordingFolder.TryDelete(race);
            // With the numbers go the texts that others have written about them: the same name with another ending.
            foreach (var numbers in session.Numbers)
                if (Path.GetDirectoryName(Path.Combine(_folder, "summaries", numbers)) is { } place && Directory.Exists(place))
                    foreach (var file in Directory.EnumerateFiles(place, Path.GetFileNameWithoutExtension(numbers) + ".*").ToList()) RecordingFolder.TryDelete(file);
        });
        CountFiles();
    }

    /// <summary>The game has closed, but its last session is still in our hands: without this its entry would come back when the app ends.</summary>
    private void ForgetPresent()
    {
        _notes.Forget();
        Recorder.Drop(_present.SessionId);
    }

    /// <summary>Forgets all sessions. The one that is running stays.</summary>
    public void EraseAll()
    {
        if (_race is not { Live: true }) ForgetPresent();
        History.EraseAll();
        _texts.Clear();
        _worker.Run(() =>
        {
            RecordingFolder.MakeRoom(Recorder.Folder, 0, inUse: Recorder.Status.File);
            foreach (var written in new[] { "summaries", RaceSummary.Folder }.Select(name => Path.Combine(_folder, name)))
                if (Directory.Exists(written)) Directory.Delete(written, recursive: true);
        });
        CountFiles();
    }

    /// <summary>Copies the recordings of a session, without anything that tells who drove, into the folder of the reports: for others who want to look at it.</summary>
    /// <param name="done">On the worker: whether it worked.</param>
    public void CopyForOthers(SessionRecord session, Action<bool> done) => _worker.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(Reports);
            _hasReports = true;
            foreach (var name in FilesOf(session).Where(Files.ContainsKey)) Nameless.Copy(Path.Combine(Recorder.Folder, name), Path.Combine(Reports, name));
            done(true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("copying a recording", error);
            done(false);
        }
    });

    public void SavePicture(string name, Surface picture, Action<bool> done) => _worker.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(Reports);
            _hasReports = true;
            Png.Save(Path.Combine(Reports, name + ".png"), picture);
            done(true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving a picture", error);
            done(false);
        }
        finally
        {
            picture.Dispose();
        }
    });

    public void Apply(AppSettings settings)
    {
        Recorder.Set(settings.Recording.On, Math.Max(100, settings.Recording.MaxTotalMb) * 1048576L);
        _keep = Knowledge.Learning = settings.Recording.On;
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
        Note(race);
        (_present, _me) = (race.Info, race.Me);
        while (race.Events.TryNext(ref _seenEvent, out var happened))
            if (happened.Kind == RaceEventKind.DriverMark) Mark(race);
        Recorder.After(race);
        FollowFlag(race);
        if (race.Now < _nextEntry) return;
        _nextEntry = race.Now + (race.Now - _homeSince < FlagFor ? EntryAfterFlag : EntryEvery);
        Store(race);
    }

    /// <summary>Also for the frames of an earlier run of the app.</summary>
    private void Note(RaceState race)
    {
        _notes.Follow(race, _keep);
        if (_keep) _sections.Follow(race);
    }

    /// <summary>The race state is where an earlier run of the app has left it. What happened then has been noted then.</summary>
    private void GoOn(RaceState race, RecordingAbout began)
    {
        _notes.Began(began.At, began.Clock);
        race.Track.Rename();
        (_seenEvent, _nextEntry) = (race.Events.LastNumber, 0);
    }

    /// <summary>
    /// The first entry after the driver's own flag waits until the game has published his last lap. Who gets out of the car then
    /// is no player any more for some games, but his race stays over.
    /// </summary>
    private void FollowFlag(RaceState race)
    {
        const double lastLapComesAfter = 5;
        var home = race.Session.IsRace && _notes.Me >= 0 && race.Laps[_notes.Me].Finished;
        if (home != double.IsNaN(_homeSince)) return;
        (_homeSince, _hasResult) = (home ? race.Now : double.NaN, false);
        if (home) _nextEntry = race.Now + lastLapComesAfter;
    }

    /// <summary>The last half minute goes into a file of its own, so that it is there also when nothing is recorded or the recording is gone one day.</summary>
    private void Mark(RaceState race)
    {
        var clip = RecordingFolder.ClipFor(DateTimeOffset.Now);
        _notes.Mark(race, clip);
        Recorder.Save(Path.Combine(Recorder.Folder, clip), SessionNotes.MarkSeconds, nameless: false);
        _nextEntry = 0;     // into the entry at once
    }

    /// <summary>The game has closed. Perhaps the session goes on, perhaps this was the last we saw of it: the entry is brought up to date now and once more at the end.</summary>
    private void KeepSoFar(RaceState race)
    {
        Recorder.HandOver();
        Store(race);
    }

    /// <summary>The session is over. When another one has begun, the recorder has seen it before us: it holds the first frame of the new one already.</summary>
    private void Finish(RaceState race)
    {
        var session = race.Info.SessionId;
        if (session == race.Frame.SessionId) Recorder.End();
        if (_notes.Counts(race)) Store(race);
        else Comeback.Leave(session);
    }

    /// <summary>Starts or stops the recording of the running session, whatever the settings say.</summary>
    public void Record(bool on)
    {
        Recorder.SetByHand(on);
        if (on) _notes.Want();
    }

    /// <summary>Writes the entry of the running session. Every few minutes too: after a power cut most of the race is still there.</summary>
    private void Store(RaceState race)
    {
        if (!_notes.Counts(race)) return;
        var (record, session) = (_notes.Record(race) with { Calls = Calls?.Invoke() ?? [], Smoothness = Smoothness?.Invoke() }, race.Info.SessionId);
        var make = race.Session.IsRace && _notes.Me >= 0 ? RaceBills.Of(race, _notes.Me, _notes.ClassPlaceOf, _sections) : static () => [];
        IReadOnlyList<RaceBill> bills = [];
        var laps = _numbers && _notes.Me >= 0 ? race.Laps[_notes.Me].All.Length : 0;
        var (isLong, isRace) = (laps >= LeastLapsForNumbers, laps >= RaceSummary.LeastLaps && race.Session.IsRace);
        var numbers = isLong || isRace ? SessionNumbers.Of(race, _notes.Me, record) : null;
        var path = Path.Combine(FileName.From(record.Track), FileName.From(record.Car), record.Id + ".json");
        if (isLong) record = record with { Numbers = [path] };
        History.Add(record, entry => entry with { Recordings = [.. Recorder.FilesOf(session)], Bills = bills = make() });
        _hasResult = race.Now >= _homeSince;
        CountFiles();
        if (numbers is null) return;
        var (name, sheet) = (NameOfSetup, race.Info.Setup);
        var summary = isRace ? Path.Combine(_folder, RaceSummary.Folder, RaceSummary.FileOf(record, race.Info)) : null;
        _worker.Run(() =>
        {
            var named = numbers with { Setup = sheet is null ? "" : name?.Invoke(sheet) ?? "" };
            if (isLong) SafeFile.Write(Path.Combine(_folder, "summaries", path), named.ToJson(bills), keepOld: false);
            // The words that somebody has written stay when the last cars come home and the numbers change once more.
            if (summary is not null) SafeFile.Write(summary, RaceSummary.ToJson(named, bills, File.Exists(summary) ? File.ReadAllBytes(summary) : null), keepOld: false);
        });
    }

    // ---- one small file for each race ----

    public string? RaceOf(SessionRecord session) => FileOfRace(session) is { } file ? File.ReadAllText(file) : null;

    public bool HasRaceText(SessionRecord session) => FileOfRace(session) is not { } file || RaceSummary.TextIn(File.ReadAllBytes(file)) is not null;

    public void KeepRaceText(SessionRecord session, RaceText text)
    {
        if (FileOfRace(session) is not { } file || RaceSummary.With(File.ReadAllBytes(file), text) is not { } whole) return;
        SafeFile.Write(file, whole, keepOld: false);
        _texts[session.Id] = RaceSummary.Page(session, RaceSummary.TextIn(whole) ?? text);
    }

    /// <summary>Its file. Null when it was no race, was too short, or the driver has deleted it.</summary>
    private string? FileOfRace(SessionRecord session)
    {
        if (session.Kind != SessionKind.Race) return null;
        var folder = Path.Combine(_folder, RaceSummary.Folder);
        var id = RaceSummary.FileOf(session, RaceInfo.Empty);
        // Heats have the number of the session behind that of the race.
        return new[] { Path.ChangeExtension(id, null) + $"-{session.SessionIndex}.json", id }.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    public IReadOnlyList<string> EarlierRaces(Sim sim, string trackKey, string carPath, int most) =>
    [
        .. History.All.Where(session => session.Kind == SessionKind.Race && session.Sim == sim && session.TrackKey == trackKey && !IsRunning(session))
            .OrderByDescending(session => session.CarPath == carPath).ThenByDescending(session => session.At).Select(RaceOf).OfType<string>().Take(most),
    ];

    // ---- the text that somebody has written about a session: beside its numbers, with the same name ----

    /// <summary>By the id of the session. Null = still being read, empty = there is none.</summary>
    private readonly ConcurrentDictionary<string, string?> _texts = new();

    int IRaceArchive.Version => History.Version;

    public IReadOnlyList<SessionRecord> Newest(int count) => [.. History.NewestWhole(count).Where(session => _hasResult || !IsRunning(session)).Select(WithNames)];

    public bool IsSettled(SessionRecord session) => !IsRunning(session) || (_hasResult && _race!.Now - _homeSince > FlagFor);

    /// <summary>The game shows this one.</summary>
    private bool IsRunning(SessionRecord session) => _race is { Live: true } && session.IsAbout(_notes.Id, _present.EventKey, _notes.SessionIndex);

    public string? RecordingOf(SessionRecord session) => session.Recordings.Select(name => Path.Combine(Recorder.Folder, Path.GetFileName(name))).LastOrDefault(File.Exists);

    public string? NumbersOf(SessionRecord session)
    {
        try
        {
            return session.Numbers is [.., var newest] && Path.Combine(_folder, "summaries", newest) is var file && File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("reading the numbers of a session", error);
            return null;
        }
    }

    public string? SummaryOf(SessionRecord session)
    {
        if (session.Numbers.Count == 0 && session.Kind != SessionKind.Race) return "";
        if (_texts.TryAdd(session.Id, null)) _worker.Run(() =>
        {
            var text = "";
            try
            {
                if (FileOfRace(session) is { } race && RaceSummary.TextIn(File.ReadAllBytes(race)) is { } words) text = RaceSummary.Page(session, words);
                else if (session.Numbers.Count > 0 && File.Exists(TextFileOf(session))) text = File.ReadAllText(TextFileOf(session));
            }
            finally
            {
                _texts.TryUpdate(session.Id, text, null);
            }
        });
        return _texts.GetValueOrDefault(session.Id);
    }

    public bool HasSummary(SessionRecord session) => session.Numbers.Count > 0 && File.Exists(TextFileOf(session));

    public void KeepSummary(SessionRecord session, string text)
    {
        // Without its numbers the driver has erased the session meanwhile.
        if (session.Numbers.Count == 0 || !File.Exists(Path.Combine(_folder, "summaries", session.Numbers[^1]))) return;
        File.WriteAllText(TextFileOf(session), text);
        _texts[session.Id] = text;
    }

    private string TextFileOf(SessionRecord session) => Path.ChangeExtension(Path.Combine(_folder, "summaries", session.Numbers[^1]), ".txt");

    /// <summary>The readable part of a problem report alone, without names of people. On the race thread.</summary>
    public static string Describe(RaceState race, string what, IReadOnlyList<ShownText> shown) => ReportText.Write(what, ReportText.Facts(race, what), shown, race.Info);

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
                _hasReports = true;
                File.WriteAllText(Path.Combine(folder, "report.txt"), ReportText.Write(what, facts, shown, info));
                done(folder);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("saving a report", error);
                done(null);
            }
        });
        _worker.Run(() =>
        {
            foreach (var old in Directory.EnumerateDirectories(Reports).OrderDescending(StringComparer.Ordinal).Skip(MostReports)) Directory.Delete(old, recursive: true);
        });
    }

    public void Dispose() => Recorder.Dispose();
}
