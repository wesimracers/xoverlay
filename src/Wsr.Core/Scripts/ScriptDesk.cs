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
    /// <summary>He has looked at it and wants it as it is now.</summary>
    void Allow(string id);
    void Run(string id);
    void Stop(string id);
    IReadOnlyList<LinkRow> Links { get; }
    void LookAtLinks();
    /// <returns>Why not, for the driver. Empty = it stands.</returns>
    string Make(FolderLink link);
    string AddLink(string place, string target);
    void Forget(FolderLink link);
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
    private readonly Lock _gate = new();
    private readonly ScriptBook _book = ScriptBook.Load(own);
    private readonly ScriptMemory _memory = ScriptMemory.Load(own);
    private readonly Dictionary<string, CancellationTokenSource> _running = [];
    private readonly CancellationTokenSource _end = new();
    private readonly List<Task> _tasks = [];
    private volatile IReadOnlyList<LinkRow> _links = [];

    public string Folder { get; } = Path.Combine(own, ScriptBook.Folder);

    public IReadOnlyList<ScriptRow> Rows
    {
        get
        {
            lock (_gate) return [.. _book.Entries.Select(entry => new ScriptRow(entry.Copy(), StateOf(entry.Id)) { IsRunning = _running.ContainsKey(entry.Id), IsAllowed = IsAllowed(entry), IsThere = File.Exists(PlaceOf(entry)) })];
        }
    }

    private string PlaceOf(ScriptEntry entry) => entry.StaysThere ? entry.File : Path.Combine(Folder, Path.GetFileName(entry.File));

    private ScriptState StateOf(string id) => _memory.States.TryGetValue(id, out var state) ? state : new ScriptState();

    // ---- the list ----

    public string Add(string file)
    {
        var kind = ScriptFile.KindOf(file);
        if (kind == ScriptKind.None) return "This is no script and no program that Windows can start.";
        var name = Path.GetFileNameWithoutExtension(file);
        var entry = new ScriptEntry { Id = RandomNumberGenerator.GetHexString(8, lowercase: true), Name = name, File = file };
        try
        {
            if (kind != ScriptKind.Program && File.ReadAllBytes(file) is var content && !ScriptFile.AsksForItsFolder(Encoding.Latin1.GetString(content).Replace("\0", "", StringComparison.Ordinal)))
            {
                Directory.CreateDirectory(Folder);
                entry.File = Path.GetFileName(file);
                for (var more = 2; File.Exists(PlaceOf(entry)); more++) entry.File = $"{name} {more}{Path.GetExtension(file)}";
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
            _memory.States[entry.Id] = new ScriptState { Allowed = PrintOf(entry) };
        }
        Save();
        return "";
    }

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
            if (isAllowed && entry.File == was.File) Known(entry.Id).Allowed = PrintOf(entry);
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
            _book.Entries.Remove(gone);
            _memory.States.Remove(id);
            if (!gone.StaysThere && File.Exists(PlaceOf(gone))) PutAside(PlaceOf(gone));
        }
        Save();
    }

    /// <summary>Perhaps he has no other copy.</summary>
    private void PutAside(string file)
    {
        try
        {
            var aside = Directory.CreateDirectory(Path.Combine(own, "scripts-removed")).FullName;
            File.Move(file, Path.Combine(aside, $"{time.GetLocalNow():yyyy-MM-dd HH.mm.ss} {Path.GetFileName(file)}"), overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("removing a script", error);
        }
    }

    public void Allow(string id)
    {
        lock (_gate)
            if (_book.Entries.Find(entry => entry.Id == id) is { } entry) Known(id).Allowed = PrintOf(entry);
        Save();
    }

    private bool IsAllowed(ScriptEntry entry) => StateOf(entry.Id).Allowed is { Length: > 0 } allowed && allowed == PrintOf(entry);

    private ScriptState Known(string id) => _memory.States.TryGetValue(id, out var state) ? state : _memory.States[id] = new ScriptState();

    /// <summary>What he has said yes to. Programs exchange their own file with every update, so there it is the way to it.</summary>
    private string PrintOf(ScriptEntry entry)
    {
        if (entry.IsProgram) return $"{entry.File} {entry.Arguments}";
        try
        {
            return $"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(PlaceOf(entry))))} {entry.Arguments}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            _book.Save(own);
            _memory.Save(own);
        }
        changed();
    }

    // ---- running ----

    /// <summary>All that wait for this moment, one after the other in the order of the list.</summary>
    public void Happened(ScriptWhen what)
    {
        List<ScriptEntry> now;
        lock (_gate) now = [.. _book.Entries.Where(entry => entry.When == what && IsAllowed(entry)).Select(static entry => entry.Copy())];
        if (now.Count > 0) Keep(Task.Run(async () =>
        {
            foreach (var entry in now)
            {
                await Task.Delay(TimeSpan.FromSeconds(entry.Wait), time, _end.Token).ConfigureAwait(false);
                await RunAsync(entry).ConfigureAwait(false);
            }
        }));
    }

    public void Run(string id)
    {
        ScriptEntry? entry;
        lock (_gate) entry = _book.Entries.Find(entry => entry.Id == id) is { } known && IsAllowed(known) ? known.Copy() : null;
        if (entry is not null) Keep(Task.Run(() => RunAsync(entry)));
    }

    /// <summary>The one that a button on the wheel names. False when there is none.</summary>
    public bool Press(string id)
    {
        Run(id);
        lock (_gate) return _book.Entries.Exists(entry => entry.Id == id);
    }

    public void Stop(string id)
    {
        lock (_gate)
            if (_running.TryGetValue(id, out var stop)) stop.Cancel();
    }

    private async Task RunAsync(ScriptEntry entry)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
        // Twice at once would mostly be a mistake.
        lock (_gate)
            if (!_running.TryAdd(entry.Id, stop)) return;
        changed();
        ScriptEnd end;
        try
        {
            if (!File.Exists(PlaceOf(entry))) end = new ScriptEnd(-1, "", $"{Path.GetFileName(entry.File)} is not there any more.");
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
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        lock (_gate)
        {
            if (_memory.Day == today) return;
            _memory.Day = today;
        }
        Save();
        Happened(ScriptWhen.OnceADay);
    }

    // ---- links ----

    public IReadOnlyList<LinkRow> Links => _links;

    public void LookAtLinks() => Keep(Task.Run(Look));

    private void Look()
    {
        var found = links.Find();
        FolderLink[] all;
        lock (_gate)
        {
            // What is known stays known when it is gone: that is the moment when he needs it.
            var fresh = found.Where(link => !_book.Links.Exists(known => known.At.Equals(link.At, StringComparison.OrdinalIgnoreCase))).ToList();
            _book.Links.AddRange(fresh);
            if (fresh.Count > 0) _book.Save(own);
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
        var link = new FolderLink(links.Tokened(Path.TrimEndingDirectorySeparator(place)), links.Tokened(Path.TrimEndingDirectorySeparator(target)));
        if (links.Make(link) is { Length: > 0 } trouble) return trouble;
        lock (_gate)
        {
            _book.Links.RemoveAll(known => known.At.Equals(link.At, StringComparison.OrdinalIgnoreCase));
            _book.Links.Add(link);
        }
        Save();
        LookAtLinks();
        return "";
    }

    /// <summary>The link itself stays where it is.</summary>
    public void Forget(FolderLink link)
    {
        lock (_gate) _book.Links.Remove(link);
        _links = [.. _links.Where(row => row.Link != link)];
        Save();
    }

    public void Dispose()
    {
        _end.Cancel();
        Done().Wait(TimeSpan.FromSeconds(2));
        _end.Dispose();
    }
}
