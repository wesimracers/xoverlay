using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Backup;
using Wsr.Core.Util;

namespace Wsr.Core.Scripts;

/// <param name="Said">The last lines that it has written.</param>
/// <param name="Problem">Why it did not run, for the driver. Empty = it has run.</param>
public sealed record ScriptEnd(int Code, string Said, string Problem = "");

/// <summary>Starts scripts and programs. The app does it with Windows.</summary>
public interface IScriptRunner
{
    /// <summary>Runs a script to its end.</summary>
    /// <param name="stop">Ends it, with everything that it has started.</param>
    Task<ScriptEnd> RunAsync(ScriptEntry script, string file, CancellationToken stop);

    /// <summary>Starts a program and does not wait for it.</summary>
    /// <returns>Why it did not start, for the driver. Empty = it runs.</returns>
    string Start(ScriptEntry program);

    /// <summary>One with this file is there already.</summary>
    bool Runs(string program);
}

/// <summary>One line of the list, as the page shows it.</summary>
public sealed record ScriptRow(ScriptEntry Entry, ScriptState State)
{
    public bool IsRunning { get; init; }
    /// <summary>The driver has looked at it, on this PC and in this version.</summary>
    public bool IsAllowed { get; init; }
    public bool IsThere { get; init; }
    /// <summary>The whole way to its file.</summary>
    public string Place { get; init; } = "";
    /// <summary>The day on which one that runs once a week has its next turn.</summary>
    public DateOnly? Next { get; init; }
}

/// <summary>The scripts, for their page. Everything returns at once, except where files are copied.</summary>
public interface IScriptDesk
{
    IReadOnlyList<ScriptRow> Rows { get; }
    string Folder { get; }
    /// <returns>Why not, for the driver. Empty = it stands at the end of the list.</returns>
    string Add(string file);
    /// <summary>All scripts that lie in it, and none of its programs: whoever points at a folder has not looked at each of them. They run only by hand until he chooses a moment.</summary>
    /// <returns>How many, and why not all of them.</returns>
    (int Added, string Trouble) AddFolder(string folder);
    void Change(ScriptEntry entry);
    /// <summary>In another order.</summary>
    void Arrange(IReadOnlyList<string> ids);
    void Remove(string id);
    /// <summary>It stays on the list and does not start until he lets it go on.</summary>
    void Pause(string id, bool on);
    /// <summary>The one that was removed last, at its old place in the list.</summary>
    void PutBack();
    /// <summary>He has looked at it and wants it as it is now.</summary>
    void Allow(string id);
    void Run(string id);
    void Stop(string id);
    /// <summary>Somebody looks at the list: every few seconds it is compared with the files.</summary>
    void Watch();
    IReadOnlyList<LinkRow> Links { get; }
    void LookAtLinks();
    /// <returns>Why not, for the driver. Empty = it stands.</returns>
    string Make(FolderLink link);
    string AddLink(string place, string target);
    /// <summary>Off the list for good. The link itself and all files stay where they are.</summary>
    void Forget(FolderLink link);
    /// <summary>On the list again.</summary>
    void PutBack(FolderLink link);
}

/// <summary>
/// The driver's own scripts, and the programs that he wants to have running, at the moments he has chosen. They run with his rights and no others, one after the other. A script that has changed, or has come with a backup, waits
/// until he has said yes to it: a file in a folder is quickly exchanged. No AI can add or start one.
/// </summary>
/// <param name="own">The folder of this Windows user.</param>
/// <param name="changed">Something on the page is another one now. Any thread.</param>
public sealed class ScriptDesk(string own, IScriptRunner runner, FolderLinks links, TimeProvider time, Action changed) : IScriptDesk, IDisposable
{
    private const int LongestSaid = 1500;
    /// <summary>What does not end well has another try on the next day, but not every day: behind it may be somebody's server.</summary>
    private const int MostTriesAWeek = 3;
    private static readonly TimeSpan WatchesEvery = TimeSpan.FromSeconds(4);

    /// <summary>A file as it was seen the last time.</summary>
    private readonly record struct Seen(bool IsThere, string Sha);

    private readonly Lock _looks = new();
    private readonly Lock _gate = new();
    private readonly ScriptBook _book = Opened(own, links);
    private readonly ScriptMemory _memory = ScriptMemory.Load(own);
    private readonly Dictionary<string, CancellationTokenSource> _running = [];
    private readonly CancellationTokenSource _end = new();
    private readonly List<Task> _tasks = [];
    /// <summary>By the id of the entry. The page and the state of the app are asked every second, and a script can lie on a server that is switched off.</summary>
    private readonly Dictionary<string, Seen> _seen = [];
    private (ScriptEntry Entry, int At, ScriptState State, string Aside)? _removed;
    private long _watched;
    private volatile IReadOnlyList<LinkRow> _links = [];

    public string Folder { get; } = Path.Combine(own, ScriptBook.Folder);

    public IReadOnlyList<ScriptRow> Rows
    {
        get
        {
            lock (_gate) return [.. _book.Entries.Select(entry => new ScriptRow(entry.Copy(), StateOf(entry.Id)) { IsRunning = _running.ContainsKey(entry.Id), IsAllowed = IsAllowed(entry), IsThere = !_seen.TryGetValue(entry.Id, out var seen) || seen.IsThere, Place = PlaceOf(entry), Next = NextOf(entry) })];
        }
    }

    /// <summary>On this PC his documents may lie elsewhere than on the one from which the list has come, and he may be called otherwise.</summary>
    private static ScriptBook Opened(string own, FolderLinks links)
    {
        var book = ScriptBook.Load(own);
        foreach (var entry in book.Entries.Where(static entry => entry.StaysThere)) entry.File = links.Resolved(entry.File);
        return book;
    }

    /// <summary>His scripts that stay where they are, because they need what lies beside them. Only those that he has let in there: whoever looks into a folder that a backup names may ask a server for it.</summary>
    public IReadOnlyList<string> Neighbours
    {
        get
        {
            lock (_gate) return [.. _book.Entries.Where(entry => entry is { StaysThere: true, IsProgram: false } && IsKnown(entry)).Select(static entry => entry.File)];
        }
    }

    /// <summary>Each of ours has a folder of its own: a script looks beside itself for what it takes over, and nobody shall be able to lay something there for it.</summary>
    private string PlaceOf(ScriptEntry entry) => entry.StaysThere ? entry.File : Path.Combine(Folder, Path.GetFileName(entry.File), Path.GetFileName(entry.File));

    private ScriptState StateOf(string id) => _memory.States.TryGetValue(id, out var state) ? state : new ScriptState();

    /// <summary>He has said yes to it once, at this very place.</summary>
    private bool IsKnown(ScriptEntry entry) => StateOf(entry.Id) is { Allowed.Length: > 0 } state && state.At == entry.File;

    // ---- looking at the files ----

    public void Watch()
    {
        var now = time.GetTimestamp();
        if (_watched != 0 && time.GetElapsedTime(_watched, now) < WatchesEvery) return;
        _watched = now;
        LookAround();
    }

    /// <summary>All of them, on another thread.</summary>
    public void LookAround() => Keep(Task.Run(() =>
    {
        ScriptEntry[] all;
        lock (_gate) all = [.. _book.Entries.Select(static entry => entry.Copy())];
        var isNew = false;
        foreach (var entry in all) isNew |= LookAt(entry);
        if (isNew) changed();
    }));

    /// <returns>It is another one than before.</returns>
    private bool LookAt(ScriptEntry entry)
    {
        var seen = SeenNow(entry);
        lock (_gate)
        {
            var isNew = !_seen.TryGetValue(entry.Id, out var before) || before != seen;
            _seen[entry.Id] = seen;
            return isNew;
        }
    }

    private Seen SeenNow(ScriptEntry entry)
    {
        var place = PlaceOf(entry);
        if (BackupList.IsOnServer(place))
            lock (_gate) if (!IsKnown(entry)) return new Seen(true, "");
        try
        {
            // Programs exchange their own file with every update, so there it is the way to it that counts.
            return !File.Exists(place) ? default : new Seen(true, entry.IsProgram ? "" : Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(place))));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    // ---- the list ----

    public string Add(string file)
    {
        var kind = ScriptFile.KindOf(file);
        if (kind == ScriptKind.None) return "This is no script and no program that Windows can start.";
        var name = Path.GetFileNameWithoutExtension(file);
        var entry = new ScriptEntry { Id = RandomNumberGenerator.GetHexString(8, lowercase: true), Name = name, File = file };
        try
        {
            if (kind != ScriptKind.Program && File.ReadAllBytes(file) is var content && !NeedsNeighbours(file, Encoding.Latin1.GetString(content).Replace("\0", "", StringComparison.Ordinal)))
            {
                entry.File = Path.GetFileName(file);
                for (var more = 2; Directory.Exists(Path.GetDirectoryName(PlaceOf(entry))); more++) entry.File = $"{name} {more}{Path.GetExtension(file)}";
                Directory.CreateDirectory(Path.GetDirectoryName(PlaceOf(entry))!);
                // Its content alone. The mark of a download stays behind: he has chosen this file himself.
                File.WriteAllBytes(PlaceOf(entry), content);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("adding a script", error);
            return "The file could not be copied.";
        }
        lock (_gate)
        {
            _book.Entries.Add(entry);
            // He has just pointed at it.
            LetIn(entry);
        }
        Save();
        return "";
    }

    private static bool NeedsNeighbours(string file, string text) =>
        ScriptFile.AsksForItsFolder(text) || (Path.GetDirectoryName(file) is { } folder && ScriptFile.NamesOneOf(text, Directory.EnumerateFileSystemEntries(folder).Take(2000).Select(static other => Path.GetFileName(other)!).Where(other => other != Path.GetFileName(file))));

    public (int Added, string Trouble) AddFolder(string folder)
    {
        const int most = 100;
        try
        {
            var files = Directory.GetFiles(folder).Where(static file => ScriptFile.KindOf(file) is not (ScriptKind.None or ScriptKind.Program)).Order(StringComparer.OrdinalIgnoreCase).Take(most).ToList();
            var troubles = files.Select(Add).Where(static trouble => trouble.Length > 0).ToList();
            return (files.Count - troubles.Count, files.Count == 0 ? "There is no script in this folder." : troubles.FirstOrDefault() ?? "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (0, "The folder cannot be read.");
        }
    }

    public void Change(ScriptEntry entry)
    {
        lock (_gate)
        {
            if (_book.Entries.FindIndex(known => known.Id == entry.Id) is not (>= 0 and var at)) return;
            // Which program it is, and with which words, is something he has just said himself.
            var was = _book.Entries[at];
            var isAllowed = IsAllowed(was);
            _book.Entries[at] = entry.Copy();
            if (entry.When == ScriptWhen.OnceAWeek && (entry.When, entry.Day) != (was.When, was.Day)) Known(entry.Id).From = Coming(entry.Day);
            if (isAllowed && entry.File == was.File) Known(entry.Id).Allowed = PrintOf(entry);
        }
        Save();
    }

    public void Pause(string id, bool on)
    {
        lock (_gate)
        {
            if (_book.Entries.Find(entry => entry.Id == id) is not { } entry) return;
            entry.Paused = on;
        }
        Save();
    }

    public void Arrange(IReadOnlyList<string> ids)
    {
        lock (_gate) _book.Entries = [.. _book.Entries.OrderBy(entry => ids.ToList().IndexOf(entry.Id) is >= 0 and var at ? at : int.MaxValue)];
        Save();
    }

    public void Remove(string id)
    {
        Stop(id);
        lock (_gate)
        {
            if (_book.Entries.Find(entry => entry.Id == id) is not { } gone) return;
            _removed = (gone, _book.Entries.IndexOf(gone), StateOf(id), gone.StaysThere ? "" : PutAside(PlaceOf(gone)));
            _book.Entries.Remove(gone);
            _memory.States.Remove(id);
            _seen.Remove(id);
        }
        Save();
    }

    public void PutBack()
    {
        lock (_gate)
        {
            if (_removed is not var (entry, at, state, aside)) return;
            _removed = null;
            if (aside.Length > 0) Move(aside, PlaceOf(entry));
            _book.Entries.Insert(Math.Min(at, _book.Entries.Count), entry);
            _memory.States[entry.Id] = state;
        }
        Save();
        LookAround();
    }

    /// <summary>Perhaps he has no other copy.</summary>
    /// <returns>Where it lies now. Empty when it does not.</returns>
    private string PutAside(string file)
    {
        var aside = Path.Combine(own, "scripts-removed", $"{time.GetLocalNow():yyyy-MM-dd HH.mm.ss} {Path.GetFileName(file)}");
        if (!Move(file, aside)) return "";
        try
        {
            // Something else can lie there when he has put it there himself.
            if (Path.GetDirectoryName(file) is { } home && !Directory.EnumerateFileSystemEntries(home).Any()) Directory.Delete(home);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It still runs, and that is the folder in which it works. An empty one harms nobody.
        }
        return aside;
    }

    private static bool Move(string from, string to)
    {
        try
        {
            if (!File.Exists(from)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("moving a script", error);
            return false;
        }
    }

    public void Allow(string id) => Keep(Task.Run(() =>
    {
        ScriptEntry? entry;
        lock (_gate) entry = _book.Entries.Find(entry => entry.Id == id);
        if (entry is null) return;
        LetIn(entry);
        Save();
    }));

    /// <summary>He has said yes to it as it is now. It can lie on a server that sleeps, so mostly not on the thread of the window.</summary>
    private void LetIn(ScriptEntry entry)
    {
        lock (_gate)
        {
            var state = Known(entry.Id);
            (state.At, state.Allowed) = (entry.File, "his choice");
            if (state.From == default) state.From = Coming(entry.Day);
        }
        LookAt(entry);
        lock (_gate) Known(entry.Id).Allowed = PrintOf(entry);
    }

    /// <summary>These files have come out of a backup, and that lies where others may get at it. What he has let in there, or what takes over something that lies beside it, waits until he has looked at it once more.</summary>
    public void Distrust(IReadOnlyList<string> files)
    {
        lock (_gate)
        {
            var doubtful = _book.Entries.FindAll(entry => entry.StaysThere && IsKnown(entry) && Path.GetDirectoryName(entry.File) is { } home && files.Any(file => BackupList.IsWithin(file, home)));
            if (doubtful.Count == 0) return;
            foreach (var entry in doubtful) Known(entry.Id).Allowed = "";
        }
        Save();
    }

    /// <summary>Before anybody has looked at the file, his word of last time counts for the list. Nothing starts on that.</summary>
    private bool IsAllowed(ScriptEntry entry) => IsKnown(entry) && (!_seen.ContainsKey(entry.Id) || StateOf(entry.Id).Allowed == PrintOf(entry));

    private ScriptState Known(string id) => _memory.States.TryGetValue(id, out var state) ? state : _memory.States[id] = new ScriptState();

    /// <summary>What he says yes to: this file as it was seen last, at this moment, with these words. One for his own hand can do harm at every start of a game.</summary>
    private string PrintOf(ScriptEntry entry) => (entry.IsProgram ? entry.File : _seen.GetValueOrDefault(entry.Id).Sha) is { Length: > 0 } what ? $"{what} {entry.When} {entry.Arguments}" : "";

    private void Save()
    {
        lock (_gate)
        {
            WriteBook();
            _memory.Save(own);
        }
        changed();
    }

    /// <summary>With names for what differs from PC to PC: the list goes along in the backup.</summary>
    private void WriteBook() => new ScriptBook
    {
        Links = _book.Links,
        Unwanted = _book.Unwanted,
        Entries = [.. _book.Entries.Select(entry =>
        {
            var line = entry.Copy();
            if (line.StaysThere) line.File = links.Tokened(line.File);
            return line;
        })],
    }.Save(own);

    // ---- running ----

    /// <summary>All that wait for this moment, one after the other in the order of the list.</summary>
    public IReadOnlyList<string> NamesFor(ScriptWhen what)
    {
        lock (_gate) return [.. _book.Entries.Where(entry => entry.When == what && !entry.Paused && IsAllowed(entry)).Select(static entry => entry.Name)];
    }

    public void Happened(ScriptWhen what)
    {
        List<(string Id, int Wait)> now;
        lock (_gate) now = [.. _book.Entries.Where(entry => entry.When == what && !entry.Paused && IsAllowed(entry)).Select(static entry => (entry.Id, entry.Wait))];
        RunAll(now);
    }

    private void RunAll(List<(string Id, int Wait)> now)
    {
        if (now.Count > 0) Keep(Task.Run(async () =>
        {
            foreach (var (id, wait) in now)
            {
                await Task.Delay(TimeSpan.FromSeconds(wait), time, _end.Token).ConfigureAwait(false);
                if (!IsPaused(id)) await RunAsync(id).ConfigureAwait(false);
            }
        }));
    }

    public void Run(string id) => Keep(Task.Run(() => RunAsync(id)));

    /// <summary>He may have paused it while it waited for its turn.</summary>
    private bool IsPaused(string id)
    {
        lock (_gate) return _book.Entries.Exists(entry => entry.Id == id && entry.Paused);
    }

    /// <summary>The one that a button on the wheel names. False when there is none.</summary>
    public bool Press(string id)
    {
        if (!IsPaused(id)) Run(id);
        lock (_gate) return _book.Entries.Exists(entry => entry.Id == id);
    }

    public void Stop(string id)
    {
        lock (_gate)
            if (_running.TryGetValue(id, out var stop)) stop.Cancel();
    }

    /// <summary>It counts what is on the list and in the file now: it may have waited ten minutes for its turn, and a file is quickly exchanged.</summary>
    private async Task RunAsync(string id)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
        ScriptEntry? entry;
        lock (_gate) entry = _book.Entries.Find(entry => entry.Id == id)?.Copy();
        if (entry is null) return;
        LookAt(entry);
        bool isThere;
        lock (_gate)
        {
            isThere = _seen.GetValueOrDefault(id).IsThere;
            // One that is gone says so below. And twice at once would mostly be a mistake.
            if ((isThere && !IsAllowed(entry)) || !IsKnown(entry) || !_running.TryAdd(id, stop)) entry = null;
        }
        changed();
        if (entry is null) return;
        var began = Today;
        ScriptEnd end;
        try
        {
            if (!isThere) end = new ScriptEnd(-1, "", $"{Path.GetFileName(entry.File)} is not there any more.");
            else if (entry.IsProgram) end = runner.Runs(entry.File) ? new ScriptEnd(0, "It was running already.") : runner.Start(entry) is { Length: > 0 } problem ? new ScriptEnd(-1, "", problem) : new ScriptEnd(0, "");
            else
            {
                if (entry.Limit > 0) stop.CancelAfter(TimeSpan.FromMinutes(entry.Limit));
                end = await runner.RunAsync(entry, PlaceOf(entry), stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            end = new ScriptEnd(-1, "", "It was stopped.");
        }
        catch (Exception error)
        {
            Log.Error($"running {entry.Name}", error);
            end = new ScriptEnd(-1, "", "It could not be started. The log says why.");
        }
        var said = end.Problem.Length > 0 ? end.Problem : end.Said.Trim();
        lock (_gate)
        {
            _running.Remove(entry.Id);
            var state = Known(entry.Id);
            (state.Last, state.Code, state.Said) = (time.GetUtcNow().UtcDateTime, end.Code, said.Length > LongestSaid ? said[^LongestSaid..] : said);
            // Also by his own hand: then it is done for this week.
            if (end.Code == 0) state.Went = began;
        }
        // Its name only: what it says may hold names and keys.
        Log.Info($"script {entry.Name}: {(end.Problem.Length > 0 ? end.Problem : $"ended with {end.Code}")}");
        Save();
    }

    private void Keep(Task task)
    {
        lock (_gate)
        {
            _tasks.RemoveAll(static known => known.IsCompleted);
            _tasks.Add(task.ContinueWith(static _ => { }, TaskScheduler.Default));
        }
    }

    /// <summary>For tests: everything that has been started has come to its end.</summary>
    internal Task Done()
    {
        lock (_gate) return Task.WhenAll(_tasks);
    }

    // ---- moments ----

    /// <param name="signedIn">When he has signed in at Windows. The app starts again now and then, and that is no start of Windows.</param>
    public void Started(string signedIn)
    {
        lock (_gate)
        {
            if (_memory.SignedIn == signedIn) return;
            _memory.SignedIn = signedIn;
        }
        Save();
        Happened(ScriptWhen.WindowsStarts);
    }

    /// <summary>Ask it now and then, while no game runs.</summary>
    public void Quiet()
    {
        var (today, isNew) = (Today, false);
        lock (_gate) (isNew, _memory.Day) = (_memory.Day != today, today);
        if (isNew)
        {
            Save();
            Happened(ScriptWhen.OnceADay);
        }
        List<(string Id, int Wait)> now = [];
        lock (_gate)
            foreach (var entry in _book.Entries.Where(entry => entry.When == ScriptWhen.OnceAWeek && !entry.Paused && IsAllowed(entry) && IsDue(entry, today)))
            {
                // Written down before it begins: whatever happens to it, it has had its turn today.
                var state = Known(entry.Id);
                (state.Tries, state.Tried) = (state.Tried < Began(entry.Day, today) ? 1 : state.Tries + 1, today);
                now.Add((entry.Id, entry.Wait));
            }
        if (now.Count == 0) return;
        Save();
        RunAll(now);
    }

    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>The day on which the week of this one began.</summary>
    private static DateOnly Began(DayOfWeek first, DateOnly day) => day.AddDays(-((day.DayOfWeek - first + 7) % 7));

    /// <summary>Whoever chooses Monday on a Saturday means the next one.</summary>
    private DateOnly Coming(DayOfWeek first) => Began(first, Today) is var began && began == Today ? began : began.AddDays(7);

    private bool IsDue(ScriptEntry entry, DateOnly day)
    {
        var (state, week) = (StateOf(entry.Id), Began(entry.Day, day));
        // A clock that was wrong for an hour must not keep it away for years.
        if (state.From > day && state.From <= day.AddDays(7)) return false;
        if (state.Went >= week && state.Went <= day) return false;
        return !(state.Tried == day || (state.Tried >= week && state.Tried < day && state.Tries >= MostTriesAWeek));
    }

    private DateOnly? NextOf(ScriptEntry entry)
    {
        if (entry.When != ScriptWhen.OnceAWeek || entry.Paused) return null;
        for (var day = Today; ; day = day.AddDays(1))
            if (IsDue(entry, day)) return day;
    }

    // ---- links ----

    public IReadOnlyList<LinkRow> Links => _links;

    public void LookAtLinks() => Keep(Task.Run(FindLinks));

    private void FindLinks()
    {
        // One look after the other: an earlier one that takes longer must not have the last word.
        lock (_looks) LookOnce();
    }

    private void LookOnce()
    {
        var found = links.Find();
        FolderLink[] all;
        lock (_gate)
        {
            // What is known stays known when it is gone: that is the moment when he needs it.
            var fresh = found.Where(link => !_book.Unwanted.Contains(link.At, StringComparer.OrdinalIgnoreCase) && !_book.Links.Exists(known => known.At.Equals(link.At, StringComparison.OrdinalIgnoreCase))).ToList();
            _book.Links.AddRange(fresh);
            if (fresh.Count > 0) WriteBook();
            all = [.. _book.Links];
        }
        _links = [.. all.Select(links.Check)];
        changed();
    }

    public string Make(FolderLink link)
    {
        var trouble = links.Make(link);
        LookAtLinks();
        return trouble;
    }

    public string AddLink(string place, string target)
    {
        // The new one stands before the old one goes, so nothing is lost when Windows does not want it.
        var link = new FolderLink(links.Tokened(Path.TrimEndingDirectorySeparator(place)), links.Tokened(Path.TrimEndingDirectorySeparator(target)));
        if (links.Make(link) is { Length: > 0 } trouble) return trouble;
        lock (_gate)
        {
            Know(link);
        }
        Save();
        LookAtLinks();
        return "";
    }

    private void Know(FolderLink link)
    {
        _book.Unwanted.RemoveAll(at => at.Equals(link.At, StringComparison.OrdinalIgnoreCase));
        _book.Links.RemoveAll(known => known.At.Equals(link.At, StringComparison.OrdinalIgnoreCase));
        _book.Links.Add(link);
    }

    public void Forget(FolderLink link)
    {
        lock (_gate)
        {
            _book.Links.Remove(link);
            if (!_book.Unwanted.Contains(link.At, StringComparer.OrdinalIgnoreCase)) _book.Unwanted.Add(link.At);
        }
        _links = [.. _links.Where(row => row.Link != link)];
        Save();
    }

    public void PutBack(FolderLink link)
    {
        lock (_gate) Know(link);
        Save();
        LookAtLinks();
    }

    public void Dispose()
    {
        _end.Cancel();
        Done().Wait(TimeSpan.FromSeconds(2));
        _end.Dispose();
    }
}
