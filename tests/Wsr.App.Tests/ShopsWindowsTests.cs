using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "wesimracers.slnx"))) root = root.Parent;
        return root.FullName;
    }

    // ---- what docs/SHOPS.md promises to whoever writes an add-on ----

    /// <summary>A shop that exists only here: a login, a list for the week, and files that only a customer who has signed in gets.</summary>
    private sealed class PretendShop : IDisposable
    {
        private readonly HttpListener _listener = new();

        public PretendShop()
        {
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            Page = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}/";
            free.Stop();
            _listener.Prefixes.Add(Page);
            _listener.Start();
            Task.Run(Answer);
        }

        public string Page { get; }

        private async Task Answer()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext visit;
                try
                {
                    visit = await _listener.GetContextAsync();
                }
                catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
                var (status, body) = visit.Request.Url!.AbsolutePath switch
                {
                    "/login" when await new StreamReader(visit.Request.InputStream).ReadToEndAsync() is var form && form.Contains("email=driver%40example.com") && form.Contains($"password={WebUtility.UrlEncode(Password)}") => (200, "welcome"u8.ToArray()),
                    "/login" => (401, []),
                    _ when visit.Request.Cookies["visit"]?.Value != "7" => (403, []),
                    "/setups" => (200, Encoding.UTF8.GetBytes(visit.Request.QueryString["week"] == "2026-12-22" ? """[ { "id": 1, "car": "Ferrari 296 GT3", "track": "Road America", "session": "Race" }, { "id": 2, "car": "Audi 90 GTO", "track": "Road America", "session": "Race" } ]""" : "[]")),
                    "/files/1" => (200, ShopStage.Sto(1)),
                    _ => (404, Array.Empty<byte>()),
                };
                if (body.Length == 7) visit.Response.AddHeader("Set-Cookie", "visit=7; path=/");
                visit.Response.StatusCode = status;
                await visit.Response.OutputStream.WriteAsync(body);
                visit.Response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }

    /// <summary>Written with nothing but the page: its first lines are taken from there, everything else is what another program needs to know from it.</summary>
    [Fact]
    public void An_add_on_that_was_written_from_the_page_alone_signs_in_and_brings_the_setups_of_the_week()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "docs", "SHOPS.md")).ReplaceLineEndings("\n");
        var begin = page[page.IndexOf("$ErrorActionPreference", StringComparison.Ordinal)..page.IndexOf("Give every Invoke-WebRequest", StringComparison.Ordinal)];
        using var shop = new PretendShop();
        var program = $$"""
            {{begin}}
            $shop = '{{shop.Page.TrimEnd('/')}}'
            if (-not $job.login) { 'Enter your name and password for the shop in wesimracers.'; exit 1 }
            $null = Invoke-WebRequest "$shop/login" -Method Post -Body @{ email = $job.login.name; password = $job.login.password } -SessionVariable visit -UseBasicParsing
            'Signed in.'
            Start-Sleep -Seconds 2
            $all = Invoke-RestMethod "$shop/setups?week=$($job.week.from)" -WebSession $visit
            $mine = @($all | Where-Object { $job.cars.name -contains $_.car })
            $notes = @()
            foreach ($one in $mine) {
                Start-Sleep -Seconds 2
                Invoke-WebRequest "$shop/files/$($one.id)" -WebSession $visit -OutFile (Join-Path $job.folder "$($one.id).sto") -UseBasicParsing
                $notes += @{ file = "$($one.id).sto"; name = "$($one.car) $($one.session).sto"; car = $one.car; track = $one.track; kind = $one.session.ToLower() }
                "$($one.car) at $($one.track)"
            }
            $notes | ConvertTo-Json | Set-Content (Join-Path $job.folder 'files.json') -Encoding UTF8
            """;
        Ready(program);
        _stage.Desk.KeepLogin(Id, "driver@example.com", Password);
        Fetch();
        Assert.Equal(("1 new in place.", true), (One.Result, One.IsAllowed));
        Assert.Equal(["ferrari296gt3/ROA/Ferrari 296 GT3 Race.sto"], _stage.InPlace);
        // And when it goes wrong the driver reads why.
        _stage.Desk.KeepLogin(Id, "driver@example.com", "forgotten");
        Fetch();
        Assert.Matches(@"^It did not work: .*\(401\)", One.Result);
        _stage.Desk.KeepLogin(Id, null, null);
        Fetch();
        Assert.Equal("It did not work: Enter your name and password for the shop in wesimracers.", One.Result);
    }

    /// <summary>The way in which he can go on using the scripts that he has.</summary>
    [Fact]
    public void Scripts_that_he_has_already_can_be_connected_as_the_page_says()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "docs", "SHOPS.md")).ReplaceLineEndings("\n");
        var own = Directory.CreateDirectory(Path.Combine(_stage.Root, "my scripts", "out")).FullName;
        File.WriteAllBytes(Path.Combine(own, "VRS_296GT3_Suzuka_R1.sto"), ShopStage.Sto(1));
        var text = page[page.LastIndexOf("$ErrorActionPreference", StringComparison.Ordinal)..];
        Ready(text[..text.IndexOf("```", StringComparison.Ordinal)].Replace(@"node 'C:\my-scripts\fetch-setups.js'", "cmd /c exit 0").Replace(@"C:\my-scripts\out", own));
        Fetch();
        Assert.Equal("1 new in place.", One.Result);
        Assert.Equal(["ferrari296gt3/SUZ/VRS_296GT3_Suzuka_R1.sto"], _stage.InPlace);
    }

    [Fact]
    public void The_example_in_this_project_works()
    {
        var mine = Directory.CreateDirectory(Path.Combine(_stage.Root, "my setups")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Desk.AddOnFolder, "shop-example")).FullName;
        // As Notepad saves it: the file keeps the mark at its beginning, without which PowerShell would read "José" wrongly.
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "samples", "shop-example")))
            File.WriteAllBytes(Path.Combine(folder, Path.GetFileName(file)), Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(File.ReadAllBytes(file)).Replace(@"'C:\my-setups'", $"'{mine}'", StringComparison.Ordinal)));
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

    /// <summary>More input than Windows takes without somebody who reads it.</summary>
    [Fact]
    public void One_that_never_reads_its_input_is_stopped_by_a_game_too()
    {
        for (var i = 0; i < 200; i++) Directory.CreateDirectory(Path.Combine(_stage.Setups, $"invented car {i}", "MON"));
        Ready("'child 0'\nStart-Sleep 600").Desk.Fetch(Id);
        Child();
        _stage.GameRuns = true;
        _stage.Pass(1);
        Until(() => !One.IsRunning, 5);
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
        Until(() =>
        {
            _stage.Desk.LookForNewAddOns();
            return One.Said.FirstOrDefault(said => said.StartsWith("child ", StringComparison.Ordinal)) is { } found && (line = found).Length > 0;
        });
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

    /// <summary>OneDrive takes files away to make room, and they come back when somebody opens them.</summary>
    [Fact]
    public void A_file_that_lies_only_in_the_cloud_is_neither_opened_nor_new_when_it_comes_back()
    {
        const string name = "VRS_296GT3_Monza_R1.sto", other = "VRS_296GT3_Spa_R1.sto";
        _stage.Download(name, ShopStage.Sto(1)).Pass(30);
        var download = Path.Combine(_stage.Downloads, name);
        File.WriteAllBytes(Path.Combine(_stage.Downloads, other), ShopStage.Sto(2));
        File.SetAttributes(Path.Combine(_stage.Downloads, other), FileAttributes.Offline);
        File.SetAttributes(download, FileAttributes.Offline);
        _stage.Desk.DownloadsChanged();
        Assert.Single(_stage.Pass(30).InPlace);
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        // Back again: the first one was dealt with, the second one never.
        foreach (var file in new[] { name, other }) File.SetAttributes(Path.Combine(_stage.Downloads, file), FileAttributes.Normal);
        _stage.Desk.DownloadsChanged();
        Assert.Equal([$"ferrari296gt3/SPA/{other}"], _stage.Pass(30).InPlace);
        // Also what we have put in place can be in the cloud: the same setup is not put beside it.
        File.SetAttributes(Path.Combine(_stage.Setups, "ferrari296gt3", "SPA", other), FileAttributes.Offline);
        _stage.Download("VRS_296GT3_Spa_R1 (1).sto", ShopStage.Sto(2)).Pass(30);
        Assert.Single(_stage.InPlace);
    }

    // ---- the app itself ----

    private static string App => Path.Combine(AppContext.BaseDirectory, "wesimracers.exe");

    /// <summary>The real program with folders of its own: nothing of this PC is touched.</summary>
    [Fact]
    public void The_app_sorts_sixty_downloads_while_they_arrive()
    {
        var settings = new SettingsStore(_stage.Own);
        (settings.Master.General.FirstRunDone, settings.Master.General.StartHidden) = (true, true);
        settings.Commit();
        settings.Flush();
        // With --data everything lies below one folder.
        Directory.Move(Path.Combine(_stage.Root, "Documents"), Path.Combine(_stage.Own, "Documents"));
        Directory.Move(Path.Combine(_stage.Root, "UserData"), Path.Combine(_stage.Own, "UserData"));
        var downloads = Directory.CreateDirectory(Path.Combine(_stage.Own, "Downloads")).FullName;
        // One that has lain there for a long time, on a PC where the app has never run.
        File.WriteAllBytes(Path.Combine(downloads, "VRS_296GT3_Zolder_R1.sto"), ShopStage.Sto(1));
        new SorterBook { Wish = SortWish.Yes }.Save(_stage.Own);
        using var app = Process.Start(App, ["--data", _stage.Own, "--background", "--no-sound"]);
        try
        {
            Until(() => SorterBook.Load(_stage.Own).Seen is not null);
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
