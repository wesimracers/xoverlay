using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Shows what lies where, and copies everything into another folder when the driver wants that, see <see cref="DataFolder"/>. The
/// copy runs on a thread of its own, only while no game runs, and can be taken up again at any time: it brings only what is missing.
/// </summary>
/// <param name="usual">The place that Windows gives the app. The note about another folder lies there.</param>
/// <param name="clips">Where the films of the last seconds go: they have a folder of their own.</param>
/// <param name="changed">Something on the page is another one now. Any thread.</param>
internal sealed class FolderService(string usual, Folders folders, Func<string> clips, Func<bool> gameRuns, Action changed) : IAppService, IFolderDesk
{
    private readonly Lock _gate = new();
    private readonly DataFolder _note = Program.StaysInItsFolder ? new DataFolder() : DataFolder.Load(usual);
    private CancellationTokenSource? _copy;
    private long _done, _all, _before = -1, _told;

    public string Name => "Folders";
    public string Page => "General";

    /// <summary>Whoever has left everything where it is sees nothing of it.</summary>
    public ServiceState State
    {
        get
        {
            lock (_gate)
            {
                return _note.Problem.Length > 0 ? new(Health.Attention, _note.Problem)
                    : _note.MovesTo.Length == 0 ? new(Health.Off, "")
                    : _note.IsCopied ? new(Health.Waiting, "Uses the new folder from its next start on")
                    : new(Health.Good, _copy is null ? "Copies your files to the new folder when no game runs" : "Copies your files to the new folder");
            }
        }
    }

    public void Apply(AppSettings settings)
    {
    }

    /// <summary>A copy that was begun goes on after the race, and after the next start.</summary>
    public void Check()
    {
        var plays = gameRuns();
        lock (_gate)
        {
            if (_note.MovesTo.Length == 0 || _note.IsCopied) return;
            if (plays) _copy?.Cancel();
            else if (_copy is null) Begin();
        }
    }

    public bool Handle(AppCommand command) => false;

    public void Dispose()
    {
        lock (_gate) _copy?.Cancel();
    }

    // ---- the page ----

    public string Home => folders.Own;
    public bool CanMove => !Program.StaysInItsFolder;

    /// <summary>The films have a folder of their own, and he can change it at any time.</summary>
    public IReadOnlyList<FilePlace> Places => [.. _places, new("Clips", "The films of the last seconds. Their folder is chosen on the page Stream and phone.", clips())];

    private readonly FilePlace[] _places = Existing(
    [
        new("Settings", "settings.json: overlays, buttons, voices and every switch.", folders.Data),
        new("Keys and sign-ins", "credentials.json. Windows opens it only in your account on this PC.", folders.Own),
        new("Races and laps", "Recordings, results, and what the app has learned about cars and tracks.", folders.Data),
        new("Race summaries", "One small file for each race.", Path.Combine(folders.Data, RaceSummary.Folder)),
        new("Scripts", "Your scripts and their list.", Path.Combine(folders.Own, ScriptBook.Folder)),
        new("AI handbook", "What your engineer's AI reads before it answers.", Path.Combine(folders.Own, AiBook.Folder)),
        new("Debug files", "What the Debug switch has kept.", Path.Combine(folders.Own, "debug")),
        new("Logs", "What the app did, for finding a fault.", Path.Combine(folders.Own, "logs")),
    ]);

    /// <summary>A button that opens a folder needs one.</summary>
    private static FilePlace[] Existing(FilePlace[] places)
    {
        foreach (var place in places)
        {
            try
            {
                Directory.CreateDirectory(place.Folder);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Then Windows says so when he presses the button.
            }
        }
        return places;
    }

    public string MovesTo
    {
        get
        {
            lock (_gate) return _note.MovesTo;
        }
    }

    public bool WaitsForStart
    {
        get
        {
            lock (_gate) return _note.MovesTo.Length > 0 && _note.IsCopied;
        }
    }

    public (long Done, long All) Copied => (Interlocked.Read(ref _done), Interlocked.Read(ref _all));

    public string Note
    {
        get
        {
            lock (_gate) return _note.Problem;
        }
    }

    public string MoveTo(string folder)
    {
        if (!CanMove) return "This copy of wesimracers keeps everything beside its program.";
        if (gameRuns()) return "A game is running. Do this after the race.";
        var why = DataFolder.Check(Home, folder, [AppContext.BaseDirectory, Path.GetDirectoryName(Installation.Usual.Program)!]);
        if (why.Length > 0) return why;
        lock (_gate)
        {
            _copy?.Cancel();
            (_copy, _note.MovesTo, _note.IsCopied, _note.Problem) = (null, Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), false, "");
            if (!Save()) return "Windows did not let wesimracers write this down. Everything stays where it is.";
            Begin();
        }
        changed();
        return "";
    }

    public void Stay()
    {
        lock (_gate)
        {
            _copy?.Cancel();
            (_copy, _note.MovesTo, _note.IsCopied, _note.Problem) = (null, "", false, "");
            Save();
        }
        changed();
    }

    /// <summary>Inside the gate.</summary>
    private bool Save()
    {
        try
        {
            _note.Save(usual);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("the note about the folder", error);
            return false;
        }
    }

    /// <summary>Inside the gate.</summary>
    private void Begin()
    {
        var (from, to, stop) = (Home, _note.MovesTo, new CancellationTokenSource());
        _copy = stop;
        (_done, _all) = (0, 0);
        Task.Run(() =>
        {
            var failed = false;
            try
            {
                Directory.CreateDirectory(to);
                File.WriteAllText(Path.Combine(to, DataFolder.Arriving), "wesimracers copies its files into this folder. When that is done, its next start uses them here, and this note goes.\r\n");
                Interlocked.Exchange(ref _all, DataFolder.Measure(from).Bytes);
                var copy = DataFolder.Copy(from, to, Seen, stop.Token);
                // The path can hold the name of his account, and the log may travel.
                Log.Info($"folder: {copy.Files} files copied, {copy.Failed.Count} wait for the next start");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("copying to the new folder", error);
                failed = true;
            }
            lock (_gate)
            {
                // He has chosen another one meanwhile, or none.
                if (_copy != stop) return;
                _copy = null;
                if (failed) (_note.MovesTo, _note.Problem) = ("", "Your files could not be copied to the new folder, so everything stays where it is. Is there room on that disk?");
                else _note.IsCopied = true;
                Save();
            }
            changed();
        });
    }

    /// <summary>The page shows it, but not thousands of times.</summary>
    private void Seen(long bytes)
    {
        Interlocked.Exchange(ref _done, bytes);
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _told) < 500) return;
        Interlocked.Exchange(ref _told, now);
        changed();
    }

    public (string Folder, long Bytes) Before
    {
        get
        {
            string folder;
            lock (_gate) folder = _note.Before;
            if (folder.Length == 0) return ("", 0);
            // How much it is, is counted once and not by the page.
            if (Interlocked.CompareExchange(ref _before, 0, -1) == -1)
                Task.Run(() =>
                {
                    Interlocked.Exchange(ref _before, Directory.Exists(folder) ? DataFolder.Measure(folder).Bytes : 0);
                    changed();
                });
            return (folder, Math.Max(0, Interlocked.Read(ref _before)));
        }
    }

    public void DeleteBefore() => Task.Run(() =>
    {
        string folder;
        lock (_gate) folder = _note.Before;
        // Gigabytes take their time, and the page asks meanwhile.
        var isGone = DataFolder.DeleteOld(folder, usual, Home);
        lock (_gate)
        {
            if (isGone) _note.Before = "";
            else _note.Problem = "Not all of the old files could be deleted. Another program may use one of them.";
            Save();
        }
        Interlocked.Exchange(ref _before, -1);
        changed();
    });
}
