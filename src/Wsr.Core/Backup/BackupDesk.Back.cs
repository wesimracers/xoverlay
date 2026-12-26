using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Wsr.Core.Buttons;
using Wsr.Core.Knowledge;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>What the next start of the app does with its own files, before it opens any of them.</summary>
/// <param name="TakesBack">It takes away again what came out of the backup. Else it brings it.</param>
/// <param name="Keep">Name of the folder in which what was there before is kept.</param>
public sealed record OwnWish(bool TakesBack, string Keep);

/// <summary>What was brought back the last time.</summary>
/// <param name="Trouble">What did not work at the start of the app, for the driver. Empty = all of it did.</param>
public sealed record BroughtBack(DateTime At, IReadOnlyList<string> Names, string Trouble = "");

/// <summary>What a key was, and what has come in its place. Among the logins of this Windows user, like the keys themselves: for every time that something was brought back, by the name of the folder that keeps the rest.</summary>
public sealed record KeyChange(string? Before, string Now);

/// <summary>The way back: what lies in the backup, what of it differs from this PC, and then, on the driver's word, everything where it belongs.</summary>
public sealed partial class BackupDesk
{
    private const string Waiting = "backup-waiting", WaitingName = "wesimracers.zip", WaitingLocked = "wesimracers-locked.zip", WishName = "wish.json", OwnKeys = "keys-of-wesimracers.json", Fetched = "backup-fetched", Before = "before-restore", NoteName = "what.json",
        Since = "changed since restore", KeysName = "keys-before-restore", Moment = "yyyy-MM-dd HH.mm.ss";
    /// <summary>What was there before something was brought back stays for so long.</summary>
    private static readonly TimeSpan KeepsBefore = TimeSpan.FromDays(90);
    private IReadOnlyList<BackupPack> _there = [];
    /// <summary>The code for the locked package of the other PC. It is kept once it has opened something. What it opens never lies open on the disk.</summary>
    private string? _code;
    private BroughtBack? _broughtBack;

    public void FindBackups() => Begin(BackupWork.Looking, async stop =>
    {
        _there = await Shelf().ListAsync(stop).ConfigureAwait(false);
        IReadOnlyList<BackupPc> pcs = [.. _there.GroupBy(static pack => pack.Pc).Select(static pc => new BackupPc(pc.Key, pc.Max(static pack => pack.Made))).OrderByDescending(static pc => pc.Newest)];
        if (pcs.Count == 0) MakeSureOfCode();
        Update(view => Shown(view) with { Pcs = pcs, Back = [], From = "", After = [] });
        if (pcs.Count == 1) ShowFrom(pcs[0].Name);
    });

    public void From(string pc) => ShowFrom(pc);

    private void ShowFrom(string pc)
    {
        // On a new PC he wants all of it. On one that is in use, only what he looks for.
        var all = _book.LastGood is null;
        var names = _there.Where(pack => pack.Pc == pc).GroupBy(static pack => pack.Name).OrderBy(static program => program.Key == BackupPack.Keys ? 1 : 0).ThenBy(static program => program.Key, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<ReturnRow> rows = [.. names.Select(program => (Name: program.Key, Versions: (IReadOnlyList<DateTime>)[.. program.Select(static pack => pack.Made).OrderDescending()]))
            .Select(program => new ReturnRow(program.Name, program.Versions, all && program.Name != BackupPack.Keys ? program.Versions[0] : null)
            {
                IsLocked = program.Name == BackupPack.Keys, IsOwn = program.Name != BackupPack.Keys && !_world.List.Programs.Any(known => known.Name == program.Name),
            })];
        Update(view => view with { From = pc, After = [], Back = rows });
    }

    public void Pick(string name, DateTime? made) => ChangeRow(name, row => row with { Chosen = made, Plan = null, Result = "" });

    public void Put(string name, string folder)
    {
        ChangeRow(name, row => row with { Place = Path.TrimEndingDirectorySeparator(folder), Plan = null, Result = "" });
        // What of it is locked goes to the same place, also when the rest of the locked ones is back already.
        ChangeRow(BackupPack.Keys, static keys => keys with { Chosen = keys.Chosen ?? keys.Done, Plan = null, Result = "" });
        Compare();
    }

    private void ChangeRow(string name, Func<ReturnRow, ReturnRow> change) => Update(view => view with { Back = [.. view.Back.Select(row => row.Name == name ? change(row) : row)] });

    public void Open(string code) => Begin(BackupWork.Fetching, async stop =>
    {
        if (SpareCode.From(code) is not { } clean) throw new BackupException("The code has 25 letters and digits. Something is missing or too much.");
        if (_view.Back.FirstOrDefault(static row => row.IsLocked) is not { } row) return;
        // The newest one can be cut off, because the PC has died while it was sent, or it was locked with another code.
        foreach (var made in row.Versions)
        {
            using var zip = Unlock(await FetchAsync(row, made, stop).ConfigureAwait(false), clean);
            if (zip is null) continue;
            _code = clean;
            ChangeRow(row.Name, open => open with { Chosen = made, IsLocked = false });
            return;
        }
        throw new BackupException(NoFit);
    });

    private const string NoFit = "This code does not open it. Is it the one from that PC?";

    /// <summary>Null when the code does not fit, or not all of it is there.</summary>
    private static ZipArchive? Unlock(string file, string code)
    {
        var box = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (LockedBox.Open(box, code) is { } plain) return new ZipArchive(plain, ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            // It is damaged further inside.
        }
        box.Dispose();
        return null;
    }

    private async Task<string> FetchAsync(ReturnRow row, DateTime made, CancellationToken stop)
    {
        var pack = _there.First(pack => pack.Pc == _view.From && pack.Name == row.Name && pack.Made == made);
        var file = Path.Combine(_world.Own, Fetched, $"{FileName.From(row.Name)}-{made:yyyyMMddHHmm}");
        if (File.Exists(file) && new FileInfo(file).Length == pack.Size) return file;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Tell(row.Name, 0);
        await Shelf().GetAsync(pack, file, got => Tell(row.Name, pack.Size > 0 ? (float)got / pack.Size : 0), stop).ConfigureAwait(false);
        if (new FileInfo(file).Length != pack.Size || (pack.Sha.Length > 0 && BackupPackage.ShaOf(file) != pack.Sha))
        {
            File.Delete(file);
            throw new BackupException($"The backup of {row.Name} did not arrive as it was sent. Please try again.");
        }
        return file;
    }

    public void Compare() => Begin(BackupWork.Fetching, async stop =>
    {
        foreach (var row in _view.Back.Where(static row => row is { Chosen: not null, Plan: null, IsLocked: false }).ToList())
        {
            using var zip = await OpenAsync(row, _code, stop).ConfigureAwait(false);
            if (NoteIn(zip, row.Name) is { } note) ChangeRow(row.Name, known => Planned(known, note));
            else ChangeRow(row.Name, static known => known with { Result = "A later version of wesimracers has made this one. Update first." });
        }
    });

    private async Task<ZipArchive> OpenAsync(ReturnRow row, string? code, CancellationToken stop)
    {
        var file = await FetchAsync(row, row.Chosen ?? row.Versions[0], stop).ConfigureAwait(false);
        try
        {
            return row.Name != BackupPack.Keys ? ZipFile.OpenRead(file) : Unlock(file, code ?? "") ?? throw new BackupException(NoFit);
        }
        catch (InvalidDataException error)
        {
            throw Damaged(row.Name, error);
        }
    }

    private static BackupNote? NoteIn(ZipArchive zip, string name)
    {
        try
        {
            return BackupPackage.ReadNote(zip);
        }
        catch (InvalidDataException error)
        {
            throw Damaged(name, error);
        }
    }

    private static BackupException Damaged(string name, Exception error) => new($"The backup of {name} is damaged. Try an older one.", needsHim: true, error);

    private ReturnRow Planned(ReturnRow row, BackupNote note)
    {
        ReturnPlan plan;
        if (row.Name == BackupPack.Keys) plan = BackupReturn.Plan(note, new BackupProgram { Id = BackupPack.Keys, Name = BackupPack.Keys }, [.. _view.Back.Where(static one => one is { IsOwn: true, Place.Length: > 0 }).Select(OwnOf), .. All], _world.Places, isLocked: true);
        else if (!row.IsOwn) plan = BackupReturn.Plan(note, All.First(program => program.Name == row.Name), _world.Places);
        else plan = BackupReturn.Plan(note, OwnOf(row = Placed(row, note)), _world.Places);
        return row with { Plan = plan, Running = RunningOf(plan), Result = "" };
    }

    private static BackupProgram OwnOf(ReturnRow row) => new() { Id = OwnFolder + row.Name, Name = row.Name, IsOwn = true, Root = row.Place, Folders = row.Place.Length == 0 ? [] : [new BackupFolder { At = row.At }] };

    /// <summary>A folder that he had added himself. Its place comes out of the backup, and that one does not decide where something is written: he does. When the folder is in his list on this PC too, he has said it already.</summary>
    private ReturnRow Placed(ReturnRow row, BackupNote note)
    {
        if (note.Folders.Concat(note.Files.Select(static file => file.At)).Distinct().ToList() is not [var at]) return row;
        var was = BackupList.IsOnServer(at) ? "" : BackupList.Resolve(_world.Places, at) ?? "";
        // A folder that came along by itself for a script he has never chosen.
        var isKnown = was.Length > 0 && !BackupReturn.IsOfWindows(was) && _book.Own.Exists(own => own.Name == row.Name && !own.IsForScripts) && All.Any(program => program.Id == OwnFolder + row.Name && program.Folders[0].At == at);
        return row with { At = at, Was = was.Length > 0 ? was : at, CanGoBack = was.Length > 0 && !BackupReturn.IsOfWindows(was), Place = row.Place.Length > 0 ? row.Place : isKnown ? was : "" };
    }

    /// <summary>Names of the programs that would write their own files over those that come back.</summary>
    private IReadOnlyList<string> RunningOf(ReturnPlan plan) => RunningOf(plan.Changing.Select(static file => file.Owner?.Id ?? "").Distinct());

    private IReadOnlyList<string> RunningOf(IEnumerable<string> owners) => [.. owners.Select(id => All.FirstOrDefault(program => program.Id == id)).OfType<BackupProgram>().Where(owner => owner.Closed.Count > 0 && _world.Running(owner.Closed).Count > 0).Select(static owner => owner.Name)];

    public void BringBack() => Begin(BackupWork.BringingBack, async stop =>
    {
        var stamp = Now.ToString(Moment, CultureInfo.InvariantCulture);
        var keep = Path.Combine(_world.Own, Before, stamp);
        List<string> after = [], names = [];
        try
        {
            foreach (var row in _view.Back.Where(static row => row is { Chosen: not null, Plan: not null }).ToList())
            {
                stop.ThrowIfCancellationRequested();
                Tell(row.Name, 0);
                if (row is { IsOwn: true, Place: "" })
                {
                    ChangeRow(row.Name, static known => known with { Result = "Choose first where it shall go." });
                    continue;
                }
                ReturnPlan plan;
                List<ReturnFile> later;
                IReadOnlyList<string> failed;
                var (isOurs, keys) = (false, 0);
                using (var zip = await OpenAsync(row, _code, stop).ConfigureAwait(false))
                {
                    // Once more: he may have worked on since he has looked.
                    plan = Planned(row, NoteIn(zip, row.Name) ?? row.Plan!.Note).Plan!;
                    if (RunningOf(plan) is { Count: > 0 } running)
                    {
                        ChangeRow(row.Name, known => known with { Running = running, Result = $"Close {Format.List(running)} first." });
                        continue;
                    }
                    // What belongs to this app takes its place when it starts, before it reads anything. Only what is never open and can be large goes there at once.
                    isOurs = plan.Program.Id == OwnId;
                    later = [.. plan.Files.Where(static file => file is { Owner.Id: OwnId, Kind: ReturnKind.New or ReturnKind.Other } && !IsLarge(file.Owner, file.Line))];
                    plan = plan with { Files = [.. plan.Files.Where(file => isOurs ? IsLarge(plan.Program, file.Line) : !later.Contains(file))] };
                    names.Add(row.Name);
                    failed = BackupReturn.Apply(plan, zip, Path.Combine(keep, FileName.From(row.Name)), stop);
                    _world.Replaced([.. plan.Changing.Select(static file => file.Target)]);
                    if (row.Name == BackupPack.Keys) keys = TakeOwnKeys(zip, stamp);
                    if (!isOurs && later.Count > 0)
                    {
                        // Of the locked package only what lies open on every PC anyway, never a key.
                        var some = Path.Combine(_world.Own, Fetched, WaitingLocked);
                        File.Delete(some);
                        BackupPackage.Copy(zip, plan.Note with { Program = OwnId, Files = [.. later.Select(static file => file.Line)] }, some);
                        Wait(new OwnWish(TakesBack: false, stamp), some, WaitingLocked);
                    }
                }
                if (isOurs)
                {
                    Wait(new OwnWish(TakesBack: false, stamp), await FetchAsync(row, row.Chosen!.Value, stop).ConfigureAwait(false), WaitingName);
                    ChangeRow(row.Name, known => known with { Result = failed.Count > 0 ? InWords(0, failed, 0) : "Ready. It comes with the next start of wesimracers." });
                    continue;
                }
                var (written, missing) = (plan.Count(ReturnKind.New) + plan.Count(ReturnKind.Other) - failed.Count + keys, plan.Count(ReturnKind.NoPlace));
                if (written + later.Count == 0) names.Remove(row.Name);
                ChangeRow(row.Name, known => known with { Result = $"{InWords(written, failed, missing)}{(later.Count > 0 ? " The rest comes with the next start of wesimracers." : "")}", Plan = null, Done = known.Chosen, Chosen = failed.Count > 0 ? known.Chosen : null });
                if (written > 0 && plan.Program.After.Length > 0) after.Add(plan.Program.After);
            }
        }
        finally
        {
            // Also when it was stopped in the middle: what is there by then can be taken back.
            if (names.Count > 0) SafeFile.Write(Path.Combine(keep, NoteName), JsonSerializer.SerializeToUtf8Bytes(new BroughtBack(Now, names), BackupJson.Default.BroughtBack));
            ForgetBefore();
            _broughtBack = NewestBrought();
        }
        Update(view => Shown(view) with { After = after });
        LookAtAll(stop);
    });

    /// <summary>Recordings and manuals.</summary>
    private static bool IsLarge(BackupProgram program, BackupLine line) => program.More.Any(more => more.At == line.At && more.Take.Any(take => new PathPattern(take).Takes(line.Path.Split('/'))));

    private static string InWords(int written, IReadOnlyList<string> failed, int missing)
    {
        List<string> words = [written == 0 && failed.Count == 0 ? "Everything was the same already." : $"{written} {(written == 1 ? "file is" : "files are")} back."];
        if (failed.Count > 0) words.Add($"{failed.Count} could not be written: {string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? " and more" : "")}.");
        if (missing > 0) words.Add($"{missing} {(missing == 1 ? "has" : "have")} no place on this PC. Is the game installed?");
        return string.Join(' ', words);
    }

    private int TakeOwnKeys(ZipArchive zip, string stamp)
    {
        using var stream = zip.GetEntry(OwnKeys)?.Open();
        return TakeKeys((stream is null ? null : JsonSerializer.Deserialize(stream, BackupJson.Default.DictionaryStringString)) ?? [], IsLasting, _code, stamp);
    }

    /// <summary>A key that never changes by itself. A sign-in that renews itself is worth nothing when it is an old one. The folder of a shop may still have to come.</summary>
    private bool IsLasting(string name) => _world.Keys.Contains(name) || name.StartsWith(AddOn.Secret, StringComparison.Ordinal);

    /// <param name="code">With which they were opened. Null = this PC did that by itself.</param>
    private int TakeKeys(IReadOnlyDictionary<string, string> keys, Func<string, bool> isWelcome, string? code, string stamp)
    {
        var changes = keys.Where(key => isWelcome(key.Key) && _world.Secrets.Read(key.Key) != key.Value).ToDictionary(static key => key.Key, key => new KeyChange(_world.Secrets.Read(key.Key), key.Value));
        // First written down, then done, like every file.
        if (changes.Count > 0) WriteKeysBefore(all => all[stamp] = changes);
        foreach (var (name, change) in changes) _world.Secrets.Write(name, change.Now);
        // From now on this PC locks with the same code, as long as it has locked nothing with another one: he has only one to look after, and he has it.
        if (code is not null && (!_world.Secrets.Has(CodeName) || !_book.Kept.ContainsKey(BackupPack.Keys)))
        {
            _world.Secrets.Write(CodeName, code);
            KeepsCode();
        }
        return changes.Count;
    }

    private void TakeKeysBack(string stamp) => WriteKeysBefore(all =>
    {
        // One that he has typed in since is newer than both.
        foreach (var (name, change) in all.GetValueOrDefault(stamp) ?? [])
            if (_world.Secrets.Read(name) == change.Now) _world.Secrets.Write(name, change.Before);
        all.Remove(stamp);
    });

    private void WriteKeysBefore(Action<Dictionary<string, Dictionary<string, KeyChange>>> change)
    {
        var text = _world.Secrets.Read(KeysName);
        var all = text is null ? [] : JsonSerializer.Deserialize(text, BackupJson.Default.DictionaryStringDictionaryStringKeyChange) ?? [];
        change(all);
        var now = all.Count == 0 ? null : JsonSerializer.Serialize(all, BackupJson.Default.DictionaryStringDictionaryStringKeyChange);
        if (now != text) _world.Secrets.Write(KeysName, now);
    }

    /// <summary>What was there before older returns. The last one stays, whatever its age: that is the one that can be taken back.</summary>
    private void ForgetBefore()
    {
        var folder = Path.Combine(_world.Own, Before);
        if (!Directory.Exists(folder)) return;
        foreach (var old in Directory.GetDirectories(folder).Order(StringComparer.Ordinal).SkipLast(1))
            if (DateTime.TryParseExact(Path.GetFileName(old), Moment, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var made) && Now - made > KeepsBefore)
            {
                TryDelete(old);
                WriteKeysBefore(all => all.Remove(Path.GetFileName(old)));
            }
    }

    /// <summary>What was fetched holds the settings of a PC and is of no use any more.</summary>
    private void Forget() => TryDelete(Path.Combine(_world.Own, Fetched));

    // ---- taking it back ----

    private string? NewestBefore() => Path.Combine(_world.Own, Before) is var folder && Directory.Exists(folder) ? Directory.GetDirectories(folder).Order(StringComparer.Ordinal).LastOrDefault() : null;

    /// <summary>What can be taken back. Not what goes with the next start anyway.</summary>
    private BroughtBack? NewestBrought()
    {
        if (NewestBefore() is not { } keep || WishThatWaits() is { TakesBack: true } wish && wish.Keep == Path.GetFileName(keep)) return null;
        return SafeFile.Read(Path.Combine(keep, NoteName), static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.BroughtBack)) ?? new BroughtBack(Directory.GetCreationTimeUtc(keep), []);
    }

    public void TakeBack() => Begin(BackupWork.BringingBack, _ =>
    {
        if (NewestBefore() is not { } keep) return Task.CompletedTask;
        var (stamp, ours) = (Path.GetFileName(keep), Path.Combine(keep, OwnId));
        if (RunningOf(Directory.GetDirectories(keep).SelectMany(BackupReturn.OwnersIn).Distinct()) is { Count: > 0 } running) throw new BackupException($"Close {Format.List(running)} first, then take it back.", needsHim: true);
        var aside = Path.Combine(_world.Own, Since, stamp);
        var (failed, changed, loose) = (0, 0, 0);
        // As long as our own files wait for the next start, nothing of them has changed, and they do not have to come at all.
        var waits = WishThatWaits() is { TakesBack: false } wish && wish.Keep == stamp;
        if (waits) Directory.Delete(Path.Combine(_world.Own, Waiting), recursive: true);
        foreach (var folder in Directory.GetDirectories(keep).Where(folder => waits || folder != ours))
        {
            var done = BackupReturn.Undo(folder, aside);
            (failed, changed, loose) = (failed + done.Failed, changed + done.Changed, loose + done.Loose);
        }
        TakeKeysBack(stamp);
        if (failed > 0) throw new BackupException($"{failed} {(failed == 1 ? "file" : "files")} could not be put back. Close the games and programs, and try again.");
        // They are open now, and the app would write over them what it knows.
        if (Directory.Exists(ours)) Wait(new OwnWish(TakesBack: true, stamp));
        else Directory.Delete(keep, recursive: true);
        _broughtBack = NewestBrought();
        List<string> after = [];
        if (loose > 0) after.Add($"The list of what was there before is damaged, so {loose} {(loose == 1 ? "file has" : "files have")} not found the way back. {(loose == 1 ? "It lies" : "They lie")} in {aside}.");
        else if (changed > 0) after.Add($"Everything is as it was before. {changed} {(changed == 1 ? "file that you have changed since then is" : "files that you have changed since then are")} kept in {aside}.");
        Update(view => Shown(view) with
        {
            After = after,
            Back = [.. view.Back.Select(static row => row with { Result = "", Plan = null })],
        });
        return Task.CompletedTask;
    });

    // ---- the next start ----

    private OwnWish? WishThatWaits() => WishIn(Path.Combine(_world.Own, Waiting));

    private static OwnWish? WishIn(string waiting) => SafeFile.Read(Path.Combine(waiting, WishName), static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.OwnWish));

    /// <param name="package">Fetched or made for this, so it can go there.</param>
    /// <param name="name">What it is called there.</param>
    private void Wait(OwnWish wish, string? package = null, string name = "")
    {
        var waiting = Directory.CreateDirectory(Path.Combine(_world.Own, Waiting)).FullName;
        if (package is not null) File.Move(package, Path.Combine(waiting, name), overwrite: true);
        SafeFile.Write(Path.Combine(waiting, WishName), JsonSerializer.SerializeToUtf8Bytes(wish, BackupJson.Default.OwnWish), keepOld: false);
    }

    /// <summary>For the start of the app, before anything of it is open: our own files that the driver has brought back take their places, or go again. It never fails: an app that does not start would be the worst of all.</summary>
    /// <param name="own">See <see cref="BackupSurroundings.Own"/>.</param>
    public static void Finish(string own, IBackupPlaces places)
    {
        var waiting = Path.Combine(own, Waiting);
        var (keep, trouble) = ("", "");
        try
        {
            if (!Directory.Exists(waiting) || WishIn(waiting) is not { Keep: not null } wish) return;
            // First of all it is no wish any more: one that went wrong would else go wrong at every start, and one that cannot be deleted would undo every day what he has changed.
            SafeFile.Patiently(() => File.Delete(Path.Combine(waiting, WishName)));
            var stamp = Path.GetFileName(wish.Keep);
            keep = Path.Combine(own, Before, stamp);
            var aside = Path.Combine(own, Since, stamp);
            if (wish.TakesBack)
            {
                var failed = BackupReturn.Undo(Path.Combine(keep, OwnId), aside).Failed;
                if (failed == 0) Directory.Delete(keep, recursive: true);
                else trouble = $"{failed} {(failed == 1 ? "file" : "files")} of wesimracers could not be put back. Try it once more.";
                Log.Info($"our own files are as they were before{(failed > 0 ? $", {failed} not" : "")}");
            }
            else trouble = Bring(waiting, Path.Combine(keep, OwnId), aside, places);
            // Everything in it has found its place already.
            new WholeSettings(own, places.Of("data")!).Remember();
        }
        catch (Exception error)
        {
            Log.Error("bringing back our own files", error);
            trouble = "The settings of wesimracers did not come back: their backup is damaged, or somebody has changed it. They are as they were. Try the one of an older day.";
        }
        finally
        {
            TryDelete(waiting);
            if (trouble.Length > 0) Say(keep, trouble);
        }
    }

    /// <summary>Nobody sees the start of the app. It stands on the page then, beside what was brought back.</summary>
    private static void Say(string keep, string trouble)
    {
        try
        {
            var note = Path.Combine(keep, NoteName);
            var brought = SafeFile.Read(note, static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.BroughtBack)) ?? new BroughtBack(DateTime.UtcNow, [OwnId]);
            SafeFile.Write(note, JsonSerializer.SerializeToUtf8Bytes(brought with { Trouble = trouble }, BackupJson.Default.BroughtBack));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("writing down what did not come back", error);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("tidying up after the backup", error);
        }
    }

    /// <returns>What did not work, for the driver. Empty = all of it did.</returns>
    private static string Bring(string waiting, string keep, string aside, IBackupPlaces places)
    {
        var us = BackupList.Known.Programs.First(static program => program.Id == OwnId);
        var (data, own) = (places.Of("data")!, places.Of("own")!);
        var words = Path.Combine(own, DriverBook.FileName);
        var (settings, shops, known) = (SettingsStore.Read(data), SorterBook.Load(own), new DriverBook(words).Lines);
        var forTheAi = new AiBook(Path.Combine(own, AiBook.Folder));
        var text = forTheAi.Whole();
        var (done, failed) = (0, new List<string>());
        try
        {
            foreach (var package in new[] { WaitingName, WaitingLocked }.Select(name => Path.Combine(waiting, name)).Where(File.Exists))
            {
                using var zip = ZipFile.OpenRead(package);
                if (BackupPackage.ReadNote(zip) is not { Program: OwnId } note) continue;
                // What is large is there already.
                var plan = BackupReturn.Plan(note with { Files = [.. note.Files.Where(line => !IsLarge(us, line))] }, us, places);
                failed.AddRange(BackupReturn.Apply(plan, zip, keep, default));
                done += plan.Changing.Count();
            }
            AskAgain(data, settings);
            AskAgain(own, shops);
            new DriverBook(words).AskAgain(known);
            forTheAi.AskAgain(text);
        }
        catch (Exception)
        {
            // Something in it could start a program, and nobody has made it ask him first. So nothing of it stays.
            BackupReturn.Undo(keep, aside);
            throw;
        }
        Log.Info($"brought back: {done - failed.Count} of our own files{(failed.Count > 0 ? $", {failed.Count} not" : "")}");
        return failed.Count == 0 ? "" : $"{failed.Count} {(failed.Count == 1 ? "file" : "files")} of wesimracers did not come back: {string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? " and more" : "")}.";
    }

    /// <summary>A button can start a program, or type into one. A backup lies where others may get at it, so what it brings along waits for his yes, like a script. What the same button did on this PC before needs none.</summary>
    private static void AskAgain(string data, AppSettings? before)
    {
        if (SettingsStore.Read(data) is not { } now) return;
        // What cannot be read as a line is none.
        var isOther = now.Buttons.Always.RemoveAll(static line => line?.Action is null) + now.Buttons.Profiles.RemoveAll(static profile => profile?.Mappings is null) > 0;
        foreach (var profile in now.Buttons.Profiles) isOther |= profile.Mappings.RemoveAll(static line => line?.Action is null) > 0;
        static (ActionKind, string, string, string, string, bool, string) What(ButtonAction action) => (action.Kind, action.Path, action.Arguments, action.Folder, action.Text, action.Enter, action.Keys);
        var known = before is null ? [] : ButtonCheck.Lines(before.Buttons).Select(static line => line.Action).Where(static action => !action.Asks).Select(What).ToHashSet();
        foreach (var action in ButtonCheck.Lines(now.Buttons).Select(static line => line.Action))
        {
            var asks = ButtonCheck.CanStart(action) && !known.Contains(What(action));
            isOther |= action.Asks != asks;
            action.Asks = asks;
        }
        if (isOther) SettingsStore.Write(data, now);
    }

    /// <summary>The same for the add-ons of his shops: programs of others that he has let in.</summary>
    private static void AskAgain(string own, SorterBook before)
    {
        var now = SorterBook.Load(own);
        foreach (var (name, note) in now.AddOns.ToList())
            if (note is null) now.AddOns.Remove(name);
            else if (before.AddOns.GetValueOrDefault(name)?.Allowed != note.Allowed) note.Allowed = "";
        now.Save(own);
    }
}
