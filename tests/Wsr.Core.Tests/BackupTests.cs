using System.IO.Compression;
using System.Text;
using Wsr.Core.Backup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His fear: "the whole computer crash and lose everything". So what is kept must be whole, and what is brought back must land where it was, and nowhere else.</summary>
public sealed class BackupTests : WithFolder
{
    private readonly MemorySecrets _secrets = new();
    private readonly StandingClock _clock = new(new DateTimeOffset(2026, 12, 26, 20, 15, 30, TimeSpan.Zero));
    private readonly List<string> _running = [];
    private bool _plays;

    private string Pc => Path.Combine(_folder, "pc");
    private string Shelf => Path.Combine(_folder, "disk");

    /// <summary>A PC is a folder in which every place of Windows has one of its own.</summary>
    private sealed class Places(string root, bool isShared = false) : IBackupPlaces
    {
        public HashSet<string> Missing { get; } = [];

        public string? Of(string name) => Missing.Contains(name) ? null : Path.Combine(root, name is "data" && !isShared ? "own" : name.Replace(':', '-'));
    }

    private string Put(string path, string content = "x", string? pc = null, int daysAgo = 3)
    {
        var file = Path.Combine([pc ?? Pc, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        File.SetLastWriteTimeUtc(file, _clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo));
        return file;
    }

    private BackupDesk Desk(string? pc = null, string name = "ACER", bool isShared = false, Places? places = null)
    {
        pc ??= Pc;
        Directory.CreateDirectory(Path.Combine(pc, "own"));
        Directory.CreateDirectory(Shelf);
        return new BackupDesk(new BackupSurroundings
        {
            Own = Path.Combine(pc, "own"), Places = places ?? new Places(pc, isShared), Secrets = _secrets, Keys = ["anthropic", "openai"], GameRuns = () => _plays, Pc = name, Version = "0.2.0", Time = _clock, Web = new FakeWeb(),
            Running = names => [.. names.Where(_running.Contains)],
        });
    }

    private static async Task<BackupView> Done(BackupDesk desk)
    {
        await desk.Job;
        return desk.View;
    }

    private string[] Kept(string pc = "ACER") => Directory.Exists(Path.Combine(Shelf, "wesimracers backup", pc)) ? [.. Directory.GetFiles(Path.Combine(Shelf, "wesimracers backup", pc), "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Path.Combine(Shelf, "wesimracers backup", pc), file).Replace('\\', '/')).Order(StringComparer.Ordinal)] : [];

    private void AnEvening()
    {
        Put("documents/iRacing/app.ini", "[Graphics]");
        Put("documents/iRacing/controls.cfg", "wheel 1");
        Put("documents/iRacing/setups/porsche992rgt3/ROA/race.sto", "sto");
        Put("documents/iRacing/lapfiles/a.blap", new string('b', 4000));
        Put("documents/iRacing/paint/much.tga", "paint");
        Put("documents/iRacing/.tmp.driveupload/1", "rubbish");
        Put("documents/iRacing/setups/old.tmp", "rubbish");
        Put("steam-2399420/UserData/player/Settings/Spa/wet.svm", "svm");
        Put("steam-2399420/UserData/Replays/large.vcr", "replay");
        Put("roaming/obs-studio/basic/profiles/Main/basic.ini", "[Video]");
        Put("roaming/obs-studio/basic/profiles/Main/service.json", "{\"key\":\"live_secret\"}");
        Put("own/settings.json", "{}");
        Put("own/debug/large.wsr", "debug");
    }

    [Fact]
    public async Task Once_a_day_every_program_has_one_zip_with_what_matters_and_nothing_else()
    {
        AnEvening();
        using var desk = Desk();
        Assert.False(desk.IsDue);
        desk.Choose(BackupTo.Folder, Shelf);
        // He may still be looking what shall go along.
        Assert.Equal((false, true), (desk.IsDue, desk.IsDueAtTheEnd));
        _clock.Now += TimeSpan.FromSeconds(150);
        Assert.True(desk.IsDue);
        _clock.Now -= TimeSpan.FromSeconds(150);
        desk.BackUp();
        var view = await Done(desk);
        Assert.Equal(("", BackupWork.Nothing, _clock.GetUtcNow().UtcDateTime), (view.Trouble, view.Work, view.LastGood));
        Assert.Equal(["Le Mans Ultimate/2026-12-26 20.15.zip", "OBS Studio/2026-12-26 20.15.zip", "iRacing/2026-12-26 20.15.zip", "wesimracers/2026-12-26 20.15.zip"], Kept());
        // Anybody can open it, also when this app is gone.
        using (var zip = ZipFile.OpenRead(Path.Combine(Shelf, "wesimracers backup/ACER/iRacing/2026-12-26 20.15.zip")))
            Assert.Equal(["documents/iRacing/app.ini", "documents/iRacing/controls.cfg", "documents/iRacing/setups/porsche992rgt3/ROA/race.sto", "what-is-in-it.json"], zip.Entries.Select(static entry => entry.FullName).Order(StringComparer.Ordinal));
        // The key of his stream is not in there, and the page says that it exists.
        using (var zip = ZipFile.OpenRead(Path.Combine(Shelf, "wesimracers backup/ACER/OBS Studio/2026-12-26 20.15.zip"))) Assert.DoesNotContain(zip.Entries, static entry => entry.Name == "service.json");
        Assert.False(desk.IsDue || desk.IsDueAtTheEnd);
        Assert.Equal((3, true, false), (view.Rows.Single(static row => row.Id == "iracing").Files, view.Rows.Single(static row => row.Id == "iracing").IsKept, view.Rows.Single(static row => row.Id == "iracing").Shrunk));

        // The next evening only what has changed goes along.
        _clock.Now += TimeSpan.FromHours(23);
        // It waits for the moment when the PC goes off.
        Assert.Equal((false, true), (desk.IsDue, desk.IsDueAtTheEnd));
        desk.AtTheEnd(false);
        _clock.Now += TimeSpan.FromMinutes(3);
        Assert.Equal((true, false), (desk.IsDue, desk.IsDueAtTheEnd));
        _plays = true;
        Assert.False(desk.IsDue);
        _plays = false;
        _clock.Now -= TimeSpan.FromMinutes(3);
        Put("documents/iRacing/app.ini", "[Graphics] more", daysAgo: 0);
        desk.BackUp();
        await Done(desk);
        Assert.Equal(["iRacing/2026-12-26 20.15.zip", "iRacing/2026-12-27 19.15.zip"], Kept().Where(static name => name.StartsWith("iRacing", StringComparison.Ordinal)));
        Assert.Equal(5, Kept().Length);
        // What he has thrown away there comes again.
        File.Delete(Path.Combine(Shelf, "wesimracers backup/ACER/Le Mans Ultimate/2026-12-26 20.15.zip"));
        _clock.Now += TimeSpan.FromHours(24);
        desk.BackUp();
        await Done(desk);
        Assert.Contains("Le Mans Ultimate/2026-12-28 19.15.zip", Kept());
        Assert.Equal(5, Kept().Length);
    }

    [Fact]
    public async Task What_is_large_and_what_he_does_not_want_is_his_choice()
    {
        AnEvening();
        Put("own-things/dash/a.json");
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.Look();
        var view = await Done(desk);
        Assert.Equal(["iracing", "lmu", "obs", "wesimracers"], view.Rows.Select(static row => row.Id).Order(StringComparer.Ordinal));
        Assert.Equal(("iracing/laps", "Lap files", false), (view.Rows.Single(static row => row.Id == "iracing").More[0].Id, view.Rows.Single(static row => row.Id == "iracing").More[0].Name, view.Rows.Single(static row => row.Id == "iracing").More[0].On));
        desk.Tick("iracing/laps", true);
        await Done(desk);
        desk.Tick("obs", false);
        desk.Add(Path.Combine(Pc, "own-things", "dash"));
        view = await Done(desk);
        Assert.Equal((4, true), (view.Rows.Single(static row => row.Id == "iracing").Files, view.Rows.Single(static row => row.Id == "own:dash").IsOwn));
        desk.BackUp();
        await Done(desk);
        Assert.Equal(["Le Mans Ultimate", "dash", "iRacing", "wesimracers"], Kept().Select(static name => name.Split('/')[0]).Order(StringComparer.Ordinal));
        // All of it is known after the next start.
        using var again = Desk();
        again.Look();
        view = await Done(again);
        Assert.Equal((false, true, BackupTo.Folder), (view.Rows.Single(static row => row.Id == "obs").On, view.Rows.Single(static row => row.Id == "iracing").More[0].On, view.To));
        again.Remove("own:dash");
        Assert.DoesNotContain(again.View.Rows, static row => row.IsOwn);
    }

    /// <summary>A game that was installed anew has a folder with three files. If that went over the good ones, the backup would be worth nothing on the day it is needed.</summary>
    [Fact]
    public async Task A_program_that_has_lost_most_of_its_files_does_not_push_its_good_ones_out()
    {
        for (var i = 0; i < 10; i++) Put($"documents/iRacing/setups/car/{i}.sto", "a setup");
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.BackUp();
        await Done(desk);
        for (var i = 0; i < 8; i++) File.Delete(Path.Combine(Pc, "documents", "iRacing", "setups", "car", $"{i}.sto"));
        _clock.Now += TimeSpan.FromDays(1);
        desk.BackUp();
        var view = await Done(desk);
        Assert.Single(Kept());
        Assert.Equal((true, false), (view.Rows.Single(static row => row.Id == "iracing").Shrunk, view.Rows.Single(static row => row.Id == "iracing").IsKept));
        desk.Agree("iracing");
        Assert.False(desk.View.Rows.Single(static row => row.Id == "iracing").Shrunk);
        desk.BackUp();
        await Done(desk);
        Assert.Equal(2, Kept().Length);
    }

    [Fact]
    public void Seven_days_stay_and_one_of_every_month_for_a_year()
    {
        var now = new DateTime(2026, 12, 26, 20, 0, 0, DateTimeKind.Utc);
        var packs = Enumerable.Range(0, 500).SelectMany(day => (BackupPack[])[new("ACER", day % 2 == 0 ? "iRacing" : "LMU", now.AddDays(-day), 1, "", $"{day}"), new("ACER", day % 2 == 0 ? "iRacing" : "LMU", now.AddDays(-day).AddHours(-5), 1, "", $"{day} at noon")]).ToList();
        var stay = packs.Except(BackupDesk.TooOld(packs, now)).Where(static pack => pack.Name == "iRacing").Select(static pack => pack.Made).ToList();
        // Of a day with two of them the later one.
        Assert.Equal(Enumerable.Range(0, 7).Select(i => now.AddDays(-2 * i)), stay.Take(7));
        // The newest of January to November, and what is left of last December.
        Assert.Equal([11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 12], stay.Skip(7).Select(static made => made.Month));
        Assert.Empty(BackupDesk.TooOld(packs.Where(static pack => !pack.Id.Contains("noon", StringComparison.Ordinal)).Take(14), now));
    }

    [Fact]
    public async Task On_a_new_pc_everything_goes_back_to_its_place()
    {
        AnEvening();
        _secrets.Write("anthropic", "sk-invented");
        using (var old = Desk())
        {
            old.Choose(BackupTo.Folder, Shelf);
            old.WithKeys(true);
            old.Tick("iracing/laps", true);
            await Done(old);
            old.BackUp();
            Assert.Equal("", (await Done(old)).Trouble);
            Assert.Equal("", old.SaveSheet(_folder));
        }
        var code = SpareCode.Shown(_secrets.Read("backup-code")!);
        Assert.Contains("Keys and sign-ins/2026-12-26 20.15.locked", Kept());
        foreach (var file in Directory.GetFiles(Shelf, "*", SearchOption.AllDirectories)) Assert.DoesNotContain("sk-invented", File.ReadAllText(file), StringComparison.Ordinal);

        // The PC is gone. LMU is not installed yet, and iRacing has written its own settings already.
        var fresh = Path.Combine(_folder, "fresh");
        _secrets.Write("anthropic", null);
        _secrets.Write("backup-code", null);
        Put("documents/iRacing/app.ini", "as installed", fresh);
        var places = new Places(fresh) { Missing = { "steam:2399420" } };
        using var desk = Desk(fresh, "NEW", places: places);
        desk.Choose(BackupTo.Folder, Shelf);
        desk.FindBackups();
        var view = await Done(desk);
        Assert.Equal(["ACER"], view.Pcs);
        Assert.Equal(["iRacing", "Le Mans Ultimate", "OBS Studio", "wesimracers", "Keys and sign-ins"], view.Back.Select(static row => row.Name));
        Assert.All(view.Back, row => Assert.Equal(!row.IsLocked, row.Chosen is not null));
        desk.Open("AAAAA-AAAAA-AAAAA-AAAAA-AAAAA");
        Assert.Equal("This code does not open it. Is it the one from that PC?", (await Done(desk)).Trouble);
        desk.Open(code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal));
        Assert.False((await Done(desk)).Back[^1].IsLocked);
        desk.Compare();
        view = await Done(desk);
        Assert.Equal("", view.Trouble);
        // Nothing has changed until he says so.
        Assert.Equal("as installed", File.ReadAllText(Path.Combine(fresh, "documents", "iRacing", "app.ini")));
        var iRacing = view.Back[0].Plan!;
        Assert.Equal((3, 1, 0), (iRacing.Count(ReturnKind.New), iRacing.Count(ReturnKind.Other), iRacing.Count(ReturnKind.NoPlace)));

        _running.Add("obs64");
        desk.BringBack();
        view = await Done(desk);
        Assert.Equal("[Graphics]", File.ReadAllText(Path.Combine(fresh, "documents", "iRacing", "app.ini")));
        Assert.Equal(new string('b', 4000), File.ReadAllText(Path.Combine(fresh, "documents", "iRacing", "lapfiles", "a.blap")));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddDays(-3), File.GetLastWriteTimeUtc(Path.Combine(fresh, "documents", "iRacing", "controls.cfg")));
        string Result(string name) => view.Back.Single(row => row.Name == name).Result;
        Assert.Equal("4 files are back.", Result("iRacing"));
        Assert.Equal("1 has no place on this PC. Is the game installed?", Result("Le Mans Ultimate").Replace("Everything was the same already. ", "", StringComparison.Ordinal));
        Assert.Equal(("Close OBS Studio first.", "Close OBS Studio first."), (Result("OBS Studio"), Result("Keys and sign-ins")));
        Assert.Equal("Ready. It comes with the next start of wesimracers.", Result("wesimracers"));
        Assert.StartsWith("Look at your controls in iRacing", Assert.Single(view.After), StringComparison.Ordinal);
        Assert.True(view is { CanUndo: true, WantsStart: true });
        Assert.False(File.Exists(Path.Combine(fresh, "own", "settings.json")));

        _running.Clear();
        desk.BringBack();
        view = await Done(desk);
        Assert.Equal("{\"key\":\"live_secret\"}", File.ReadAllText(Path.Combine(fresh, "roaming", "obs-studio", "basic", "profiles", "Main", "service.json")));
        Assert.Equal(("sk-invented", code), (_secrets.Read("anthropic"), view.Code));
        // With the next start, before anything is open.
        BackupDesk.Finish(Path.Combine(fresh, "own"), places, _clock.GetUtcNow().UtcDateTime);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(fresh, "own", "settings.json")));
        Assert.False(File.Exists(Path.Combine(fresh, "own", "debug", "large.wsr")));
        BackupDesk.Finish(Path.Combine(fresh, "own"), places, _clock.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public async Task What_he_has_brought_back_can_be_taken_back()
    {
        AnEvening();
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.BackUp();
        await Done(desk);
        Put("documents/iRacing/app.ini", "newer");
        File.Delete(Path.Combine(Pc, "documents", "iRacing", "controls.cfg"));
        desk.FindBackups();
        // On a PC that is in use nothing is chosen for him.
        Assert.All((await Done(desk)).Back, static row => Assert.Null(row.Chosen));
        desk.Pick("iRacing", desk.View.Back.Single(static row => row.Name == "iRacing").Versions[0]);
        desk.Compare();
        Assert.Equal((1, 1, 1), (await Done(desk)).Back.Single(static row => row.Name == "iRacing").Plan is { } plan ? (plan.Count(ReturnKind.New), plan.Count(ReturnKind.Other), plan.Count(ReturnKind.Same)) : default);
        desk.BringBack();
        await Done(desk);
        Assert.Equal("[Graphics]", File.ReadAllText(Path.Combine(Pc, "documents", "iRacing", "app.ini")));
        desk.TakeBack();
        var view = await Done(desk);
        Assert.Equal(("", "newer", false, false), (view.Trouble, File.ReadAllText(Path.Combine(Pc, "documents", "iRacing", "app.ini")), File.Exists(Path.Combine(Pc, "documents", "iRacing", "controls.cfg")), view.CanUndo));
    }

    /// <summary>A backup lies on somebody else's server. Whoever gets at it must not be able to put a program into the start folder of Windows with it.</summary>
    [Theory]
    [InlineData("{roaming}/Microsoft/Windows/Start Menu/Programs/Startup", "evil.cmd")]
    [InlineData("{documents}/iRacing", "../../roaming/evil.cmd")]
    [InlineData("{documents}/iRacing", "setups/../../evil.cmd")]
    [InlineData("{documents}/iRacing", "evil.exe")]
    [InlineData("{documents}/iRacing", "setups/evil.sto:stream")]
    [InlineData("{documents}/iRacing/..", "app.ini")]
    [InlineData("C:/Windows/System32", "evil.dll")]
    [InlineData("C:/Users/x/AppData/Roaming/Microsoft/Windows/Start Menu/Programs/Startup", "evil.cmd")]
    public async Task A_changed_backup_writes_nothing_where_its_program_has_nothing_to_look_for(string at, string path)
    {
        foreach (var name in (string[])["iRacing", "A folder of mine"])
        {
            var note = new BackupNote { Program = "iracing", Name = name, Pc = "ACER", Made = _clock.GetUtcNow().UtcDateTime };
            var folder = Path.Combine(Shelf, "wesimracers backup", "ACER", name);
            Directory.CreateDirectory(folder);
            using (var zip = ZipFile.Open(Path.Combine(folder, "2026-12-26 20.15.zip"), ZipArchiveMode.Create))
            {
                using (var entry = zip.CreateEntry("evil").Open()) entry.Write("evil"u8);
                note = note with { Files = [new BackupLine(at, path, "evil", 4, note.Made, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("evil"u8)))] };
                using var into = zip.CreateEntry(BackupPackage.NoteName).Open();
                into.Write(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { kind = 1, program = note.Program, name, pc = "ACER", made = note.Made, files = new[] { new { at, path, entry = "evil", size = 4, written = note.Made, sha = note.Files[0].Sha } } })));
            }
        }
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.FindBackups();
        await Done(desk);
        desk.Compare();
        var view = await Done(desk);
        Assert.Equal("", view.Trouble);
        Assert.All(view.Back, static row => Assert.Equal(ReturnKind.NoPlace, Assert.Single(row.Plan!.Files).Kind));
        desk.BringBack();
        await Done(desk);
        Assert.Empty(Directory.GetFiles(Pc, "evil*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_damaged_package_changes_nothing_and_says_so()
    {
        AnEvening();
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.BackUp();
        await Done(desk);
        var file = Path.Combine(Shelf, "wesimracers backup/ACER/iRacing/2026-12-26 20.15.zip");
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^40]);
        desk.FindBackups();
        var made = (await Done(desk)).Back.Single(static row => row.Name == "iRacing").Versions[0];
        desk.Pick("iRacing", made);
        desk.Compare();
        Assert.Equal("The backup of iRacing is damaged. Try an older one.", (await Done(desk)).Trouble);
    }

    [Fact]
    public async Task A_disk_that_is_not_there_is_told_and_tried_again()
    {
        AnEvening();
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Path.Combine(_folder, "stick"));
        _clock.Now += TimeSpan.FromMinutes(1);
        desk.BackUp();
        var view = await Done(desk);
        Assert.Equal(($"The folder {Path.Combine(_folder, "stick")} is not there. Is the disk connected?", null), (view.Trouble, view.LastGood));
        // Not every minute anew, and nobody is woken up for one evening without his stick.
        _clock.Now += TimeSpan.FromMinutes(30);
        Assert.True(desk is { IsDue: false, IsOverdue: false });
        _clock.Now += TimeSpan.FromHours(1);
        Assert.True(desk.IsDue);
        _clock.Now += TimeSpan.FromDays(3);
        Assert.False(desk.IsOverdue && desk.View.LastGood is not null);
        Assert.True(desk.IsOverdue);
        Directory.CreateDirectory(Path.Combine(_folder, "stick"));
        desk.BackUp();
        Assert.Equal("", (await Done(desk)).Trouble);
        Assert.False(desk.IsOverdue);
        desk.BackUp();
        desk.Stop();
        await Done(desk);
    }

    /// <summary>Windows is new, the PC has its old name. A week of nearly empty backups would push out the last good ones of the old one.</summary>
    [Fact]
    public async Task A_new_pc_with_the_old_name_does_not_write_into_the_backup_of_the_old_one()
    {
        AnEvening();
        using (var old = Desk())
        {
            old.Choose(BackupTo.Folder, Shelf);
            old.BackUp();
            await Done(old);
        }
        var before = Kept();
        var fresh = Path.Combine(_folder, "fresh");
        Put("documents/iRacing/app.ini", "as installed", fresh);
        using var desk = Desk(fresh);
        desk.Choose(BackupTo.Folder, Shelf);
        for (var day = 0; day < 10; day++)
        {
            Put("documents/iRacing/app.ini", $"day {day}", fresh, daysAgo: 0);
            _clock.Now += TimeSpan.FromDays(1);
            desk.BackUp();
            Assert.Equal("", (await Done(desk)).Trouble);
        }
        Assert.Equal("ACER 2", desk.View.Pc);
        Assert.Equal(before, Kept());
        // Of the ten days the last seven. The last one of December is among them.
        Assert.Equal(7, Kept("ACER 2").Length);
    }

    /// <summary>Windows gives half a minute. A film of his races would be cut off there every evening, and nothing else would ever get its turn.</summary>
    [Fact]
    public async Task When_the_pc_goes_off_the_small_ones_come_first_and_large_ones_wait()
    {
        AnEvening();
        using (var large = File.Create(Put("documents/iRacing/lapfiles/large.blap"))) large.SetLength(70 << 20);
        using var desk = Desk();
        desk.Choose(BackupTo.Folder, Shelf);
        desk.Tick("iracing/laps", true);
        await Done(desk);
        await desk.BackUpAtTheEndAsync(default);
        Assert.Equal(["Le Mans Ultimate", "OBS Studio", "wesimracers"], Kept().Select(static name => name.Split('/')[0]).Order(StringComparer.Ordinal));
        Assert.True(desk.View is { IsOpen: true, LastGood: not null, Trouble: "" });
        // With the next start of the app.
        _clock.Now += TimeSpan.FromHours(12);
        using var next = Desk();
        Assert.True(next.IsDue);
        next.BackUp();
        Assert.False((await Done(next)).IsOpen);
        Assert.Equal(4, Kept().Length);
        Assert.False(next.IsDue);
        // Cut short: it is told, and it is due again.
        Put("documents/iRacing/app.ini", "more", daysAgo: 0);
        _clock.Now += TimeSpan.FromHours(12);
        using var ended = new CancellationTokenSource();
        await ended.CancelAsync();
        await next.BackUpAtTheEndAsync(ended.Token);
        Assert.Equal(("Stopped. The next backup goes on from there.", true), (next.View.Trouble, next.View.IsOpen));
        _clock.Now += TimeSpan.FromHours(2);
        Assert.True(next.IsDue);
    }

    /// <summary>His iRacing folder has links to another drive with a hundred gigabytes behind them, and Windows allows links that lead in a circle.</summary>
    [Fact]
    public async Task Links_are_followed_only_where_the_list_names_them()
    {
        Put("elsewhere/setups/car/a.sto");
        Put("elsewhere/large/b.sto");
        Put("documents/iRacing/app.ini");
        Directory.CreateSymbolicLink(Path.Combine(Pc, "documents", "iRacing", "setups"), Path.Combine(Pc, "elsewhere", "setups"));
        Directory.CreateSymbolicLink(Path.Combine(Pc, "documents", "iRacing", "cameras"), Path.Combine(Pc, "documents", "iRacing"));
        Directory.CreateSymbolicLink(Path.Combine(Pc, "elsewhere", "setups", "more"), Path.Combine(Pc, "elsewhere", "large"));
        using var desk = Desk();
        desk.Look();
        await Done(desk);
        // The file behind the link, and the two that the circle brings: it is walked once and not again.
        Assert.Equal(3, desk.View.Rows.Single(static row => row.Id == "iracing").Files);
    }

    [Fact]
    public void The_list_of_programs_holds_together()
    {
        var list = BackupList.Known;
        Assert.True(list.Programs.Count > 50);
        Assert.Equal(list.Programs.Count, list.Programs.Select(static program => program.Id).Distinct().Count());
        Assert.Equal(list.Programs.Count, list.Programs.Select(static program => program.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var places = new Places(Pc);
        foreach (var program in list.Programs)
        {
            Assert.True(program.Folders.Count > 0 && program.Group.Length > 0, program.Id);
            Assert.DoesNotContain(program.Name, static letter => "\\/:*?\"<>|".Contains(letter, StringComparison.Ordinal));
            foreach (var at in program.Folders.Select(static folder => folder.At).Concat(program.More.Select(static more => more.At))) Assert.StartsWith(Pc, BackupList.Resolve(places, at), StringComparison.Ordinal);
            // What holds a login is among what goes along: else it would be forgotten without a word.
            foreach (var folder in program.Folders.Where(static folder => folder.Take.Count > 0))
                foreach (var login in folder.Logins) Assert.True(folder.Take.Any(take => take == login || (take.EndsWith('/') && login.StartsWith(take, StringComparison.Ordinal)) || new PathPattern(take).Takes(login.Split('/'))), $"{program.Id}: {login}");
        }
        Assert.All(list.SignIn, one => Assert.NotNull(BackupList.Resolve(places, one.Seen)));
        // Never the sign-in of Steam itself, and no cookies.
        Assert.DoesNotContain(list.Programs.SelectMany(static program => program.Folders).SelectMany(static folder => folder.Take), static take => take.Contains("loginusers", StringComparison.OrdinalIgnoreCase) || take.Contains("ookies", StringComparison.Ordinal) || take.EndsWith("config.vdf", StringComparison.Ordinal) && !take.EndsWith("localconfig.vdf", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_his_code_opens_the_locked_box()
    {
        var code = SpareCode.New();
        Assert.Equal((25, code), (code.Length, SpareCode.From(SpareCode.Shown(code).ToLowerInvariant())));
        var box = LockedBox.Close("keys"u8, code);
        Assert.DoesNotContain("keys", Encoding.Latin1.GetString(box), StringComparison.Ordinal);
        Assert.Equal("keys", Encoding.UTF8.GetString(LockedBox.Open(box, code)!));
        Assert.Null(LockedBox.Open(box, SpareCode.New()));
        for (var at = 0; at < box.Length; at += 7)
        {
            var changed = (byte[])box.Clone();
            changed[at] ^= 1;
            Assert.Null(LockedBox.Open(changed, code));
        }
        Assert.Null(LockedBox.Open([], code));
        Assert.Null(SpareCode.From("too short"));
    }
}
