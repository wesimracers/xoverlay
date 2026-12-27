using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>His scripts on a real Windows: they run, say what came of them, and can be stopped with all that they have started.</summary>
public sealed class ScriptWindowsTests : WithFolder
{
    private readonly ScriptProgram _runner = new();

    private string Put(string name, string text)
    {
        var file = Path.Combine(_folder, name);
        // As the editor of Windows writes it: else PowerShell reads "café" as something else.
        File.WriteAllText(file, text, new System.Text.UTF8Encoding(name.EndsWith(".ps1", StringComparison.Ordinal)));
        return file;
    }

    private Task<ScriptEnd> Run(string file, string arguments = "", CancellationToken stop = default) => _runner.RunAsync(new ScriptEntry { Name = "one", File = Path.GetFileName(file), Arguments = arguments }, file, stop);

    [Fact]
    public async Task Every_kind_of_script_runs_with_its_words_and_says_what_came_of_it()
    {
        var end = await Run(Put("a b.ps1", "param([string]$what)\nWrite-Output \"$what café\"\nWrite-Error 'broken'\nexit 3"), "-what \"two words\"");
        Assert.Equal(3, end.Code);
        Assert.Contains("two words café", end.Said, StringComparison.Ordinal);
        Assert.Contains("broken", end.Said, StringComparison.Ordinal);
        end = await Run(Put("c d.cmd", "@echo off\r\necho got %~1 and %~2\r\nexit /b 4\r\n"), "\"two words\" more");
        Assert.Equal((4, "got two words and more"), (end.Code, end.Said));
        end = await Run(Put("e.vbs", "WScript.Echo \"hello \" & WScript.Arguments(0)\r\nWScript.Quit 5"), "you");
        Assert.Equal((5, "hello you"), (end.Code, end.Said));
        // A question that nobody can see gets no answer, and does not wait for one.
        end = await Run(Put("asks.cmd", "@echo off\r\nset /p name=Your name? \r\necho done\r\n"));
        Assert.EndsWith("done", end.Said, StringComparison.Ordinal);
        // Only the end of a long story.
        end = await Run(Put("long.ps1", "1..20000 | ForEach-Object { \"line $_\" }"));
        Assert.True(end.Said.Length < 20_000 && end.Said.EndsWith("line 20000", StringComparison.Ordinal), end.Said[^50..]);
    }

    [Fact]
    public async Task What_is_stopped_ends_with_all_that_it_has_started()
    {
        var file = Put("starts.ps1", "$p = Start-Process powershell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep 300' -PassThru -WindowStyle Hidden\nSet-Content -Path \"$PSScriptRoot\\id.txt\" -Value $p.Id\nStart-Sleep 300");
        using var stop = new CancellationTokenSource();
        var run = Run(file, stop: stop.Token);
        var note = Path.Combine(_folder, "id.txt");
        for (var tries = 0; tries < 300 && !(File.Exists(note) && new FileInfo(note).Length > 0); tries++) await Task.Delay(100);
        var id = int.Parse(await File.ReadAllTextAsync(note));
        using var child = Process.GetProcessById(id);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(child.WaitForExit(5000));
    }

    /// <summary>Windows deletes no folder in which a program works. The bin on a script that runs just now takes it off the list all the same, and brings it back.</summary>
    [Fact]
    public async Task The_bin_takes_a_script_that_still_runs()
    {
        using var desk = new ScriptDesk(Path.Combine(_folder, "own"), _runner, new FolderLinks(new BackupPlaces(new UserFolders(_folder), new Folders(_folder, _folder), _folder), Junction.Make), TimeProvider.System, static () => { });
        Assert.Equal("", desk.Add(Put("waits.cmd", "@echo off\r\necho x > ready.txt\r\nping -n 60 127.0.0.1 > nul\r\n")));
        var home = Path.Combine(desk.Folder, "waits.cmd");
        desk.Run(desk.Rows[0].Entry.Id);
        for (var tries = 0; tries < 300 && !File.Exists(Path.Combine(home, "ready.txt")); tries++) await Task.Delay(50);
        File.Delete(Path.Combine(home, "ready.txt"));
        desk.Remove(desk.Rows[0].Entry.Id);
        Assert.Empty(desk.Rows);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "own", "scripts-removed")));
        await desk.Done();
        desk.PutBack();
        await desk.Done();
        Assert.Equal((true, true), (desk.Rows[0].IsThere, desk.Rows[0].IsAllowed));
    }

    /// <summary>"Start my programs" is what many scripts are for: they end, and what they have started stays.</summary>
    [Fact]
    public async Task What_a_script_has_started_goes_on_when_it_ends()
    {
        var file = Put("starts.ps1", "$p = Start-Process powershell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep 60' -PassThru -WindowStyle Hidden\nWrite-Output $p.Id");
        var end = await Run(file);
        using var child = Process.GetProcessById(int.Parse(end.Said.Trim()));
        Assert.False(child.WaitForExit(1500));
        child.Kill();
    }

    [Fact]
    public void A_program_that_runs_in_his_session_is_found_and_one_that_is_gone_says_so()
    {
        using var me = Process.GetCurrentProcess();
        Assert.True(_runner.Runs($@"C:\somewhere\{me.ProcessName}.exe"));
        Assert.False(_runner.Runs(@"C:\somewhere\nobody has this.exe"));
        Assert.Equal("gone.exe is not there any more.", _runner.Start(new ScriptEntry { File = Path.Combine(_folder, "gone.exe") }));
    }

    [Fact]
    public void A_link_needs_no_administrator_and_goes_without_what_it_leads_to()
    {
        var (place, target) = (Path.Combine(_folder, "Documents", "iRacing", "paint"), Path.Combine(_folder, "disk ü", "paint"));
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        Junction.Make(place, target);
        Assert.Equal(target, new DirectoryInfo(place).LinkTarget);
        File.WriteAllText(Path.Combine(place, "car.tga"), "x");
        Assert.True(File.Exists(Path.Combine(target, "car.tga")));
        var links = new FolderLinks(new BackupPlaces(new UserFolders(_folder), new Folders(_folder, _folder), _folder), Junction.Make);
        // His whole profile is the folder of the test.
        Assert.Equal(new FolderLink("{documents}/iRacing/paint", "{profile}/disk ü/paint"), Assert.Single(links.Find()));
        Assert.Equal(LinkHealth.Good, links.Check(links.Find()[0]).Health);
        Directory.Delete(place);
        Assert.True(File.Exists(Path.Combine(target, "car.tga")));
        Assert.Equal("", links.Make(new FolderLink("{documents}/iRacing/paint", target.Replace('\\', '/'))));
        Assert.True(File.Exists(Path.Combine(place, "car.tga")));
        // A share in the network cannot be the end of such a link. Nothing stays behind.
        Assert.Throws<IOException>(() => Junction.Make(Path.Combine(_folder, "net"), @"\\server\share"));
        Assert.False(Directory.Exists(Path.Combine(_folder, "net")));
    }

    [Fact]
    public async Task Games_that_come_and_go_start_what_belongs_to_them()
    {
        var plays = false;
        var desk = new ScriptDesk(Path.Combine(_folder, "own"), _runner, new FolderLinks(new BackupPlaces(new UserFolders(_folder), new Folders(_folder, _folder), _folder), Junction.Make), TimeProvider.System, static () => { });
        using var service = new ScriptService(desk, () => plays) { Steady = 100, Quiet = int.MaxValue };
        Assert.Equal("", service.State.Text);
        foreach (var (name, when) in ((string, ScriptWhen)[])[("windows", ScriptWhen.WindowsStarts), ("start", ScriptWhen.GameStarts), ("end", ScriptWhen.GameEnds), ("day", ScriptWhen.OnceADay), ("hand", ScriptWhen.ByHand)])
        {
            Assert.Equal("", desk.Add(Put($"{name}.cmd", $"@echo {name}>> \"{_folder}\\ran.txt\"")));
            var entry = desk.Rows[^1].Entry;
            entry.When = when;
            desk.Change(entry);
        }
        Assert.NotEqual("", Visit.Began());
        Assert.Equal(Visit.Began(), Visit.Began());
        service.Check();
        await Reaches("windows");
        plays = true;
        await Reaches("windows start");
        plays = false;
        await Reaches("windows start end");
        service.Quiet = 300;
        await Reaches("windows start end day");
        Assert.True(service.Handle(new AppCommand(CommandKind.RunScript, desk.Rows[^1].Entry.Id)));
        await Reaches("windows start end day hand");
        Assert.False(service.Handle(new AppCommand(CommandKind.RunScript, "nobody")));
        // The last one has written its line, but it may still be on its way out.
        await desk.Done();
        Assert.Equal((Health.Good, "5 scripts"), (service.State.Health, service.State.Text));

        async Task Reaches(string words)
        {
            for (var tries = 0; tries < 200 && Ran() != words; tries++)
            {
                await Task.Delay(50);
                service.Check();
            }
            Assert.Equal(words, Ran());
        }

        string Ran() => File.Exists(Path.Combine(_folder, "ran.txt")) ? string.Join(' ', ReadPatiently()) : "";

        // The script may just be writing.
        string[] ReadPatiently()
        {
            string[] lines = [];
            SafeFile.Patiently(() => lines = File.ReadAllLines(Path.Combine(_folder, "ran.txt")));
            return lines;
        }
    }
}
