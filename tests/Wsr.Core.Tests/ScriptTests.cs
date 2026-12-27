using Wsr.Core.Backup;
using Wsr.Core.Scripts;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His scripts run when he wants it, in his order, and never one that he has not seen.</summary>
public sealed class ScriptTests : WithFolder
{
    private readonly FakeRunner _runner = new();
    private readonly StandingClock _clock = new(new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero));

    private sealed class FakeRunner : IScriptRunner
    {
        public List<string> Ran { get; } = [];
        public HashSet<string> Running { get; } = [];
        public Func<ScriptEntry, CancellationToken, Task<ScriptEnd>> Then { get; set; } = static (_, _) => Task.FromResult(new ScriptEnd(0, "Done."));

        public async Task<ScriptEnd> RunAsync(ScriptEntry script, string file, CancellationToken stop)
        {
            lock (Ran) Ran.Add($"{Path.GetFileName(file)} {script.Arguments}".TrimEnd());
            return await Then(script, stop);
        }

        public string Start(ScriptEntry program)
        {
            lock (Ran) Ran.Add($"{Path.GetFileName(program.File)} {program.Arguments}".TrimEnd());
            return "";
        }

        public bool Runs(string program) => Running.Contains(program);
    }

    private sealed class Places(string root) : IBackupPlaces
    {
        public string? Of(string name) => name.StartsWith("steam", StringComparison.Ordinal) ? null : Path.Combine(root, name);
    }

    private string Own => Path.Combine(_folder, "own");
    private Places Here => new(Path.Combine(_folder, "pc"));

    private ScriptDesk Desk() => new(Own, _runner, new FolderLinks(Here, static (place, target) => Directory.CreateSymbolicLink(place, target)), _clock, static () => { });

    private string Put(string name, string text = "echo")
    {
        var file = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    /// <summary>One that reads a list beside it would find nothing in our folder.</summary>
    [Theory]
    [InlineData("sync.ps1", "$list = Join-Path $PSScriptRoot 'folders.json'")]
    [InlineData("clean.cmd", "@echo off\ncd /d %~dp0")]
    [InlineData("lights.py", "here = os.path.dirname(os.path.abspath(__file__))")]
    [InlineData("lamps.py", "import json\nfrom helper import color")]
    [InlineData("copy.cmd", "robocopy /job:folders.txt")]
    public async Task A_script_that_needs_its_neighbours_stays_beside_them(string name, string text)
    {
        using var desk = Desk();
        var file = Put(name, text);
        foreach (var beside in (string[])["helper.py", "folders.txt"]) Put(beside);
        Assert.Equal("", desk.Add(file));
        var row = Assert.Single(desk.Rows);
        Assert.Equal((file, true, false, true, true), (row.Entry.File, row.Entry.StaysThere, row.Entry.IsProgram, row.IsAllowed, row.IsThere));
        desk.Run(row.Entry.Id);
        await desk.Done();
        Assert.Equal([name], _runner.Ran);
        // It is asked about again when somebody has changed it, like all others.
        File.AppendAllText(file, "\n# more");
        await Look(desk);
        Assert.False(desk.Rows[0].IsAllowed);
        Assert.Equal([file], desk.Neighbours);
        // His own file is not ours to move.
        desk.Remove(row.Entry.Id);
        Assert.True(File.Exists(file));
        Assert.Empty(desk.Rows);
    }

    [Fact]
    public void A_whole_folder_comes_in_at_once_and_waits_for_his_word()
    {
        using var desk = Desk();
        foreach (var name in (string[])["his/b.ps1", "his/a.cmd", "his/c.py", "his/tool.exe", "his/notes.txt", "his/more/d.ps1"]) Put(name);
        Assert.Equal((3, ""), desk.AddFolder(Path.Combine(_folder, "his")));
        Assert.Equal(["a", "b", "c"], desk.Rows.Select(static row => row.Entry.Name));
        Assert.All(desk.Rows, static row => Assert.Equal((ScriptWhen.ByHand, true), (row.Entry.When, row.IsAllowed)));
        Assert.Equal((0, "There is no script in this folder."), desk.AddFolder(Path.Combine(_folder, "his", "more", "..", "..", "own")));
        Assert.Equal((0, "The folder cannot be read."), desk.AddFolder(Path.Combine(_folder, "gone")));
    }

    [Fact]
    public async Task At_its_moment_everything_runs_in_his_order()
    {
        using var desk = Desk();
        foreach (var name in (string[])["one.ps1", "two.cmd", "music.exe", "later.py"]) Assert.Equal("", desk.Add(Put(name)));
        Assert.Equal("This is no script and no program that Windows can start.", desk.Add(Put("notes.txt")));
        // His own file may go, the copy stays.
        File.Delete(Path.Combine(_folder, "one.ps1"));
        foreach (var row in desk.Rows)
        {
            row.Entry.When = row.Entry.Name == "later" ? ScriptWhen.GameEnds : ScriptWhen.WindowsStarts;
            if (row.Entry.Name == "two") row.Entry.Arguments = "-quiet";
            desk.Change(row.Entry);
        }
        desk.Arrange([desk.Rows[2].Entry.Id, desk.Rows[1].Entry.Id, desk.Rows[0].Entry.Id, desk.Rows[3].Entry.Id]);
        desk.Started("today 8 o'clock");
        await desk.Done();
        Assert.Equal(["music.exe", "two.cmd -quiet", "one.ps1"], _runner.Ran);
        Assert.All(desk.Rows.Take(3), static row => Assert.Equal((0, false), (row.State.Code, row.IsRunning)));
        Assert.Equal("Done.", desk.Rows[2].State.Said);

        // The app starts again after an update: that is no start of Windows. And everything is known.
        using var again = Desk();
        again.Started("today 8 o'clock");
        await again.Done();
        Assert.Equal(3, _runner.Ran.Count);
        again.Happened(ScriptWhen.GameEnds);
        await again.Done();
        Assert.Equal("later.py", _runner.Ran[^1]);
        // A program that is there already is not started a second time.
        _runner.Running.Add(Path.Combine(_folder, "music.exe"));
        again.Started("tomorrow 9 o'clock");
        await again.Done();
        Assert.Equal((6, "It was running already."), (_runner.Ran.Count, again.Rows[0].State.Said));
    }

    /// <summary>"Beside delete, you can also add pause": it stays on the list, and nothing but his own click runs it.</summary>
    [Fact]
    public async Task A_paused_one_stays_on_the_list_and_does_not_start()
    {
        using var desk = Desk();
        foreach (var name in (string[])["one.ps1", "two.cmd"])
        {
            Assert.Equal("", desk.Add(Put(name)));
            var entry = desk.Rows[^1].Entry;
            entry.When = ScriptWhen.GameStarts;
            desk.Change(entry);
        }
        var id = desk.Rows[0].Entry.Id;
        desk.Pause(id, on: true);
        Assert.Equal(["two"], desk.NamesFor(ScriptWhen.GameStarts));
        desk.Happened(ScriptWhen.GameStarts);
        // The button on the wheel is still that of this script, so nobody says that there is none.
        Assert.True(desk.Press(id));
        await desk.Done();
        Assert.Equal(["two.cmd"], _runner.Ran);
        desk.Run(id);
        await desk.Done();
        Assert.Equal("one.ps1", _runner.Ran[^1]);

        // It is still paused after the next start of the app, and goes on as before when he wants it.
        using var again = Desk();
        Assert.True(again.Rows[0].Entry.Paused);
        again.Pause(id, on: false);
        again.Happened(ScriptWhen.GameStarts);
        await again.Done();
        Assert.Equal(["one.ps1", "two.cmd"], _runner.Ran.TakeLast(2));
    }

    /// <summary>"Once a week starting from Monday, once it is done, next week. If I do not log in on Monday it is the next day, the important part is only once."</summary>
    [Fact]
    public async Task Once_a_week_is_once_a_week_from_the_first_day_on_that_he_is_there()
    {
        var desk = Desk();
        desk.Add(Put("fetch.ps1"));
        var entry = desk.Rows[0].Entry;
        entry.When = ScriptWhen.OnceAWeek;
        desk.Change(entry);
        // It is Saturday, so the first turn is on Monday.
        Assert.Equal((DayOfWeek.Monday, new DateOnly(2026, 12, 28)), (entry.Day, desk.Rows[0].Next));
        await Quiet(26, 0);
        await Quiet(27, 0);
        await Quiet(28, 1);
        Assert.Equal(new DateOnly(2027, 1, 4), desk.Rows[0].Next);
        for (var day = 29; day <= 34; day++) await Quiet(day, 1);
        // He is away on Monday and on Tuesday, and the app has been closed meanwhile.
        desk.Dispose();
        desk = Desk();
        await Quiet(37, 2);
        for (var day = 38; day <= 41; day++) await Quiet(day, 2);
        // The next week, and on that Monday something goes wrong: again on the next days, but not on every day of the week.
        _runner.Then = static (_, _) => Task.FromResult(new ScriptEnd(1, "No connection."));
        await Quiet(42, 3);
        Assert.Equal(new DateOnly(2027, 1, 12), desk.Rows[0].Next);
        await Quiet(43, 4);
        await Quiet(44, 5);
        for (var day = 45; day <= 48; day++) await Quiet(day, 5);
        Assert.Equal(new DateOnly(2027, 1, 18), desk.Rows[0].Next);
        // On the Sunday he runs it himself, and that week is done. The next one is not.
        _runner.Then = static (_, _) => Task.FromResult(new ScriptEnd(0, "Done."));
        desk.Run(entry.Id);
        await desk.Done();
        Assert.Equal(6, _runner.Ran.Count);
        await Quiet(48, 6);
        await Quiet(49, 7);
        // By his own hand on a Thursday before its turn: not once more on the Friday.
        entry = desk.Rows[0].Entry;
        entry.Day = DayOfWeek.Friday;
        desk.Change(entry);
        Assert.Equal(new DateOnly(2027, 1, 22), desk.Rows[0].Next);
        await Quiet(52, 7);
        desk.Run(entry.Id);
        await desk.Done();
        await Quiet(53, 9);
        await Quiet(54, 9);
        desk.Dispose();

        async Task Quiet(int december, int ran)
        {
            _clock.Now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddDays(december - 1);
            for (var more = 0; more < 3; more++)
            {
                desk.Quiet();
                await desk.Done();
            }
            Assert.True(ran == _runner.Ran.Count, $"{december} December: {_runner.Ran.Count}");
        }
    }

    /// <summary>The PC goes off in the middle of it, or he has stopped it: that was its turn for this day.</summary>
    [Fact]
    public async Task One_that_was_cut_short_has_its_next_turn_on_the_next_day()
    {
        var entry = default(ScriptEntry)!;
        using (var desk = Desk())
        {
            desk.Add(Put("fetch.ps1"));
            entry = desk.Rows[0].Entry;
            (entry.When, entry.Day) = (ScriptWhen.OnceAWeek, DayOfWeek.Saturday);
            desk.Change(entry);
            Assert.Equal(new DateOnly(2026, 12, 26), desk.Rows[0].Next);
            _runner.Then = static async (_, stop) =>
            {
                await Task.Delay(Timeout.Infinite, stop);
                return new ScriptEnd(0, "");
            };
            desk.Quiet();
            Assert.True(SpinWait.SpinUntil(() => desk.Rows[0].IsRunning && _runner.Ran.Count == 1, 5000));
        }
        using var again = Desk();
        _runner.Then = static (_, _) => Task.FromResult(new ScriptEnd(0, "Done."));
        again.Quiet();
        await again.Done();
        Assert.Equal((1, new DateOnly(2026, 12, 27)), (_runner.Ran.Count, again.Rows[0].Next));
        _clock.Now += TimeSpan.FromDays(1);
        again.Quiet();
        await again.Done();
        Assert.Equal((2, new DateOnly(2027, 1, 2)), (_runner.Ran.Count, again.Rows[0].Next));
    }

    /// <summary>A file in a folder is quickly exchanged, and a backup lies on somebody else's server.</summary>
    [Fact]
    public async Task What_he_has_not_seen_does_not_run()
    {
        using (var desk = Desk())
        {
            desk.Add(Put("clean.ps1", "his own"));
            var entry = desk.Rows[0].Entry;
            entry.When = ScriptWhen.OnceADay;
            desk.Change(entry);
            desk.Quiet();
            await desk.Done();
            Assert.Single(_runner.Ran);
            // Once a day is once a day.
            desk.Quiet();
            await desk.Done();
            Assert.Single(_runner.Ran);
            File.WriteAllText(Path.Combine(Own, "scripts", "clean.ps1", "clean.ps1"), "something else");
            _clock.Now += TimeSpan.FromDays(1);
            desk.Quiet();
            desk.Run(entry.Id);
            await desk.Done();
            Assert.Single(_runner.Ran);
            Assert.False(desk.Rows[0].IsAllowed);
            // Another name or other words are no yes to it.
            entry.Name = "Clean up";
            desk.Change(entry);
            Assert.False(desk.Rows[0].IsAllowed);
            desk.Allow(entry.Id);
            await desk.Done();
            desk.Run(entry.Id);
            await desk.Done();
            Assert.Equal(2, _runner.Ran.Count);
        }
        // On the next PC, out of the backup: the scripts and the list are there, what he has allowed is not.
        foreach (var file in Directory.GetFiles(Own, "scripts-state*")) File.Delete(file);
        using var fresh = Desk();
        fresh.Quiet();
        fresh.Run(fresh.Rows[0].Entry.Id);
        await fresh.Done();
        Assert.Equal((2, "Clean up", false), (_runner.Ran.Count, fresh.Rows[0].Entry.Name, fresh.Rows[0].IsAllowed));
        Assert.Contains("scripts/", BackupList.Known.Programs.First(static program => program.Id == "wesimracers").Folders[0].Take);
        Assert.DoesNotContain(BackupList.Known.Programs.First(static program => program.Id == "wesimracers").Folders[0].Take, static take => take.StartsWith("scripts-state", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_that_fails_or_hangs_says_why_and_the_next_one_runs_all_the_same()
    {
        _runner.Then = static async (script, stop) =>
        {
            if (script.Name == "hangs") await Task.Delay(Timeout.Infinite, stop);
            return script.Name == "bad" ? throw new InvalidOperationException() : new ScriptEnd(script.Name == "wrong" ? 3 : 0, new string('x', 5000) + "end");
        };
        using var desk = Desk();
        foreach (var name in (string[])["bad.ps1", "wrong.ps1", "hangs.ps1", "good.ps1"])
        {
            desk.Add(Put(name));
            var entry = desk.Rows[^1].Entry;
            entry.When = ScriptWhen.GameStarts;
            desk.Change(entry);
        }
        desk.Happened(ScriptWhen.GameStarts);
        for (var tries = 0; tries < 200 && !desk.Rows[2].IsRunning; tries++) await Task.Delay(10);
        desk.Stop(desk.Rows[2].Entry.Id);
        await desk.Done();
        Assert.Equal(["It could not be started. The log says why.", "It was stopped."], [desk.Rows[0].State.Said, desk.Rows[2].State.Said]);
        Assert.Equal((3, 0), (desk.Rows[1].State.Code, desk.Rows[3].State.Code));
        Assert.True(desk.Rows[1].State.Said is { Length: 1500 } said && said.EndsWith("end", StringComparison.Ordinal));
        // Taken off the list, its file is still somewhere, and one click brings it back.
        desk.Remove(desk.Rows[0].Entry.Id);
        Assert.Equal(3, desk.Rows.Count);
        Assert.EndsWith("bad.ps1", Assert.Single(Directory.GetFiles(Path.Combine(Own, "scripts-removed"))), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Own, "scripts", "bad.ps1")));
        desk.PutBack();
        Assert.Equal(("bad", ScriptWhen.GameStarts, true, true), (desk.Rows[0].Entry.Name, desk.Rows[0].Entry.When, desk.Rows[0].IsAllowed, desk.Rows[0].IsThere));
        desk.PutBack();
        Assert.Equal(4, desk.Rows.Count);
    }

    private static Task Look(ScriptDesk desk)
    {
        desk.LookAround();
        return desk.Done();
    }

    /// <summary>One takes its ten minutes, and the next ones wait. What counts then is what is there then.</summary>
    [Fact]
    public async Task What_has_changed_while_it_waits_for_its_turn_does_not_run()
    {
        var (began, goesOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        _runner.Then = async (script, _) =>
        {
            if (script.Name != "one") return new ScriptEnd(0, "");
            began.TrySetResult();
            await goesOn.Task;
            return new ScriptEnd(0, "");
        };
        using var desk = Desk();
        foreach (var name in (string[])["one.cmd", "two.cmd", "tool.exe", "four.cmd"])
        {
            Assert.Equal("", desk.Add(Put(name)));
            var entry = desk.Rows[^1].Entry;
            entry.When = ScriptWhen.GameStarts;
            desk.Change(entry);
        }
        desk.Happened(ScriptWhen.GameStarts);
        await began.Task;
        File.WriteAllText(desk.Rows[1].Place, "something else");
        desk.Remove(desk.Rows[2].Entry.Id);
        goesOn.SetResult();
        await desk.Done();
        Assert.Equal(["one.cmd", "four.cmd"], _runner.Ran);
        Assert.False(desk.Rows[1].IsAllowed);
    }

    /// <summary>He has allowed it for his own hand. A changed backup says: with every start of a game.</summary>
    [Fact]
    public async Task Another_moment_needs_a_new_yes_when_it_is_not_his_own()
    {
        using (var desk = Desk())
        {
            Assert.Equal("", desk.Add(Put("shut-down.cmd", "shutdown /s /t 0")));
            var entry = desk.Rows[0].Entry;
            entry.When = ScriptWhen.GameEnds;
            desk.Change(entry);
            Assert.True(desk.Rows[0].IsAllowed);
        }
        var list = Path.Combine(Own, "scripts", "scripts.json");
        File.WriteAllText(list, File.ReadAllText(list).Replace("GameEnds", "GameStarts", StringComparison.Ordinal));
        using var next = Desk();
        next.Happened(ScriptWhen.GameStarts);
        await next.Done();
        Assert.Empty(_runner.Ran);
        Assert.False(next.Rows[0].IsAllowed);
    }

    /// <summary>The page and the state of the app ask for the list every second, and a script can lie on a server that is switched off.</summary>
    [Fact]
    public async Task Nobody_waits_for_a_file_when_the_list_is_shown()
    {
        var file = Put("far.ps1", "$PSScriptRoot");
        using (var desk = Desk()) desk.Add(file);
        File.Delete(file);
        using var next = Desk();
        // Before anybody has looked, his word of last time counts for the list. Nothing starts on that.
        Assert.Equal((true, true), (next.Rows[0].IsThere, next.Rows[0].IsAllowed));
        next.Run(next.Rows[0].Entry.Id);
        await next.Done();
        Assert.Equal((false, "far.ps1 is not there any more."), (next.Rows[0].IsThere, next.Rows[0].State.Said));
        Assert.Empty(_runner.Ran);
    }

    /// <summary>What is missing in a file counts for nothing, and the rest of the list stays.</summary>
    [Theory]
    [InlineData("""{ "entries": [ null, { "id": "1", "name": "x", "file": null }, { "id": "2", "name": "fine", "file": "fine.cmd" } ], "links": [ null, { "at": null, "target": "x" } ] }""", 1)]
    [InlineData("""{ "entries": null, "links": null }""", 0)]
    public async Task A_list_with_holes_in_it_is_read_as_far_as_it_goes(string list, int count)
    {
        Put("own/scripts/scripts.json", list);
        using var desk = Desk();
        desk.LookAtLinks();
        await Look(desk);
        Assert.Equal((count, 0, 0), (desk.Rows.Count, desk.Neighbours.Count, desk.Links.Count));
    }

    // ---- links ----

    /// <summary>His own sync had stopped for three weeks because a link led to a drive that he had cleared, and nothing said so.</summary>
    [Fact]
    public async Task A_link_that_leads_to_nowhere_is_told_and_can_be_made_again()
    {
        var disk = Path.Combine(_folder, "disk");
        foreach (var name in (string[])["paint", "telemetry"])
        {
            Directory.CreateDirectory(Path.Combine(disk, name));
            Directory.CreateDirectory(Path.Combine(_folder, "pc", "documents", "iRacing"));
            Directory.CreateSymbolicLink(Path.Combine(_folder, "pc", "documents", "iRacing", name), Path.Combine(disk, name));
        }
        using var desk = Desk();
        desk.LookAtLinks();
        await desk.Done();
        Assert.Equal([("{documents}/iRacing/paint", LinkHealth.Good), ("{documents}/iRacing/telemetry", LinkHealth.Good)], desk.Links.Select(static row => (row.Link.At, row.Health)));
        Directory.Delete(Path.Combine(disk, "paint"));
        Directory.Delete(Path.Combine(_folder, "pc", "documents", "iRacing", "telemetry"));
        desk.LookAtLinks();
        await desk.Done();
        Assert.Equal([LinkHealth.Broken, LinkHealth.Missing], desk.Links.Select(static row => row.Health));
        foreach (var row in desk.Links) Assert.Equal("", desk.Make(row.Link));
        await desk.Done();
        Assert.All(desk.Links, static row => Assert.Equal(LinkHealth.Good, row.Health));
        File.WriteAllText(Path.Combine(_folder, "pc", "documents", "iRacing", "paint", "car.tga"), "x");
        Assert.True(File.Exists(Path.Combine(disk, "paint", "car.tga")));

        // On another PC the user is called otherwise, and there is a folder with files in the place of one link.
        Directory.Delete(Path.Combine(_folder, "pc"), recursive: true);
        Directory.CreateDirectory(Path.Combine(_folder, "pc", "documents", "iRacing", "paint"));
        File.WriteAllText(Path.Combine(_folder, "pc", "documents", "iRacing", "paint", "new.tga"), "x");
        desk.LookAtLinks();
        await desk.Done();
        Assert.Equal([LinkHealth.Covered, LinkHealth.Missing], desk.Links.Select(static row => row.Health));
        Assert.StartsWith("There is a folder with files at", desk.Make(desk.Links[0].Link), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_folder, "pc", "documents", "iRacing", "paint", "new.tga")));
        Assert.Equal("", desk.Make(desk.Links[1].Link));
        // What was in the folder it leads to is still there.
        Assert.True(File.Exists(Path.Combine(disk, "paint", "car.tga")));
        desk.Forget(desk.Links[0].Link);
        Assert.Single(desk.Links);
    }

    /// <summary>It stands on his disk as before, so every look finds it again.</summary>
    [Fact]
    public async Task A_link_that_he_has_taken_off_the_list_stays_off_until_he_wants_it_back()
    {
        var (place, target) = (Path.Combine(_folder, "pc", "documents", "iRacing", "paint"), Path.Combine(_folder, "disk", "paint"));
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        Directory.CreateSymbolicLink(place, target);
        using (var desk = Desk())
        {
            desk.LookAtLinks();
            await desk.Done();
            desk.Forget(Assert.Single(desk.Links).Link);
            desk.LookAtLinks();
            await desk.Done();
            Assert.Empty(desk.Links);
        }
        using var next = Desk();
        next.LookAtLinks();
        await next.Done();
        Assert.Empty(next.Links);
        Assert.Equal(target, new DirectoryInfo(place).LinkTarget);
        next.PutBack(new FolderLink("{documents}/iRacing/paint", target));
        await next.Done();
        Assert.Equal(LinkHealth.Good, Assert.Single(next.Links).Health);
        Assert.Empty(ScriptBook.Load(Own).Unwanted);
    }

    [Fact]
    public async Task A_link_of_his_own_is_made_and_remembered()
    {
        var (place, target) = (Path.Combine(_folder, "pc", "documents", "iRacing", "replay"), Path.Combine(_folder, "large", "replay"));
        using var desk = Desk();
        Assert.Equal("", desk.AddLink(place, target));
        await desk.Done();
        Assert.Equal(("{documents}/iRacing/replay", LinkHealth.Good), (desk.Links[0].Link.At, desk.Links[0].Health));
        // The new place is on his server, and Windows cannot make such a link: the one that works stays.
        using (var other = new ScriptDesk(Own, _runner, new FolderLinks(Here, static (_, _) => throw new IOException("Such a link cannot lead to a folder in the network.")), _clock, static () => { }))
            Assert.StartsWith("Windows did not allow it", other.AddLink(place, Path.Combine(_folder, "server")), StringComparison.Ordinal);
        Assert.Equal(target, new DirectoryInfo(place).LinkTarget);
        // It was made and cannot take the place of the old one, because a window is open there: nothing of it stays behind.
        using (var third = new ScriptDesk(Own, _runner, new FolderLinks(Here, static (fresh, to) =>
        {
            Directory.CreateSymbolicLink(fresh, to);
            throw new IOException("Another program holds it.");
        }), _clock, static () => { }))
            Assert.StartsWith("Windows did not allow it", third.AddLink(place, Path.Combine(_folder, "third")), StringComparison.Ordinal);
        Assert.Equal(["replay"], Directory.GetFileSystemEntries(Path.GetDirectoryName(place)!).Select(Path.GetFileName));
        Assert.Equal(target, new DirectoryInfo(place).LinkTarget);
        // One that would lead into itself, and Windows walks in a circle.
        Assert.Equal("The folder it leads to lies in the link itself.", desk.AddLink(Path.Combine(_folder, "a"), Path.Combine(_folder, "a", "b")));
        Assert.Single(ScriptBook.Load(Own).Links);
    }
}
