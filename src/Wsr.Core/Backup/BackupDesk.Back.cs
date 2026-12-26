using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Wsr.Core.Buttons;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>What the next start of the app does with its own files, before it opens any of them.</summary>
/// <param name="TakesBack">It takes away again what came out of the backup. Else it brings it.</param>
/// <param name="Keep">Name of the folder in which what was there before is kept.</param>
public sealed record OwnWish(bool TakesBack, string Keep);

/// <summary>What was brought back the last time.</summary>
public sealed record BroughtBack(DateTime At, IReadOnlyList<string> Names);

/// <summary>What a key was, and what has come in its place. Among the logins of this Windows user, like the keys themselves.</summary>
public sealed record KeyChange(string? Before, string Now);

public sealed record KeysBefore(string Keep, Dictionary<string, KeyChange> Keys);

/// <summary>The way back: what lies in the backup, what of it differs from this PC, and then, on the driver's word, everything where it belongs.</summary>
public sealed partial class BackupDesk
{
    private const string Waiting = "backup-waiting", WaitingName = "wesimracers.zip", WishName = "wish.json", OwnKeys = "keys-of-wesimracers.json", Fetched = "backup-fetched", Before = "before-restore", NoteName = "what.json",
        Since = "changed since restore", KeysName = "keys-before-restore", Moment = "yyyy-MM-dd HH.mm.ss";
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
        using (await OpenAsync(row, clean, stop).ConfigureAwait(false)) _code = clean;
        ChangeRow(row.Name, static open => open with { Chosen = open.Chosen ?? open.Versions[0], IsLocked = false });
    });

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
            if (row.Name != BackupPack.Keys) return ZipFile.OpenRead(file);
            var plain = LockedBox.Open(await File.ReadAllBytesAsync(file, stop).ConfigureAwait(false), code ?? "") ?? throw new BackupException("This code does not open it. Is it the one from that PC?");
            return new ZipArchive(new MemoryStream(plain), ZipArchiveMode.Read);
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
        // Not one on a server: Windows signs in there as soon as somebody asks for a file.
        var was = at.StartsWith("//", StringComparison.Ordinal) || at.StartsWith(@"\\", StringComparison.Ordinal) ? "" : BackupList.Resolve(_world.Places, at) ?? "";
        var isKnown = was.Length > 0 && All.Any(program => program.IsOwn && program.Name == row.Name && program.Folders[0].At == at);
        return row with { At = at, Was = was.Length > 0 ? was : at, CanGoBack = was.Length > 0 && !BackupReturn.IsOfWindows(was), Place = row.Place.Length > 0 ? row.Place : isKnown ? was : "" };
    }

    /// <summary>Names of the programs that would write their own files over those that come back.</summary>
    private IReadOnlyList<string> RunningOf(ReturnPlan plan) => RunningOf(plan.Files.Where(static file => file.Kind is ReturnKind.New or ReturnKind.Other).Select(static file => file.Owner?.Id ?? "").Distinct());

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
                var plan = row.Plan!;
                if (row is { IsOwn: true, Place: "" })
                {
                    ChangeRow(row.Name, static known => known with { Result = "Choose first where it shall go." });
                    continue;
                }
                if (RunningOf(plan) is { Count: > 0 } running)
                {
                    ChangeRow(row.Name, known => known with { Running = running, Result = $"Close {Format.List(running)} first." });
                    continue;
                }
                var isOurs = plan.Program.Id == OwnId;
                IReadOnlyList<string> failed;
                int keys;
                using (var zip = await OpenAsync(row, _code, stop).ConfigureAwait(false))
                {
                    // Of ours only what is never open and can be large. The rest takes its place when the app starts, before it reads anything.
                    if (isOurs) plan = plan with { Files = [.. plan.Files.Where(file => IsLarge(plan.Program, file.Line))] };
                    names.Add(row.Name);
                    failed = BackupReturn.Apply(plan, zip, Path.Combine(keep, FileName.From(row.Name)), stop);
                    keys = row.Name == BackupPack.Keys ? TakeOwnKeys(zip, stamp) : 0;
                }
                if (isOurs)
                {
                    Wait(new OwnWish(TakesBack: false, stamp), await FetchAsync(row, row.Chosen!.Value, stop).ConfigureAwait(false));
                    ChangeRow(row.Name, known => known with { Result = failed.Count > 0 ? InWords(0, failed, 0) : "Ready. It comes with the next start of wesimracers." });
                    continue;
                }
                var (written, missing) = (plan.Count(ReturnKind.New) + plan.Count(ReturnKind.Other) - failed.Count + keys, plan.Count(ReturnKind.NoPlace));
                if (written == 0) names.Remove(row.Name);
                ChangeRow(row.Name, known => known with { Result = InWords(written, failed, missing), Plan = null, Done = known.Chosen, Chosen = failed.Count > 0 ? known.Chosen : null });
                if (written > 0 && plan.Program.After.Length > 0) after.Add(plan.Program.After);
            }
        }
        finally
        {
            // Also when it was stopped in the middle: what is there by then can be taken back.
            if (names.Count > 0) SafeFile.Write(Path.Combine(keep, NoteName), JsonSerializer.SerializeToUtf8Bytes(new BroughtBack(Now, names), BackupJson.Default.BroughtBack));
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
        var keys = stream is null ? [] : JsonSerializer.Deserialize(stream, BackupJson.Default.DictionaryStringString) ?? [];
        var changes = keys.Where(key => _world.Keys.Contains(key.Key) && _world.Secrets.Read(key.Key) != key.Value).ToDictionary(static key => key.Key, key => new KeyChange(_world.Secrets.Read(key.Key), key.Value));
        // First written down, then done, like every file.
        if (changes.Count > 0) _world.Secrets.Write(KeysName, JsonSerializer.Serialize(new KeysBefore(stamp, changes), BackupJson.Default.KeysBefore));
        foreach (var (name, change) in changes) _world.Secrets.Write(name, change.Now);
        // From now on this PC locks with the same code, as long as it has locked nothing with another one: he has only one to look after, and he has it.
        if (_code is not null && (!_world.Secrets.Has(CodeName) || !_book.Kept.ContainsKey(BackupPack.Keys)))
        {
            _world.Secrets.Write(CodeName, _code);
            KeepsCode();
        }
        return changes.Count;
    }

    private void TakeKeysBack(string stamp)
    {
        if (_world.Secrets.Read(KeysName) is not { } text || JsonSerializer.Deserialize(text, BackupJson.Default.KeysBefore) is not { } before || before.Keep != stamp) return;
        // One that he has typed in since is newer than both.
        foreach (var (name, change) in before.Keys.Where(one => _world.Secrets.Read(one.Key) == one.Value.Now)) _world.Secrets.Write(name, change.Before);
        _world.Secrets.Write(KeysName, null);
    }

    /// <summary>What was fetched holds the settings of a PC and is of no use any more.</summary>
    private void Forget()
    {
        try
        {
            if (Path.Combine(_world.Own, Fetched) is var folder && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("tidying up after the backup", error);
        }
    }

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
        var (failed, changed) = (0, 0);
        // As long as our own files wait for the next start, nothing of them has changed, and they do not have to come at all.
        var waits = WishThatWaits() is { TakesBack: false } wish && wish.Keep == stamp;
        if (waits) Directory.Delete(Path.Combine(_world.Own, Waiting), recursive: true);
        foreach (var folder in Directory.GetDirectories(keep).Where(folder => waits || folder != ours))
        {
            var (notBack, his) = BackupReturn.Undo(folder, aside);
            (failed, changed) = (failed + notBack, changed + his);
        }
        TakeKeysBack(stamp);
        if (failed > 0) throw new BackupException($"{failed} {(failed == 1 ? "file" : "files")} could not be put back. Close the games and programs, and try again.");
        // They are open now, and the app would write over them what it knows.
        if (Directory.Exists(ours)) Wait(new OwnWish(TakesBack: true, stamp));
        else Directory.Delete(keep, recursive: true);
        _broughtBack = NewestBrought();
        Update(view => Shown(view) with
        {
            After = changed > 0 ? [$"Everything is as it was before. {changed} {(changed == 1 ? "file that you have changed since then is" : "files that you have changed since then are")} kept in {aside}."] : [],
            Back = [.. view.Back.Select(static row => row with { Result = "", Plan = null })],
        });
        return Task.CompletedTask;
    });

    // ---- the next start ----

    private OwnWish? WishThatWaits() => WishIn(Path.Combine(_world.Own, Waiting));

    private static OwnWish? WishIn(string waiting) => SafeFile.Read(Path.Combine(waiting, WishName), static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.OwnWish));

    /// <param name="package">Fetched for this, so it can go there.</param>
    private void Wait(OwnWish wish, string? package = null)
    {
        var waiting = Directory.CreateDirectory(Path.Combine(_world.Own, Waiting)).FullName;
        if (package is not null) File.Move(package, Path.Combine(waiting, WaitingName), overwrite: true);
        SafeFile.Write(Path.Combine(waiting, WishName), JsonSerializer.SerializeToUtf8Bytes(wish, BackupJson.Default.OwnWish), keepOld: false);
    }

    /// <summary>For the start of the app, before anything of it is open: our own files that the driver has brought back take their places, or go again. It never fails: an app that does not start would be the worst of all.</summary>
    /// <param name="own">See <see cref="BackupSurroundings.Own"/>.</param>
    public static void Finish(string own, IBackupPlaces places)
    {
        var waiting = Path.Combine(own, Waiting);
        try
        {
            if (!Directory.Exists(waiting) || WishIn(waiting) is not { Keep: not null } wish) return;
            // First of all it is no wish any more: one that went wrong would else go wrong at every start, and one that cannot be deleted would undo every day what he has changed.
            SafeFile.Patiently(() => File.Delete(Path.Combine(waiting, WishName)));
            var stamp = Path.GetFileName(wish.Keep);
            var keep = Path.Combine(own, Before, stamp);
            if (wish.TakesBack)
            {
                var (failed, _) = BackupReturn.Undo(Path.Combine(keep, OwnId), Path.Combine(own, Since, stamp));
                if (failed == 0) Directory.Delete(keep, recursive: true);
                Log.Info($"our own files are as they were before{(failed > 0 ? $", {failed} not" : "")}");
            }
            else Bring(Path.Combine(waiting, WaitingName), Path.Combine(keep, OwnId), places);
        }
        catch (Exception error)
        {
            Log.Error("bringing back our own files", error);
        }
        finally
        {
            TryDelete(waiting);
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

    private static void Bring(string package, string keep, IBackupPlaces places)
    {
        using var zip = ZipFile.OpenRead(package);
        if (BackupPackage.ReadNote(zip) is not { Program: OwnId } note) return;
        var us = BackupList.Known.Programs.First(static program => program.Id == OwnId);
        // What is large is there already.
        var plan = BackupReturn.Plan(note with { Files = [.. note.Files.Where(line => !IsLarge(us, line))] }, us, places);
        var (data, own) = (places.Of("data")!, places.Of("own")!);
        var (settings, shops) = (SettingsStore.Read(data), SorterBook.Load(own));
        var failed = BackupReturn.Apply(plan, zip, keep, default);
        AskAgain(data, settings);
        AskAgain(own, shops);
        Log.Info($"brought back: {plan.Count(ReturnKind.New) + plan.Count(ReturnKind.Other) - failed.Count} of our own files{(failed.Count > 0 ? $", {failed.Count} not" : "")}");
    }

    /// <summary>A button can start a program. A backup lies where others may get at it, so what it brings along waits for his yes, like a script. What the same button did on this PC before needs none.</summary>
    private static void AskAgain(string data, AppSettings? before)
    {
        if (SettingsStore.Read(data) is not { } now) return;
        static IEnumerable<ButtonAction> Starts(AppSettings of) => of.Buttons.Always.Concat(of.Buttons.Profiles.SelectMany(static profile => profile.Mappings)).Select(static line => line.Action).Where(static action => action.Kind == ActionKind.Launch);
        var known = before is null ? [] : Starts(before).Where(static action => !action.Asks).Select(static action => (action.Path, action.Arguments, action.Folder)).ToHashSet();
        var isOther = false;
        foreach (var action in Starts(now))
        {
            var asks = !known.Contains((action.Path, action.Arguments, action.Folder));
            isOther |= action.Asks != asks;
            action.Asks = asks;
        }
        if (isOther) SettingsStore.Write(data, now);
    }

    /// <summary>The same for the add-ons of his shops: programs of others that he has let in.</summary>
    private static void AskAgain(string own, SorterBook before)
    {
        var now = SorterBook.Load(own);
        foreach (var (name, note) in now.AddOns)
            if (before.AddOns.GetValueOrDefault(name)?.Allowed != note.Allowed) note.Allowed = "";
        now.Save(own);
    }
}
