using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Util;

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
        await TidyUpAsync(() => shelf.TidyAsync(PcName, stop)).ConfigureAwait(false);
        await TidyUpAsync(() => TakeOutAsync(shelf, stop)).ConfigureAwait(false);
        await TidyUpAsync(() => DropUnwantedAsync(shelf, stop)).ConfigureAwait(false);
        // What he has thrown away there has to go there once more.
        var there = await shelf.ListAsync(stop).ConfigureAwait(false);
        // Before it brings something: the disk may be full of them.
        await DropOldAsync(shelf, there, stop).ConfigureAwait(false);
        LookAtAll(stop);
        var made = BackupPack.ToMinute(Now);
        // The small ones first: when something comes in between, only one or two are missing.
        List<BackupFound> work;
        lock (_gate) work = [.. Listed.Where(program => !_book.Without.Contains(program.Id)).Select(program => _found.GetValueOrDefault(program.Id)).OfType<BackupFound>().Where(static found => found.Files.Count > 0).OrderBy(static found => found.Size)];
        // What has suddenly much less is left alone, with all that is kept of it, until he has said that this is right.
        var asks = work.Where(HasShrunk).ToList();
        work.RemoveAll(asks.Contains);
        var temp = Path.Combine(_world.Own, "backup-temp");
        // What a crash has left there.
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        try
        {
            var hasLeft = !await SaveKeysAsync(shelf, work, there, made, temp, isQuick, stop).ConfigureAwait(false);
            // One of his own also when all of it is locked: its open package says where it was.
            var changed = work.Where(found => (found.Program.IsOwn || found.Files.Any(static file => !file.IsLogin)) && !IsThere(there, found.Program.Name, found.Print)).ToList();
            hasLeft |= isQuick && changed.RemoveAll(static found => found.Size > Quick) > 0;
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

    /// <summary>An old file that cannot be deleted there, because it is held or protected, is a nuisance. No backup would be worse.</summary>
    private static async Task TidyUpAsync(Func<Task> deletes)
    {
        try
        {
            await deletes().ConfigureAwait(false);
        }
        catch (BackupException error)
        {
            Log.Error("deleting an old backup", error);
        }
    }

    private async Task TakeOutAsync(IBackupShelf shelf, CancellationToken stop)
    {
        string[] names;
        lock (_gate) names = [.. _book.Out];
        foreach (var name in names)
        {
            await shelf.TakeOutAsync(PcName, name, stop).ConfigureAwait(false);
            Note(book => book.Out.Remove(name), stop);
        }
    }

    /// <summary>What he has taken off the list together with its packages. Where one does not go, the others go all the same, and that one is tried again with every backup.</summary>
    private async Task DropUnwantedAsync(IBackupShelf shelf, CancellationToken stop)
    {
        string[] names;
        lock (_gate) names = [.. _book.Drop];
        BackupException? trouble = null;
        foreach (var name in names)
        {
            Tell(name, 0);
            try
            {
                await shelf.DropAllAsync(PcName, name, stop).ConfigureAwait(false);
            }
            catch (BackupException error)
            {
                trouble = error;
                continue;
            }
            Note(book =>
            {
                book.Drop.Remove(name);
                if (!book.Own.Exists(own => own.Name == name)) book.Names.Remove(name);
            }, stop);
        }
        if (trouble is not null) throw trouble;
    }

    private async Task DropOldAsync(IBackupShelf shelf, IReadOnlyList<BackupPack> there, CancellationToken stop)
    {
        HashSet<(string, DateTime)> best;
        // When files of a program are held every day, the last package that has all of them is the best there is. And in the locked one each program has a last one of its own.
        lock (_gate) best = [.. _book.Kept.Where(static one => one.Value.Whole is not null).Select(static one => (one.Key, one.Value.Whole!.Value)), .. _book.Locked.Values.Select(static logins => (BackupPack.Keys, logins.Made))];
        foreach (var pack in TooOld(there.Where(pack => pack.Pc == PcName)).Where(pack => !best.Contains((pack.Name, pack.Made)))) await TidyUpAsync(() => shelf.DropAsync(pack, stop)).ConfigureAwait(false);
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
    /// <returns>False when it is too large for this moment.</returns>
    private async Task<bool> SaveKeysAsync(IBackupShelf shelf, IReadOnlyList<BackupFound> work, IReadOnlyList<BackupPack> there, DateTime made, string temp, bool isQuick, CancellationToken stop)
    {
        MakeSureOfCode();
        if (!HasKeys || _world.Secrets.Read(CodeName) is not { } code) return true;
        // Whoever has signed in with an older version has it only in there.
        KeepClient();
        var files = work.SelectMany(static found => found.Files.Where(static file => file.IsLogin)).ToList();
        var keys = Keys.Where(_world.Secrets.Has).ToDictionary(static name => name, name => _world.Secrets.Read(name)!);
        if (files.Count + keys.Count == 0) return true;
        var own = JsonSerializer.SerializeToUtf8Bytes(keys, BackupJson.Default.DictionaryStringString);
        // The print stays on this PC. Nobody can learn a key from it either.
        var print = $"{BackupScan.PrintOf(files)}{Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.ASCII.GetBytes(code), own))[..32]}";
        if (IsThere(there, BackupPack.Keys, print)) return true;
        if (isQuick && files.Sum(static file => file.Size) > Quick) return false;
        Tell(BackupPack.Keys, 0);
        var file = Path.Combine(temp, "keys" + BackupPack.LockedEnd);
        BackupNote note;
        using (var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var box = LockedBox.Close(target, code)) note = BackupPackage.Write(box, NoteFor(BackupPack.Keys, BackupPack.Keys, made), files, stop, (OwnKeys, own));
        CryptographicOperations.ZeroMemory(own);
        var pack = new BackupPack(PcName, BackupPack.Keys, made, new FileInfo(file).Length, BackupPackage.ShaOf(file), "");
        await shelf.PutAsync(pack, file, sent => Tell(BackupPack.Keys, (float)sent / pack.Size), stop).ConfigureAwait(false);
        Kept(BackupPack.Keys, print, note, files.Count + keys.Count, 0, pack, stop);
        var written = note.Files.Select(static line => (line.At, line.Path)).ToHashSet();
        Note(book =>
        {
            foreach (var found in work)
                if (LoginsIn(found) is > 0 and var logins && found.Files.All(one => !one.IsLogin || written.Contains((one.At, one.Path)))) book.Locked[found.Program.Name] = new KeptLogins(logins, pack.Made);
        }, stop);
        return true;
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
