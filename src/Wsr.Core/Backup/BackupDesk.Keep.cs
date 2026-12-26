using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wsr.Core.Backup;

/// <summary>The way there: one zip for every program that has changed, and one locked package for keys and logins.</summary>
public sealed partial class BackupDesk
{
    private const int KeptDays = 7, KeptMonths = 12;
    /// <summary>What is larger waits when the PC goes off: Windows gives half a minute, and what is cut short has to be sent again from its beginning.</summary>
    private const long Quick = 60 << 20;

    public void BackUp() => Begin(BackupWork.Saving, stop => SaveAllAsync(isQuick: false, stop));

    /// <summary>For the moment when the PC goes off: what is small first, and nothing that is large.</summary>
    /// <param name="stop">Windows does not wait any longer.</param>
    public async Task BackUpAtTheEndAsync(CancellationToken stop)
    {
        Begin(BackupWork.Saving, stop => SaveAllAsync(isQuick: true, stop));
        using var end = stop.Register(Stop);
        await _job.ConfigureAwait(false);
    }

    private async Task SaveAllAsync(bool isQuick, CancellationToken stop)
    {
        var shelf = Shelf();
        // Until it has come to its end it counts as cut short.
        Change(book => (book.LastTry, book.IsOpen) = (Now, true));
        // What he has thrown away there has to go there once more.
        var there = await shelf.ListAsync(stop).ConfigureAwait(false);
        NameThisPc(there);
        LookAtAll(stop);
        var made = BackupPack.ToMinute(Now);
        // The small ones first: when something comes in between, only one or two are missing.
        List<BackupFound> work;
        lock (_gate) work = [.. Programs.Where(program => !_book.Without.Contains(program.Id)).Select(program => _found[program.Id]).Where(static found => found.Files.Count > 0).OrderBy(static found => found.Size)];
        var temp = Path.Combine(_world.Own, "backup-temp");
        // What a crash has left there.
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        var hasLeft = false;
        try
        {
            await SaveKeysAsync(shelf, work, made, temp, stop).ConfigureAwait(false);
            var changed = work.Where(found => found.Files.Any(static file => !file.IsLogin) && !HasShrunk(found) && !IsKept(found)).ToList();
            hasLeft = isQuick && changed.RemoveAll(static found => found.Size > Quick) > 0;
            var (all, done) = (Math.Max(1, changed.Sum(static found => found.Size)), 0L);
            foreach (var found in changed)
            {
                stop.ThrowIfCancellationRequested();
                await SaveAsync(shelf, found, made, temp, share => Tell(found.Program.Name, (done + (found.Size * share)) / all), stop).ConfigureAwait(false);
                done += found.Size;
            }
            Change(book => (book.LastGood, book.IsOpen) = (Now, hasLeft));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        foreach (var pack in TooOld((await shelf.ListAsync(stop).ConfigureAwait(false)).Where(pack => pack.Pc == PcName), Now)) await shelf.DropAsync(pack, stop).ConfigureAwait(false);

        bool IsKept(BackupFound found) => _book.Kept.GetValueOrDefault(found.Program.Name) is { } kept && kept.Print == found.Print && there.Any(pack => pack.Pc == PcName && pack.Name == found.Program.Name && pack.Made == kept.Made);
    }

    /// <summary>The first time at this place. When another PC with this name lies there already, it is the one that is gone: the first days of the new one must not push its good ones out.</summary>
    private void NameThisPc(IReadOnlyList<BackupPack> there)
    {
        if (_book.Names.ContainsKey(PlaceName)) return;
        var (name, free) = (PcName, PcName);
        for (var more = 2; there.Any(pack => pack.Pc.Equals(free, StringComparison.OrdinalIgnoreCase)); more++) free = $"{name} {more}";
        Change(book => book.Names[PlaceName] = free);
    }

    private async Task SaveAsync(IBackupShelf shelf, BackupFound found, DateTime made, string temp, Action<float> tell, CancellationToken stop)
    {
        tell(0);
        var (name, file) = (found.Program.Name, Path.Combine(temp, "package.zip"));
        BackupNote note;
        using (var target = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) note = BackupPackage.Write(target, NoteFor(found.Program.Id, name, made), found.Files.Where(static one => !one.IsLogin), stop);
        var pack = new BackupPack(PcName, name, made, new FileInfo(file).Length, BackupPackage.ShaOf(file), "");
        await shelf.PutAsync(pack, file, sent => tell((float)sent / pack.Size), stop).ConfigureAwait(false);
        // A file that its program has held just now is a reason to make the next one anyway.
        Change(book => book.Kept[name] = new KeptPack(note.Missed.Count == 0 ? found.Print : "", made, found.Files.Count, found.Size, pack.Size));
    }

    private BackupNote NoteFor(string program, string name, DateTime made) => new() { Program = program, Name = name, Pc = PcName, Made = made, By = _world.Version };

    /// <summary>Keys of this app, and the files of others in which a login stands: one package, locked with his code. It is never on the disk of this PC unlocked.</summary>
    private async Task SaveKeysAsync(IBackupShelf shelf, IReadOnlyList<BackupFound> work, DateTime made, string temp, CancellationToken stop)
    {
        if (!_book.WithKeys) return;
        if (_world.Secrets.Read(CodeName) is not { } code)
        {
            WithKeys(false);
            throw new BackupException("The code for your keys is gone from this PC. Switch them on again, and you get a new one.", needsHim: true);
        }
        var files = work.SelectMany(static found => found.Files.Where(static file => file.IsLogin)).ToList();
        var keys = _world.Keys.Where(_world.Secrets.Has).ToDictionary(static name => name, name => _world.Secrets.Read(name)!);
        if (files.Count + keys.Count == 0) return;
        var own = JsonSerializer.SerializeToUtf8Bytes(keys, BackupJson.Default.DictionaryStringString);
        // The print stays on this PC. Nobody can learn a key from it either.
        var print = $"{BackupScan.PrintOf(files)}{Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.ASCII.GetBytes(code), own))[..32]}";
        if (_book.Kept.GetValueOrDefault(BackupPack.Keys)?.Print == print) return;
        Tell(BackupPack.Keys, 0);
        using var plain = new MemoryStream();
        BackupPackage.Write(plain, NoteFor(BackupPack.Keys, BackupPack.Keys, made), files, stop);
        using (var zip = new ZipArchive(plain, ZipArchiveMode.Update, leaveOpen: true))
        using (var entry = zip.CreateEntry(OwnKeys).Open()) entry.Write(own);
        var file = Path.Combine(temp, "keys" + BackupPack.LockedEnd);
        await File.WriteAllBytesAsync(file, LockedBox.Close(plain.GetBuffer().AsSpan(0, (int)plain.Length), code), stop).ConfigureAwait(false);
        CryptographicOperations.ZeroMemory(plain.GetBuffer());
        CryptographicOperations.ZeroMemory(own);
        var size = new FileInfo(file).Length;
        await shelf.PutAsync(new BackupPack(PcName, BackupPack.Keys, made, size, BackupPackage.ShaOf(file), ""), file, static _ => { }, stop).ConfigureAwait(false);
        Change(book => book.Kept[BackupPack.Keys] = new KeptPack(print, made, files.Count + keys.Count, 0, size));
    }

    /// <summary>Of a day the last one, for the newest seven days that have one, and of every month the last one, for a year.</summary>
    public static IReadOnlyList<BackupPack> TooOld(IEnumerable<BackupPack> packs, DateTime now)
    {
        List<BackupPack> old = [];
        foreach (var program in packs.GroupBy(static pack => (pack.Pc, pack.Name)))
        {
            var (days, months) = (new HashSet<DateTime>(), new HashSet<(int, int)>());
            foreach (var pack in program.OrderByDescending(static pack => pack.Made))
            {
                var day = pack.Made.ToLocalTime().Date;
                var isDaily = !days.Contains(day) && days.Count < KeptDays && days.Add(day);
                var isMonthly = months.Add((day.Year, day.Month)) && pack.Made > now.AddMonths(-KeptMonths);
                if (!isDaily && !isMonthly) old.Add(pack);
            }
        }
        return old;
    }
}
