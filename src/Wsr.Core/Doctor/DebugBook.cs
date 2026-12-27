using System.Globalization;
using System.IO.Compression;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Doctor;

/// <summary>
/// While the driver has "Debug" switched on it keeps what helps to find a fault later: one folder for each session, and in it what the game handed out, what was
/// heard, said, held back, asked and shown. Whoever has something for it hands it over and goes on; the files are the work of the worker, and what a slow or full
/// disk does not take in time is left out. Switched off it is nothing: no file, no thread, and nobody puts anything together for it.
/// </summary>
/// <param name="folder">Of this Windows user alone: it holds his voice.</param>
public sealed class DebugBook(string folder, IWorker worker, TimeProvider? time = null) : IDebugDesk, IDisposable
{
    /// <summary>For parts that live without it.</summary>
    public static readonly DebugBook None = new("", RunAtOnce.Instance);

    // In seconds.
    private const double ShownEvery = 5, FirstShown = 1;
    /// <summary>So long after its last picture a session is still what everything is about.</summary>
    private const double Epilogue = 600;
    private const double RoomEvery = 60, TriesAgain = 10;
    /// <summary>The facts about a session come a moment after its first numbers, and its folder with them. A saved replay never has any.</summary>
    private const double FactsComeWithin = 10;
    private const long LeastFree = 1L << 30;
    /// <summary>Letters and bytes: more does not wait for a slow disk.</summary>
    private const int MostWaiting = 4 << 20;
    /// <summary>What Windows says when somebody else has a file open.</summary>
    private const int InUse = unchecked((int)0x80070020);
    private const string Talk = "talk.txt", Shown = "overlays.txt", Diary = "log.txt", ReadMe = "read-me.txt", LookBegins = "game-", LookEnding = ".look", TimeInName = "yyMMdd-HHmmss";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    // ---- any thread ----
    private volatile bool _on, _isLost;
    private volatile int _lap = -1, _turn;
    private volatile Sim _sim;
    private volatile DebugState _state = DebugState.Nothing;
    private int _waiting, _voices, _begun;
    /// <summary>
    /// Sessions that have begun and whose folder is not there yet. A line of the log that comes in that moment waits for it with all
    /// those before it: the race thread knows of the new session already, and without this they would all go into the folder of the old one.
    /// </summary>
    private int _opening;
    private double _seen;

    // ---- window thread ----
    private int _mostMb;
    private double _countedAt = double.NegativeInfinity;

    // ---- race thread ----
    private GameLook? _look;
    /// <summary>The session that is kept, and which switching on that was: whoever switches it off and on again gets another folder.</summary>
    private (int Epoch, int Turn) _running = (-1, 0);
    private double _nextShown, _firstSeen = double.NaN;
    private bool _hasFacts;

    // ---- worker ----
    /// <summary>What waits for the disk, by file.</summary>
    private readonly Dictionary<string, StringBuilder> _texts = [];
    private bool _writes;
    /// <summary>The folder for what comes now, what is driven, empty when nothing is, and since when. No path = the next entry that is worth it opens one.</summary>
    private (string Path, string Session, DateTimeOffset Began) _chapter = ("", "", default);
    private FileStream? _file;
    /// <summary>The recording that has a second name in this folder, and what stands last in the file of the overlays.</summary>
    private string _recorded = "", _shown = "";
    private long _most = long.MaxValue;
    private double _nextRoom;
    /// <summary>The number of the last fault. That the disk is full is news once, and not with every try.</summary>
    private int _fault;

    public string Folder => folder;

    /// <summary>Ask before anything is put together for it. Any thread.</summary>
    public bool IsOn => _on;

    /// <summary>Another number for every folder: what somebody writes down only once he writes into each of them. Any thread.</summary>
    public int FolderNumber => (Volatile.Read(ref _begun) * 2) + (Steady - Volatile.Read(ref _seen) > Epilogue ? 1 : 0);

    /// <summary>The recording that is being written, empty when none is. Any thread.</summary>
    public Func<string> Recording { get; init; } = static () => "";

    /// <summary>Gives a file a second name: from, to. It takes no room, and the file stays as long as one of its names is there. False when the drive cannot do that.</summary>
    public Func<string, string, bool> Link { get; init; } = static (_, _) => false;

    /// <summary>Which program has written it, down to the source: he may have several, and changed ones of his own.</summary>
    public string Version { get; init; } = typeof(DebugBook).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>How the engineer is set, one line for the head of every folder. Any thread.</summary>
    public Func<string> Engineer { get; init; } = static () => "";

    /// <summary>Bytes that are free for a folder.</summary>
    internal Func<string, long> Free { get; init; } = SafeFile.FreeSpace;

    private DateTimeOffset Now => _time.GetLocalNow();
    /// <summary>Seconds. Nobody can set this clock back.</summary>
    private double Steady => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    // ---- the switch and the page, window thread ----

    public void Set(bool on, int mostMb)
    {
        if (mostMb != _mostMb)
        {
            _mostMb = mostMb;
            worker.Run(() => (_most, _nextRoom) = (mostMb * 1048576L, 0));
        }
        Switch(on);
    }

    /// <summary>The app ends: the files are closed.</summary>
    public void Dispose() => Switch(on: false);

    private void Switch(bool on)
    {
        if (on == _on) return;
        if (on)
        {
            // First the worker, then all the others: an entry that comes at once finds the book open.
            worker.Run(Open);
            _turn++;
            Interlocked.Increment(ref _begun);
            _on = true;
            Log.Written += Note;
            return;
        }
        Log.Written -= Note;
        _on = false;
        worker.Run(Close);
    }

    public DebugState State
    {
        get
        {
            const double countedFor = 10;
            // Files can come and go behind our back: whoever looks at the numbers gets them from the disk.
            if (Steady - _countedAt < countedFor) return _state;
            _countedAt = Steady;
            worker.Run(() => Try(() => Count()));
            return _state;
        }
    }

    /// <summary>"Debug is on: 1.2 GB", for the menu and for Home. Empty while it is off.</summary>
    public string Sign => !_on ? "" : _state.Problem.Length > 0 ? "Debug cannot save" : $"Debug is on: {_state.Size}";

    public void Delete() => worker.Run(() =>
    {
        CloseLook();
        foreach (var chapter in Chapters()) Remove(chapter.Path, patient: true);
        // He may have done it because there was no room.
        _nextRoom = 0;
        Try(() => Count());
    });

    // ---- entries, any thread ----

    /// <summary>One line of talk.txt.</summary>
    /// <param name="who">"YOU", "HE", "HELD BACK": the file that explains the others has all of them.</param>
    /// <param name="note">What a reader wants to know about it: how it was understood, how long it took, why.</param>
    public void Say(string who, string text, string note = "")
    {
        if (_on) Add(Talk, $"{Now:HH:mm:ss}  {(_lap < 0 ? "" : $"lap {_lap}"),-8} {who,-10} {OnOneLine(text)}{(note.Length > 0 ? $"  [{OnOneLine(note)}]" : "")}\n");
    }

    /// <summary>Puts a text at the end of a file of this session.</summary>
    public void Add(string file, string text) => Post(text.Length, () => Write(file, text));

    /// <summary>Keeps what the driver has said, as a sound file. Returns its name for the line in talk.txt.</summary>
    public string Hear(byte[] wav)
    {
        var name = $"voice/{Interlocked.Increment(ref _voices):000}_{Now:HHmmss}.wav";
        Post(wav.Length, () => Try(() =>
        {
            var path = Path.Combine(Place(), name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, wav);
        }));
        return name;
    }

    private void Post(int size, Action work)
    {
        if (!_on || Volatile.Read(ref _waiting) > MostWaiting) return;
        Interlocked.Add(ref _waiting, size);
        worker.Run(() =>
        {
            Interlocked.Add(ref _waiting, -size);
            if (_writes) work();
        });
    }

    private void Note(string line) => Add(Diary, line + "\n");

    private static string OnOneLine(string text) => text.ReplaceLineEndings(" / ");

    // ---- race thread ----

    /// <summary>
    /// After every picture of the race: a new session gets a new folder, and every five seconds the texts on the screen are kept. Beside a saved replay too: nobody knows
    /// which session it is, so it goes where everything goes that belongs to none.
    /// </summary>
    public void Follow(RaceState race, Func<IReadOnlyList<ShownText>> shown)
    {
        if (!_on) return;
        var isKnown = race.Info.SessionId != 0 && race.Info.SessionId == race.Frame.SessionId;
        _lap = isKnown && race.Me >= 0 ? race.Frame.PlayerCar.Lap : -1;
        if (isKnown) _hasFacts = true;
        else if (!(Steady > _firstSeen + FactsComeWithin)) return;
        // Whoever comes back after a long break finds his folder closed.
        var isNew = isKnown && (_running != (race.Epoch, _turn) || race.Now > _nextShown + Epilogue);
        if (isNew || race.Now >= _nextShown) Keep(race, isKnown, isNew, shown);
    }

    /// <summary>Apart from the rest: what the worker gets here is an object, and that would be made with every picture.</summary>
    private void Keep(RaceState race, bool isKnown, bool isNew, Func<IReadOnlyList<ShownText>> shown)
    {
        var at = Now;
        // What stands there when another session begins belongs to the one before.
        if ((!isNew || _running.Turn == _turn) && shown() is var texts) worker.Run(() => Show(texts, at));
        _nextShown = race.Now + (isNew ? FirstShown : ShownEvery);
        if (isNew) Interlocked.Increment(ref _opening);
        if (isKnown) Volatile.Write(ref _seen, Steady);
        if (!isNew) return;
        _running = (race.Epoch, _turn);
        _look?.BeginAnew();
        Volatile.Write(ref _voices, 0);
        Interlocked.Increment(ref _begun);
        var (info, kind) = (race.Info, race.Session.Kind);
        worker.Run(() =>
        {
            try
            {
        // worker.Run(() => Turn(RecordingFolder.NameFor(at, info, kind), string.Join(", ", new[] { $"{info.Sim.Name()} {info.GameBuild}", $"{info.Track.Name} {info.Track.Layout}", info.PlayerCar.Name, kind.Name() }.Select(part => part.Trim()).Where(part => part.Length > 0)), at));  // 261227-124901 CLA
                Turn(RecordingFolder.NameFor(at, info, kind), string.Join(", ", new[] { $"{info.Sim.Name()} {info.GameBuild}", $"{info.Track.Name} {info.Track.Layout}", info.PlayerCar.Name, kind.Name() }.Select(part => part.Trim()).Where(part => part.Length > 0)), at);  // 261227-124901 CLA
            }
            finally
            {
                Interlocked.Decrement(ref _opening);
            }
        });
    }

    /// <summary>After every reading of the game, with news or without: when our reader does not understand what is there, it is worth most.</summary>
    /// <param name="game">Null = it has gone.</param>
    public void Look(IGameReader? game, bool hasNews)
    {
        if (!_on || game is null)
        {
            _look?.HandOver();
            if (!_on) _look = null;
            (_hasFacts, _firstSeen, _lap, _sim) = (false, double.NaN, -1, Sim.None);
        }
        else if (hasNews || game.Problem is not null)
        {
            var now = Steady;
            _sim = game.Sim;
            if (double.IsNaN(_firstSeen)) _firstSeen = now;
            if (_hasFacts || now > _firstSeen + FactsComeWithin) (_look ??= new GameLook(worker.Run, Store)).Take(game, now, _isLost);
        }
    }

    // ---- worker ----

    private void Open()
    {
        (_writes, _isLost, _chapter, _nextRoom, _fault) = (true, false, ("", "", default), 0, 0);
        Try(() => Count());
    }

    private void Close()
    {
        CloseLook();
        Flush();
        _writes = false;
        _texts.Clear();
        _state = _state with { Problem = "" };
        Try(() => Count());
    }

    /// <summary>The session of this folder ended so long ago that what comes now has nothing to do with it.</summary>
    private bool IsLongOver => _chapter.Session.Length > 0 && Steady - Volatile.Read(ref _seen) > Epilogue;

    /// <summary>Everything from now on goes into this folder. It is made with the first entry.</summary>
    /// <param name="session">What is driven, empty when nothing is.</param>
    private void Turn(string name, string session, DateTimeOffset at)
    {
        CloseLook();
        _chapter = (Path.Combine(folder, name), session, at);
    }

    /// <summary>The folder for what comes now. Somebody may have deleted it meanwhile.</summary>
    private string Place()
    {
        if (_chapter.Path.Length == 0 || IsLongOver) Turn($"{Now.ToString(TimeInName, CultureInfo.InvariantCulture)}_{(_sim == Sim.None ? "no-game" : FileName.From(_sim.Name()))}", "", Now);
        if (Directory.Exists(_chapter.Path)) return _chapter.Path;
        // The file with the memory of the game is gone too, and whoever goes on writing into it writes for nobody.
        CloseLook();
        Directory.CreateDirectory(_chapter.Path);
        File.WriteAllText(Path.Combine(_chapter.Path, ReadMe), About());
        (_recorded, _shown) = ("", "");
        return _chapter.Path;
    }

    private void Write(string file, string text)
    {
        if (!_texts.TryGetValue(file, out var waits)) _texts[file] = waits = new StringBuilder();
        if (waits.Length < MostWaiting) waits.Append(text);
        Flush();
    }

    private void Flush()
    {
        // Lines of the log alone are not worth a folder. They wait for somebody who opens one.
        // if ((_chapter.Path.Length == 0 || IsLongOver) && _texts.All(text => text.Key == Diary || text.Value.Length == 0)) return;  // 261227-124901 CLA
        if ((_chapter.Path.Length == 0 || IsLongOver || Volatile.Read(ref _opening) > 0) && _texts.All(text => text.Key == Diary || text.Value.Length == 0)) return;  // 261227-124901 CLA
        Try(() =>
        {
            foreach (var name in _texts.Keys.ToArray())
            {
                if (_texts[name] is not { Length: > 0 } lines) continue;
                try
                {
                    File.AppendAllText(Path.Combine(Place(), name), lines.ToString());
                    lines.Clear();
                }
                catch (IOException error) when (error.HResult == InUse)
                {
                    // He reads it just now with a program that lets nobody else write into it. Its lines wait, and all the rest goes on.
                }
            }
        });
    }

    private void Show(IReadOnlyList<ShownText> texts, DateTimeOffset at)
    {
        if (!_writes) return;
        var text = ReportText.Of(texts, static cell => cell);
        if (text != _shown)
        {
            // "They were gone all of a sudden" is a fault too.
            Write(Shown, $"{at:HH:mm:ss}\n{(text.Length > 0 ? text : "(no overlay was to be seen)\n")}\n");
            _shown = text;
        }
        Try(TakeRecording);
    }

    /// <summary>Our own recording of the session gets a second name here: so it stays as long as this folder does, and goes with it.</summary>
    private void TakeRecording()
    {
        var recording = Recording();
        var name = Path.GetFileName(RecordingFolder.WithoutMark(recording));
        if (name.Length == 0 || name == _recorded) return;
        var here = Path.Combine(Place(), name);
        _recorded = name;
        if (!Link(recording, here)) Write(Diary, $"The recording of this session lies in the folder of the recordings: {name}\n");
    }

    /// <summary>Every block is packed by itself: after a crash all of the file can be read but the last one.</summary>
    private void Store(LookBlock block)
    {
        if (!_writes) return;
        Try(() =>
        {
            if (block.Begins)
            {
                CloseLook();
                var began = Now.AddSeconds(block.Began - Steady);
                // Others may read it, and delete it too.
                _file = new FileStream(Unused(Path.Combine(Place(), $"{LookBegins}{began:HHmmss}")), FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete, bufferSize: 0);
                _isLost = false;
            }
            if (_file is not { } file)
            {
                _isLost = true;
                return;
            }
            using var zip = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true);
            zip.Write(block.Bytes, 0, block.Length);
        });
    }

    /// <summary>At the end of summer time the clock of the PC goes back, and the same time comes twice in one race.</summary>
    private static string Unused(string path)
    {
        var name = path + LookEnding;
        for (var count = 2; File.Exists(name); count++) name = $"{path}-{count}{LookEnding}";
        return name;
    }

    private void CloseLook()
    {
        var file = _file;
        _file = null;
        try
        {
            file?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("closing a debug file", error);
        }
    }

    // ---- worker, the disk ----

    /// <summary>Does something with the disk when there is room for it. A fault costs a pause: a disk that is full now may have room again later.</summary>
    private void Try(Action work)
    {
        try
        {
            if (_writes && Steady >= _nextRoom) MakeRoom();
            if (_state.Problem.Length == 0) work();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (error.HResult != _fault) Log.Error("debug", error);
            _fault = error.HResult;
            // While it is off it only counts what is there, and somebody may be deleting that just now.
            if (_writes) Stop("The files could not be written. Is the disk full?", TriesAgain);
        }
    }

    private void Stop(string problem, double pause)
    {
        CloseLook();
        (_isLost, _nextRoom, _state) = (true, Steady + pause, _state with { Problem = problem });
    }

    /// <summary>Now and then: is everything within the limit, is there room on the drive, and is the file still where we think?</summary>
    private void MakeRoom()
    {
        (_nextRoom, _state) = (Steady + RoomEvery, _state with { Problem = "" });
        if (_file is { } file && !File.Exists(file.Name)) CloseLook();
        if (Count() is var all && _state.Bytes > _most)
        {
            DeleteOldest(all, _state.Bytes - _most);
            Count();
        }
        if (Free(folder) < LeastFree) Stop("Less than 1 GB is free on this drive, so nothing more is saved.", RoomEvery);
    }

    /// <summary>The oldest sessions go first, then the beginning of the one that runs. When all of it is in one file, the next one begins.</summary>
    /// <param name="tooMuch">Bytes.</param>
    private void DeleteOldest(IReadOnlyList<Chapter> all, long tooMuch)
    {
        foreach (var chapter in all)
            if (tooMuch > 0 && chapter.Path != _chapter.Path && Remove(chapter.Path)) tooMuch -= chapter.Bytes;
        if (tooMuch <= 0 || !Directory.Exists(_chapter.Path)) return;
        foreach (var part in new DirectoryInfo(_chapter.Path).EnumerateFiles("*" + LookEnding).OrderBy(part => part.CreationTimeUtc).ToList())
        {
            if (tooMuch <= 0) return;
            if (part.FullName == _file?.Name) _isLost = true;
            else if (RecordingFolder.TryDelete(part.FullName)) tooMuch -= part.Length;
        }
    }

    /// <summary>The folder of a session.</summary>
    /// <param name="Hours">How long the game handed something out, 0 when it did not or when the beginning of it has gone for want of room: what is left says nothing about an hour then.</param>
    private readonly record struct Chapter(string Path, long Bytes, double Hours);

    /// <summary>The oldest first: their names begin with the time.</summary>
    private List<Chapter> Chapters() => Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal).Select(Measure)] : [];

    private Chapter Measure(string path)
    {
        const double atOnce = 30;
        var (bytes, last, hasBeginning, name) = (0L, DateTime.MinValue, false, Path.GetFileName(path));
        var hasTime = DateTime.TryParseExact(name[..Math.Min(name.Length, TimeInName.Length)], TimeInName, CultureInfo.InvariantCulture, DateTimeStyles.None, out var began);
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var isLook = file.Extension == LookEnding;
            // In the list of a folder Windows gives no size to a file that is being written, only when it is asked for just this one.
            bytes += isLook || file.Extension == RecordingFile.Ending ? new FileInfo(file.FullName).Length : file.Length;
            var written = file.FullName == _file?.Name ? Now.DateTime : file.LastWriteTime;
            if (isLook && written > last) last = written;
            hasBeginning |= isLook && TimeSpan.TryParseExact(file.Name.AsSpan(LookBegins.Length, 6), "hhmmss", CultureInfo.InvariantCulture, out var at) && Math.Abs((at - began.TimeOfDay).TotalSeconds) < atOnce;
        }
        return new Chapter(path, bytes, hasTime && hasBeginning && last > began ? (last - began).TotalHours : 0);
    }

    private List<Chapter> Count()
    {
        // Everything the game has goes into the first look, so a few minutes say little about an hour.
        const double enough = 0.05;
        var all = Chapters();
        var driven = all.Where(chapter => chapter.Hours > 0).ToList();
        var hours = driven.Sum(chapter => chapter.Hours);
        _state = _state with { Bytes = all.Sum(chapter => chapter.Bytes), PerHour = hours < enough ? 0 : driven.Sum(chapter => chapter.Bytes) / hours };
        return all;
    }

    private static bool Remove(string path, bool patient = false)
    {
        try
        {
            SafeFile.Patiently(() => Directory.Delete(path, recursive: true), patient ? 2000 : 0);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Somebody is looking at it just now.
            Log.Error("deleting debug files", error);
            return false;
        }
    }

    private string About() =>
        // wsr-lab is in the source of the app, https://github.com/wesimracers/xoverlay, folder tools.  // 261226-224151 CLA
        $"""
        wesimracers {Version} has written this from {_chapter.Began.ToString("d MMMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture)} on, because "Debug" was switched on (page General).
        {(_chapter.Session.Length > 0 ? _chapter.Session : "No session of a game was running.")}
        Windows {Environment.OSVersion.Version}, {Environment.ProcessorCount} processor cores
        {Engineer()}

        All of it was made on this PC, and nothing was sent anywhere. It holds the voice of the driver and the names of everybody who was there, but no keys and no chat.
        Give it only to somebody you trust.

        talk.txt      Begin here: everything that was said, one line after the other. The time is that of the end of a sentence.
                      YOU                   The driver: what was understood, what the app took it for, and the sound file.
                      EARS                  What the free ears have written down, how sure they were, and what the app made of it.
                      HE                    The engineer.
                      HELD BACK, CUT OFF    What he kept to himself or did not finish, and why. Of an AI too: what the check did not let through.
                      PUT RIGHT             A sentence of the AI with something wrong in it, and what the data says.
                      CAME TRUE, WAS WRONG  What became of something that he had said about the race to come.
                      CHAT                  That a message was read aloud, or an answer spoken. The words are not kept.
        voice         What the driver said while he held the talk button.
        ai.txt        What an AI was asked and what it answered.
        overlays.txt  What stood on the overlays, every five seconds when something had changed.
        log.txt       The diary of the app, and every ten seconds what it costs.
        *.look        What the game handed out, byte for byte, without the chat. The name says the time at which it begins. To play it: wsr-lab look <file>
        *.wsr         The app's own recording of the session. To play it: wsr-lab replay <file>, and to hear the engineer again: wsr-lab engineer <file>
        wsr-lab is in the source of the app, https://github.com/wesimracers/overlay, folder tools.

        """;
}
