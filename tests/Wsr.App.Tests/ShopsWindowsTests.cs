using System.Diagnostics;
using System.Text;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>Add-ons as real programs, and the app itself with the downloads of an invented Windows user.</summary>
[Collection(Alone.Name)]
public sealed class ShopsWindowsTests : IDisposable
{
    private const string Id = "invented", Password = "pässwörd € \"1\"";
    private const string Begin = "$ErrorActionPreference = 'Stop'\n[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)\n$job = [Console]::In.ReadToEnd() | ConvertFrom-Json\n";
    private readonly ShopStage _stage = new() { Runner = new AddOnProgram() };

    public void Dispose() => _stage.Dispose();

    private AddOnView One => Assert.Single(_stage.View.AddOns);

    /// <summary>He has it in its folder, has allowed it and given his login, and no game runs.</summary>
    private ShopStage Ready(string program, string start = "fetch.ps1")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Desk.AddOnFolder, Id)).FullName;
        File.WriteAllText(Path.Combine(folder, "shop.json"), $$"""{ "interface": 1, "name": "Invented", "address": "https://example.com", "start": "{{start}}", "login": true, "minutes": 1 }""");
        File.WriteAllText(Path.Combine(folder, start), program, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        _stage.Desk.Look();
        _stage.Desk.Allow(Id, One.AddOn.Print);
        _stage.Desk.KeepLogin(Id, "driver", Password);
        return _stage.Pass(1);
    }

    private void Fetch()
    {
        _stage.Desk.Fetch(Id);
        Until(() => !One.IsRunning);
    }

    private static void Until(Func<bool> isSo, double seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!isSo() && clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(20);
        Assert.True(isSo(), $"Not within {seconds} seconds.");
    }

    private static bool Runs(int process)
    {
        try
        {
            using var found = Process.GetProcessById(process);
            return !found.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [Fact]
    public void The_example_in_this_project_works()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "wesimracers.slnx"))) root = root.Parent;
        var mine = Directory.CreateDirectory(Path.Combine(_stage.Root, "my setups")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Desk.AddOnFolder, "shop-example")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(root.FullName, "samples", "shop-example")))
            File.WriteAllText(Path.Combine(folder, Path.GetFileName(file)), File.ReadAllText(file).Replace(@"'C:\my-setups'", $"'{mine}'", StringComparison.Ordinal));
        _stage.Desk.Look();
        _stage.Desk.Allow("shop-example", One.AddOn.Print);
        _stage.Pass(1).Desk.Fetch("shop-example");
        Until(() => !One.IsRunning);
        Assert.Equal("It found nothing for this week.", One.Result);
        // One name in two folders, and one that is too old.
        foreach (var (car, seed) in new[] { ("bmwm4gt3", 1), ("ferrari296gt3", 2) })
        {
            Directory.CreateDirectory(Path.Combine(mine, car));
            File.WriteAllBytes(Path.Combine(mine, car, "Monza R1.sto"), ShopStage.Sto(seed));
        }
        File.WriteAllBytes(Path.Combine(mine, "VRS_296GT3_Spa_R1.sto"), ShopStage.Sto(3));
        File.SetLastWriteTimeUtc(Path.Combine(mine, "VRS_296GT3_Spa_R1.sto"), new DateTime(2026, 11, 1));
        _stage.Desk.Fetch("shop-example");
        Until(() => !One.IsRunning);
        Assert.Equal(("2 new in place.", true), (One.Result, One.IsAllowed));
        Assert.Equal(["bmwm4gt3/MON/Monza R1.sto", "ferrari296gt3/MON/Monza R1.sto"], _stage.InPlace);
    }

    [Fact]
    public void A_program_gets_its_login_and_a_low_priority_and_what_it_leaves_elsewhere_stays_there()
    {
        // The letters are compared as numbers, so that nothing depends on how this file is read.
        var letters = string.Join(',', Password.Select(letter => (int)letter));
        Ready($$"""
            {{Begin}}
            $right = (($job.login.password.ToCharArray() | ForEach-Object { [int]$_ }) -join ',') -eq '{{letters}}'
            "login $right, priority $((Get-Process -Id $PID).PriorityClass), folder $((Get-Location).Path -eq $job.folder), grüße"
            [Console]::Error.WriteLine("error with $($job.login.password)")
            [IO.File]::WriteAllText((Join-Path (Split-Path $job.folder) 'outside.sto'), 'x')
            exit 3
            """);
        List<string> said = [];
        Action<string> listen = line =>
        {
            lock (said) said.Add(line);
        };
        Core.Util.Log.Written += listen;
        Fetch();
        Core.Util.Log.Written -= listen;
        // What it says comes over two ways, and either can be the last one.
        Assert.Contains(One.Result, new[] { "It did not work: login True, priority BelowNormal, folder True, grüße", "It did not work: error with ***" });
        lock (said) Assert.DoesNotContain(said, line => line.Contains("sswörd", StringComparison.Ordinal));
        Assert.Empty(_stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
        Assert.True(File.Exists(Path.Combine(_stage.Own, "outside.sto")));
        Assert.False(Directory.Exists(Path.Combine(_stage.Own, "shops-work")));
    }

    private const string Hangs = $"{Begin}$child = Start-Process ping -ArgumentList '-n', '600', '127.0.0.1' -PassThru -WindowStyle Hidden\n\"child $($child.Id)\"\nStart-Sleep 600";

    [Fact]
    public void A_game_that_starts_ends_it_with_everything_it_has_started()
    {
        Ready(Hangs).Desk.Fetch(Id);
        var child = Child();
        Assert.True(Runs(child));
        _stage.GameRuns = true;
        var clock = Stopwatch.StartNew();
        _stage.Pass(1);
        Until(() => !One.IsRunning, 5);
        Until(() => !Runs(child), 5);
        Assert.True(clock.Elapsed.TotalSeconds < 5);
        Assert.StartsWith("It was stopped, because a game has started.", One.Result);
    }

    [Fact]
    public void The_driver_can_stop_one_that_hangs()
    {
        Ready(Hangs).Desk.Fetch(Id);
        var child = Child();
        _stage.Desk.StopFetching();
        Until(() => !One.IsRunning && !Runs(child), 10);
        Assert.Equal("You have stopped it.", One.Result);
    }

    [Fact]
    public void One_that_ends_leaves_nothing_behind_that_goes_on()
    {
        // The child holds on to our end of the pipe, as a browser does that a script has forgotten.
        Ready($"{Begin}$start = [Diagnostics.ProcessStartInfo]::new('ping', '-n 600 127.0.0.1')\n$start.UseShellExecute = $false\n$child = [Diagnostics.Process]::Start($start)\n\"child $($child.Id)\"\nexit 5");
        Fetch();
        Assert.StartsWith("It did not work: ", One.Result);
        Assert.DoesNotContain(Process.GetProcessesByName("PING"), ping => ping.StartTime > DateTime.Now.AddMinutes(-1) && Runs(ping.Id));
    }

    private int Child()
    {
        var line = "";
        Until(() => (_stage.Set().View.AddOns[0].Said.FirstOrDefault(said => said.StartsWith("child ", StringComparison.Ordinal)) is { } found) && (line = found).Length > 0);
        return int.Parse(line[6..]);
    }

    [Fact]
    public void Windows_own_mark_of_a_download_stays_in_force()
    {
        Ready($"{Begin}'hello'");
        var script = Path.Combine(_stage.Desk.AddOnFolder, Id, "fetch.ps1");
        File.WriteAllText($"{script}:Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        Fetch();
        Assert.StartsWith("Windows holds this program back, because it was downloaded.", One.Result);
    }

    /// <summary>Most people do not have them, but this machine may.</summary>
    [Theory]
    [InlineData("Python", "fetch.py", "import json, sys\nimport helper\njob = json.load(sys.stdin)\nopen(job['folder'] + '/Monza R1.sto', 'wb').write(open(sys.argv[0].replace('fetch.py', 'one.sto'), 'rb').read())\nprint('ready, größer', job['login']['password'] == 'x')\n")]
    [InlineData("Node", "fetch.js", "const fs = require('fs'), path = require('path');\nconst job = JSON.parse(fs.readFileSync(0, 'utf8'));\nfs.copyFileSync(path.join(__dirname, 'one.sto'), path.join(job.folder, 'Monza R1.sto'));\nconsole.log('ready');\n")]
    public void Python_and_Node_work_too_and_change_nothing_in_the_folder(string runs, string start, string program)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Desk.AddOnFolder, Id)).FullName;
        File.WriteAllText(Path.Combine(folder, "helper.py"), "x = 1\n");
        File.WriteAllBytes(Path.Combine(folder, "one.sto"), ShopStage.Sto(1));
        File.WriteAllText(Path.Combine(folder, "files.json"), "[]");
        Ready(program, start);
        Fetch();
        if (One.Result == $"{runs} is not installed on this PC, and this add-on needs it.")
        {
            Assert.DoesNotContain((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'), place => !place.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(place, $"{runs}.exe")));
            return;
        }
        Assert.Equal("1 wait for your answer.", One.Result);
        Fetch();
        Assert.True(One.IsAllowed);
    }

    // ---- the app itself ----

    private static string App => Path.Combine(AppContext.BaseDirectory, "wesimracers.exe");

    /// <summary>The real program with folders of its own: nothing of this PC is touched.</summary>
    [Fact]
    public void The_app_sorts_sixty_downloads_while_they_arrive()
    {
        var settings = new SettingsStore(_stage.Own);
        (settings.Master.General.FirstRunDone, settings.Master.General.StartHidden, settings.Master.Shops.SortDownloads) = (true, true, true);
        settings.Commit();
        settings.Flush();
        // With --data everything lies below one folder.
        Directory.Move(Path.Combine(_stage.Root, "Documents"), Path.Combine(_stage.Own, "Documents"));
        Directory.Move(Path.Combine(_stage.Root, "UserData"), Path.Combine(_stage.Own, "UserData"));
        var downloads = Directory.CreateDirectory(Path.Combine(_stage.Own, "Downloads")).FullName;
        // One that has lain there for a long time, on a PC where the app has never run.
        File.WriteAllBytes(Path.Combine(downloads, "VRS_296GT3_Zolder_R1.sto"), ShopStage.Sto(1));
        File.Delete(SorterBook.PathIn(_stage.Own));
        using var app = Process.Start(App, ["--data", _stage.Own, "--background", "--no-sound"]);
        try
        {
            Until(() => File.Exists(SorterBook.PathIn(_stage.Own)));
            foreach (var item in ShopEvening.Items)
            {
                var path = Path.Combine(downloads, item.Name);
                // As a browser does it: another name until the last byte is there.
                File.WriteAllBytes($"{path}.crdownload", item.Content);
                if (item.Page.Length > 0) File.WriteAllText($"{path}.crdownload:Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl={item.Page}\r\nHostUrl=https://files.example.com/x?token=secret\r\n");
                File.Move($"{path}.crdownload", path);
            }
            var expected = ShopEvening.Items.SelectMany(item => item.Places).Order(StringComparer.Ordinal).ToList();
            Until(() => InPlace().Count >= expected.Count);
            Thread.Sleep(2000);
            Assert.Equal(expected, InPlace());
            Assert.All(Directory.GetFiles(Path.Combine(_stage.Own, "Documents"), "*.sto", SearchOption.AllDirectories), file => Assert.False(File.Exists($"{file}:Zone.Identifier")));
            var book = File.ReadAllText(SorterBook.PathIn(_stage.Own));
            Assert.DoesNotContain("token", book);
            Assert.DoesNotContain("example.com", book);
            var log = string.Concat(Directory.GetFiles(Path.Combine(_stage.Own, "logs")).Select(ReadShared));
            Assert.DoesNotContain("VRS_", log);
        }
        finally
        {
            User32.PostMessage(User32.FindWindow(AppHost.WindowClass, null), AppHost.QuitMessage, 0, 0);
            if (!app.WaitForExit(20000)) app.Kill();
        }

        List<string> InPlace() => [.. Places(Path.Combine(_stage.Own, "Documents", "iRacing", "setups"), "").Concat(Places(Path.Combine(_stage.Own, "UserData", "player", "Settings"), "LMU/")).Order(StringComparer.Ordinal)];

        static IEnumerable<string> Places(string folder, string before) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith(".new", StringComparison.Ordinal)).Select(file => before + Path.GetRelativePath(folder, file).Replace('\\', '/'));

        static string ReadShared(string file)
        {
            using var log = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return log.ReadToEnd();
        }
    }

    [Fact]
    public void Whoever_writes_an_add_on_sees_where_its_files_would_go()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Root, "my shop")).FullName;
        Directory.Move(Path.Combine(_stage.Root, "Documents"), Path.Combine(_stage.Own, "Documents"));
        File.WriteAllText(Path.Combine(folder, "shop.json"), """{ "interface": 1, "name": "Mine", "address": "https://example.com", "start": "fetch.ps1", "login": true }""");
        File.WriteAllBytes(Path.Combine(folder, "one.sto"), ShopStage.Sto(1));
        File.WriteAllText(Path.Combine(folder, "fetch.ps1"), $"{Begin}\"login is there: $($null -ne $job.login)\"\nCopy-Item \"$PSScriptRoot\\one.sto\" 'VRS_296GT3_Monza_R1.sto'\nCopy-Item \"$PSScriptRoot\\one.sto\" 'Q.sto'\n'x' | Set-Content 'notes.txt'");
        var start = new ProcessStartInfo(App, ["--try-shop", folder, "--data", _stage.Own]) { RedirectStandardOutput = true, UseShellExecute = false };
        using var app = Process.Start(start)!;
        var said = app.StandardOutput.ReadToEnd().Replace("\r", "", StringComparison.Ordinal).TrimEnd().Split('\n');
        Assert.True(app.WaitForExit(60000));
        Assert.Equal(
            ["Mine: starting fetch.ps1 with PowerShell, without a login.", "  login is there: False", "notes.txt: ignored, because it is no setup, no lap file and no zip.", "Q.sto: the app would ask for the car and the track.", @"VRS_296GT3_Monza_R1.sto: ferrari296gt3\MON\VRS_296GT3_Monza_R1.sto", "2 files. Nothing was put in place, this was only a try."],
            said);
        Assert.Equal(0, app.ExitCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_stage.Own, "Documents"), "*.sto", SearchOption.AllDirectories));
    }
}
