using System.Globalization;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>A package as it lies where the backups are kept.</summary>
/// <param name="Pc">The name the driver has given to this PC in his backups.</param>
/// <param name="Name">The program, as its folder is called.</param>
/// <param name="Made">Universal time, to the minute.</param>
/// <param name="Sha">Of the whole package. Empty = the place does not tell.</param>
/// <param name="Id">How the place finds it again.</param>
public sealed record BackupPack(string Pc, string Name, DateTime Made, long Size, string Sha, string Id)
{
    /// <summary>The folder in which everything of this app lies there, for people who look for it themselves.</summary>
    public const string Root = "wesimracers", EarlierRoot = "wesimracers backup";
    /// <summary>In it lies what he has taken off the list together with its backups, for as long as <see cref="InQuarantine"/>.</summary>
    public const string Quarantine = "quarantine";
    public static readonly TimeSpan InQuarantine = TimeSpan.FromDays(30);
    /// <summary>The package with keys and logins. It is locked, so it is no zip that anybody can open.</summary>
    public const string Keys = "Keys and sign-ins", LockedEnd = ".locked", ZipEnd = ".zip";
    private const string Moment = "yyyy-MM-dd HH.mm";

    public string FileName => Made.ToString(Moment, CultureInfo.InvariantCulture) + (Name == Keys ? LockedEnd : ZipEnd);

    /// <summary>Null when the driver has put a file of his own there.</summary>
    public static DateTime? MadeAt(string fileName) =>
        Path.GetExtension(fileName) is ZipEnd or LockedEnd && DateTime.TryParseExact(Path.GetFileNameWithoutExtension(fileName), Moment, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var made) ? made : null;

    public static DateTime ToMinute(DateTime time) => new(time.Ticks - (time.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
}

/// <summary>What went wrong at the place of the backups, in words for the driver.</summary>
/// <param name="needsHim">Trying again does not help: he has to do something.</param>
public sealed class BackupException(string message, bool needsHim = false, Exception? inner = null) : IOException(message, inner)
{
    public bool NeedsHim { get; } = needsHim;
}

/// <summary>Where the backups are kept. Every failure is a <see cref="BackupException"/>.</summary>
public interface IBackupShelf
{
    /// <summary>All packages of all PCs. What is not ours is left out.</summary>
    Task<IReadOnlyList<BackupPack>> ListAsync(CancellationToken stop);

    /// <summary>Brings a file there. When it returns, the package is whole and was compared.</summary>
    /// <param name="sent">Learns how many bytes have arrived.</param>
    /// <returns>The same with its <see cref="BackupPack.Id"/>.</returns>
    Task<BackupPack> PutAsync(BackupPack pack, string file, Action<long> sent, CancellationToken stop);

    Task GetAsync(BackupPack pack, string file, Action<long> got, CancellationToken stop);

    /// <summary>Takes away one that this app has made itself.</summary>
    Task DropAsync(BackupPack pack, CancellationToken stop);

    /// <summary>All that is there of one program of one PC goes into the quarantine. Nothing lists it any more.</summary>
    Task DropAllAsync(string pc, string name, CancellationToken stop);

    /// <summary>What lies in the quarantine of this program goes back to its place.</summary>
    Task TakeOutAsync(string pc, string name, CancellationToken stop);

    /// <summary>What was cut off on its way there and nobody will ever finish, and what has been in the quarantine for long enough.</summary>
    Task TidyAsync(string pc, CancellationToken stop);
}

/// <summary>A folder: on another disk, a stick, a server at home, or one that another program brings into its cloud.</summary>
/// <param name="folder">Chosen by the driver. Ours lies in it.</param>
public sealed class FolderShelf(string folder, TimeProvider time) : IBackupShelf
{
    private const string Unfinished = ".part", Day = "yyyy-MM-dd";
    private string _root = Path.Combine(folder, BackupPack.Root);

    public Task<IReadOnlyList<BackupPack>> ListAsync(CancellationToken stop) => Try<IReadOnlyList<BackupPack>>(() =>
    {
        MustBeThere();
        List<BackupPack> all = [];
        if (!Directory.Exists(_root)) return all;
        foreach (var pc in new DirectoryInfo(_root).GetDirectories())
            foreach (var program in pc.GetDirectories())
                foreach (var file in program.GetFiles())
                {
                    stop.ThrowIfCancellationRequested();
                    if (BackupPack.MadeAt(file.Name) is { } made) all.Add(new BackupPack(pc.Name, program.Name, made, file.Length, "", file.FullName));
                }
        return all;
    }, stop);

    public Task<BackupPack> PutAsync(BackupPack pack, string file, Action<long> sent, CancellationToken stop) => Try(() =>
    {
        MustBeThere();
        var target = Path.Combine(_root, pack.Pc, pack.Name, pack.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Copy(file, target + Unfinished, sent, stop);
        // A tired disk or a line that breaks off says nothing by itself.
        if (pack.Sha.Length > 0 && BackupPackage.ShaOf(target + Unfinished) != pack.Sha)
        {
            File.Delete(target + Unfinished);
            throw new BackupException($"{folder} has not kept what was written there. Is the disk all right?", needsHim: true);
        }
        File.Move(target + Unfinished, target, overwrite: true);
        return pack with { Id = target };
    }, stop);

    public Task GetAsync(BackupPack pack, string file, Action<long> got, CancellationToken stop) => Try(() =>
    {
        Copy(pack.Id, file, got, stop);
        return true;
    }, stop);

    public Task DropAsync(BackupPack pack, CancellationToken stop) => Try(() =>
    {
        // Only what has a name that we give.
        if (BackupPack.MadeAt(Path.GetFileName(pack.Id)) is not null) File.Delete(pack.Id);
        return true;
    }, stop);

    public async Task DropAllAsync(string pc, string name, CancellationToken stop)
    {
        // By the day on which it came there: so he sees himself how long it stays.
        var today = Path.Combine(_root, BackupPack.Quarantine, time.GetUtcNow().ToString(Day, CultureInfo.InvariantCulture), pc, name);
        foreach (var pack in (await ListAsync(stop).ConfigureAwait(false)).Where(pack => pack.Pc == pc && pack.Name == name)) await Try(() => MoveInto(today, pack.Id), stop).ConfigureAwait(false);
        await Try(() => RemoveEmpty(Path.Combine(_root, pc, name)), stop).ConfigureAwait(false);
    }

    public Task TakeOutAsync(string pc, string name, CancellationToken stop) => Try(() =>
    {
        MustBeThere();
        foreach (var day in Days())
        {
            var place = Path.Combine(day.FullName, pc, name);
            if (!Directory.Exists(place)) continue;
            foreach (var file in Directory.GetFiles(place).Where(static file => BackupPack.MadeAt(Path.GetFileName(file)) is not null)) MoveInto(Path.Combine(_root, pc, name), file);
            RemoveEmpty(place);
            RemoveEmpty(Path.GetDirectoryName(place)!);
            RemoveEmpty(day.FullName);
        }
        return true;
    }, stop);

    private static bool MoveInto(string place, string file)
    {
        Directory.CreateDirectory(place);
        // The same package twice: the one that is there already is as good.
        if (Path.Combine(place, Path.GetFileName(file)) is var target && File.Exists(target)) File.Delete(file);
        else File.Move(file, target);
        return true;
    }

    /// <summary>With something of his own in it a folder stays.</summary>
    private static bool RemoveEmpty(string place)
    {
        if (Directory.Exists(place) && !Directory.EnumerateFileSystemEntries(place).Any()) Directory.Delete(place);
        return true;
    }

    /// <summary>The folders of the quarantine, one for every day on which something came there.</summary>
    private DirectoryInfo[] Days() => new DirectoryInfo(Path.Combine(_root, BackupPack.Quarantine)) is { Exists: true } all ? all.GetDirectories() : [];

    public Task TidyAsync(string pc, CancellationToken stop) => Try(() =>
    {
        if (Path.Combine(_root, pc) is var place && Directory.Exists(place))
            foreach (var left in Directory.GetFiles(place, "*" + Unfinished, SearchOption.AllDirectories).Where(static file => BackupPack.MadeAt(Path.GetFileNameWithoutExtension(file)) is not null)) File.Delete(left);
        foreach (var day in Days())
        {
            if (!DateTime.TryParseExact(day.Name, Day, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var came) || time.GetUtcNow() - came <= BackupPack.InQuarantine) continue;
            foreach (var file in day.GetFiles("*", SearchOption.AllDirectories).Where(static file => BackupPack.MadeAt(file.Name) is not null)) file.Delete();
            foreach (var below in day.GetDirectories("*", SearchOption.AllDirectories).OrderByDescending(static below => below.FullName.Length)) RemoveEmpty(below.FullName);
            RemoveEmpty(day.FullName);
        }
        return true;
    }, stop);

    /// <summary>It is a folder with backups of this app. By its name alone it could be something of his.</summary>
    public static bool IsOne(string folder)
    {
        if (Path.GetFileName(folder).Equals(BackupPack.EarlierRoot, StringComparison.OrdinalIgnoreCase)) return true;
        if (!Path.GetFileName(folder).Equals(BackupPack.Root, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return new DirectoryInfo(folder) is { Exists: true } root && root.EnumerateDirectories().SelectMany(static pc => pc.EnumerateDirectories()).Any(static program =>
                program.Name.Length > 0 && (program.EnumerateFiles().Any(static file => BackupPack.MadeAt(file.Name) is not null) || program.Parent?.Name == BackupPack.Quarantine));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void MustBeThere()
    {
        if (!Directory.Exists(folder)) throw new BackupException($"The folder {folder} is not there. Is the disk connected?", needsHim: true);
        var (now, earlier) = (Path.Combine(folder, BackupPack.Root), Path.Combine(folder, BackupPack.EarlierRoot));
        if (!Directory.Exists(earlier)) return;
        // A folder that is called like ours may be something else of his.
        if (Directory.Exists(now)) _root = earlier;
        else Directory.Move(earlier, now);
    }

    private static void Copy(string from, string to, Action<long> done, CancellationToken stop)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        var (room, all) = (new byte[1 << 18], 0L);
        for (int count; (count = source.Read(room)) > 0; done(all += count))
        {
            stop.ThrowIfCancellationRequested();
            target.Write(room, 0, count);
        }
        target.Flush(flushToDisk: true);
    }

    /// <summary>Disks can take seconds to wake up, so nobody waits for them on his own thread.</summary>
    private Task<T> Try<T>(Func<T> work, CancellationToken stop) => Task.Run(() =>
    {
        try
        {
            return work();
        }
        catch (Exception error) when (error is IOException and not BackupException or UnauthorizedAccessException)
        {
            var isFull = SafeFile.IsFull(error);
            throw new BackupException(isFull ? $"There is no room left in {folder}." : $"{folder} does not let us in: {error.Message}", isFull, error);
        }
    }, stop);
}
