using System.Diagnostics;
using System.IO.Compression;
using Wsr.Core.Backup;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>From one PC to the next one, and the way back when he does not like it there.</summary>
public sealed class BackupJourneyTests : BackupRig
{
    private string Fresh => Path.Combine(_folder, "fresh");

    // ---- taking it back ----

    /// <summary>He has uninstalled the game since, and its folder is gone. Then there is nothing to take away.</summary>
    [Fact]
    public async Task What_is_gone_needs_no_way_back()
    {
        for (var i = 0; i < 4; i++) Put($"documents/iRacing/setups/car/{i}.sto", $"{i}");
        using (var old = Ready()) await BackUp(old);
        using var desk = Ready(Fresh, "NEW");
        await BringBack(desk);
        Directory.Delete(Path.Combine(Fresh, "documents"), recursive: true);
        var clock = Stopwatch.StartNew();
        desk.TakeBack();
        var view = await Done(desk);
        Assert.Equal(("", null), (view.Trouble, view.Brought));
        // It does not wait two seconds for each of them.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 2);
    }

    /// <summary>The power went off, and Windows has left zeros in the list of what was there before.</summary>
    [Fact]
    public async Task What_was_there_before_is_kept_when_nobody_knows_any_more_where_it_belongs()
    {
        Put("documents/iRacing/app.ini", "from the backup");
        using (var old = Ready()) await BackUp(old);
        Put("documents/iRacing/app.ini", "his own, years of work", Fresh);
        using var desk = Ready(Fresh, "NEW");
        await BringBack(desk);
        var list = Assert.Single(Directory.GetFiles(Path.Combine(Fresh, "own", "before-restore"), "undo.txt", SearchOption.AllDirectories));
        File.WriteAllBytes(list, new byte[new FileInfo(list).Length]);
        desk.TakeBack();
        var view = await Done(desk);
        var aside = Path.Combine(Fresh, "own", "changed since restore", "2026-12-26 20.15.30");
        Assert.Equal(("", null, $"The list of what was there before is damaged, so 1 file has not found the way back. It lies in {aside}."), (view.Trouble, view.Brought, Assert.Single(view.After)));
        Assert.Equal("his own, years of work", File.ReadAllText(Assert.Single(Directory.GetFiles(aside))));
    }

    /// <summary>G HUB has run with the database from the backup, and was not closed well.</summary>
    [Fact]
    public async Task The_older_database_does_not_get_the_journal_of_the_newer_one()
    {
        var database = Put("local/LGHUB/settings.db", "from the backup");
        using var desk = Ready();
        await BackUp(desk);
        Put("local/LGHUB/settings.db", "his own of today", daysAgo: 0);
        await BringBack(desk, "Logitech G HUB");
        var journal = Put("local/LGHUB/settings.db-wal", "changes of the one from the backup", daysAgo: 0);
        desk.TakeBack();
        Assert.Equal("", (await Done(desk)).Trouble);
        Assert.Equal(("his own of today", false), (File.ReadAllText(database), File.Exists(journal)));
        Assert.Equal("changes of the one from the backup", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(Pc, "own", "changed since restore"), "*", SearchOption.AllDirectories))));
    }

    /// <summary>"Everything goes to Google Drive, including my client_secret file, right?" His client does, locked. The sign-in made with it does not: it renews itself, and an old one is worth nothing.</summary>
    [Fact]
    public async Task His_own_Google_client_goes_along_with_the_keys()
    {
        _secrets.Write(DriveShelf.Secret, """{"access":"key-1","renew":"renew-1","client":"his-client","clientSecret":"his-secret","rights":"drive"}""");
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        foreach (var name in (string[])[DriveShelf.Secret, "google-client"]) _secrets.Write(name, null);
        desk.FindBackups();
        await Done(desk);
        desk.Open(_secrets.Read("backup-code")!);
        await Done(desk);
        desk.Pick(BackupPack.Keys, Back(desk, BackupPack.Keys).Versions[0]);
        desk.Compare();
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal((false, """{"installed":{"client_id":"his-client","client_secret":"his-secret"}}"""), (_secrets.Has(DriveShelf.Secret), _secrets.Read("google-client")));
    }

    /// <summary>He tries the keys of two days, one after the other, and then wants those of today again.</summary>
    [Fact]
    public async Task Keys_go_back_step_by_step()
    {
        _secrets.Write("anthropic", "sk-first");
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        _secrets.Write("anthropic", "sk-second");
        await NextDay(desk);
        _secrets.Write("anthropic", "sk-typed in today");
        foreach (var day in (int[])[0, 1])
        {
            desk.FindBackups();
            await Done(desk);
            desk.Open(_secrets.Read("backup-code")!);
            await Done(desk);
            desk.Pick(BackupPack.Keys, Back(desk, BackupPack.Keys).Versions[day]);
            desk.Compare();
            await Done(desk);
            desk.BringBack();
            await Done(desk);
            _clock.Now += TimeSpan.FromMinutes(1);
        }
        Assert.Equal("sk-first", _secrets.Read("anthropic"));
        desk.TakeBack();
        await Done(desk);
        Assert.Equal("sk-second", _secrets.Read("anthropic"));
        desk.TakeBack();
        await Done(desk);
        Assert.Equal(("sk-typed in today", null, false), (_secrets.Read("anthropic"), desk.View.Brought, _secrets.Has("keys-before-restore")));
    }

    [Fact]
    public async Task What_was_there_before_does_not_pile_up_for_ever()
    {
        var file = Put("documents/iRacing/app.ini", "from the backup");
        using var desk = Ready();
        await BackUp(desk);
        for (var i = 0; i < 5; i++)
        {
            File.WriteAllText(file, $"of today {i}");
            _clock.Now += TimeSpan.FromDays(40);
            await BringBack(desk, "iRacing");
        }
        // Those of the last ninety days, and the last one whatever its age.
        Assert.Equal(3, Directory.GetDirectories(Path.Combine(Pc, "own", "before-restore")).Length);
        _clock.Now += TimeSpan.FromDays(400);
        desk.TakeBack();
        await Done(desk);
        Assert.Equal("of today 4", File.ReadAllText(file));
    }

    // ---- the other PC ----

    /// <summary>He has looked what would change, and has broken something before he clicked.</summary>
    [Fact]
    public async Task What_counts_is_what_is_there_when_he_clicks()
    {
        var file = Put("documents/iRacing/app.ini", "from the backup");
        using var desk = Ready();
        await BackUp(desk);
        desk.FindBackups();
        await Done(desk);
        desk.Pick("iRacing", desk.View.Back.Single().Versions[0]);
        desk.Compare();
        Assert.Equal(ReturnKind.Same, (await Done(desk)).Back.Single().Plan!.Files.Single().Kind);
        File.WriteAllText(file, "broken since");
        desk.BringBack();
        Assert.Equal("1 file is back.", (await Done(desk)).Back.Single().Result);
        Assert.Equal("from the backup", File.ReadAllText(file));
    }

    /// <summary>Nobody sees the start of the app, so what does not work there has to stand on the page.</summary>
    [Fact]
    public async Task What_does_not_come_back_at_the_start_is_told()
    {
        Put("own/settings.json", "{ }");
        Put("own/drivers.json", "{ }");
        using (var old = Ready()) await BackUp(old);
        using (var desk = Ready(Fresh, "NEW")) await BringBack(desk);
        // Something stands in the way of one of them.
        Directory.CreateDirectory(Path.Combine(Fresh, "own", "drivers.json", "x"));
        BackupDesk.Finish(Path.Combine(Fresh, "own"), new Places(Fresh));
        using var next = Desk(Fresh, "NEW");
        Assert.Equal(("1 file of wesimracers did not come back: drivers.json: another program holds it, or Windows does not allow it.", true), (next.View.Brought!.Trouble, File.Exists(Path.Combine(Fresh, "own", "settings.json"))));
    }

    /// <summary>A token stands in the words behind one of his scripts, so the whole list goes only locked. The list of the app that runs must not be written over it.</summary>
    [Fact]
    public async Task His_list_of_scripts_comes_back_also_when_it_was_locked()
    {
        using (var scripts = Scripts())
        {
            Assert.Equal("", scripts.Add(Put("mine/lights.py", "print(1)")));
            var entry = scripts.Rows[0].Entry;
            entry.Arguments = "--host nas --token=abcdefgh12";
            scripts.Change(entry);
            using var old = Ready(withKeys: true);
            await BackUp(old);
        }
        Assert.Equal("Keys and sign-ins/2026-12-26 20.15.locked", Assert.Single(With("scripts.json")));
        var code = _secrets.Read("backup-code")!;
        _secrets.All.Clear();
        using (var running = Scripts(Fresh))
        using (var desk = Ready(Fresh, "NEW"))
        {
            desk.FindBackups();
            await Done(desk);
            desk.Open(code);
            await Done(desk);
            desk.Compare();
            await Done(desk);
            desk.BringBack();
            Assert.Equal((true, true), ((await Done(desk)).WantsStart, Back(desk, BackupPack.Keys).Result.EndsWith("The rest comes with the next start of wesimracers.", StringComparison.Ordinal)));
            // A new day begins for the scripts of the app that runs, and it writes its list down.
            running.Quiet();
        }
        BackupDesk.Finish(Path.Combine(Fresh, "own"), new Places(Fresh));
        using (var next = Scripts(Fresh)) Assert.Equal(("lights", "--host nas --token=abcdefgh12", false), (Assert.Single(next.Rows).Entry.Name, next.Rows[0].Entry.Arguments, next.Rows[0].IsAllowed));
        // It goes again like everything else.
        using (var desk = Desk(Fresh, "NEW"))
        {
            desk.TakeBack();
            await Done(desk);
        }
        BackupDesk.Finish(Path.Combine(Fresh, "own"), new Places(Fresh));
        Assert.Empty(ScriptBook.Load(Path.Combine(Fresh, "own")).Entries);
    }

    /// <summary>"C:\Users\Max" is "C:\Users\Anna" there. The script stays beside what it needs, and its folder came along by itself.</summary>
    [Fact]
    public async Task A_script_finds_its_folder_on_a_pc_where_he_is_called_otherwise()
    {
        var (max, other) = (Path.Combine(_folder, "Users", "Max"), Path.Combine(_folder, "Users", "Anna"));
        using (var scripts = Scripts(max))
        {
            Assert.Equal("", scripts.Add(Put("documents/tools/fetch.ps1", "$PSScriptRoot", max)));
            Assert.Contains("{documents}/tools/fetch.ps1", File.ReadAllText(Path.Combine(max, "own", "scripts", "scripts.json")), StringComparison.Ordinal);
            using var old = Ready(max, scripts: () => scripts.Neighbours);
            await BackUp(old);
        }
        // On the same PC nothing has changed for it.
        using (var again = await Looked(Scripts(max))) Assert.Equal((true, Path.Combine(max, "documents", "tools", "fetch.ps1")), (again.Rows[0].IsAllowed, again.Rows[0].Place));
        Directory.Delete(max, recursive: true);
        using (var desk = Ready(other, "NEW"))
        {
            await BringBack(desk, "wesimracers", "tools");
            desk.Pick("tools", Back(desk, "tools").Versions[0]);
            desk.Put("tools", Back(desk, "tools").Was);
            await Done(desk);
            desk.BringBack();
            await Done(desk);
        }
        BackupDesk.Finish(Path.Combine(other, "own"), new Places(other));
        using var next = await Looked(Scripts(other));
        Assert.Equal((Path.Combine(other, "documents", "tools", "fetch.ps1"), true, false), (next.Rows[0].Entry.File, next.Rows[0].IsThere, next.Rows[0].IsAllowed));
    }
}
