using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TargetPageTests : WithFolder
{
    private readonly StandInCues _cues = new();
    private readonly TargetWatch _alone = TargetPages.Watch(laps: 0);
    private StandInLaps _laps;

    public TargetPageTests() => _laps = TargetPages.Found(_alone, TargetPages.Coach, TargetPages.Other, TargetPages.Own);

    private Stage Open(Action<AppSettings>? prepare = null, TargetWatch? watch = null)
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        prepare?.Invoke(app.Settings);
        app.Save();
        WholeApp.Furnish(app, _folder);
        app.Extras.InsertRange(0, [_laps, _cues, watch ?? _alone]);
        // return new Stage(app, WholeApp.Pages(), 1180, 2400).Open("Target lap").Send(default).Wait();  // 261226-174142 CLA
        return new Stage(app, WholeApp.Pages(), 1600, 2400).Open("Overlays").Send(default).Click("Inputs").Wait();  // 261226-174142 CLA
    }

    /// <summary>He is faster than the lap he has chosen, so nothing is missing anywhere.</summary>
    [Fact]
    public void Whoever_is_faster_than_the_target_reads_that_and_nothing_else()
    {
        var (stage, watch, quick) = (new TargetStage(perSecond: 20), new TargetWatch(), TargetStage.Lap(TargetStage.AtTheLimit()));
        stage.Race.Target.Choose(TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f));
        for (var lap = 0; lap < 5; lap++) stage.Drive(quick, each: _ => watch.Follow(stage.Race));
        var page = Open(watch: watch);
        Assert.True(page.Shows("It has nothing to teach you any more"));
        Assert.False(page.Shows("What is missing is missing everywhere alike"));
    }

    [Fact]
    public void It_says_which_lap_is_used_and_why_this_one()
    {
        var stage = Open();
        Assert.True(stage.Shows("Coach Example"));
        Assert.True(stage.Shows("The fastest of 2 lap files for this car and track. Driven with iRacing of 8 Dec 2026."), stage.Read());
        _laps = new StandInLaps { Fitting = [_laps.Fitting[0], _laps.Fitting[2]], Now = _laps.Fitting[0] };
        Assert.True(Open().Shows("The only lap file for this car and track. Driven with iRacing of 8 Dec 2026."));
        _laps = new StandInLaps { Fitting = [_laps.Fitting[1]], Now = _laps.Fitting[1] };
        stage = Open();
        Assert.True(stage.Shows("Your own best lap here"));
        Assert.True(stage.Shows("There is no lap file for this car and track."));
        // He has become faster than the coach.
        _laps = new StandInLaps { Fitting = [TargetPages.Own with { Time = 90 }, TargetPages.Coach with { Time = 91 }], Now = TargetPages.Own with { Time = 90 } };
        Assert.True(Open().Shows("It is faster than the only lap file for this car and track."));
    }

    /// <summary>Only iRacing has lap files. Who drives something else shall not look for them.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void In_the_other_games_nobody_speaks_of_lap_files(Sim sim)
    {
        _laps = new StandInLaps { Fitting = [_laps.Fitting[2]], Now = _laps.Fitting[2] };
        Assert.True(In(_alone).Shows("Your own best lap here"));
        _laps = new StandInLaps();
        Assert.True(In(TargetPages.Watch(laps: 0, target: false)).Shows("Drive one clean lap."));
        Assert.True(In(new TargetWatch()).Shows("Get into a car once."));

        Stage In(TargetWatch watch)
        {
            var stage = Open(watch: watch);
            ((StandInApp)stage.App).Status = AppStatus.Empty with { Sim = sim };
            stage.Send(default);
            // foreach (var word in (string[])["file", "iRacing"]) Assert.DoesNotContain(word, stage.Read()[stage.Read().IndexOf("Target lap", StringComparison.Ordinal)..], StringComparison.Ordinal);  // 261226-174142 CLA
            foreach (var word in (string[])["file", "iRacing"]) Assert.DoesNotContain(word, stage.Read()[stage.Read().IndexOf("The lap\n", StringComparison.Ordinal)..], StringComparison.Ordinal);  // 261226-174142 CLA
            return stage;
        }
    }

    [Fact]
    public void Another_lap_is_chosen_from_the_list_and_none_too()
    {
        var stage = Open();
        stage.Click("Always the fastest lap").Click($"{TimeOf(1)}  Another Example, 100002_testcar.blap");
        Assert.Equal("other", stage.App.Settings.Race.Target.Lap);
        _laps.Now = _laps.Fitting[1];
        Assert.True(stage.Send(default).Shows("You have chosen it. Driven with iRacing of 2 Sep 2026."));
        stage.Click($"{TimeOf(1)}  Another Example, 100002_testcar.blap").Click("No target");
        Assert.Equal(TargetSettings.None, stage.App.Settings.Race.Target.Lap);

        string TimeOf(int lap)
        {
            Span<char> buffer = stackalloc char[16];
            return Util.Format.LapTime(buffer, _laps.Fitting[lap].Time).ToString();
        }
    }

    [Fact]
    public void A_choice_for_another_track_does_not_leave_the_list_empty_here()
    {
        var stage = Open(settings => settings.Race.Target.Lap = "a lap at Monza");
        Assert.True(stage.Shows("Always the fastest lap"));
        Assert.True(stage.Shows("The fastest of 2 lap files for this car and track. Driven with iRacing of 8 Dec 2026."));
        Assert.Equal("a lap at Monza", stage.App.Settings.Race.Target.Lap);
    }

    [Fact]
    public void Files_that_do_not_fit_are_explained_and_another_one_can_be_added()
    {
        _laps = new StandInLaps { Problem = "Your folder MON (Monza) holds a lap file, but it is from Road America. It belongs in ROA." };
        var stage = Open(watch: TargetPages.Watch(laps: 0, target: false));
        Assert.True(stage.Shows("There is no lap to drive against yet."));
        Assert.True(stage.Shows("Your folder MON (Monza) holds a lap file, but it is from Road America. It belongs in ROA."), stage.Read());
        stage.Click("Add a file");
        Assert.Empty(_laps.Added);
        stage.File = @"D:\Laps\fast.blap";
        stage.Click("Add a file");
        Assert.Equal([@"D:\Laps\fast.blap"], _laps.Added);
    }

    [Fact]
    public void Whoever_opens_the_page_makes_the_app_look_into_the_folders_again_but_not_with_every_drawing()
    {
        var stage = Open();
        var looks = _laps.Looks;
        Assert.Equal(1, looks);
        for (var i = 0; i < 20; i++)
        {
            stage.Clock += 1;
            stage.Send(default);
        }
        Assert.Equal(looks, _laps.Looks);
        stage.Open("Home").Send(default);
        stage.Clock += 60;
        // stage.Open("Target lap").Send(default);  // 261226-174142 CLA
        stage.Open("Overlays").Send(default);  // 261226-174142 CLA
        Assert.Equal(looks + 1, _laps.Looks);
    }

    [Fact]
    public void An_AI_gets_a_bought_lap_only_after_its_owner_was_asked()
    {
        var stage = Open();
        stage.Click("An AI may know what it shows");
        Assert.False(stage.App.Settings.Race.Target.BoughtAllowed);
        stage.Click("Leave it off");
        Assert.False(stage.App.Settings.Race.Target.BoughtAllowed);
        stage.Click("An AI may know what it shows").Click("I have read them, allow it");
        Assert.True(stage.App.Settings.Race.Target.BoughtAllowed);
        stage.Click("An AI may know what it shows");
        Assert.False(stage.App.Settings.Race.Target.BoughtAllowed);
        // His own lap may go where he wants.
        _laps = new StandInLaps { Fitting = [_laps.Fitting[2]], Now = _laps.Fitting[2] };
        Assert.False(Open().Shows("An AI may know what it shows"));
    }

    /// <summary>"The target lap is part of the overlay on the input that also shares into the dashboard": whoever chooses a lap sees it, whatever was compared before, and Dashboard draws the same one.</summary>
    [Fact]
    // public void One_switch_brings_the_overlay_and_the_target_in_it()  // 261226-174142 CLA
    // removed  261226-174142 CLA
    public void The_lap_that_is_chosen_is_the_one_that_Inputs_and_Dashboard_draw()
    {
        var inputs = new InputsOverlay().Spec;
        // var stage = Open(settings => settings.EditOverlay(inputs).Options["ahead"] = "0");  // 261226-134130 CLA
        var stage = Open(settings => settings.EditOverlay(inputs).Options["compare"] = "session");  // 261226-174142 CLA
        // stage.Click("In the overlay Inputs");  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // var settings = stage.App.Settings.Overlay(inputs);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // Assert.True(settings.On);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // Assert.DoesNotContain("ahead", settings.Options.Keys);  // 261226-134130 CLA
        // removed  261226-174142 CLA
        // stage.Click("In the overlay Inputs");  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // With his own laps there is no file to choose.
        Assert.False(stage.Shows("Which lap"));
        stage.Click("Your best lap of this session").Click("A lap file (VRS and others)");
        stage.Click("Always the fastest lap").Click($"{Util.Format.LapTime(stackalloc char[16], _laps.Fitting[1].Time).ToString()}  Another Example, 100002_testcar.blap");
        // settings = stage.App.Settings.Overlay(inputs);  // 261226-174142 CLA
        Assert.Equal("other", stage.App.Settings.Race.Target.Lap);  // 261226-174142 CLA
        // Assert.Equal((true, "0"), (settings.On, settings.Options["ahead"]));  // 261226-134130 CLA
        Assert.Equal("file", stage.App.Settings.Overlay(inputs).Options["compare"]);  // 261226-174142 CLA
        // There is one place for it: no page of its own, and Dashboard leads here.
        Assert.False(stage.Open("Home").Send(default).Shows("Target lap"));
        stage.Open("Overlays").Send(default).Click("Dashboard");
        Assert.False(stage.Shows("Which lap"));
        Assert.True(stage.Shows("What Inputs shows"));
    }

    [Fact]
    public void The_sound_brings_its_settings_and_can_be_heard_before_it_is_switched_on()
    {
        var stage = Open();
        Assert.False(stage.Shows("Step by step"));
        stage.Click("Let me hear it");
        Assert.Equal(1, _cues.Plays);
        stage.Click("Ticks before the braking point").Click("Like the target").Click("Two notes when the foot goes down").Click("Only where it is worth most").Click("Also in races");
        var settings = stage.App.Settings.Race.Target;
        Assert.Equal((true, CuePace.LikeTheTarget, true, false, true), (settings.Sound, settings.Pace, settings.ThrottleSound, settings.OnlyTheWorst, settings.SoundInRaces));
        // Whoever hears nothing on his first laps shall not look for a fault.
        Assert.True(stage.Shows("You hear them after three clean laps"));
        Assert.False(Open(all => all.Race.Target.Sound = true, TargetPages.Watch(laps: 6)).Shows("You hear them after three clean laps"));
        _cues.Problem = "No speaker or headset found. Plug one in, or switch it on in the Windows sound settings.";
        Assert.True(stage.Send(default).Shows("No speaker or headset found."), stage.Read());
    }

    [Fact]
    public void While_the_countdown_plays_the_red_reaches_the_line_when_the_last_tick_is_heard()
    {
        var stage = Open();
        var rest = RedAt(stage);
        _cues.Heard = stage.Clock + 1;
        stage.Click("Let me hear it");
        var line = LineAt(stage);
        Assert.NotEqual(rest, RedAt(stage));
        // It asks to be drawn again and again while it plays, and then it comes to rest.
        Assert.InRange(stage.Ui.WakeAt - stage.Clock, 0.01, 0.05);
        stage.Clock = _cues.Heard;
        Assert.InRange(RedAt(stage.Send(default)) - line, -1, 1);
        stage.Clock = _cues.Heard + 1;
        Assert.Equal(rest, RedAt(stage.Send(default)));

        static int RedAt(Stage stage) => Find(stage, command => command.Color == Theme.Standard.Brake.WithAlpha(0.7f));
        static int LineAt(Stage stage) => Find(stage, command => command.Color == UiTheme.Strong && command.Box is { Width: 2, Height: 34 });
        static int Find(Stage stage, Func<DrawCommand, bool> wanted)
        {
            foreach (var command in stage.List.Commands)
                if (command.Kind == DrawKind.Fill && wanted(command)) return command.Box.X;
            throw new InvalidOperationException(stage.Read());
        }
    }

    [Fact]
    public void Headphones_that_are_late_are_set_by_ear()
    {
        (_cues.Speaker, _cues.UsualDelay) = ("headset", 250);
        var stage = Open().Click("The last tick comes too late?");
        Assert.True(stage.Shows("250 ms"));
        var delays = stage.App.Settings.Engineer.SpeakerDelays;
        Assert.Empty(delays);
        var row = stage.Find("250 ms")!.Value;
        stage.Click(row.X - 40, row.Y + (row.Height / 2));
        Assert.InRange(Assert.Single(delays, delay => delay.Key == "headset").Value, 300, 500);
        // The next evening he sits in front of his loudspeakers.
        (_cues.Speaker, _cues.UsualDelay) = ("desk", 25);
        Assert.True(stage.Send(default).Shows("25 ms"), stage.Read());
    }

    [Fact]
    public void Before_he_has_driven_the_target_shows_how_it_takes_every_corner()
    {
        var stage = Open();
        Assert.True(stage.Shows("What the target does"));
        Assert.Equal(TargetBraking.In(_alone.Now.Lap!).Length, _alone.Now.Rows.Count);
        var (lap, braking) = (_alone.Now.Lap!, TargetBraking.In(_alone.Now.Lap!)[0]);
        var (from, slowest) = (lap.SpeedAt(braking.From) * 3.6f, lap.SpeedAt(braking.Slowest) * 3.6f);
        Assert.True(stage.Shows($"It brakes at {from:F0} km/h, is {slowest:F0} km/h at the slowest point, and takes the corner in gear {braking.Gear}."), stage.Read());
        Assert.DoesNotContain("\nYou\n", stage.Read(), StringComparison.Ordinal);
        // In miles for whoever drives in miles.
        Assert.True(Open(settings => settings.Look.MetricUnits = false).Shows($"It brakes at {from / 1.609344f:F0} mph, is {slowest / 1.609344f:F0} mph at the slowest point, and takes the corner in gear {braking.Gear}."));
    }

    /// <summary>The invented driver brakes 14 m too early for the first corner, is 8 km/h too slow in the third and has his foot down 22 m too late in the seventh. And his car is heavier.</summary>
    [Fact]
    public void Afterwards_it_says_where_the_time_is_and_why_the_most_expensive_corner_first()
    {
        var watch = TargetPages.Watch(laps: 6);
        var (stage, view) = (Open(watch: watch), watch.Now);
        var all = view.Rows.Sum(row => row.Compared!.Lost);
        Assert.True(stage.Shows($"The target is {all:0.00} s faster than your usual lap."), stage.Read());
        Assert.True(stage.Shows("everywhere alike: fuel, tyres, the car or the setup"));
        // What is written adds up to the whole, to the last hundredth.
        var parts = view.Worst.Sum(corner => Round(corner.Worth));
        Assert.Contains($"{Round(view.Worst.Sum(corner => corner.Worth)):0.00} s", stage.Read(), StringComparison.Ordinal);
        Assert.InRange(parts, 0.5, all);

        string[] faults = ["The target brakes 1", "km/h faster at the slowest point.", "The target has its foot down 2"];
        Assert.All(faults, fault => Assert.Contains(fault, stage.Read(), StringComparison.Ordinal));
        var rows = view.Rows.OrderByDescending(row => row.Compared!.Worth).Take(3).ToList();
        int[] places = [.. rows.Select(row => stage.Find(row.Name)!.Value.Y)];
        Assert.Equal(places.Order(), places);
        Assert.Equal([620, 1400, 3560], rows.Select(row => (int)(TargetStage.Turns.MinBy(turn => MathF.Abs(turn.Apex - (row.Target!.Value.Slowest * TargetStage.Length))).Apex)).Order());

        static float Round(float seconds) => MathF.Round(seconds, 2, MidpointRounding.AwayFromZero);
    }

    [Fact]
    public void A_click_on_a_corner_opens_its_graph_with_both_laps_and_the_pointer_reads_the_numbers()
    {
        var watch = TargetPages.Watch(laps: 6);
        var stage = Open(watch: watch);
        var rows = watch.Now.Rows.OrderByDescending(row => row.Compared!.Worth).ToList();
        // The most expensive one is open from the start. Three curves of each: speed, throttle and brake.
        Assert.Equal(6, Curves().Count);
        Assert.InRange(Curves()[0].Y, stage.Find(rows[0].Name)!.Value.Y, stage.Find(rows[1].Name)!.Value.Y);
        stage.Click(rows[1].Name);
        Assert.Equal(6, Curves().Count);
        Assert.InRange(Curves()[0].Y, stage.Find(rows[1].Name)!.Value.Y, stage.Find(rows[2].Name)!.Value.Y);
        Assert.True(stage.Shows("At the slowest point"));

        var curve = Curves()[0];
        stage.Move(curve.X + (curve.Width / 8), curve.Y + 20);
        Assert.Matches(@"\nYou\n\d+ km/h, gear \d\nTarget\n\d+ km/h, gear \d\n\d+ m before\n", stage.Read());

        // List<Box> Curves() => [.. stage.List.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace).Select(command => command.Box)];  // 261226-174142 CLA
        List<Box> Curves() => [.. stage.List.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace && command.Box.Y > stage.Find("The lap")!.Value.Y).Select(command => command.Box)];  // 261226-174142 CLA
    }

    [Fact]
    public void A_screen_reader_gets_the_numbers_too()
    {
        var watch = TargetPages.Watch(laps: 6);
        var stage = Open(watch: watch);
        stage.Ui.Nodes = [];
        stage.Send(default);
        string[] read = [.. stage.Ui.Nodes.Select(node => node.Name)];
        var worst = watch.Now.Rows.MaxBy(row => row.Compared!.Worth)!;
        Assert.Contains(read, text => text.StartsWith("The target lap: 1:", StringComparison.Ordinal));
        Assert.Contains(read, text => text.StartsWith($"{worst.Compared!.Worth:0.00} s. The target ", StringComparison.Ordinal));
        Assert.Contains(read, text => text.StartsWith($"{worst.Name}: at the slowest point you ", StringComparison.Ordinal));
    }

    [Fact]
    public void Against_his_own_best_lap_nobody_else_is_named()
    {
        _laps = new StandInLaps { Fitting = [_laps.Fitting[2]], Now = _laps.Fitting[2] };
        var stage = Open(watch: TargetPages.Watch(laps: 6, bought: false));
        Assert.Contains("Your best lap is ", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("On your best lap your foot was down ", stage.Read(), StringComparison.Ordinal);
        Assert.DoesNotContain("The target ", stage.Read(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ghost")]
    [InlineData("reference")]
    [InlineData("blap")]
    [InlineData("VRS")]
    [InlineData("coach")]
    [InlineData("brake point")]
    [InlineData("beep")]
    [InlineData("headphones")]
    [InlineData("ibt")]
    public void The_search_finds_it_by_the_words_of_other_programs(string word)
    {
        var stage = Open().Open("Home").Click("Find a setting").Type(word);
        Assert.False(stage.Shows("Nothing found."));
        // Assert.Contains("Target lap", stage.Read(), StringComparison.Ordinal);  // 261226-174142 CLA
        Assert.Contains("Overlays", stage.Read(), StringComparison.Ordinal);  // 261226-174142 CLA
    }
}
