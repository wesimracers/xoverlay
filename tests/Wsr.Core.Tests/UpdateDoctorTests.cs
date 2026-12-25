using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The look around before a race: right when it speaks, silent when it is not sure. And the report that holds nothing private.</summary>
public sealed class UpdateDoctorTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 18, 0, 0, TimeSpan.Zero);

    private static CheckUp Look(params Finding?[] findings) => CheckUp.Of([() => findings]);

    // ---- one line ----

    [Fact]
    public void One_line_says_that_all_is_well_or_what_is_not()
    {
        Assert.Equal("All is well.", CheckUp.Fine.Line);
        Assert.Equal("All is well.", Look(new Finding(false, "A hint", "Not important.")).Line);
        Assert.Equal("This PC runs on its battery. Plug it in. On the battery Windows slows the game down.", Look(null, new Finding(false, "A hint", "Not important."), Checks.Power(new(OnBattery: true, Saving: true))).Line);
        var two = Look(new Finding(false, "A hint", "Not important."), new Finding(true, "One", "Do this."), new Finding(true, "Two", "Do that."));
        Assert.Equal(("One. Do this. And 1 more.", "One. And 1 more."), (two.Line, two.Short));
    }

    [Fact]
    public void A_check_that_breaks_is_silent_and_does_not_stop_the_others()
    {
        var result = CheckUp.Of([() => throw new InvalidOperationException("the registry is gone"), () => [new Finding(true, "Real", "Do something.")]]);
        Assert.Equal("Real", Assert.Single(result.Findings).Title);
    }

    [Fact]
    public void The_same_thing_found_by_two_checks_is_said_once() =>
        Assert.Single(Look(Checks.Game("Switch on the plugins."), Checks.Game("Switch on the plugins.")).Findings);

    // ---- the checks ----

    [Fact]
    public void A_game_that_would_say_nothing_is_an_alarm_and_missing_files_only_a_hint()
    {
        Assert.Null(Checks.Game(null));
        Assert.Null(Checks.Game(""));
        Assert.True(Checks.Game("Switch on the plugins.")!.Serious);
        Assert.False(Checks.Files("Change this line.", wanted: true)!.Serious);
        Assert.Null(Checks.Files("Change this line.", wanted: false));
        Assert.Null(Checks.Files(null, wanted: true));
    }

    [Fact]
    public void Only_a_drive_that_is_really_full_is_worth_a_word()
    {
        Assert.Null(Checks.Drive("C:", 5L << 30));
        Assert.Null(Checks.Drive("C:", -1));
        Assert.StartsWith("Only 412 MB are left.", Checks.Drive("C:", 412L << 20)!.Text);
    }

    [Fact]
    public void An_overlay_on_a_monitor_that_is_gone_is_named_but_one_that_is_off_is_not()
    {
        var overlays = AllOverlays.Create();
        var settings = new AppSettings();
        foreach (var overlay in overlays) settings.EditOverlay(overlay.Spec).On = false;
        Screen[] screens = [new(1, "main", new Box(0, 0, 1920, 1080), default, true, 1, 0.3f)];
        var (first, second) = (settings.Overlays[overlays[0].Spec.Id], settings.Overlays[overlays[1].Spec.Id]);
        (first.Monitor, second.Monitor) = ("left", "main");
        Assert.Null(Checks.Monitors(settings, overlays, screens));
        (first.On, second.On) = (true, true);
        Assert.Equal($"{overlays[0].Spec.Title} belongs to it and shows up on the game's monitor instead. Switch it on, or move the overlay.", Checks.Monitors(settings, overlays, screens)!.Text);
        // A layout of its own may keep it elsewhere.
        settings.Layouts.Add(new LayoutSettings { Name = "Night", Overlays = { [overlays[0].Spec.Id] = new OverlaySettings { On = true, Monitor = "main" } } });
        settings.FixedLayout = "Night";
        Assert.Null(Checks.Monitors(settings, overlays, screens));
        // While Windows arranges the monitors anew there can be none at all.
        settings.FixedLayout = "";
        Assert.Null(Checks.Monitors(settings, overlays, []));
    }

    [Fact]
    public void Other_programs_count_only_when_they_get_in_the_way()
    {
        static CheckUp With(bool talks, params string[] running) => CheckUp.Of([() => Checks.OtherPrograms(running, talks)]);
        Assert.Empty(With(true, "Discord", "SimHubWPF", "obs64").Findings);
        Assert.Equal((true, "The old Overlay Manager is running"), (With(false, "OverlayApp").Findings[0] is var old ? old.Serious : default, old.Title));
        var two = Assert.Single(With(false, "RacelabApps", "iOverlay", "CrewChiefV4").Findings);
        Assert.Equal((false, "RaceLab and iOverlay are running too. Together they are a common cause of stutter."), (two.Serious, two.Text));
        Assert.Equal("Two voices", Assert.Single(With(true, "CrewChiefV4").Findings).Title);
    }

    [Fact]
    public void A_wheel_that_is_still_off_is_no_alarm_before_the_game_runs()
    {
        Assert.Null(Checks.Controllers([], gameRuns: true));
        Assert.False(Checks.Controllers(["Left box"], gameRuns: false)!.Serious);
        var missing = Checks.Controllers(["Left box", "Wheel"], gameRuns: true)!;
        Assert.Equal((true, "Left box and Wheel are not connected", "Some of your buttons need them. Plug them in or switch them on."), (missing.Serious, missing.Title, missing.Text));
    }

    [Fact]
    public void Trouble_with_the_shared_data_is_an_alarm_and_somebody_elses_newer_version_a_hint()
    {
        Assert.Empty(CheckUp.Of([() => Checks.SharedData("", null)]).Findings);
        Assert.False(CheckUp.Of([() => Checks.SharedData("The setup that you shared is gone.", null)]).Ready);
        var hint = CheckUp.Of([() => Checks.SharedData("", new Version(1, 5, 0))]);
        Assert.Equal((true, "Somebody who shares your settings has version 1.5.0"), (hint.Ready, Assert.Single(hint.Findings).Title));
    }

    [Fact]
    public void A_part_of_the_app_that_needs_the_driver_is_no_green_light()
    {
        var result = CheckUp.Of([() => Checks.Parts([
            new("Quiet while racing", Health.Waiting, "Watching for a game."), new("Stream and phone", Health.Off, "Off"),
            new("Chat", Health.Attention, "Sign in to Twitch first.", "Chat"), new("Buttons", Health.Broken, "Switch them off and on again.", "Buttons")])]);
        Assert.False(result.Ready);
        Assert.Equal(["Chat: please look", "Buttons: not working"], result.Findings.Select(finding => finding.Title));
        Assert.Equal("Chat: please look. Sign in to Twitch first. And 1 more.", result.Line);
        Assert.Equal("Chat", result.Findings[0].Help);
    }

    [Fact]
    public void Sign_ins_that_cannot_be_read_are_told_in_the_words_of_the_part_that_keeps_them()
    {
        Assert.Null(Checks.Logins(""));
        Assert.Equal("They belong to another PC.", Checks.Logins("They belong to another PC.")!.Text);
    }

    [Theory]
    // Enough, unknown, or no plan yet.
    [InlineData(80, 100, 2.5f, 1.2f, null)]
    [InlineData(float.NaN, 100, 2.5f, -3, null)]
    [InlineData(80, 100, float.NaN, -3, null)]
    [InlineData(80, 100, 2.5f, float.NaN, null)]
    // The whole race would fit into the tank.
    [InlineData(40, 100, 2.5f, -4, "40 litres are about 4 laps short. With about 10 litres more you would not have to stop.")]
    // It takes a stop anyway: only a tank that is clearly not full is worth a word.
    [InlineData(98, 100, 2.5f, -30, null)]
    [InlineData(60, 100, 2.5f, -30, "60 litres of 100 litres. A full tank takes you about 16 laps further before the first stop.")]
    [InlineData(60, float.NaN, 2.5f, -30, null)]
    public void Fuel_on_the_grid_is_compared_with_the_race(float level, float capacity, float perLap, float margin, string? expected) =>
        Assert.Equal(expected, Checks.Tank(level, capacity, perLap, margin, metric: true)?.Text);

    [Theory]
    [InlineData("IMSA", null, null)]
    [InlineData("IMSA", "IMSA", null)]
    [InlineData("", "NOTC", null)]
    [InlineData("", "IMSA", "Here the tank is filled first, then come the tyres.")]
    [InlineData("IMSA", "", "Here the tyres are changed while the tank fills.")]
    public void Other_pit_rules_than_last_time_are_mentioned(string now, string? before, string? expected)
    {
        var found = Checks.PitRules(now, before, stops: true);
        Assert.Equal(expected is null, found is null);
        if (expected is null) return;
        Assert.StartsWith(expected, found!.Text);
        // In a race without a stop nobody needs to think of it.
        Assert.Equal((true, false), (found.Serious, Checks.PitRules(now, before, stops: false)!.Serious));
    }

    private sealed class Remembers : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _kept = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => (T?)_kept.GetValueOrDefault(key);
        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept[key] = document;
    }

    [Fact]
    public void The_rules_of_the_last_race_in_this_car_are_compared_on_the_grid_and_only_there()
    {
        var knowledge = new Remembers();

        List<string> Race(string car, string tag, SessionKind kind = SessionKind.Race)
        {
            var grid = new GridCheck(knowledge);
            var stage = new LapsStage(1, kind, at: -0.3);
            stage.Info = stage.Info with { PlayerCar = new() { Path = car }, Rules = new() { SeriesTag = tag } };
            stage.Run(8, () => grid.Follow(stage.Race));
            var before = grid.Look(stage.Race, metric: true).OfType<Finding>().Select(finding => finding.Text).ToList();
            stage.Phase = SessionPhase.Racing;
            stage.Run(5, () => grid.Follow(stage.Race));
            Assert.Empty(grid.Look(stage.Race, metric: true));
            return before;
        }

        Assert.Empty(Race("gt3", "IMSA"));
        Assert.Empty(Race("gt3", "IMSA"));
        Assert.Empty(Race("gt3", "", SessionKind.Practice));
        Assert.Empty(Race("gtp", ""));
        Assert.StartsWith("Here the tank is filled first", Assert.Single(Race("gt3", "")));
        Assert.StartsWith("Here the tyres are changed while the tank fills", Assert.Single(Race("gt3", "IMSA")));
    }

    /// <summary>He has a cover and streams, and OBS was there before the app: the source is empty and his setup is public.</summary>
    [Fact]
    public void A_garage_cover_that_OBS_has_never_opened_is_told_before_the_race()
    {
        Assert.Equal((true, "Stream and phone"), (Checks.GarageCover(wanted: true, obsRuns: true, now: null)!.Serious, Checks.GarageCover(true, true, null)!.Help));
        Assert.Null(Checks.GarageCover(wanted: false, obsRuns: true, now: null));
        Assert.Null(Checks.GarageCover(wanted: true, obsRuns: false, now: null));
        foreach (var isShown in (bool[])[true, false]) Assert.Null(Checks.GarageCover(wanted: true, obsRuns: true, isShown));
    }

    [Fact]
    public void A_microphone_that_nobody_needs_may_be_blocked()
    {
        Assert.Null(Checks.Microphone(blocked: true, wanted: false));
        Assert.Null(Checks.Microphone(blocked: false, wanted: true));
        Assert.True(Checks.Microphone(blocked: true, wanted: true)!.Serious);
    }

    // ---- the report ----

    private static Exception Broken(string message)
    {
        try
        {
            try
            {
                throw new IOException(message);
            }
            catch (IOException inner)
            {
                throw new TypeInitializationException("Wsr.Something", inner);
            }
        }
        catch (TypeInitializationException error)
        {
            return error;
        }
    }

    [Fact]
    public void Nothing_private_gets_into_a_report()
    {
        const string secret = "Johanna";
        var report = new ProblemReport
        {
            Version = "1.4.0+3f2a1bc", Place = "installed", Windows = new Version(10, 0, 26100), Cores = 12, MemoryGb = 31.9f, Game = "iRacing", GameBuild = $"2026.12.16.02\n{secret}: C:\\Users\\{secret}", Running = TimeSpan.FromMinutes(47),
            Screens = [new Screen(1, $@"\\?\DISPLAY#{secret}", new Box(0, 0, 2560, 1440), default, true, 1.25f, 0.2f)], Overlays = ["relative"],
            Parts = [new PartStatus("Buttons", Health.Attention, $"{secret}'s wheel is not connected.")],
            Errors = [Fault.Of(Broken($@"C:\Users\{secret}\key.txt sk-123"), "1.4.0")],
            Crash = Fault.OfWindows(Entry.Replace("nvwgf2umx.dll", $@"C:\{secret} (1)\x.dll", StringComparison.Ordinal)),
        }.Write();
        foreach (var word in new[] { secret, "sk-123", "wheel", "DISPLAY", "Users" }) Assert.DoesNotContain(word, report);
        Assert.Contains("Game: iRacing 2026.12.16.02\n", report);
        Assert.Contains("- x.dll + 0x1a2b3c", report);
        Assert.Contains("IOException in TypeInitializationException 0x", report);
        Assert.Contains("- Wsr.Core.Tests.UpdateDoctorTests.Broken", report);
        Assert.Contains("Monitors: 2560 x 1440 at 125%", report);
        Assert.Contains("Parts: Buttons (attention)", report);
    }

    private const string Entry = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID Qualifiers='0'>1000</EventID><TimeCreated SystemTime='2027-01-12T17:58:01.1234567Z'/><Computer>JOHANNA-PC</Computer></System><EventData><Data>wesimracers.exe</Data><Data>1.4.0.0</Data><Data>67a1b2c3</Data><Data>nvwgf2umx.dll</Data><Data>32.0.15.6109</Data><Data>66f0e0d0</Data><Data>c0000005</Data><Data>00000000001a2b3c</Data><Data>1f2c</Data><Data>01db650f</Data><Data>C:\\Users\\Johanna\\AppData\\Local\\Programs\\wesimracers\\wesimracers.exe</Data><Data>C:\\Windows\\x.dll</Data><Data>5f0c</Data></EventData></Event>";

    [Fact]
    public void What_Windows_wrote_about_a_crash_is_understood_in_both_forms()
    {
        var fault = Fault.OfWindows(Entry)!;
        Assert.Equal(("Windows stopped it 0xc0000005", "nvwgf2umx.dll + 0x1a2b3c", "1.4.0.0"), (fault.Kind, Assert.Single(fault.Where), fault.Version));
        Assert.Equal(new DateTime(2027, 1, 12, 17, 58, 1), fault.At.UtcDateTime, TimeSpan.FromSeconds(1));
        var names = 0;
        var named = Fault.OfWindows(string.Join("", Entry.Split("<Data>").Select((piece, i) => i == 0 ? piece : $"<Data Name='N{names++}'>{piece}")));
        Assert.Equal(fault.Kind, named?.Kind);
        Assert.Null(Fault.OfWindows("<Event/>"));
        Assert.Null(Fault.OfWindows(""));
    }

    [Fact]
    public void A_long_report_travels_by_clipboard_instead_of_in_the_address()
    {
        Assert.Contains("wesimracers%201.4.0", ProblemReport.AddressFor("wesimracers 1.4.0"));
        var address = ProblemReport.AddressFor(new string('ä', 3000));
        Assert.True(address.Length < 6000);
        Assert.Contains("clipboard", address);
    }

    [Theory]
    [InlineData(@"Could not find 'C:\Users\Max Muster\AppData\x.json'.", @"Could not find '~\x.json'.")]
    [InlineData(@"Access to 'C:\Users\Max' is denied.", "Access to '~' is denied.")]
    [InlineData(@"Access to the path 'D:\Max Muster\Documents\iRacing\telemetry\x.ibt' is denied.", @"Access to the path '~\x.ibt' is denied.")]
    [InlineData(@"The network path '\\PC-OF-MAX\races\x.wsr' was not found.", @"The network path '~\x.wsr' was not found.")]
    [InlineData(@"Could not copy 'C:\Users\O'Neil\a.txt' to 'D:\Kim\b.txt'.", @"Could not copy '~\b.txt'.")]
    [InlineData("copy C:\\users\\O'Neil\\a to D:\\Kim\\b\nnext line", "copy ~\nnext line")]
    [InlineData("The operation has timed out: 10 s.", "The operation has timed out: 10 s.")]
    public void Names_of_people_in_folders_never_reach_the_log(string text, string expected) => Assert.Equal(expected, Log.Clean(text));

    /// <summary>Lists have names as their keys: files he has downloaded, controllers, cars. The message about a damaged one would repeat them.</summary>
    [Fact]
    public void What_stands_in_a_damaged_file_never_reaches_the_log()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-log").FullName;
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Log.Written += lines.Enqueue;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shops.json"), """{ "Seen": { "Bought Setup of Max.sto": { "x": 1 } } }""");
            Wsr.Core.Shops.SorterBook.Load(folder);
        }
        finally
        {
            Log.Written -= lines.Enqueue;
            Directory.Delete(folder, recursive: true);
        }
        Assert.Contains(lines, line => line.Contains("reading shops.json: JsonException: line 1", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("Max", StringComparison.Ordinal));
    }
}
