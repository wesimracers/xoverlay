using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>The way back: what lies in the backup, what of it differs from this PC, and then, on the driver's word, everything where it belongs.</summary>
public sealed partial class BackupDesk
{
    private const string Waiting = "backup-waiting", WaitingName = "wesimracers.zip", OwnKeys = "keys-of-wesimracers.json", Fetched = "backup-fetched", Before = "before-restore";
    private IReadOnlyList<BackupPack> _there = [];
    /// <summary>The code for the locked package of the other PC. It is kept once it has opened something.</summary>
    private string? _code;
    /// <summary>The locked package as it is when it is open. It never lies on the disk like that.</summary>
    private byte[]? _keys;

    public void FindBackups() => Begin(BackupWork.Looking, async stop =>
    {
        _there = await Shelf().ListAsync(stop).ConfigureAwait(false);
        IReadOnlyList<string> pcs = [.. _there.GroupBy(static pack => pack.Pc).OrderByDescending(static pc => pc.Max(static pack => pack.Made)).Select(static pc => pc.Key)];
        Update(view => view with { Pcs = pcs, Back = [], From = "", After = [] });
        if (pcs.Count == 1) ShowFrom(pcs[0]);
    });

    public void From(string pc) => ShowFrom(pc);

    private void ShowFrom(string pc)
    {
        // On a new PC he wants all of it. On one that is in use, only what he looks for.
        var all = _book.LastGood is null;
        var names = _there.Where(pack => pack.Pc == pc).GroupBy(static pack => pack.Name).OrderBy(static program => program.Key == BackupPack.Keys ? 1 : 0).ThenBy(static program => program.Key, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<ReturnRow> rows = [.. names.Select(program => (Name: program.Key, Versions: (IReadOnlyList<DateTime>)[.. program.Select(static pack => pack.Made).OrderDescending()]))
            .Select(program => new ReturnRow(program.Name, program.Versions, all && program.Name != BackupPack.Keys ? program.Versions[0] : null) { IsLocked = program.Name == BackupPack.Keys })];
        Update(view => view with { From = pc, After = [], Back = rows });
    }

    public void Pick(string name, DateTime? made) => ChangeRow(name, row => row with { Chosen = made, Plan = null, Result = "" });

    private void ChangeRow(string name, Func<ReturnRow, ReturnRow> change) => Update(view => view with { Back = [.. view.Back.Select(row => row.Name == name ? change(row) : row)] });

    public void Open(string code) => Begin(BackupWork.Fetching, async stop =>
    {
        if (SpareCode.From(code) is not { } clean) throw new BackupException("The code has 25 letters and digits. Something is missing or too much.");
        if (_view.Back.FirstOrDefault(static row => row.IsLocked) is not { } row) return;
        var file = await FetchAsync(row, row.Chosen ?? row.Versions[0], stop).ConfigureAwait(false);
        _keys = LockedBox.Open(await File.ReadAllBytesAsync(file, stop).ConfigureAwait(false), clean) ?? throw new BackupException("This code does not open it. Is it the one from that PC?");
        _code = clean;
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
            using var zip = await OpenAsync(row, stop).ConfigureAwait(false);
            var plan = PlanFor(row, zip);
            ChangeRow(row.Name, known => known with { Plan = plan, Running = plan is null ? [] : RunningOf(plan), Result = plan is null ? "A later version of wesimracers has made this one. Update first." : "" });
        }
    });

    private async Task<ZipArchive> OpenAsync(ReturnRow row, CancellationToken stop)
    {
        try
        {
            return row.Name == BackupPack.Keys ? new ZipArchive(new MemoryStream(_keys ?? []), ZipArchiveMode.Read) : ZipFile.OpenRead(await FetchAsync(row, row.Chosen!.Value, stop).ConfigureAwait(false));
        }
        catch (InvalidDataException error)
        {
            throw new BackupException($"The backup of {row.Name} is damaged. Try an older one.", needsHim: true, error);
        }
    }

    private ReturnPlan? PlanFor(ReturnRow row, ZipArchive zip)
    {
        if (BackupPackage.ReadNote(zip) is not { } note) return null;
        if (row.Name == BackupPack.Keys) return BackupReturn.Plan(note, new BackupProgram { Id = BackupPack.Keys, Name = BackupPack.Keys }, Programs, _world.Places);
        return BackupReturn.Plan(note, Programs.FirstOrDefault(program => program.Name == note.Name) ?? OwnFolderOf(note), _world.Places);
    }

    /// <summary>A folder that he had added on the other PC. Its place comes out of the backup, so it must not be one from which Windows starts things or in which programs lie.</summary>
    private static BackupProgram OwnFolderOf(BackupNote note)
    {
        IReadOnlyList<string> places = [.. note.Files.Select(static file => file.At).Distinct()];
        var isHis = places is [var only] && !only.StartsWith('{') && !IsOfWindows(only);
        return new BackupProgram { Id = "own:" + note.Name, Name = note.Name, IsOwn = true, Folders = isHis ? [new BackupFolder { At = places[0] }] : [] };
    }

    private static bool IsOfWindows(string folder)
    {
        string[] theirs = ["/windows", "/program files", "/program files (x86)", "/programdata/microsoft", "/appdata/roaming/microsoft", "/appdata/local/microsoft", "/start menu", "/startup"];
        var plain = "/" + folder.Replace('\\', '/').Trim('/').ToLowerInvariant() + "/";
        // Without its drive.
        if (plain.IndexOf(':', StringComparison.Ordinal) is > 0 and var drive) plain = plain[(drive + 1)..];
        return plain is "/" or "//" || theirs.Any(one => plain.StartsWith(one + "/", StringComparison.Ordinal) || (one.Count(static letter => letter == '/') > 1 || one is "/start menu" or "/startup") && plain.Contains(one + "/", StringComparison.Ordinal));
    }

    /// <summary>Names of the programs that would write their own files over those that come back.</summary>
    private IReadOnlyList<string> RunningOf(ReturnPlan plan)
    {
        IEnumerable<BackupProgram> owners = plan.Program.Name == BackupPack.Keys ? Programs.Where(program => plan.Files.Any(file => program.Folders.Any(folder => folder.At == file.Line.At))) : [plan.Program];
        return [.. owners.Where(owner => owner.Closed.Count > 0 && _world.Running(owner.Closed).Count > 0).Select(static owner => owner.Name)];
    }

    public void BringBack() => Begin(BackupWork.BringingBack, async stop =>
    {
        var keep = Path.Combine(_world.Own, Before, Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture));
        List<string> after = [];
        foreach (var row in _view.Back.Where(static row => row is { Chosen: not null, Plan: not null }).ToList())
        {
            stop.ThrowIfCancellationRequested();
            Tell(row.Name, 0);
            var plan = row.Plan!;
            if (RunningOf(plan) is { Count: > 0 } running)
            {
                ChangeRow(row.Name, known => known with { Running = running, Result = $"Close {Format.List(running)} first." });
                continue;
            }
            // Our own files are open. They change places when the app starts, before it reads anything.
            if (plan.Program.Id == OwnId)
            {
                Directory.CreateDirectory(Path.Combine(_world.Own, Waiting));
                File.Copy(await FetchAsync(row, row.Chosen!.Value, stop).ConfigureAwait(false), Path.Combine(_world.Own, Waiting, WaitingName), overwrite: true);
                ChangeRow(row.Name, static known => known with { Result = "Ready. It comes with the next start of wesimracers." });
                continue;
            }
            using var zip = await OpenAsync(row, stop).ConfigureAwait(false);
            var failed = BackupReturn.Apply(plan, zip, Path.Combine(keep, FileName.From(row.Name)), stop);
            var keys = row.Name == BackupPack.Keys ? TakeOwnKeys(zip) : 0;
            var (written, missing) = (plan.Count(ReturnKind.New) + plan.Count(ReturnKind.Other) - failed.Count + keys, plan.Count(ReturnKind.NoPlace));
            ChangeRow(row.Name, known => known with { Result = InWords(written, failed, missing), Plan = null, Chosen = failed.Count > 0 ? known.Chosen : null });
            if (written > 0 && plan.Program.After.Length > 0) after.Add(plan.Program.After);
        }
        Update(view => view with { After = after });
        LookAtAll(stop);
    });

    private static string InWords(int written, IReadOnlyList<string> failed, int missing)
    {
        List<string> words = [written == 0 && failed.Count == 0 ? "Everything was the same already." : $"{written} {(written == 1 ? "file is" : "files are")} back."];
        if (failed.Count > 0) words.Add($"{failed.Count} could not be written: {string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? " and more" : "")}.");
        if (missing > 0) words.Add($"{missing} {(missing == 1 ? "has" : "have")} no place on this PC. Is the game installed?");
        return string.Join(' ', words);
    }

    private int TakeOwnKeys(ZipArchive zip)
    {
        using var stream = zip.GetEntry(OwnKeys)?.Open();
        var keys = stream is null ? [] : JsonSerializer.Deserialize(stream, BackupJson.Default.DictionaryStringString) ?? [];
        var count = 0;
        foreach (var (name, value) in keys.Where(key => _world.Keys.Contains(key.Key) && _world.Secrets.Read(key.Key) != key.Value))
        {
            _world.Secrets.Write(name, value);
            count++;
        }
        // From now on this PC locks with the same code: he has only one to look after.
        if (_code is not null && !_world.Secrets.Has(CodeName)) _world.Secrets.Write(CodeName, _code);
        return count;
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

    private string? NewestBefore() => Path.Combine(_world.Own, Before) is var folder && Directory.Exists(folder) ? Directory.GetDirectories(folder).Order(StringComparer.Ordinal).LastOrDefault() : null;

    public void TakeBack() => Begin(BackupWork.BringingBack, _ =>
    {
        if (NewestBefore() is not { } keep) return Task.CompletedTask;
        var failed = Directory.GetDirectories(keep).Sum(BackupReturn.Undo);
        if (failed > 0) throw new BackupException($"{failed} {(failed == 1 ? "file" : "files")} could not be put back. Close the games and programs, and try again.");
        Directory.Delete(keep, recursive: true);
        Update(static view => view with { After = [], Back = [.. view.Back.Select(static row => row with { Result = "", Plan = null })] });
        return Task.CompletedTask;
    });

    /// <summary>For the start of the app, before anything of it is open: our own files that the driver has brought back take their places.</summary>
    /// <param name="own">See <see cref="BackupSurroundings.Own"/>.</param>
    public static void Finish(string own, IBackupPlaces places, DateTime now)
    {
        var waiting = Path.Combine(own, Waiting, WaitingName);
        if (!File.Exists(waiting)) return;
        try
        {
            using (var zip = ZipFile.OpenRead(waiting))
                if (BackupPackage.ReadNote(zip) is { Program: OwnId } note)
                {
                    var failed = BackupReturn.Apply(BackupReturn.Plan(note, BackupList.Known.Programs.First(static program => program.Id == OwnId), places), zip, Path.Combine(own, Before, now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture), OwnId), default);
                    Log.Info($"brought back: {note.Files.Count - failed.Count} of our own files{(failed.Count > 0 ? $", {failed.Count} not" : "")}");
                }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("bringing back our own files", error);
        }
        // Also when it went wrong: else it would go wrong with every start.
        SafeFile.Patiently(() => File.Delete(waiting));
    }
}
