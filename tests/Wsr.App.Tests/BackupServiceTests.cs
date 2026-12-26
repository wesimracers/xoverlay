using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Backup;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The backup finds its moments by itself, and never one beside a game.</summary>
public sealed class BackupServiceTests : WithFolder
{
    private readonly MemorySecrets _secrets = new();
    private readonly StandingClock _clock = new(new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero));
    private bool _plays = true;

    private BackupDesk Desk(BackupPlaces places) => new(new BackupSurroundings { Own = Path.Combine(_folder, "data"), Places = places, Secrets = _secrets, GameRuns = () => _plays, Running = static _ => [], Web = new FakeWeb(), Pc = "RIG-1 (27)", Time = _clock });

    private BackupPlaces Places() => new(new UserFolders(_folder), new Folders(Path.Combine(_folder, "data"), Path.Combine(_folder, "data")), _folder);

    private void Put(string path, string text = "x")
    {
        var file = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public async Task It_waits_for_the_end_of_the_game_and_then_for_some_quiet()
    {
        Put(@"Documents\iRacing\app.ini");
        var safe = Directory.CreateDirectory(Path.Combine(_folder, "safe")).FullName;
        using var desk = Desk(Places());
        var told = new List<string>();
        using var service = new BackupService(desk, () => _plays, (title, _) => told.Add(title)) { Quiet = 200 };
        Assert.Equal(Health.Off, service.State.Health);
        desk.Choose(BackupTo.Folder, safe);
        _clock.Now += TimeSpan.FromMinutes(5);
        service.Check();
        await desk.Job;
        Assert.Equal((Health.Waiting, "The first one starts soon"), (service.State.Health, service.State.Text));
        _plays = false;
        service.Check();
        Assert.Null(desk.View.LastGood);
        await Task.Delay(400);
        service.Check();
        await desk.Job;
        Assert.Equal((Health.Good, true), (service.State.Health, desk.View.LastGood is not null));
        Assert.Single(Directory.GetFiles(safe, "*.zip", SearchOption.AllDirectories));
        // As soon as something is locked he has to take the code with him, and Home says so until he has.
        _secrets.Write("anthropic", "sk-invented");
        desk.BackUp();
        await desk.Job;
        Assert.Equal((Health.Attention, "Keep the code for your sign-ins somewhere else than on this PC"), (service.State.Health, service.State.Text));
        desk.KeepsCode();
        Assert.Equal(Health.Good, service.State.Health);

        // The disk is gone for days: he hears it once a day, and not on the first evening.
        Directory.Delete(safe, recursive: true);
        for (var hours = 0; hours < 90; hours += 30)
        {
            _clock.Now += TimeSpan.FromHours(31);
            service.Check();
            await desk.Job;
            service.Check();
        }
        Assert.Equal(["No backup for three days"], told);
        Assert.Equal(Health.Attention, service.State.Health);
        Assert.Contains("is not there", service.State.Text, StringComparison.Ordinal);
    }

    /// <summary>The app starts with Windows, and the program of Google makes its drive half a minute later. That drive is gone as soon as its program ends, so then our turn has to come first.</summary>
    [Fact]
    public async Task A_drive_that_comes_after_the_app_is_known_too()
    {
        var drive = Path.Combine(_folder, "G");
        using var desk = Desk(Places());
        desk.Choose(BackupTo.Folder, drive);
        var said = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        using var service = new BackupService(desk, () => _plays, static (_, _) => { }, place =>
        {
            said.Enqueue(Directory.Exists(place));
            return said.Last();
        }) { Again = 0 };
        await CheckUntil(() => said.Count >= 2);
        Assert.DoesNotContain(true, said);
        Directory.CreateDirectory(drive);
        await CheckUntil(() => said.Contains(true));
        // Now it is known, and nobody asks a third time.
        await Task.Delay(100);
        var count = said.Count;
        for (var i = 0; i < 5; i++) service.Check();
        await Task.Delay(100);
        Assert.Equal((true, count), (said.Last(), said.Count));

        async Task CheckUntil(Func<bool> isDone)
        {
            for (var tries = 0; tries < 200 && !isDone(); tries++)
            {
                service.Check();
                await Task.Delay(10);
            }
        }
    }

    [Fact]
    public void Games_of_steam_are_found_wherever_they_lie()
    {
        Put(@"Steam\steamapps\libraryfolders.vdf", $"\"libraryfolders\"\n{{\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{Path.Combine(_folder, "games").Replace(@"\", @"\\", StringComparison.Ordinal)}\"\n\t}}\n}}");
        Put(@"games\steamapps\appmanifest_2399420.acf", "\"AppState\"\n{\n\t\"installdir\"\t\t\"Le Mans Ultimate\"\n}");
        Put(@"games\steamapps\common\Le Mans Ultimate\UserData\player\Settings.JSON");
        var places = Places();
        Assert.Equal(Path.Combine(_folder, @"games\steamapps\common\Le Mans Ultimate"), places.Of("steam:2399420"));
        Assert.Null(places.Of("steam:365960"));
        Assert.Null(places.Of("somewhere"));
        var lmu = BackupList.Known.Programs.Single(static program => program.Id == "lmu");
        Assert.Equal("player/Settings.JSON", Assert.Single(BackupScan.Look(lmu, places, BackupList.Known.Never, [], default).Files).Path);
    }

    /// <summary>On the PC as it is: every place is a folder that Windows knows, and looking through all of them does no harm.</summary>
    [Fact]
    public void On_a_real_pc_every_place_is_known()
    {
        var places = new BackupPlaces(new UserFolders(""), new Folders(_folder, _folder), "");
        foreach (var name in (string[])["documents", "savedgames", "roaming", "local", "programdata", "public", "programs86"]) Assert.True(Path.IsPathFullyQualified(places.Of(name)!), name);
        foreach (var name in (string[])["documents", "roaming", "local", "programdata", "public"]) Assert.True(Directory.Exists(places.Of(name)), name);
        foreach (var program in BackupList.Known.Programs) BackupScan.Look(program, places, BackupList.Known.Never, [], default);
        Assert.NotNull(places.Clouds());
    }
}
