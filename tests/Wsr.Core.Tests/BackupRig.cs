using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Backup;
using Wsr.Core.Scripts;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>For the tests of the backup: a PC is a folder in which every place of Windows has one of its own, and the backup goes onto a second disk.</summary>
public abstract class BackupRig : WithFolder
{
    private protected readonly MemorySecrets _secrets = new();
    private protected readonly StandingClock _clock = new(new DateTimeOffset(2026, 12, 26, 20, 15, 30, TimeSpan.Zero));
    private protected readonly List<string> _running = [];
    private protected bool _plays;

    private protected string Pc => Path.Combine(_folder, "pc");
    private protected string Shelf => Path.Combine(_folder, "disk");
    private protected string Root => Path.Combine(Shelf, "wesimracers");

    private protected sealed class Places(string root, bool isShared = false) : IBackupPlaces
    {
        public HashSet<string> Missing { get; } = [];
        public Action<string>? Asked { get; set; }

        public string? Of(string name)
        {
            Asked?.Invoke(name);
            return Missing.Contains(name) ? null : Path.Combine(root, name is "data" && !isShared ? "own" : name.Replace(':', '-'));
        }
    }

    private protected string Put(string path, string content = "x", string? pc = null, int daysAgo = 3)
    {
        var file = Path.Combine([pc ?? Pc, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        File.SetLastWriteTimeUtc(file, _clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo));
        return file;
    }

    private protected BackupDesk Desk(string? pc = null, string name = "RIG-1", bool isShared = false, Places? places = null, string mark = "", (string, string)? google = null, Func<IReadOnlyList<string>>? scripts = null, Func<IReadOnlyList<CloudFolder>>? clouds = null, Action<IReadOnlyList<string>>? replaced = null, IBackupShelf? shelf = null)
    {
        pc ??= Pc;
        Directory.CreateDirectory(Path.Combine(pc, "own"));
        Directory.CreateDirectory(Shelf);
        return new BackupDesk(new BackupSurroundings
        {
            Own = Path.Combine(pc, "own"), Places = places ?? new Places(pc, isShared), Secrets = _secrets, Keys = ["anthropic", "openai", "google-client"], GameRuns = () => _plays, Pc = name, Mark = () => mark, Version = "0.2.0", Time = _clock, Web = new FakeWeb(),
            Running = names => [.. names.Where(_running.Contains)], GoogleClient = google, Scripts = scripts ?? (static () => []), Clouds = clouds ?? (static () => []), Replaced = replaced ?? (static _ => { }), InFolder = (folder, time) => shelf ?? new FolderShelf(folder, time),
        });
    }

    /// <summary>One that goes onto the second disk.</summary>
    private protected BackupDesk Ready(string? pc = null, string name = "RIG-1", bool withKeys = false, string mark = "", Places? places = null, Func<IReadOnlyList<string>>? scripts = null, Action<IReadOnlyList<string>>? replaced = null)
    {
        var desk = Desk(pc, name, mark: mark, places: places, scripts: scripts, replaced: replaced);
        desk.Choose(BackupTo.Folder, Shelf);
        desk.WithKeys(withKeys);
        return desk;
    }

    private protected static async Task<BackupView> Done(BackupDesk desk)
    {
        await desk.Job;
        return desk.View;
    }

    private protected static async Task<BackupView> BackUp(BackupDesk desk)
    {
        desk.BackUp();
        var view = await Done(desk);
        Assert.Equal("", view.Trouble);
        return view;
    }

    private protected async Task<BackupView> NextDay(BackupDesk desk)
    {
        _clock.Now += TimeSpan.FromDays(1);
        return await BackUp(desk);
    }

    /// <summary>All that lies there, looked at and brought back.</summary>
    private protected static async Task<BackupView> BringBack(BackupDesk desk, params string[] names)
    {
        desk.FindBackups();
        await Done(desk);
        foreach (var row in desk.View.Back.Where(row => names.Contains(row.Name)).ToList()) desk.Pick(row.Name, row.Versions[0]);
        desk.Compare();
        await Done(desk);
        desk.BringBack();
        return await Done(desk);
    }

    private protected static BackupRow Row(BackupDesk desk, string id) => desk.View.Rows.Single(row => row.Id == id);

    private protected static ReturnRow Back(BackupDesk desk, string name) => desk.View.Back.Single(row => row.Name == name);

    private protected string[] Kept(string pc = "RIG-1") => Directory.Exists(Path.Combine(Root, pc)) ? [.. Directory.GetFiles(Path.Combine(Root, pc), "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Path.Combine(Root, pc), file).Replace('\\', '/')).Order(StringComparer.Ordinal)] : [];

    /// <summary>The locked package, opened with his code.</summary>
    private protected ZipArchive Unlocked(string file) => new(LockedBox.Open(File.OpenRead(file), _secrets.Read("backup-code")!) ?? throw new InvalidDataException("It does not open."));

    /// <summary>All packages in which a file with this name lies, with the way from the folder of the PC.</summary>
    private protected string[] With(string name) => [.. Kept().Where(package =>
    {
        var file = Path.Combine(Root, "RIG-1", package);
        using var zip = package.EndsWith(BackupPack.LockedEnd, StringComparison.Ordinal) ? Unlocked(file) : ZipFile.OpenRead(file);
        return zip.Entries.Any(entry => entry.Name == name);
    })];

    /// <summary>His scripts on this PC. None of them really runs.</summary>
    private protected ScriptDesk Scripts(string? pc = null) => new(Path.Combine(pc ?? Pc, "own"), new Nobody(), new FolderLinks(new Places(pc ?? Pc), static (_, _) => { }), _clock, static () => { });

    private protected sealed class Nobody : IScriptRunner
    {
        public Task<ScriptEnd> RunAsync(ScriptEntry script, string file, CancellationToken stop) => Task.FromResult(new ScriptEnd(0, ""));
        public string Start(ScriptEntry program) => "";
        public bool Runs(string program) => false;
    }

    private protected static async Task<ScriptDesk> Looked(ScriptDesk scripts)
    {
        scripts.LookAround();
        await scripts.Done();
        return scripts;
    }

    private protected static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>A package as somebody makes it who can write into the folder of the cloud.</summary>
    private protected string Changed(string name, string program, params (string At, string Path, string Content)[] files)
    {
        var (made, place) = (_clock.GetUtcNow().UtcDateTime, Path.Combine(Root, "RIG-1", name));
        Directory.CreateDirectory(place);
        var package = Path.Combine(place, "2026-12-26 20.15.zip");
        using var zip = ZipFile.Open(package, ZipArchiveMode.Create);
        var lines = new List<object>();
        foreach (var (at, path, content) in files)
        {
            var entry = $"f{lines.Count}";
            using (var into = zip.CreateEntry(entry).Open()) into.Write(Encoding.UTF8.GetBytes(content));
            lines.Add(new { at, path, entry, size = Encoding.UTF8.GetByteCount(content), written = made, sha = Sha(content) });
        }
        using var note = zip.CreateEntry(BackupPackage.NoteName).Open();
        note.Write(JsonSerializer.SerializeToUtf8Bytes(new { kind = 1, program, name, pc = "RIG-1", made, files = lines }));
        return package;
    }
}
