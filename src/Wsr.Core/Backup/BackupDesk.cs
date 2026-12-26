using System.Text;
using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

public sealed record BackupSurroundings
{
    /// <summary>The folder of this Windows user, see <see cref="BackupBook"/>.</summary>
    public required string Own { get; init; }
    public required IBackupPlaces Places { get; init; }
    public required ISecretStore Secrets { get; init; }
    /// <summary>Names of keys that work on every PC. A login that renews itself works in one place only and is not among them.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [.. AiService.All.Select(static service => service.Id), YouTubeChat.KeySecret, DiscordChat.Secret, Obs.Secret, Pulsoid.Widget];
    public required Func<bool> GameRuns { get; init; }
    /// <summary>His scripts that stay where they are, because they need what lies beside them.</summary>
    public Func<IReadOnlyList<string>> Scripts { get; init; } = static () => [];
    /// <summary>Which of these programs run now.</summary>
    public required Func<IReadOnlyList<string>, IReadOnlyList<string>> Running { get; init; }
    public required IWeb Web { get; init; }
    /// <summary>In his browser.</summary>
    public Action<string> OpenLink { get; init; } = static _ => { };
    /// <summary>What this version brings along for the sign-in. Null = he makes one for himself.</summary>
    public (string Id, string Secret)? GoogleClient { get; init; }
    public Func<IReadOnlyList<CloudFolder>> Clouds { get; init; } = static () => [];
    public BackupList List { get; init; } = BackupList.Known;
    /// <summary>A name for this PC and its Windows user: two of them have two backups.</summary>
    public string Pc { get; init; } = "This PC";
    /// <summary>What makes that name one that no other PC has, see <see cref="BackupBook.Name"/>.</summary>
    public Func<string> Mark { get; init; } = static () => SpareCode.New()[..4];
    public string Version { get; init; } = "";
    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>Something on the page is another one now. Any thread.</summary>
    public Action Changed { get; init; } = static () => { };
}

/// <summary>
/// Keeps the settings of all games and programs of the rig: once a day, one zip for each program that has changed, and never one over the other. What a package was good for shows on the day when it is needed, so a
/// program that has suddenly lost most of its files does not push its good ones out: the driver is asked first.
/// </summary>
public sealed partial class BackupDesk : IBackupDesk, IDisposable
{
    /// <summary>Name of the code among the own logins.</summary>
    private const string CodeName = "backup-code", OwnFolder = "own:", Stopped = "Stopped. The next backup goes on from there.";
    /// <summary>This app itself in the list of programs.</summary>
    internal const string OwnId = "wesimracers";
    private readonly BackupSurroundings _world;
    /// <summary>Around the book, the view and what was found: the page asks and changes while a backup is at work.</summary>
    private readonly Lock _gate = new();
    private readonly BackupBook _book;
    private readonly Dictionary<string, BackupFound> _found = [];
    private IReadOnlyList<BackupProgram>? _all;
    private IReadOnlyList<CloudFolder> _clouds = [];
    private CancellationTokenSource? _stop;
    private Task _job = Task.CompletedTask;
    /// <summary>For a job that is still at work when the app ends.</summary>
    private TimeSpan _patience = TimeSpan.FromSeconds(3);
    private DateTime _touched;
    private bool _isOver, _looksAgain;
    private volatile BackupView _view = BackupView.Empty;

    public BackupDesk(BackupSurroundings world)
    {
        _world = world;
        _book = BackupBook.Load(world.Own);
        if (_book.Name.Length == 0) _book.Name = $"{CleanName(world.Pc)} {world.Mark()}".TrimEnd();
        _broughtBack = NewestBrought();
        Show();
    }

    public BackupView View => _view;

    /// <summary>What it is doing now. It never fails.</summary>
    public Task Job => _job;

    /// <summary>For the name of a folder. Google keeps a note of 124 bytes with it, and letters of other scripts have two or three.</summary>
    private static string CleanName(string name)
    {
        const int most = 90;
        var clean = string.Concat(name.Select(static letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or ' ' or '(' or ')' ? letter : '-')).Trim(' ', '-');
        while (Encoding.UTF8.GetByteCount(clean) > most) clean = clean[..^1];
        return clean.TrimEnd(' ', '-') is { Length: > 0 } good ? good : "PC";
    }

    /// <summary>What can lie in a backup: all programs that we know, and what he has added himself.</summary>
    private IReadOnlyList<BackupProgram> All
    {
        get
        {
            lock (_gate) return _all ??= [.. _world.List.Programs, .. _book.Own.Select(ProgramOf)];
        }
    }

    /// <summary>Those that he has not taken off the list.</summary>
    private IReadOnlyList<BackupProgram> Listed
    {
        get
        {
            lock (_gate) return [.. All.Where(program => !_book.Off.Contains(program.Id))];
        }
    }

    private BackupProgram ProgramOf(OwnBackupFolder own) => new()
    {
        Id = OwnFolder + own.Name, Name = own.Name, Group = own.IsForScripts ? "Folders of your scripts" : "Your own folders and files", IsOwn = true,
        // His documents are elsewhere on the next PC, or he is called otherwise there.
        Folders = [own.IsFile ? new BackupFolder { At = BackupList.Tokened(_world.Places, Path.GetDirectoryName(own.Path) ?? own.Path), Take = [Path.GetFileName(own.Path)] } : new BackupFolder { At = BackupList.Tokened(_world.Places, own.Path) }],
    };

    private DateTime Now => _world.Time.GetUtcNow().UtcDateTime;

    // ---- when ----

    private bool CanStart => _book.To != BackupTo.Nowhere && _view.Work == BackupWork.Nothing && !_world.GameRuns();

    /// <summary>
    /// It is time, while the PC runs. The usual moment is when it goes off, so here only what that has left, or for a PC that is never switched off. Whoever is just choosing what shall go along is not hurried, and after a
    /// failure it waits for an hour.
    /// </summary>
    public bool IsDue => CanStart && !(Past(_touched) is { } touched && Now - touched <= TimeSpan.FromMinutes(2)) && (_book.IsOpen || LastGood is not { } last || Now - last > TimeSpan.FromHours(_book.AtTheEnd ? 30 : 20))
        && !(Past(_book.LastTry) is { } tried && tried > (LastGood ?? DateTime.MinValue) && Now - tried < TimeSpan.FromHours(1));

    /// <summary>The PC goes off. Whoever only starts it again has nothing new to keep. But an evening counts, also when something was left over from the day before and followed at its beginning.</summary>
    public bool IsDueAtTheEnd => _book.AtTheEnd && CanStart && (_book.IsOpen || LastGood is not { } last || Now - last > TimeSpan.FromHours(1));

    private DateTime? LastGood => Past(_book.LastGood);

    /// <summary>A clock that was wrong once has written down a time that has not come yet. That one counts for nothing: else there would be no backup until then.</summary>
    private DateTime? Past(DateTime? time) => time <= Now + TimeSpan.FromHours(1) ? time : null;

    private static readonly TimeSpan Long = TimeSpan.FromDays(3);

    /// <summary>What he has to hear although he does not look at the page: he believes that he has a backup, and has none. Three days without one, although it was tried, or a program that waits so long for his word. Null = all is well.</summary>
    public (string Title, string Text)? Alarm
    {
        get
        {
            lock (_gate)
            {
                if (_book.To == BackupTo.Nowhere) return null;
                var since = LastGood ?? Past(_book.Chosen) ?? DateTime.MinValue;
                if (Past(_book.LastTry) > since && Now - since > Long) return ("No backup for three days", _view.Trouble.Length > 0 ? _view.Trouble : "It was cut short every time. The page Backup says more.");
                return _book.Asks.FirstOrDefault(name => _book.Kept.GetValueOrDefault(name) is { } kept && Now - kept.Made > Long) is { } asks ? ("One program is not kept any more", Waits(asks)) : null;
            }
        }
    }

    public bool IsOverdue => Alarm is not null;

    /// <summary>For the driver, about a program that has much less than the last time.</summary>
    public static string Waits(string name) => $"{name} has much less than before, so it is not kept any more. Say on the page Backup if that is right.";

    // ---- what he chooses ----

    public void Look()
    {
        // What he has just added while something else goes on is looked at after that.
        lock (_gate) _looksAgain = !_job.IsCompleted;
        Begin(BackupWork.Looking, stop =>
        {
            var clouds = _world.Clouds();
            lock (_gate) _clouds = clouds;
            LookAtAll(stop);
            return Task.CompletedTask;
        });
    }

    public void Choose(BackupTo to, string folder = "")
    {
        lock (_gate) if (_book.To == to && _book.Folder == folder) return;
        // One that is on its way goes to the place of before, and counts for nothing here.
        if (_view.Work is BackupWork.Saving or BackupWork.Deleting) Stop();
        Change(book =>
        {
            (book.To, book.Folder, book.Kept, book.Asks, book.Drop, book.LastGood, book.LastTry, book.IsOpen, book.Chosen) = (to, folder, [], [], [], null, null, false, Now);
            _view = _view with { Pcs = null, Back = [], From = "", Trouble = "" };
        });
    }

    private bool HasKeys => _book.To != BackupTo.Nowhere && !_book.WithoutKeys;

    /// <summary>One for all that is locked from now on. When Windows cannot open his logins any more it is gone too: then there is another one, and he has to write that down. Whoever comes from another PC may still type in the one that he has.</summary>
    private void MakeSureOfCode()
    {
        if (!HasKeys || _world.Secrets.Has(CodeName)) return;
        try
        {
            _world.Secrets.Write(CodeName, SpareCode.New());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("making the code for the backup", error);
        }
        lock (_gate) _book.KeepsCode = false;
    }

    public void AtTheEnd(bool on) => Change(book => book.AtTheEnd = on);

    public void Tick(string id, bool on)
    {
        var isMore = id.Contains('/', StringComparison.Ordinal) && !id.StartsWith(OwnFolder, StringComparison.Ordinal);
        Change(book =>
        {
            var (list, isIn) = isMore ? (book.Also, on) : (book.Without, !on);
            list.Remove(id);
            if (isIn) list.Add(id);
            // With much less in it, it would look as if something was lost.
            if (isMore && !on && All.FirstOrDefault(program => id.StartsWith(program.Id + "/", StringComparison.Ordinal)) is { } program) book.Kept.Remove(program.Name);
        });
        // What is large has not been counted yet.
        if (isMore) Look();
    }

    public void Add(string path, bool isFile = false)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        var isOurs = ((string[])["own", "data"]).Any(name => _world.Places.Of(name) is { } ours && BackupList.IsWithin(path, ours));
        if (isOurs || path.Split(Path.DirectorySeparatorChar).Contains(BackupPack.Root, StringComparer.OrdinalIgnoreCase))
        {
            Update(view => view with { Trouble = isOurs ? "What this app keeps goes along by itself: it is the first one in the list." : "There lies the backup itself." });
            return;
        }
        Change(book =>
        {
            book.NotAgain.RemoveAll(known => known.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (book.Own.FindIndex(known => known.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at) book.Own[at] = book.Own[at] with { IsForScripts = false };
            else book.Own.Add(new OwnBackupFolder(FreeName(book, path), path, isFile));
        });
        Look();
    }

    private string FreeName(BackupBook book, string path)
    {
        var name = CleanName(Path.GetFileName(path) is { Length: > 0 } last ? last : path);
        var free = name;
        // Not the name of one whose packages are about to be deleted either.
        for (var more = 2; _world.List.Programs.Select(static known => known.Name).Concat(book.Own.Select(static own => own.Name)).Concat(book.Drop).Contains(free, StringComparer.OrdinalIgnoreCase); more++) free = $"{name} {more}";
        return free;
    }

    /// <summary>Whoever expects his scripts in the backup expects also what they need. So the folder of a script that stays where it is goes along by itself, until he takes it off the list.</summary>
    private void TakeScriptsAlong(CancellationToken stop)
    {
        // Of a folder in which everything of his lies only the script itself.
        List<(string Script, string Path, bool IsFile)> scripts = [.. _world.Scripts().Select(script => Path.GetDirectoryName(script) is { } folder && !IsWide(folder) ? (script, folder, false) : (script, script, true))];
        static bool IsFor(OwnBackupFolder own, string script) => own.IsFile ? own.Path.Equals(script, StringComparison.OrdinalIgnoreCase) : BackupList.IsWithin(script, own.Path);
        bool IsMissing(BackupBook book, (string Script, string Path, bool IsFile) one) => !book.NotAgain.Contains(one.Path, StringComparer.OrdinalIgnoreCase) && !book.Own.Exists(own => IsFor(own, one.Script));
        bool IsLeft(OwnBackupFolder own) => own.IsForScripts && !scripts.Exists(one => IsFor(own, one.Script));
        lock (_gate) if (!_book.Own.Exists(IsLeft) && !scripts.Exists(one => IsMissing(_book, one))) return;
        Note(book =>
        {
            book.Own.RemoveAll(IsLeft);
            foreach (var one in scripts)
                if (IsMissing(book, one)) book.Own.Add(new OwnBackupFolder(FreeName(book, one.Path), one.Path, one.IsFile, IsForScripts: true));
        }, stop);

        bool IsWide(string folder) => Path.GetPathRoot(folder) == folder || ((string[])["profile", "documents", "public"]).Any(name => _world.Places.Of(name) is { } place && place.Equals(folder, StringComparison.OrdinalIgnoreCase))
            || (_world.Places.Of("profile") is { } home && ((string[])["Desktop", "Downloads"]).Any(name => Path.Combine(home, name).Equals(folder, StringComparison.OrdinalIgnoreCase)));
    }

    public void TakeOff(string id, bool withBackups)
    {
        if (All.FirstOrDefault(program => program.Id == id) is not { } program) return;
        Change(book =>
        {
            if (book.Own.Find(own => OwnFolder + own.Name == id) is { } own)
            {
                book.Own.Remove(own);
                if (own.IsForScripts) book.NotAgain.Add(own.Path);
            }
            else if (!book.Off.Contains(id)) book.Off.Add(id);
            book.Asks.Remove(program.Name);
            if (!withBackups) return;
            book.Kept.Remove(program.Name);
            if (!book.Drop.Contains(program.Name)) book.Drop.Add(program.Name);
        });
        // When something else is going on it follows after that, and when the place cannot be reached with the next backup.
        if (withBackups) Begin(BackupWork.Deleting, stop => DropUnwantedAsync(Shelf(), stop));
    }

    public void PutBack(string id)
    {
        Change(book =>
        {
            book.Off.Remove(id);
            if (All.FirstOrDefault(program => program.Id == id) is { } program) book.Drop.Remove(program.Name);
        });
        Look();
    }

    /// <summary>From now on what is there now is what the next time is measured against.</summary>
    public void Agree(string id) => Change(book =>
    {
        if (All.FirstOrDefault(program => program.Id == id) is not { } program) return;
        book.Kept.Remove(program.Name);
        book.Asks.Remove(program.Name);
    });

    public void WithKeys(bool on)
    {
        Change(book => book.WithoutKeys = !on);
        MakeSureOfCode();
        Show();
    }

    public void KeepsCode() => Change(static book => book.KeepsCode = true);

    public string SaveSheet(string folder)
    {
        try
        {
            // Google shows an app only what the same client has made. When a version brings one along, the backup of whoever began with his own goes on with that.
            var client = _book.To == BackupTo.GoogleDrive && Client is { } his && his.Id != _world.GoogleClient?.Id ? Client : null;
            MakeSureOfCode();
            Show();
            var place = _book.To == BackupTo.Folder ? Path.Combine(_book.Folder, BackupPack.Root) : $"your Google Drive, folder \"{BackupPack.Root}\"";
            File.WriteAllText(Path.Combine(folder, BackupSheet.FileName), BackupSheet.Write(PcName, place, HasKeys ? _view.Code : "", client));
            if (HasKeys) KeepsCode();
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("writing the page about the backup", error);
            return "It could not be written there. Please take another folder.";
        }
    }

    private void Change(Action<BackupBook> change)
    {
        lock (_gate)
        {
            change(_book);
            _all = null;
            _touched = Now;
            _book.Save(_world.Own);
            _view = Shown(_view);
        }
        _world.Changed();
    }

    /// <summary>What a job writes down. After it was stopped it writes nothing any more: he may have chosen another place meanwhile.</summary>
    private void Note(Action<BackupBook> change, CancellationToken stop) => Change(book =>
    {
        if (!stop.IsCancellationRequested) change(book);
    });

    // ---- one thing after the other ----

    public void Stop() => _stop?.Cancel();

    /// <summary>Does nothing while something else is going on: every button of the page waits for it.</summary>
    private void Begin(BackupWork work, Func<CancellationToken, Task> job)
    {
        lock (_gate)
        {
            if (!_job.IsCompleted) return;
            _stop?.Dispose();
            _stop = new CancellationTokenSource();
            var stop = _stop.Token;
            _view = Shown(_view) with { Work = work, Doing = "", Share = 0, Trouble = "" };
            _job = Task.Run(async () =>
            {
                var trouble = await TroubleOfAsync(work, job, stop).ConfigureAwait(false);
                lock (_gate) _view = Shown(_view) with { Work = BackupWork.Nothing, Doing = "", SignInLink = "", Trouble = trouble };
                _world.Changed();
            });
            _job.ContinueWith(_ => GoOn(work), TaskScheduler.Default);
        }
        _world.Changed();
    }

    /// <summary>What he has asked for while something else was going on.</summary>
    private void GoOn(BackupWork last)
    {
        bool looks, drops;
        lock (_gate) (looks, drops, _looksAgain) = (_looksAgain && !_isOver, _book.Drop.Count > 0 && last != BackupWork.Deleting && !_isOver && !_world.GameRuns(), false);
        if (looks) Look();
        else if (drops) Begin(BackupWork.Deleting, stop => DropUnwantedAsync(Shelf(), stop));
    }

    private static async Task<string> TroubleOfAsync(BackupWork work, Func<CancellationToken, Task> job, CancellationToken stop)
    {
        try
        {
            await job(stop).ConfigureAwait(false);
            return "";
        }
        catch (OperationCanceledException)
        {
            return work == BackupWork.Saving ? Stopped : "Stopped.";
        }
        catch (Exception error) when (error is BackupException or ChatException)
        {
            return error.Message;
        }
        catch (WebFault)
        {
            return "Google cannot be reached.";
        }
        catch (IOException error) when (SafeFile.IsFull(error))
        {
            return "There is no room left on the drive of this PC.";
        }
        catch (Exception error)
        {
            Log.Error("backup", error);
            return "Something went wrong. The log says what.";
        }
    }

    private void Tell(string doing, float share) => Update(view => view with { Doing = doing, Share = Math.Clamp(share, 0, 1) });

    private void Update(Func<BackupView, BackupView> change)
    {
        lock (_gate) _view = change(_view);
        _world.Changed();
    }

    private void Show() => Update(Shown);

    /// <summary>What this PC is called there.</summary>
    private string PcName => _book.Name;

    private BackupView Shown(BackupView view)
    {
        lock (_gate)
        {
            return view with
            {
                To = _book.To, Folder = _book.Folder, Pc = PcName, AtTheEnd = _book.AtTheEnd, SignedIn = _world.Secrets.Has(DriveShelf.Secret), WantsClient = _world.GoogleClient is null, Clouds = _clouds, HasLooked = _found.Count > 0,
                LastGood = LastGood, IsOpen = _book.IsOpen, WithKeys = !_book.WithoutKeys, KeepsCode = _book.KeepsCode, HasLocked = _book.Kept.ContainsKey(BackupPack.Keys), Code = _world.Secrets.Read(CodeName) is { } code ? SpareCode.Shown(code) : "", Rows = [.. Listed.Select(RowOf).OfType<BackupRow>()],
                Off = [.. All.Where(program => _book.Off.Contains(program.Id)).Select(static program => new ProgramOff(program.Id, program.Name))], Asks = [.. _book.Asks], KeysMissed = _book.Kept.GetValueOrDefault(BackupPack.Keys)?.Missed ?? 0,
                SignIn = [.. _world.List.SignIn.Where(one => BackupList.Resolve(_world.Places, one.Seen) is { } seen && Directory.Exists(seen)).Select(static one => one.Name)],
                Brought = _broughtBack, WantsStart = WishThatWaits() is not null,
            };
        }
    }

    private BackupRow? RowOf(BackupProgram program)
    {
        var kept = _book.Kept.GetValueOrDefault(program.Name);
        // Most drivers have ten of the sixty.
        if (!_found.TryGetValue(program.Id, out var found) || (found.Files.Count == 0 && kept is null && !program.IsOwn)) return null;
        var logins = found.Files.Count(static file => file.IsLogin);
        // Nothing but a login: it is in the locked package or nowhere.
        var isAllLogin = logins == found.Files.Count && logins > 0;
        if (isAllLogin) kept = HasKeys ? _book.Kept.GetValueOrDefault(BackupPack.Keys) : null;
        var isKept = kept is not null && (isAllLogin ? kept.Missed == 0 && found.Files.All(file => file.Written < kept.Made.AddMinutes(1)) : kept.Print == found.Print);
        return new BackupRow(program.Id, program.Name, program.Group, !_book.Without.Contains(program.Id), found.Files.Count, found.Size, kept?.Made, isKept, HasShrunk(found))
        {
            IsOwn = program.IsOwn, Place = _book.Own.Find(own => OwnFolder + own.Name == program.Id)?.Path ?? "", Logins = logins, Unread = found.Unread, Links = found.Links, TooMany = found.TooMany, FilesBefore = kept?.Files ?? 0,
            Missed = isAllLogin ? 0 : kept?.Missed ?? 0, WholeAt = isAllLogin ? null : kept?.Whole, IsHuge = found.Size > Huge,
            More = [.. program.More.Where(more => BackupList.Resolve(_world.Places, more.At) is { } root && more.Take.Any(take => Directory.Exists(Path.Combine(root, take.TrimEnd('/')))))
                .Select(more => new BackupRow($"{program.Id}/{more.Id}", more.Name, program.Group, _book.Also.Contains($"{program.Id}/{more.Id}"), 0, 0, null, false, false))],
        };
    }

    // ---- looking ----

    private void LookAtAll(CancellationToken stop)
    {
        TakeScriptsAlong(stop);
        foreach (var program in Listed)
        {
            stop.ThrowIfCancellationRequested();
            string[] also;
            lock (_gate) also = [.. _book.Also.Where(id => id.StartsWith(program.Id + "/", StringComparison.Ordinal)).Select(id => id[(program.Id.Length + 1)..])];
            var found = BackupScan.Look(program, _world.Places, _world.List.Never, also, stop);
            bool isKnown;
            lock (_gate)
            {
                isKnown = _found.ContainsKey(program.Id) || _book.Kept.ContainsKey(program.Name);
                _found[program.Id] = found;
            }
            // Nobody has asked him about it, so nothing huge goes along without his word.
            if (!isKnown && found.Size > Huge && _book.Own.Exists(own => own.IsForScripts && OwnFolder + own.Name == program.Id)) Note(book => book.Without.Add(program.Id), stop);
        }
    }

    private const long Huge = 300L << 20;

    /// <summary>Less than half of the files, or of the bytes, of last time: something may have been emptied. Not when it was next to nothing before.</summary>
    private bool HasShrunk(BackupFound found)
    {
        const float much = 0.5f;
        const int fewFiles = 3, fewBytes = 4096;
        return _book.Kept.GetValueOrDefault(found.Program.Name) is { } kept && ((found.Lasting < kept.Files * much && kept.Files - found.Lasting >= fewFiles) || (found.LastingSize < kept.Bytes * much && kept.Bytes - found.LastingSize >= fewBytes));
    }

    public void Dispose()
    {
        if (_isOver) return;
        _isOver = true;
        Stop();
        // A package that is on its way is given up. The next time begins with it.
        if (_job.Wait(_patience)) _stop?.Dispose();
        Forget();
    }
}
