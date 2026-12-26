using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wsr.Core.Backup;

/// <summary>The way there: one zip for every program that has changed, and one locked package for keys and logins.</summary>
public sealed partial class BackupDesk
{
    /// <summary>The months: this one and the twelve before it.</summary>
    private const int KeptDays = 7, KeptMonths = 13;
    /// <summary>What is larger waits when the PC goes off: Windows gives half a minute, and what is cut short has to be sent again from its beginning.</summary>
    private const long Quick = 60 << 20;

    public void BackUp() => Begin(BackupWork.Saving, stop => SaveAllAsync(isQuick: false, stop));

    /// <summary>For the moment when the PC goes off: what is small first, and nothing that is large.</summary>
    /// <param name="stop">Windows does not wait any longer.</param>
    public async Task BackUpAtTheEndAsync(CancellationToken stop)
    {
        Begin(BackupWork.Saving, stop => SaveAllAsync(isQuick: true, stop));
        // Afterwards nobody waits a second time for a disk that does not answer.
        _patience = TimeSpan.Zero;
        using var end = stop.Register(Stop);
        await _job.ConfigureAwait(false);
    }

    private async Task SaveAllAsync(bool isQuick, CancellationToken stop)
    {
        // Until it has come to its end it counts as cut short. One that does not even find its place was a try too: else there would be one every second, and nobody would hear of it.
        Change(book => (book.LastTry, book.IsOpen) = (Now, true));
        var shelf = Shelf();
        await shelf.TidyAsync(PcName, stop).ConfigureAwait(false);
        await DropUnwantedAsync(shelf, stop).ConfigureAwait(false);
        // What he has thrown away there has to go there once more.
        var there = await shelf.ListAsync(stop).ConfigureAwait(false);
        // Before it brings something: the disk may be full of them.
        await DropOldAsync(shelf, there, stop).ConfigureAwait(false);
        LookAtAll(stop);
        var made = BackupPack.ToMinute(Now);
        // The small ones first: when something comes in between, only one or two are missing.
        List<BackupFound> work;
        lock (_gate) work = [.. Listed.Where(program => !_book.Without.Contains(program.Id)).Select(program => _found.GetValueOrDefault(program.Id)).OfType<BackupFound>().Where(static found => found.Files.Count > 0).OrderBy(static found => found.Size)];
        var temp = Path.Combine(_world.Own, "backup-temp");
        // What a crash has left there.
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        try
        {
            await SaveKeysAsync(shelf, work, there, made, temp, stop).ConfigureAwait(false);
            // One of his own also when all of it is locked: its open package says where it was.
            var open = work.Where(static found => found.Program.IsOwn || found.Files.Any(static file => !file.IsLogin)).ToList();
            var asks = open.Where(HasShrunk).ToList();
            var changed = open.Except(asks).Where(found => !IsThere(there, found.Program.Name, found.Print)).ToList();
            var hasLeft = isQuick && changed.RemoveAll(static found => found.Size > Quick) > 0;
            var (all, done) = (Math.Max(1, changed.Sum(static found => found.Size)), 0L);
            foreach (var found in changed)
            {
                stop.ThrowIfCancellationRequested();
                await SaveAsync(shelf, found, made, temp, share => Tell(found.Program.Name, (done + (found.Size * share)) / all), stop).ConfigureAwait(false);
                done += found.Size;
            }
            Note(book => (book.LastGood, book.IsOpen, book.Asks) = (Now, hasLeft, [.. asks.Select(static found => found.Program.Name)]), stop);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        await DropOldAsync(shelf, await shelf.ListAsync(stop).ConfigureAwait(false), stop).ConfigureAwait(false);
    }

    /// <summary>The newest package with this content is there, and as long as it was: the program of a cloud can leave an empty file, and a stick that is pulled out half of one.</summary>
    private bool IsThere(IReadOnlyList<BackupPack> there, string name, string print) =>
        _book.Kept.GetValueOrDefault(name) is { } kept && kept.Print == print && there.Any(pack => pack.Pc == PcName && pack.Name == name && pack.Made == kept.Made && pack.Size == kept.Packed);

    /// <summary>What he has taken off the list together with its packages.</summary>
    private async Task DropUnwantedAsync(IBackupShelf shelf, CancellationToken stop)
    {
        string[] names;
        lock (_gate) names = [.. _book.Drop];
        foreach (var name in names)
        {
            Tell(name, 0);
            await shelf.DropAllAsync(PcName, name, stop).ConfigureAwait(false);
            Note(book => book.Drop.Remove(name), stop);
        }
    }

    private async Task DropOldAsync(IBackupShelf shelf, IReadOnlyList<BackupPack> there, CancellationToken stop)
    {
        Dictionary<string, DateTime?> whole;
        lock (_gate) whole = _book.Kept.ToDictionary(static one => one.Key, static one => one.Value.Whole);
        // When files of a program are held every day, the last package that has all of them is the best there is.
        foreach (var pack in TooOld(there.Where(pack => pack.Pc == PcName)).Where(pack => whole.GetValueOrDefault(pack.Name) != pack.Made)) await shelf.DropAsync(pack, stop).ConfigureAwait(false);
    }

    private async Task SaveAsync(IBackupShelf shelf, BackupFound found, DateTime made, string temp, Action<float> tell, CancellationToken stop)
    {
        tell(0);
        var (name, file) = (found.Program.Name, Path.Combine(temp, "package.zip"));
        BackupNote note;
        using (var target = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) note = BackupPackage.Write(target, NoteFor(found.Program.Id, name, made) with { Folders = [.. found.Program.Folders.Select(static folder => folder.At)] }, found.Files.Where(static one => !one.IsLogin), stop);
        var pack = new BackupPack(PcName, name, made, new FileInfo(file).Length, BackupPackage.ShaOf(file), "");
        await shelf.PutAsync(pack, file, sent => tell((float)sent / pack.Size), stop).ConfigureAwait(false);
        Kept(name, found.Print, note, found.Lasting, found.LastingSize, pack, stop);
    }

    /// <summary>A file that its program has held just now is a reason to make the next one anyway.</summary>
    private void Kept(string name, string print, BackupNote note, int files, long bytes, BackupPack pack, CancellationToken stop) => Note(book =>
    {
        var missed = note.Missed.Count;
        book.Kept[name] = new KeptPack(missed == 0 ? print : "", pack.Made, files, bytes, pack.Size, missed, missed == 0 ? pack.Made : book.Kept.GetValueOrDefault(name)?.Whole);
    }, stop);

    private BackupNote NoteFor(string program, string name, DateTime made) => new() { Program = program, Name = name, Pc = PcName, Made = made, By = _world.Version };

    /// <summary>Keys of this app, and the files of others in which a login stands: one package, locked with his code. It is never on the disk of this PC unlocked.</summary>
    private async Task SaveKeysAsync(IBackupShelf shelf, IReadOnlyList<BackupFound> work, IReadOnlyList<BackupPack> there, DateTime made, string temp, CancellationToken stop)
    {
        MakeSureOfCode();
        if (!HasKeys || _world.Secrets.Read(CodeName) is not { } code) return;
        var files = work.SelectMany(static found => found.Files.Where(static file => file.IsLogin)).ToList();
        var keys = _world.Keys.Where(_world.Secrets.Has).ToDictionary(static name => name, name => _world.Secrets.Read(name)!);
        if (files.Count + keys.Count == 0) return;
        var own = JsonSerializer.SerializeToUtf8Bytes(keys, BackupJson.Default.DictionaryStringString);
        // The print stays on this PC. Nobody can learn a key from it either.
        var print = $"{BackupScan.PrintOf(files)}{Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.ASCII.GetBytes(code), own))[..32]}";
        if (IsThere(there, BackupPack.Keys, print)) return;
        Tell(BackupPack.Keys, 0);
        using var plain = new MemoryStream();
        var note = BackupPackage.Write(plain, NoteFor(BackupPack.Keys, BackupPack.Keys, made), files, stop);
        using (var zip = new ZipArchive(plain, ZipArchiveMode.Update, leaveOpen: true))
        using (var entry = zip.CreateEntry(OwnKeys).Open()) entry.Write(own);
        var file = Path.Combine(temp, "keys" + BackupPack.LockedEnd);
        await File.WriteAllBytesAsync(file, LockedBox.Close(plain.GetBuffer().AsSpan(0, (int)plain.Length), code), stop).ConfigureAwait(false);
        CryptographicOperations.ZeroMemory(plain.GetBuffer());
        CryptographicOperations.ZeroMemory(own);
        var pack = new BackupPack(PcName, BackupPack.Keys, made, new FileInfo(file).Length, BackupPackage.ShaOf(file), "");
        await shelf.PutAsync(pack, file, static _ => { }, stop).ConfigureAwait(false);
        Kept(BackupPack.Keys, print, note, files.Count + keys.Count, 0, pack, stop);
    }

    /// <summary>Of a day the last one, for the newest seven days that have one, and of a month the last one, for the newest thirteen that have one. By their number and not by their age: a clock that was wrong once must not make all others too old.</summary>
    public static IReadOnlyList<BackupPack> TooOld(IEnumerable<BackupPack> packs)
    {
        List<BackupPack> old = [];
        foreach (var program in packs.GroupBy(static pack => (pack.Pc, pack.Name)))
        {
            var (days, months) = (new HashSet<DateTime>(), new HashSet<(int, int)>());
            foreach (var pack in program.OrderByDescending(static pack => pack.Made))
            {
                var day = pack.Made.ToLocalTime().Date;
                var isDaily = !days.Contains(day) && days.Count < KeptDays && days.Add(day);
                var isMonthly = !months.Contains((day.Year, day.Month)) && months.Count < KeptMonths && months.Add((day.Year, day.Month));
                if (!isDaily && !isMonthly) old.Add(pack);
            }
        }
        return old;
    }
}
