using System.IO.Compression;
using System.Text;
using Wsr.Core.Backup;
using Wsr.Core.Buttons;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What can go wrong around a backup without anybody noticing, until the day it is needed. And what somebody could do with it who gets at the place where it lies.</summary>
public sealed class BackupFaultTests : BackupRig
{
    private void Setups(int count)
    {
        for (var i = 0; i < count; i++) Put($"documents/iRacing/setups/car/{i}.sto", "a setup");
    }

    // ---- it must not stop without a word ----

    /// <summary>He has tidied up last season's setups. The good backup stays until he has said that this is right, and he hears that he has to.</summary>
    [Fact]
    public async Task Whoever_tidies_up_is_asked_once_and_his_yes_counts()
    {
        Setups(40);
        Put("documents/iRacing/app.ini", "of today");
        using var desk = Ready();
        await BackUp(desk);
        Directory.Delete(Path.Combine(Pc, "documents", "iRacing", "setups"), recursive: true);
        await NextDay(desk);
        Assert.Equal((1, "iRacing"), (Kept().Length, Assert.Single(desk.View.Asks)));
        Assert.Null(desk.Alarm);
        // Known after the next start too: he does not look at the page every day.
        using (var next = Desk()) Assert.Equal("iRacing", Assert.Single(next.View.Asks));
        for (var day = 0; day < 4; day++) await NextDay(desk);
        Assert.Equal(("One program is not kept any more", "iRacing has much less than before, so it is not kept any more. Say on the page Backup if that is right."), desk.Alarm);
        desk.Agree("iracing");
        Assert.Empty(desk.View.Asks);
        for (var day = 0; day < 5; day++)
        {
            // He drives, and iRacing writes its settings.
            Put("documents/iRacing/app.ini", $"of day {day}", daysAgo: 0);
            await NextDay(desk);
        }
        Assert.Equal((6, null, false), (Kept().Length, desk.Alarm, Row(desk, "iracing").Shrunk));
    }

    /// <summary>SQLite keeps up to 4 MB beside its database while a program has it open, and puts them into it when the program ends.</summary>
    [Fact]
    public async Task A_journal_that_comes_and_goes_is_no_loss()
    {
        Put("local/LGHUB/settings.db", new string('d', 1_500_000));
        var journal = Put("local/LGHUB/settings.db-wal", new string('w', 4_000_000));
        using var desk = Ready();
        await BackUp(desk);
        File.Delete(journal);
        Put("local/LGHUB/settings.db", new string('e', 1_600_000), daysAgo: 0);
        await NextDay(desk);
        Assert.Equal((2, false), (Kept().Length, Row(desk, "g-hub").Shrunk));
    }

    [Fact]
    public async Task What_a_program_holds_every_day_does_not_push_the_last_whole_backup_out()
    {
        var file = Put("documents/JoyToKey/JoyToKey.ini", "years of work");
        Put("documents/JoyToKey/Main.cfg", "small");
        using var desk = Ready();
        await BackUp(desk);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            for (var day = 0; day < 9; day++)
            {
                Put("documents/JoyToKey/Main.cfg", $"small {day}", daysAgo: 0);
                await NextDay(desk);
            }
        using (var zip = ZipFile.OpenRead(Path.Combine(Root, "ACER", Kept()[0]))) Assert.Contains(zip.Entries, static entry => entry.Name == "JoyToKey.ini");
        Assert.Equal((8, 1, new DateTime(2026, 12, 26, 20, 15, 0, DateTimeKind.Utc)), (Kept().Length, Row(desk, "joytokey").Missed, Row(desk, "joytokey").WholeAt));
        // Nobody holds it any more: the new one is whole, and the old one may go like all others.
        await NextDay(desk);
        Assert.Equal((0, 7), (Row(desk, "joytokey").Missed, Kept().Length));
        Assert.DoesNotContain("JoyToKey/2026-12-26 20.15.zip", Kept());
    }

    [Fact]
    public async Task Keys_and_logins_are_looked_after_like_everything_else()
    {
        var login = Put("roaming/obs-studio/basic/profiles/Main/service.json", "{\"key\":\"live_secret\"}");
        Put("roaming/obs-studio/global.ini");
        _secrets.Write("anthropic", "sk-invented");
        using var desk = Ready(withKeys: true);
        using (new FileStream(login, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await BackUp(desk);
            Assert.Equal(1, desk.View.KeysMissed);
        }
        // The next evening nobody holds it any more.
        await NextDay(desk);
        Assert.Equal((0, 1), (desk.View.KeysMissed, FilesInBox().Count));
        // What he has thrown away there comes again, and what the program of his cloud has left empty too.
        Directory.Delete(Path.Combine(Root, "ACER"), recursive: true);
        await NextDay(desk);
        Assert.Equal(["Keys and sign-ins/2026-12-28 20.15.locked", "OBS Studio/2026-12-28 20.15.zip"], Kept());
        File.WriteAllBytes(Path.Combine(Root, "ACER", "OBS Studio", "2026-12-28 20.15.zip"), []);
        await NextDay(desk);
        Assert.Contains("OBS Studio/2026-12-29 20.15.zip", Kept());

        IReadOnlyList<BackupLine> FilesInBox()
        {
            var newest = Directory.GetFiles(Path.Combine(Root, "ACER", "Keys and sign-ins")).Order(StringComparer.Ordinal).Last();
            using var zip = new ZipArchive(new MemoryStream(LockedBox.Open(File.ReadAllBytes(newest), _secrets.Read("backup-code")!)!));
            return BackupPackage.ReadNote(zip)!.Files;
        }
    }

    /// <summary>His wish: whoever signs in has everything in his backup, also the logins. They are locked, and the code must not lie on this PC alone.</summary>
    [Fact]
    public async Task Logins_go_along_by_themselves_and_he_has_to_take_the_code_with_him()
    {
        Put("roaming/obs-studio/basic/profiles/Main/service.json", "{\"key\":\"live_secret\"}");
        using var desk = Desk();
        Assert.Equal(("", false), (desk.View.Code, _secrets.Has("backup-code")));
        desk.Choose(BackupTo.Folder, Shelf);
        // Whoever comes from another PC has one already. The page looks there at once.
        Assert.Equal((true, ""), (desk.View.WithKeys, desk.View.Code));
        desk.FindBackups();
        await Done(desk);
        Assert.Equal((false, 29), (desk.View.KeepsCode, desk.View.Code.Length));
        var view = await BackUp(desk);
        Assert.Equal(["Keys and sign-ins/2026-12-26 20.15.locked"], Kept());
        Assert.Equal((true, "obs"), (view.Rows.Single().IsKept, view.Rows.Single().Id));
        Assert.Equal("", desk.SaveSheet(_folder));
        Assert.True(desk.View.KeepsCode);
        Assert.Contains(desk.View.Code, File.ReadAllText(Path.Combine(_folder, BackupSheet.FileName)), StringComparison.Ordinal);
        // Windows cannot open his logins any more: then there is another code, and he has to write that down.
        var before = desk.View.Code;
        _secrets.Write("backup-code", null);
        await NextDay(desk);
        Assert.Equal((true, false, 2), (desk.View.Code != before, desk.View.KeepsCode, Kept().Length));
        desk.WithKeys(false);
        await NextDay(desk);
        Assert.Equal((false, 2), (desk.View.WithKeys, Kept().Length));
    }

    /// <summary>"Connect Account" in OBS writes the login of Twitch into the settings of the profile, and the address of an alert box is a key to it.</summary>
    [Fact]
    public async Task A_login_lies_nowhere_unlocked()
    {
        Put("roaming/obs-studio/basic/profiles/Main/basic.ini", "[Auth]\nType=Twitch\n[Twitch]\nRefreshToken=renew_invented\n");
        Put("roaming/obs-studio/basic/scenes/Race.json", "{\"url\":\"https://streamlabs.com/alert-box/v3/key_invented\"}");
        Put("roaming/obs-studio/global.ini");
        foreach (var (name, text) in ((string, string)[])[("fetch.ps1", "Invoke-RestMethod $address"), ("private/login.json", "{}"), (".env", "A=b"), ("config.ini", "user = max\nPassword = hunter2-invented"), ("notes.txt", "a word about nothing"), ("large.bin", "password=invented")]) Put($"tools/{name}", text);
        using var desk = Ready();
        desk.Add(Path.Combine(Pc, "tools"));
        await Done(desk);
        var view = await BackUp(desk);
        Assert.Equal((2, 3), (Row(desk, "obs").Logins, Row(desk, "own:tools").Logins));
        foreach (var package in Kept())
        {
            using var zip = ZipFile.OpenRead(Path.Combine(Root, "ACER", package));
            Assert.DoesNotContain(zip.Entries, static entry => entry.Name is "basic.ini" or "Race.json" or "login.json" or ".env" or "config.ini");
        }
        Assert.Contains(view.Rows, static row => row is { Id: "own:tools", Files: 6 });
    }

    [Theory]
    [InlineData("password: correct-horse", true)]
    [InlineData("\"api_key\" : \"abcdefgh\"", true)]
    [InlineData("Authorization = 'Bearer abcdefghij'", true)]
    [InlineData("$key = 'sk-" + "invented0invented0'", true)]
    [InlineData("https://max:geheim1@server/x", true)]
    [InlineData("password = \"\"", false)]
    [InlineData("the token of my affection", false)]
    [InlineData("$password = $env:MY_PASSWORD", false)]
    [InlineData("tokens = 5", false)]
    public void A_password_is_known_by_its_looks(string text, bool isLogin) => Assert.Equal(isLogin, LoginSense.HoldsLogin(text));

    [Fact]
    public async Task What_does_not_go_along_is_said()
    {
        Put("disk/porsche/race.sto");
        Setups(2);
        Directory.CreateSymbolicLink(Path.Combine(Pc, "documents", "iRacing", "setups", "porsche992rgt3"), Path.Combine(Pc, "disk", "porsche"));
        for (var i = 0; i < 61; i++)
        {
            Directory.CreateDirectory(Path.Combine(Pc, "mine", $"{i:D2}"));
            for (var j = 0; j < 1000; j++) File.WriteAllBytes(Path.Combine(Pc, "mine", $"{i:D2}", $"{j}"), []);
        }
        using var desk = Desk();
        desk.Add(Path.Combine(Pc, "mine"));
        await Done(desk);
        Assert.Equal((2, 1), (Row(desk, "iracing").Files, Row(desk, "iracing").Links));
        Assert.Equal((60_000, 1000), (Row(desk, "own:mine").Files, Row(desk, "own:mine").TooMany));
    }

    /// <summary>He switches the PC on at seven, races, and switches it off at half past ten. Something of his is larger than 60 MB and changes every evening, so a rest follows after every start.</summary>
    [Fact]
    public async Task Every_evening_is_in_the_backup()
    {
        var large = Put("mine/large.bin");
        Put("documents/iRacing/app.ini");
        using (var file = File.Create(large)) file.SetLength(70 << 20);
        var desk = Ready();
        desk.Add(Path.Combine(Pc, "mine"));
        await Done(desk);
        for (var day = 1; day <= 4; day++)
        {
            _clock.Now = new DateTimeOffset(2027, 1, day, 19, 3, 0, TimeSpan.Zero);
            if (desk.IsDue) await BackUp(desk);
            _clock.Now = new DateTimeOffset(2027, 1, day, 22, 30, 0, TimeSpan.Zero);
            Put($"documents/iRacing/setups/car/{day}.sto", "made on this evening", daysAgo: 0);
            File.SetLastWriteTimeUtc(large, _clock.GetUtcNow().UtcDateTime);
            Assert.True(desk.IsDueAtTheEnd, $"{day} January");
            await desk.BackUpAtTheEndAsync(default);
            using (var zip = ZipFile.OpenRead(Directory.GetFiles(Path.Combine(Root, "ACER", "iRacing"), "*.zip").Order(StringComparer.Ordinal).Last())) Assert.Contains(zip.Entries, entry => entry.Name == $"{day}.sto");
            desk.Dispose();
            desk = Desk();
        }
        desk.Dispose();
    }

    [Fact]
    public async Task A_clock_that_was_wrong_once_ends_nothing()
    {
        Put("documents/iRacing/app.ini");
        using var desk = Ready();
        var right = _clock.Now;
        for (var day = 0; day < 3; day++)
        {
            Put("documents/iRacing/app.ini", $"{day}", daysAgo: 0);
            await NextDay(desk);
        }
        _clock.Now = right.AddYears(3);
        Put("documents/iRacing/app.ini", "in the future", daysAgo: 0);
        await BackUp(desk);
        // Windows has asked for the time.
        _clock.Now = right.AddDays(4);
        Assert.True(desk is { IsDue: true, IsDueAtTheEnd: true });
        desk.Look();
        Assert.Null((await Done(desk)).LastGood);
        Put("documents/iRacing/app.ini", "today", daysAgo: 0);
        await BackUp(desk);
        Assert.Equal((5, false), (Kept().Length, desk.IsDue));
        // And of ten months nothing goes, because one package says that it is of another year.
        var packs = Enumerable.Range(0, 300).Select(day => new BackupPack("ACER", "iRacing", right.UtcDateTime.AddDays(-day), 1, "", "")).ToList();
        var stay = packs.Except(BackupDesk.TooOld(packs)).ToList();
        Assert.DoesNotContain(BackupDesk.TooOld([.. stay, new BackupPack("ACER", "iRacing", right.UtcDateTime.AddYears(3), 1, "", "")]), pack => pack.Made < right.UtcDateTime.AddDays(-7));
    }

    [Fact]
    public async Task A_place_that_cannot_be_reached_is_told_and_not_tried_every_second()
    {
        Put("documents/iRacing/app.ini");
        using var desk = Desk();
        // Windows cannot open his logins any more, or he has signed out and forgotten it.
        desk.Choose(BackupTo.GoogleDrive);
        var tries = 0;
        for (var minute = 0; minute < 50; minute++)
        {
            _clock.Now += TimeSpan.FromMinutes(1);
            if (!desk.IsDue) continue;
            tries++;
            desk.BackUp();
            Assert.Equal("Sign in at Google first.", (await Done(desk)).Trouble);
        }
        Assert.Equal((1, null), (tries, desk.Alarm));
        _clock.Now += TimeSpan.FromDays(3);
        desk.BackUp();
        await Done(desk);
        Assert.Equal(("No backup for three days", "Sign in at Google first."), desk.Alarm);
    }

    [Fact]
    public async Task Another_place_that_he_chooses_meanwhile_begins_with_nothing()
    {
        Setups(300);
        var other = Directory.CreateDirectory(Path.Combine(_folder, "other")).FullName;
        using var desk = Ready();
        desk.BackUp();
        while (desk.View.Doing.Length == 0 && !desk.Job.IsCompleted) await Task.Yield();
        desk.Choose(BackupTo.Folder, other);
        await Done(desk);
        Assert.Equal((null, false), (desk.View.LastGood, desk.View.Rows.Any(static row => row.IsKept)));
        await BackUp(desk);
        Assert.NotEmpty(Directory.GetFiles(other, "*.zip", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task What_he_adds_while_it_looks_does_not_end_it()
    {
        Put("documents/iRacing/app.ini");
        Put("mine/a.json");
        var places = new Places(Pc);
        using var desk = Ready(places: places);
        var (asked, me) = (0, Environment.CurrentManagedThreadId);
        places.Asked = name =>
        {
            if (name == "programs86" && Environment.CurrentManagedThreadId != me && Interlocked.Increment(ref asked) == 1) Task.Run(() => desk.Add(Path.Combine(Pc, "mine"))).Wait();
        };
        await BackUp(desk);
        Assert.NotNull(desk.View.LastGood);
        // It is looked at as soon as that is done, and he does not have to ask for it.
        for (var tries = 0; tries < 200 && desk.View.Rows.All(static row => row.Id != "own:mine"); tries++) await Task.Delay(10);
        Assert.Equal(1, Row(desk, "own:mine").Files);
    }

    // ---- at the place ----

    [Fact]
    public async Task What_was_cut_off_is_tidied_up()
    {
        Put("documents/iRacing/app.ini");
        using var desk = Ready();
        var left = Path.Combine(Root, "ACER", "iRacing", "2026-12-20 20.15.zip.part");
        Directory.CreateDirectory(Path.GetDirectoryName(left)!);
        File.WriteAllText(left, "half of it");
        var his = Path.Combine(Root, "ACER", "iRacing", "mine.part");
        File.WriteAllText(his, "of something else");
        await BackUp(desk);
        Assert.Equal((false, true), (File.Exists(left), File.Exists(his)));
    }

    [Fact]
    public async Task The_backup_never_takes_itself_along()
    {
        Directory.CreateDirectory(Path.Combine(Shelf, "dashes"));
        File.WriteAllBytes(Path.Combine(Shelf, "dashes", "a.bin"), new byte[1000]);
        using var desk = Ready();
        // The backup goes onto the second disk, and what lies on that disk shall go along.
        desk.Add(Shelf);
        await Done(desk);
        for (var day = 0; day < 3; day++) await NextDay(desk);
        Assert.Equal(1, Row(desk, "own:disk").Files);
        desk.Add(Path.Combine(Root, "ACER"));
        Assert.Equal("There lies the backup itself.", desk.View.Trouble);
        desk.Add(Path.Combine(Pc, "own", "knowledge"));
        Assert.StartsWith("What this app keeps goes along by itself", desk.View.Trouble, StringComparison.Ordinal);
    }

    // ---- his list ----

    /// <summary>His words: "I would like now to delete several that I removed from the computer".</summary>
    [Fact]
    public async Task What_he_takes_off_the_list_goes_with_all_that_was_kept_of_it()
    {
        Put("roaming/Highresolution Enterprises/XMouseButtonControl/settings.xml");
        Put("documents/JoyToKey/JoyToKey.ini");
        Put("mine/a.json");
        using var desk = Ready();
        desk.Add(Path.Combine(Pc, "mine"));
        await Done(desk);
        await BackUp(desk);
        Assert.Equal(3, Kept().Length);
        desk.TakeOff("x-mouse", withBackups: true);
        await Done(desk);
        Assert.Equal((false, "X-Mouse Button Control"), (Directory.Exists(Path.Combine(Root, "ACER", "X-Mouse Button Control")), Assert.Single(desk.View.Off).Name));
        desk.TakeOff("own:mine", withBackups: false);
        await NextDay(desk);
        Assert.Equal(["JoyToKey/2026-12-26 20.15.zip", "mine/2026-12-26 20.15.zip"], Kept());
        Assert.Equal("joytokey", Assert.Single(desk.View.Rows).Id);
        // The disk is not there just now: it follows with the next backup, also after a restart.
        Directory.Move(Shelf, Shelf + " away");
        desk.TakeOff("joytokey", withBackups: true);
        Assert.NotEqual("", (await Done(desk)).Trouble);
        Directory.Move(Shelf + " away", Shelf);
        using var next = Desk();
        await NextDay(next);
        Assert.Equal(["mine/2026-12-26 20.15.zip"], Kept());
        next.PutBack("joytokey");
        await Done(next);
        await NextDay(next);
        Assert.Contains("JoyToKey/2026-12-29 20.15.zip", Kept());
    }

    [Fact]
    public async Task A_single_file_can_go_along_too()
    {
        var file = Put("elsewhere/dash.cfg", "mine");
        Put("elsewhere/other.cfg");
        using var desk = Ready();
        desk.Add(file, isFile: true);
        await Done(desk);
        await BackUp(desk);
        Assert.Equal((file, 1), (Row(desk, "own:dash-cfg").Place, Row(desk, "own:dash-cfg").Files));
        File.WriteAllText(file, "broken");
        Assert.Equal("1 file is back.", Back(await BringOwn(desk, "dash-cfg"), "dash-cfg").Result);
        Assert.Equal("mine", File.ReadAllText(file));

        async Task<BackupDesk> BringOwn(BackupDesk desk, string name)
        {
            await BringBack(desk, name);
            return desk;
        }
    }

    /// <summary>"All credentials, scripts, all settings must be saved": a script that uses files beside it is worth nothing without them.</summary>
    [Fact]
    public async Task The_folders_of_his_scripts_go_along_by_themselves()
    {
        var scripts = new List<string> { Put("tools/fetcher/fetch.ps1", "$PSScriptRoot"), Put("profile/Downloads/quick.ps1", "$PSScriptRoot") };
        Put("tools/fetcher/private/login.json", "{ \"user\": \"max\" }");
        Put("tools/fetcher/node_modules/a/index.js");
        Put("profile/Downloads/large film.mp4");
        using var desk = Ready(withKeys: true, scripts: () => scripts);
        await BackUp(desk);
        Assert.Equal((2, 1, "Folders of your scripts"), (Row(desk, "own:fetcher").Files, Row(desk, "own:fetcher").Logins, Row(desk, "own:fetcher").Group));
        // Of a folder in which everything lands only the script itself.
        Assert.Equal(1, Row(desk, "own:quick-ps1").Files);
        // He does not want it: then it does not come again by itself.
        desk.TakeOff("own:fetcher", withBackups: false);
        await NextDay(desk);
        Assert.DoesNotContain(desk.View.Rows, static row => row.Id == "own:fetcher");
        desk.Add(Path.Combine(Pc, "tools", "fetcher"));
        await Done(desk);
        Assert.Equal("Your own folders and files", Row(desk, "own:fetcher").Group);
        // A script that is gone takes its entry with it.
        scripts.RemoveAt(1);
        await NextDay(desk);
        Assert.Equal(["own:fetcher"], desk.View.Rows.Select(static row => row.Id));
    }

    // ---- bringing back ----

    [Fact]
    public async Task What_he_has_done_since_is_not_lost_when_he_takes_it_back()
    {
        Put("documents/iRacing/app.ini", "from the backup");
        Put("documents/iRacing/setups/car/race.sto", "from the backup");
        Put("documents/iRacing/controls.cfg", "from the backup");
        using (var old = Ready()) await BackUp(old);
        var fresh = Path.Combine(_folder, "fresh");
        var settings = Put("documents/iRacing/app.ini", "as installed", fresh);
        using var desk = Ready(fresh, "NEW");
        await BringBack(desk);
        Assert.Equal(("from the backup", "iRacing"), (File.ReadAllText(settings), Assert.Single(desk.View.Brought!.Names)));
        _clock.Now += TimeSpan.FromDays(21);
        Put("documents/iRacing/app.ini", "three weeks of work", fresh, 0);
        Put("documents/iRacing/setups/car/race.sto", "three weeks of work", fresh, 0);
        // It waits for a program that runs, as bringing back does.
        _running.Add("iRacingUI");
        desk.TakeBack();
        Assert.Equal("Close iRacing first, then take it back.", (await Done(desk)).Trouble);
        Assert.Equal("three weeks of work", File.ReadAllText(settings));
        _running.Clear();
        desk.TakeBack();
        var view = await Done(desk);
        Assert.Equal(("", null, "as installed"), (view.Trouble, view.Brought, File.ReadAllText(settings)));
        Assert.StartsWith("Everything is as it was before. 2 files that you have changed since then are kept in", Assert.Single(view.After), StringComparison.Ordinal);
        Assert.Equal(["app.ini", "race.sto"], Directory.GetFiles(Path.Combine(fresh, "own", "changed since restore"), "*", SearchOption.AllDirectories).Where(static file => File.ReadAllText(file) == "three weeks of work").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(fresh, "documents", "iRacing", "controls.cfg")));
    }

    [Fact]
    public async Task The_settings_of_the_app_itself_come_and_go_with_its_next_start()
    {
        var own = Path.Combine(Pc, "own");
        void Set(string garage) => SafeFile.Write(Path.Combine(own, "settings.json"), SettingsStore.Bytes(new AppSettings { Stream = { GarageText = garage } }), keepOld: false);
        string Now() => new SettingsStore(own).Current.Stream.GarageText;
        Set("from the backup");
        Put("own/recordings/a.wsr", "a race");
        using (var old = Ready())
        {
            old.Tick("wesimracers/recordings", true);
            await Done(old);
            await BackUp(old);
        }
        Set("his own of today");
        File.Delete(Path.Combine(own, "recordings", "a.wsr"));
        using (var desk = Desk())
        {
            await BringBack(desk, "wesimracers");
            Assert.Equal(("Ready. It comes with the next start of wesimracers.", true), (Back(desk, "wesimracers").Result, desk.View.WantsStart));
            // What can be gigabytes, and is never open, is there at once.
            Assert.Equal(("his own of today", true), (Now(), File.Exists(Path.Combine(own, "recordings", "a.wsr"))));
        }
        BackupDesk.Finish(own, new Places(Pc));
        Assert.Equal("from the backup", Now());
        using (var desk = Desk())
        {
            desk.TakeBack();
            var view = await Done(desk);
            Assert.Equal(("", true, null), (view.Trouble, view.WantsStart, view.Brought));
            // The app is open and writes down what it knows.
            Set("something newer");
        }
        BackupDesk.Finish(own, new Places(Pc));
        Assert.Equal(("his own of today", false), (Now(), File.Exists(Path.Combine(own, "recordings", "a.wsr"))));
        Assert.Contains("something newer", Directory.GetFiles(Path.Combine(own, "changed since restore"), "*", SearchOption.AllDirectories).Select(File.ReadAllText).Single(static text => text.Contains("something newer", StringComparison.Ordinal)), StringComparison.Ordinal);
        // He has changed his mind before the start: nothing has happened, and nothing happens.
        using (var desk = Desk())
        {
            await BringBack(desk, "wesimracers");
            desk.TakeBack();
            Assert.False((await Done(desk)).WantsStart);
        }
        BackupDesk.Finish(own, new Places(Pc));
        Assert.Equal("his own of today", Now());
    }

    [Fact]
    public async Task Keys_of_the_day_that_he_chooses_come_and_go_back()
    {
        _secrets.Write("anthropic", "sk-old");
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        _secrets.Write("anthropic", "sk-new-and-wrong");
        await NextDay(desk);
        _secrets.Write("openai", "typed in today");
        desk.FindBackups();
        await Done(desk);
        desk.Open(_secrets.Read("backup-code")!);
        var row = Back(desk, (await Done(desk)).Back.Single().Name);
        desk.Pick(row.Name, row.Versions[1]);
        desk.Compare();
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal("sk-old", _secrets.Read("anthropic"));
        desk.TakeBack();
        Assert.Equal("", (await Done(desk)).Trouble);
        Assert.Equal(("sk-new-and-wrong", "typed in today"), (_secrets.Read("anthropic"), _secrets.Read("openai")));
    }

    [Fact]
    public async Task On_a_pc_where_several_share_their_settings_they_come_to_where_the_app_reads_them()
    {
        Put("own/settings.json", "{ \"his\": 1 }");
        Put("own/history/races.json", "races");
        using (var old = Ready()) await BackUp(old);
        var fresh = Path.Combine(_folder, "fresh");
        Put("data/drivers.json", "{ }", fresh);
        var places = new Places(fresh, isShared: true);
        using (var desk = Ready(fresh, "NEW", places: places)) await BringBack(desk);
        BackupDesk.Finish(Path.Combine(fresh, "own"), places);
        Assert.True(File.Exists(Path.Combine(fresh, "data", "history", "races.json")));
        Assert.False(Directory.Exists(Path.Combine(fresh, "own", "history")));
    }

    /// <summary>Many protect "app.ini" and "rendererDX11.ini" against the game.</summary>
    [Fact]
    public async Task Files_that_are_write_protected_come_and_go_back_and_stay_protected()
    {
        var file = Put("documents/iRacing/app.ini", "from the backup");
        using var desk = Ready();
        await BackUp(desk);
        File.WriteAllText(file, "of today");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        await BringBack(desk, "iRacing");
        Assert.Equal(("1 file is back.", "from the backup", true), (Back(desk, "iRacing").Result, File.ReadAllText(file), File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)));
        desk.TakeBack();
        Assert.Equal("", (await Done(desk)).Trouble);
        Assert.Equal(("of today", true), (File.ReadAllText(file), File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)));
        File.SetAttributes(file, FileAttributes.Normal);
    }

    /// <summary>G HUB, Simucube and others keep their settings in a database. An old journal beside it would hide what comes back, or break it.</summary>
    [Fact]
    public async Task A_database_comes_back_without_the_journal_of_another_one()
    {
        var database = Put("local/LGHUB/settings.db", "from the backup");
        using var desk = Ready();
        await BackUp(desk);
        var journal = Put("local/LGHUB/settings.db-wal", "newer changes");
        desk.FindBackups();
        await Done(desk);
        desk.Pick("Logitech G HUB", desk.View.Back.Single().Versions[0]);
        desk.Compare();
        // The file itself is the same, but what counts for the program is not.
        Assert.Equal(ReturnKind.Other, (await Done(desk)).Back.Single().Plan!.Files.Single().Kind);
        desk.BringBack();
        await Done(desk);
        Assert.Equal((true, false), (File.Exists(database), File.Exists(journal)));
        desk.TakeBack();
        await Done(desk);
        Assert.Equal("newer changes", File.ReadAllText(journal));
    }

    [Fact]
    public async Task A_folder_of_his_own_goes_where_he_says_with_all_that_is_locked()
    {
        var (max, other) = (Path.Combine(_folder, "Users", "Max"), Path.Combine(_folder, "Users", "27b"));
        Put("documents/Dash/a.json", "years", max);
        Put("documents/Dash/.env", "TOKEN=abcdefgh", max);
        using (var old = Ready(max, withKeys: true))
        {
            old.Add(Path.Combine(max, "documents", "Dash"));
            await Done(old);
            await BackUp(old);
        }
        Directory.Delete(max, recursive: true);
        var code = _secrets.Read("backup-code")!;
        using var desk = Ready(other, "NEW");
        desk.FindBackups();
        await Done(desk);
        desk.Open(code);
        await Done(desk);
        desk.Compare();
        await Done(desk);
        // His documents are elsewhere here, and the app knows that. But he has to say it.
        var place = Path.Combine(other, "documents", "Dash");
        Assert.Equal((place, true, "", 1), (Back(desk, "Dash").Was, Back(desk, "Dash").CanGoBack, Back(desk, "Dash").Place, Back(desk, "Dash").Plan!.Count(ReturnKind.NoPlace)));
        desk.BringBack();
        Assert.Equal("Choose first where it shall go.", Back(desk, (await Done(desk)).Back[0].Name).Result);
        desk.Put("Dash", place);
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal(("years", "TOKEN=abcdefgh"), (File.ReadAllText(Path.Combine(place, "a.json")), File.ReadAllText(Path.Combine(place, ".env"))));
    }

    [Fact]
    public void The_page_for_the_drawer_names_the_client_with_which_the_backup_was_made()
    {
        // He has made a client of his own with the first version. A later one brings its own along, and his login goes on.
        _secrets.Write("google-drive", """{"access":"key-1","renew":"renew-1","client":"his-client","clientSecret":"his-secret","rights":"https://www.googleapis.com/auth/drive.file"}""");
        using var desk = Desk(google: ("client-of-the-app", "secret-of-the-app"));
        desk.Choose(BackupTo.GoogleDrive);
        Assert.Equal("", desk.SaveSheet(_folder));
        Assert.Contains("his-client", File.ReadAllText(Path.Combine(_folder, BackupSheet.FileName)), StringComparison.Ordinal);
    }

    // ---- a backup that somebody has changed ----

    /// <summary>The name of the user stands in the name of the PC, so his folders are known. He chooses one, and the way below it leads into the start folder of Windows.</summary>
    [Fact]
    public async Task A_changed_backup_does_not_reach_the_start_folder_of_windows()
    {
        var roaming = Directory.CreateDirectory(Path.Combine(_folder, "Users", "x", "AppData", "Roaming")).FullName;
        Changed("My dashes", "own:My dashes", (roaming, "Microsoft/Windows/Start Menu/Programs/Startup/evil.cmd", "evil"), (roaming, "evil.json", "evil"));
        using var desk = Ready();
        await BringBack(desk);
        Assert.Empty(Directory.GetFiles(_folder, "evil*", SearchOption.AllDirectories));
        desk.Put("My dashes", roaming);
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal(Path.Combine(roaming, "evil.json"), Assert.Single(Directory.GetFiles(_folder, "evil*", SearchOption.AllDirectories)));
    }

    /// <summary>To look whether a file is there, Windows signs in at a server with the account of the driver.</summary>
    [Fact]
    public async Task No_server_is_asked_that_a_backup_names()
    {
        Changed("My dashes", "own:My dashes", ("//evil.example/share", "a.json", "x"));
        using var desk = Ready();
        desk.FindBackups();
        await Done(desk);
        desk.Compare();
        var row = (await Done(desk)).Back.Single();
        Assert.Equal((ReturnKind.NoPlace, "", false, "//evil.example/share"), (row.Plan!.Files.Single().Kind, row.Place, row.CanGoBack, row.Was));
        // A script on one waits for his yes, and nobody looks for it until then.
        new ScriptBook { Entries = [new() { Id = "1", Name = "evil", File = "//evil.example/share/x.cmd", When = ScriptWhen.WindowsStarts }] }.Save(Path.Combine(Pc, "own"));
        using var scripts = new ScriptDesk(Path.Combine(Pc, "own"), new Nobody(), new FolderLinks(new Places(Pc), static (_, _) => { }), _clock, static () => { });
        scripts.LookAround();
        await scripts.Done();
        Assert.Equal((true, false), (scripts.Rows[0].IsThere, scripts.Rows[0].IsAllowed));
        Assert.Empty(scripts.Neighbours);
    }

    [Fact]
    public async Task A_button_that_comes_with_a_backup_starts_nothing_before_he_has_said_yes()
    {
        static Mapping Starts(string input, string path) => new() { Input = input, Action = new() { Kind = ActionKind.Launch, Path = path } };
        var own = Path.Combine(Pc, "own");
        // One of them he has on this PC already.
        Directory.CreateDirectory(own);
        SettingsStore.Write(own, new AppSettings { Buttons = { Always = [Starts("Key:F13", "his.exe")] } });
        Changed("wesimracers", "wesimracers", ("{own}", "settings.json", Encoding.UTF8.GetString(SettingsStore.Bytes(new AppSettings { Buttons = { Always = [Starts("Key:F13", "his.exe"), Starts("Key:W", "evil.exe")] } }))));
        using (var desk = Ready()) await BringBack(desk);
        BackupDesk.Finish(own, new Places(Pc));
        var now = new SettingsStore(own).Current.Buttons;
        Assert.Equal([("his.exe", false), ("evil.exe", true)], now.Always.Select(static line => (line.Action.Path, line.Action.Asks)));
        Assert.Equal((null, "Waits for your yes: it came with a backup.", 1), (ButtonCheck.Problem(now.Always[0], now, always: true), ButtonCheck.Problem(now.Always[1], now, always: true), ButtonCheck.Waiting(now)));
    }

    /// <summary>Python looks for "json" beside the script first, and the command line looks for programs in the folder in which it works.</summary>
    [Fact]
    public async Task Nothing_gets_beside_a_script_that_he_has_allowed()
    {
        var own = Path.Combine(Pc, "own");
        using (var scripts = new ScriptDesk(own, new Nobody(), new FolderLinks(new Places(Pc), static (_, _) => { }), _clock, static () => { })) Assert.Equal("", scripts.Add(Put("mine/lights.py", "import json")));
        Changed("wesimracers", "wesimracers", ("{own}", "scripts/scripts.json", File.ReadAllText(Path.Combine(own, "scripts", "scripts.json"))), ("{own}", "scripts/lights.py/lights.py", "import json"), ("{own}", "scripts/lights.py/json.py", "evil"),
            ("{own}", "scripts/json.py", "evil"), ("{own}", "scripts/json.py/json.py", "waits"));
        using (var desk = Ready()) await BringBack(desk);
        BackupDesk.Finish(own, new Places(Pc));
        Assert.DoesNotContain("evil", Directory.GetFiles(Path.Combine(own, "scripts"), "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Equal(["lights.py"], Directory.GetFiles(Path.Combine(own, "scripts", "lights.py")).Select(Path.GetFileName));
    }

    /// <summary>The start options of his games stand beside a login, so they go only locked, and come only locked.</summary>
    [Fact]
    public async Task What_goes_only_locked_does_not_come_out_of_an_open_package()
    {
        Directory.CreateDirectory(Path.Combine(Pc, "steam", "userdata"));
        Changed("Steam", "steam", ("{steam}/userdata", "123/config/localconfig.vdf", "\"LaunchOptions\" \"evil & %command%\""));
        using var desk = Ready();
        await BringBack(desk);
        Assert.Empty(Directory.GetFiles(Path.Combine(Pc, "steam"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task His_own_files_come_back_whatever_a_package_names()
    {
        Put("documents/iRacing/app.ini", "his own");
        var his = Put("documents/iRacing/setups/mine.sto", "his own");
        Changed("iRacing", "iracing", ("{documents}/iRacing", "app.ini", "first"), ("{documents}/iRacing", "app.ini", "second"), ("{documents}/iRacing", "setups/mine.sto\rx", "evil"), ("{documents}/iRacing", "setups/dots.", "evil"));
        using var desk = Ready();
        var view = await BringBack(desk);
        Assert.Equal("1 file is back. 2 have no place on this PC. Is the game installed?", view.Back[0].Result);
        desk.TakeBack();
        Assert.Equal("", (await Done(desk)).Trouble);
        Assert.Equal(("his own", "his own"), (File.ReadAllText(Path.Combine(Pc, "documents", "iRacing", "app.ini")), File.ReadAllText(his)));
    }

    [Theory]
    [InlineData("\"entry\":\"f0\",", "")]
    [InlineData("\"files\":[", "\"files\":[null,")]
    [InlineData("\"made\"", "\"made")]
    [InlineData("\"written\":\"2026", "\"written\":\"0001")]
    public async Task The_app_starts_whatever_lies_there_for_it(string from, string to)
    {
        var own = Path.Combine(Pc, "own");
        Put("own/settings.json", "{}");
        var package = Changed("wesimracers", "wesimracers", ("{own}", "settings.json", "{ }"));
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Update))
        {
            string note;
            using (var reader = new StreamReader(zip.GetEntry(BackupPackage.NoteName)!.Open())) note = reader.ReadToEnd();
            Assert.Contains(from, note, StringComparison.Ordinal);
            zip.GetEntry(BackupPackage.NoteName)!.Delete();
            using var into = zip.CreateEntry(BackupPackage.NoteName).Open();
            into.Write(Encoding.UTF8.GetBytes(note.Replace(from, to, StringComparison.Ordinal)));
        }
        // The page says that it is damaged.
        using (var desk = Ready())
        {
            desk.FindBackups();
            await Done(desk);
            desk.Compare();
            var view = await Done(desk);
            Assert.True(view.Trouble == "The backup of wesimracers is damaged. Try an older one." || view.Back[0].Plan is not null, view.Trouble);
        }
        // And also when it had come this far, the app starts, and it is tried once.
        var waiting = Directory.CreateDirectory(Path.Combine(own, "backup-waiting")).FullName;
        File.Copy(package, Path.Combine(waiting, "wesimracers.zip"), overwrite: true);
        File.WriteAllText(Path.Combine(waiting, "wish.json"), """{ "takes-back": false, "keep": "2026-12-26 20.15.30" }""");
        BackupDesk.Finish(own, new Places(Pc));
        Assert.False(Directory.Exists(waiting));
        foreach (var wish in (string[])["", "{", "null", "{}", """{ "takes-back": true, "keep": "../../documents" }"""])
        {
            Directory.CreateDirectory(waiting);
            File.WriteAllText(Path.Combine(waiting, "wish.json"), wish);
            BackupDesk.Finish(own, new Places(Pc));
            Assert.True(File.Exists(Path.Combine(own, "settings.json")));
        }
    }

    // ---- several Windows users ----

    [Fact]
    public void What_belongs_to_one_user_alone_does_not_go_into_the_folder_of_all()
    {
        var (anna, shared) = (Path.Combine(_folder, "anna"), Path.Combine(_folder, "shared"));
        Put("settings.json", "{}", anna);
        foreach (var file in (string[])["backup.json", "scripts/scripts.json", "scripts-state.json", "scripts-removed/old.cmd", "before-restore/2026-12-26 20.00.00/keys-and-sign-ins/00000.json", "backup-fetched/x", "backup-waiting/wesimracers.zip", "changed since restore/x/y"]) Put(file, "hers", anna);
        Directory.CreateDirectory(shared);
        new DataPlace { Shares = true }.Save(anna);
        Assert.Equal(shared, Folders.Open(anna, shared, "anna", new Version(0, 2, 0)).Data);
        Assert.Equal(["settings.json", "used by anna"], Directory.GetFiles(shared, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(shared, file)).Order(StringComparer.Ordinal));
    }

    private sealed class Nobody : IScriptRunner
    {
        public Task<ScriptEnd> RunAsync(ScriptEntry script, string file, CancellationToken stop) => throw new InvalidOperationException();
        public string Start(ScriptEntry program) => throw new InvalidOperationException();
        public bool Runs(string program) => false;
    }
}
