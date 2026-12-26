using System.Text;
using System.Text.Encodings.Web;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>How an add-on has ended.</summary>
/// <param name="Code">What it gave back, 0 = good.</param>
/// <param name="Problem">Why it did not even get that far, a sentence for the driver. Empty = it ran to its end.</param>
public sealed record AddOnEnd(int Code, string Problem = "");

/// <summary>Starts a foreign program without a window and with low priority, and makes sure that nothing of it is left when it ends.</summary>
public interface IAddOnRunner
{
    /// <param name="work">The folder it starts in and leaves its files in.</param>
    /// <param name="input">Written to its standard input, which is then closed.</param>
    /// <param name="line">Gets everything it writes, on any thread.</param>
    /// <param name="stop">Ends it at once with everything it has started.</param>
    Task<AddOnEnd> RunAsync(AddOn addOn, string work, byte[] input, Action<string> line, CancellationToken stop);
}

/// <summary>Add-ons: which there are, what the driver has allowed, and when they run.</summary>
public sealed partial class ShopDesk
{
    private const int MostLines = 200, LongestLine = 300;
    private const string TooMuch = "A part of it was too much for one time, or damaged.";
    /// <summary>Seconds without a game before one is started: between two races nobody wants a browser in the background. And seconds between two questions whether a game runs, as long as no add-on does.</summary>
    private const double Quiet = 120, Patience = 5;
    private static readonly TimeSpan TryAgain = TimeSpan.FromHours(2), Days = TimeSpan.FromDays(2);
    private volatile IReadOnlyList<AddOn> _addOns = [];
    private double _quietSince = double.NaN, _askAgainAt;
    /// <summary>Names and times of the folders when they were read.</summary>
    private string _foldersRead = "";

    /// <summary>The one that runs now.</summary>
    private sealed class Running(string id)
    {
        public string Id => id;
        public CancellationTokenSource Stop { get; } = new();
        public List<string> Said { get; } = [];
        /// <summary>Why it had to stop, when that was not the driver's wish: then it did nothing wrong and gets another chance.</summary>
        public volatile string? Obstacle;
    }

    private volatile Running? _running;

    /// <summary>Where the driver puts add-ons, one folder each.</summary>
    // public string AddOnFolder => Path.Combine(_own, "shops");  // 261226-140050 CLA
    public string AddOnFolder => Path.Combine(_own, AddOn.Home);  // 261226-140050 CLA

    private AddOnNote NoteOf(string id) => _book.AddOns.TryGetValue(id, out var note) ? note : _book.AddOns[id] = new AddOnNote();

    private void CheckAddOns(Func<bool> game)
    {
        if (_running is null && (_view.AddOns.Count == 0 || Clock < _askAgainAt)) return;
        _askAgainAt = Clock + Patience;
        var gameRuns = game();
        if (gameRuns) _quietSince = double.NaN;
        else if (double.IsNaN(_quietSince)) _quietSince = Clock;
        if (_running is { } running)
        {
            if (gameRuns) Hinder(running, "a game has started");
            return;
        }
        if (gameRuns || !(Clock - _quietSince > Quiet)) return;
        if (_view.AddOns.FirstOrDefault(IsDue) is { } next) Fetch(next.AddOn.Id);
    }

    private static void Hinder(Running running, string obstacle)
    {
        running.Obstacle ??= obstacle;
        running.Stop.Cancel();
    }

    internal FetchTime TimeOf(AddOn addOn) => _settings.Fetch.GetValueOrDefault(addOn.Id) ?? new FetchTime { Day = addOn.Day, Hour = addOn.Hour };

    private bool IsDue(AddOnView one)
    {
        var when = TimeOf(one.AddOn);
        if (!one.IsAllowed || !when.On || (one.AddOn.NeedsLogin && !one.HasLogin)) return false;
        var now = _time.GetLocalNow();
        var due = AddOn.LastDue(when.Day, when.Hour, now);
        // After a failure, without internet for example, it is tried again for two days.
        return one.Started < due || (!one.IsDone && now - one.Started > TryAgain && now - due < Days);
    }

    /// <summary>The page is open: a folder that he has just put there is read, and he sees what the one that runs has printed. Looking costs next to nothing, reading all files of them again would not.</summary>
    internal void LookForNewAddOns() => _worker.Run(() =>
    {
        if (StateOfFolders() != _foldersRead) Do(ReadAddOns);
        else if (_running is not null) Publish();
    });

    private string StateOfFolders()
    {
        try
        {
            return !Directory.Exists(AddOnFolder) ? "" : string.Join('|', new DirectoryInfo(AddOnFolder).EnumerateDirectories().Select(folder => $"{folder.Name} {folder.LastWriteTimeUtc.Ticks} {File.GetLastWriteTimeUtc(Path.Combine(folder.FullName, AddOn.FileName)).Ticks}"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return _foldersRead;
        }
    }

    private void ReadAddOns()
    {
        _foldersRead = StateOfFolders();
        try
        {
            _addOns = !Directory.Exists(AddOnFolder) ? [] : [.. Directory.EnumerateDirectories(AddOnFolder).Select(AddOn.Read).OrderBy(addOn => addOn.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("looking for add-ons", error);
            return;
        }
        // Whoever deletes an add-on takes its login and his yes with it.
        foreach (var gone in _book.AddOns.Keys.Where(id => !_addOns.Any(addOn => addOn.Id == id)).ToArray())
        {
            _book.AddOns.Remove(gone);
            WriteLogin(gone, null, null);
            Save();
        }
    }

    // ---- what the page asks for ----

    /// <param name="print">Of the files he has been shown. When they are others by now, he is asked again.</param>
    internal void Allow(string id, string print) => Do(() =>
    {
        ReadAddOns();
        if (_addOns.FirstOrDefault(addOn => addOn.Id == id) is not { Problem.Length: 0 } addOn || addOn.Print != print) return;
        NoteOf(id).Allowed = print;
        Save();
    });

    /// <summary>Whom he does not trust any more keeps no login either.</summary>
    internal void Forbid(string id)
    {
        if (_running is { } running && running.Id == id) running.Stop.Cancel();
        Do(() =>
        {
            NoteOf(id).Allowed = "";
            WriteLogin(id, null, null);
            Save();
        });
    }

    /// <returns>False when the disk refuses: it then counts until the app ends.</returns>
    internal bool KeepLogin(string id, string? name, string? password)
    {
        var isKept = WriteLogin(id, name, password);
        Do(() => { });
        return isKept;
    }

    private bool WriteLogin(string id, string? name, string? password)
    {
        try
        {
            var secrets = AddOn.SecretsOf(id);
            // _secrets.Write($"shop:{id}:name", name);  // 261226-140050 CLA
            _secrets.Write(secrets.Name, name);  // 261226-140050 CLA
            // _secrets.Write($"shop:{id}:password", password);  // 261226-140050 CLA
            _secrets.Write(secrets.Password, password);  // 261226-140050 CLA
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("keeping the login of an add-on", error);
            return false;
        }
    }

    internal void StopFetching() => _running?.Stop.Cancel();

    /// <summary>No game runs, not even its menu.</summary>
    internal bool MayFetch => double.IsFinite(_quietSince);

    /// <summary>Starts an add-on now. Nothing happens when one runs already, or when it is not allowed as it is at this moment.</summary>
    internal void Fetch(string id)
    {
        if (_running is not null || !MayFetch) return;
        var running = _running = new Running(id);
        Do(() =>
        {
            ReadAddOns();
            if (_addOns.FirstOrDefault(addOn => addOn.Id == id) is not { } addOn || NoteOf(id).Allowed != addOn.Print || addOn.Print.Length == 0) _running = null;
            else _ = RunAsync(addOn, running);
        });
    }

    private async Task RunAsync(AddOn addOn, Running running)
    {
        var work = Path.Combine(_own, "shops-work");
        var note = NoteOf(addOn.Id);
        (note.Started, note.IsDone) = (_time.GetLocalNow(), false);
        AddOnEnd end;
        try
        {
            end = await StartAsync(addOn, work, LoginOf(addOn), line => Hear(running, line), running.Stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            end = new AddOnEnd(-1, running.Obstacle is { } obstacle ? $"It was stopped, because {obstacle}.{(TimeOf(addOn).On ? " It goes on later." : "")}" : "You have stopped it.");
            note.IsDone = running.Obstacle is null;
        }
        catch (Exception error)
        {
            Log.Error("an add-on", error);
            end = new AddOnEnd(-1, "It could not be started.");
        }
        Do(() =>
        {
            try
            {
                Finish(addOn, note, running, work, end);
            }
            catch (Exception error)
            {
                // Whatever a foreign program has left there: the next one must be able to run.
                Log.Error("what an add-on has left", error);
                note.Result = "What it has left cannot be read.";
            }
            _running = null;
        });
    }

    // private (string Name, string Password)? LoginOf(AddOn addOn) => addOn.NeedsLogin && _secrets.Read($"shop:{addOn.Id}:name") is { } name ? (name, _secrets.Read($"shop:{addOn.Id}:password") ?? "") : null;  // 261226-140050 CLA
    private (string Name, string Password)? LoginOf(AddOn addOn) => addOn.NeedsLogin && AddOn.SecretsOf(addOn.Id) is var secrets && _secrets.Read(secrets.Name) is { } name ? (name, _secrets.Read(secrets.Password) ?? "") : null;  // 261226-140050 CLA

    /// <summary>Starts it in an empty folder and stops it when it takes too long.</summary>
    /// <param name="hear">Gets its lines, without the login.</param>
    private async Task<AddOnEnd> StartAsync(AddOn addOn, string work, (string, string)? login, Action<string> hear, CancellationToken stop)
    {
        Empty(work);
        Directory.CreateDirectory(work);
        var input = AddOn.Input(RaceWeek.ToPrepare(_time.GetUtcNow()), work, _places.Cars().Where(car => car.IsUsed).Select(car => (car.Folder, _sorter.NameOf(car.Folder))), Driven().Select(SetupTracks.In).OfType<SetupTrack>().Distinct(), login);
        var secrets = login is var (name, password) ? FormsOf(name, password) : [];
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(addOn.Minutes), _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, stop);
        try
        {
            return await _runner.RunAsync(addOn, work, input, line => hear(secrets.Aggregate(line, (rest, secret) => rest.Replace(secret, "***", StringComparison.OrdinalIgnoreCase))), both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            return new AddOnEnd(-1, $"It was stopped after {Format.Count(addOn.Minutes, "minute")}, because it did not come to an end.");
        }
    }

    /// <summary>
    /// For whoever writes an add-on: starts it once, now, and says where each of its files would go. Nothing is put in place
    /// and nothing is remembered.
    /// </summary>
    /// <returns>True when it has ended well.</returns>
    public async Task<bool> TryAsync(string folder, Action<string> say, CancellationToken stop)
    {
        var addOn = AddOn.Read(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        if (addOn.Problem.Length > 0)
        {
            say(addOn.Problem);
            return false;
        }
        // His login goes only to an add-on that he has allowed in the app, and only as it was then.
        var login = Path.GetDirectoryName(addOn.Folder) == AddOnFolder && _book.AddOns.GetValueOrDefault(addOn.Id)?.Allowed == addOn.Print ? LoginOf(addOn) : null;
        say($"{addOn.Name}: starting {addOn.How}{(addOn.NeedsLogin ? login is null ? ", without a login" : ", with your login" : "")}.");
        var work = Path.Combine(_own, "shops-try");
        var end = await StartAsync(addOn, work, login, line => say($"  {line}"), stop).ConfigureAwait(false);
        if (end.Code != 0) say(end.Problem.Length > 0 ? end.Problem : $"It has ended with code {end.Code}, so it did not work.");
        else
        {
            foreach (var other in new DirectoryInfo(work).EnumerateFiles().Where(file => !Parcel.IsWanted(file.Name) && !Parcel.IsZip(file.Name) && file.Name != AddOn.NotesName)) say($"{other.Name}: ignored, because it is no setup, no lap file and no zip.");
            var parcels = AddOn.Results(work, addOn.Id, addOn.Address, out var isCut);
            foreach (var line in _sorter.Preview(parcels)) say(line);
            if (isCut) say(TooMuch);
            say(parcels.Count == 0 ? "It has brought nothing." : $"{Format.Count(parcels.Count, "file")}. Nothing was put in place, this was only a try.");
        }
        Empty(work);
        return end.Code == 0;
    }

    private void Finish(AddOn addOn, AddOnNote note, Running running, string work, AddOnEnd end)
    {
        // With the next quiet moment it is due again.
        if (running.Obstacle is not null) note.Started = default;
        note.Result = end.Problem;
        if (end is { Problem.Length: 0, Code: not 0 })
        {
            // The words stay on the page: what a foreign program says does not belong into our diary.
            Log.Info($"an add-on has ended with {end.Code}");
            string last;
            lock (running.Said) last = running.Said.LastOrDefault(line => line.Length > 0) ?? "";
            note.Result = last.Length > 0 ? $"It did not work: {last}" : $"It did not work and said nothing about why (code {end.Code}).";
        }
        else if (end.Problem.Length == 0)
        {
            var result = _sorter.Sort(AddOn.Results(work, addOn.Id, addOn.Address, out var isCut), addOn.Name);
            var files = result.Placed.Sum(batch => batch.Files.Count);
            var parts = new[] { files > 0 ? $"{files} new in place" : "", result.AlreadyThere > 0 ? $"{result.AlreadyThere} there already" : "", result.Asked > 0 ? $"{result.Asked} wait for your answer" : "", result.Damaged > 0 ? $"{result.Damaged} damaged" : "" };
            note.Result = parts.All(part => part.Length == 0) ? "It found nothing for this week." : $"{string.Join(", ", parts.Where(part => part.Length > 0))}.{(isCut ? $" {TooMuch}" : "")}";
            note.IsDone = !result.Failed;
            Take(result);
        }
        Save();
        try
        {
            Empty(work);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warn("what an add-on has left could not be deleted, the next start tries again");
        }
    }

    private static void Empty(string work) => SafeFile.Patiently(() =>
    {
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
    });

    private void Hear(Running running, string line)
    {
        lock (running.Said)
        {
            if (running.Said.Count >= MostLines) running.Said.RemoveAt(0);
            running.Said.Add(AddOn.Clean(line, LongestLine));
        }
    }

    /// <summary>Whatever a program writes about the login, it is not shown and not kept: not as it is, and not as it stands in an address, in JSON or in the head of a request.</summary>
    private static List<string> FormsOf(string name, string password)
    {
        const int shortest = 3;
        return [.. new[] { $"{name}:{password}", password, name }.Where(secret => secret.Length >= shortest).SelectMany(secret => (string[])
            [secret, Uri.EscapeDataString(secret), Uri.EscapeDataString(secret).Replace("%20", "+", StringComparison.Ordinal), JavaScriptEncoder.UnsafeRelaxedJsonEscaping.Encode(secret), JavaScriptEncoder.Default.Encode(secret), Convert.ToBase64String(Encoding.UTF8.GetBytes(secret))]).Distinct()];
    }

    private IReadOnlyList<AddOnView> ViewOfAddOns() => [.. _addOns.Select(addOn =>
    {
        var (note, running) = (_book.AddOns.GetValueOrDefault(addOn.Id) ?? new AddOnNote(), _running is { } now && now.Id == addOn.Id ? now : null);
        IReadOnlyList<string> said = [];
        if (running is not null)
            lock (running.Said) said = [.. running.Said.TakeLast(6)];
        // return new AddOnView(addOn, addOn.Print.Length > 0 && note.Allowed == addOn.Print, note.Allowed.Length > 0, _secrets.Has($"shop:{addOn.Id}:password"), running is not null, note.IsDone, note.Result, note.Started, said);  // 261226-140050 CLA
        return new AddOnView(addOn, addOn.Print.Length > 0 && note.Allowed == addOn.Print, note.Allowed.Length > 0, _secrets.Has(AddOn.SecretsOf(addOn.Id).Password), running is not null, note.IsDone, note.Result, note.Started, said);  // 261226-140050 CLA
    })];

    /// <summary>The app ends: nothing of a foreign program may be left.</summary>
    public void Dispose()
    {
        if (_running is { } running) Hinder(running, "wesimracers was closed");
    }
}
