using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>How the Now panel and its small neighbours are drawn, in every state they have.</summary>
public sealed class CockpitPictureTests
{
    private static readonly OverlaySettings Everything = new() { Options = { ["lap"] = "on", ["last-race"] = "on" } };

    internal static IEnumerable<(string Title, Overlay Overlay, CockpitStage Stage, OverlaySettings? Settings)> All() =>
        CockpitStage.Moments().Select(moment => (moment.Title, (Overlay)new NowOverlay(), moment.Stage, (OverlaySettings?)null)).Concat(CockpitStage.Signs());

    [Fact]
    public void No_word_and_no_number_is_cut_off_in_any_size()
    {
        foreach (var (title, overlay, stage, settings) in All())
            foreach (var size in (float[])[11, 13, 15, 18.5f, 22.5f, 30])
                Assert.True(CockpitStage.CutOff(stage.Draw(overlay, size, settings)) is [], $"{title} at {size}: {string.Join(", ", CockpitStage.CutOff(stage.Draw(overlay, size, settings)))}");
    }

    [Fact]
    public void The_narrow_panel_still_says_everything_in_its_top_line()
    {
        var (narrow, missing) = (new OverlaySettings { Options = { ["width"] = "70" } }, new List<string>());
        foreach (var (title, stage) in CockpitStage.Moments())
        {
            var list = stage.Draw(new NowOverlay(), 15, narrow);
            foreach (var cut in CockpitStage.CutOff(list))
                if (list.Commands.ToArray().Any(command => command.Kind == DrawKind.Text && command.Box.Bottom < list.Height / 2 && list.TextOf(command).SequenceEqual(cut))) missing.Add($"{title}: {cut}");
        }
        Assert.Equal([], missing);
    }

    [Fact]
    public void Nothing_is_written_over_anything_else()
    {
        foreach (var (title, overlay, stage, settings) in All())
            foreach (var size in (float[])[11, 15, 22.5f, 30])
                Assert.True(CockpitStage.Covered(stage.Draw(overlay, size, settings)) is [], $"{title} at {size}");
        foreach (var (title, stage) in CockpitStage.Moments())
            foreach (var width in (string[])["70", "150"])
                Assert.True(CockpitStage.Covered(stage.Draw(new NowOverlay(), 15, new OverlaySettings { Options = { ["width"] = width } })) is [], $"{title}, {width}% wide");
    }

    [Fact]
    public void Everything_stays_inside_of_its_window()
    {
        foreach (var (title, overlay, stage, settings) in All())
        {
            var list = stage.Draw(overlay, 15, settings);
            foreach (var command in list.Commands.ToArray())
                Assert.True(command.Kind == DrawKind.Text || new Box(0, 0, list.Width, list.Height).Union(command.Box) == new Box(0, 0, list.Width, list.Height), $"{title}: {command.Kind} {command.Box}");
        }
    }

    /// <summary>Every repainted place costs smoothness. The seconds have the same room for one digit as for two, so nothing beside them moves.</summary>
    [Fact]
    public void When_the_seconds_run_down_only_they_change()
    {
        var stage = new CockpitStage();
        var (overlay, dirty) = (new NowOverlay(), new DirtyRegion());
        var topic = NowTopic.None with { Kind = NowKind.FasterBehind, Car = 0, Count = 2, Seconds = 10, Place = new Place(PlaceKind.Turn, 9, "", 0.6f), Value = 1 };
        var before = stage.Topic(topic).Draw(overlay);
        foreach (var seconds in (float[])[9, 8, 1, 0])
        {
            var after = stage.Topic(topic with { Seconds = seconds }).Draw(overlay);
            dirty.Compare(before, after);
            Assert.Equal(1, dirty.Count);
            Assert.InRange(dirty.Area, 1, before.Width * before.Height / 15);
            before = after;
        }
    }

    [Fact]
    public void The_same_moment_is_the_same_picture()
    {
        var dirty = new DirtyRegion();
        foreach (var (title, overlay, stage, settings) in All())
        {
            var style = CockpitStage.Dress(overlay, stage.Info, 15, settings);
            stage.Draw(overlay, style, new DisplayList());
            dirty.Compare(stage.Draw(overlay, style, new DisplayList()), stage.Draw(overlay, style, new DisplayList()));
            Assert.True(dirty.IsEmpty, title);
        }
    }

    [Fact]
    public void Only_lines_with_something_on_them_hide_the_game()
    {
        var panel = new NowOverlay();
        var stage = new CockpitStage().Calm().Topic(NowTopic.None);
        Assert.Equal(0, stage.Draw(panel).Count);
        var quiet = stage.Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4)).Draw(panel);
        Assert.Equal("HOLD | 35 s / 53 s", CockpitStage.TextsOf(quiet));
        Assert.All(quiet.Commands.ToArray(), command => Assert.True(command.Box.Y >= quiet.Height * 6 / 10));
        // The engineer speaks: the middle line comes, the top line stays free.
        var speaks = stage.Says("Hold this pace, you have room.").Draw(panel);
        Assert.Equal("Hold this pace, you have room. | HOLD | 35 s / 53 s", CockpitStage.TextsOf(speaks));
        Assert.All(speaks.Commands.ToArray(), command => Assert.True(command.Box.Y >= quiet.Height * 3 / 10));
        // A topic without more words is one line, and no hole is left between it and the lower one.
        var topic = NowTopic.None with { Kind = NowKind.FasterBehind, Car = 0, Count = 2, Seconds = 8, Value = 1 };
        Assert.Equal((0, quiet.Height), Ground(stage.Says().Topic(topic).Draw(panel)));
        var alone = Ground(new CockpitStage().Calm().Topic(topic).Draw(panel));
        Assert.Equal(0, alone.Top);
        Assert.InRange(alone.Bottom, quiet.Height * 0.4, quiet.Height * 0.55);
        // After six seconds he has read it.
        Assert.Equal("HOLD | 35 s / 53 s", CockpitStage.TextsOf(stage.Says("Hold this pace, you have room.").Run(12).Calm().Topic(NowTopic.None).Draw(panel)));

        static (int Top, int Bottom) Ground(DisplayList list)
        {
            var whole = list.Commands.ToArray().Select(command => command.Box).Aggregate((one, other) => one.Union(other));
            return (whole.Y, whole.Bottom);
        }
    }

    [Fact]
    public void The_middle_line_belongs_to_the_engineer_as_long_as_he_has_something_to_say()
    {
        var panel = new NowOverlay();
        var stage = new CockpitStage().Calm().Topic(NowTopic.None with { Kind = NowKind.Fight, Car = 8, Seconds = 0.8f, Value = 4, Place = new Place(PlaceKind.Turn, 5, "", 0.3f) });
        Assert.Equal("P4 | ahead | 0.8 s | you are quicker in T5", CockpitStage.TextsOf(stage.Draw(panel)));
        Assert.Equal("P4 | ahead | 0.8 s | 62 L and new dry tyres? | TAP | set it", CockpitStage.TextsOf(stage.Says(proposal: "62 L and new dry tyres?", tap: "set it").Draw(panel)));
        Assert.Equal("P4 | ahead | 0.8 s | listening", CockpitStage.TextsOf(stage.Says("He stops first.", listens: true).Draw(panel)));
        // What proves a sentence stands there instead of the sentence, which he has just heard.
        var proof = stage.Says("He stops first.", proof: ["gap 6.4 s", "tread 62% (3 laps)"]).Draw(panel);
        Assert.Equal("P4 | ahead | 0.8 s | gap 6.4 s | tread 62% (3 laps)", CockpitStage.TextsOf(proof));
        var inks = proof.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).ToDictionary(command => proof.TextOf(command).ToString(), command => command.Color);
        Assert.NotEqual(inks["gap 6.4 s"], inks["tread 62% (3 laps)"]);
    }

    /// <summary>In braking zones and corners the driver must not see anything move, except when he has to do something.</summary>
    [Fact]
    public void While_he_is_busy_only_the_topic_changes()
    {
        var (panel, stage, busy, before) = (new NowOverlay(), new CockpitStage(seconds: 200), 0, "");
        var wasBusy = false;
        for (var i = 0; i < 600; i++)
        {
            stage.Says($"Sentence {i}", tap: $"tap {i}").Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, i, i, float.NaN, 4)).Run(0.1).Topic(NowTopic.None);
            var now = CockpitStage.TextsOf(stage.Draw(panel));
            if (wasBusy && stage.Race.Track.Busy)
            {
                Assert.Equal(before, now);
                busy++;
            }
            (before, wasBusy) = (now, stage.Race.Track.Busy);
        }
        Assert.True(busy > 100 || !stage.Race.Track.Ready);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Any_name_and_any_class_fits(Sim sim)
    {
        string[] names = ["", "W", "\u5C71\u7530 \u592A\u90CE", "Maximilian-Alexander von und zu Hohenstein-Wittelsbach III", "\u0410\u043B\u0435\u043A\u0441\u0435\u0439 \U0001F3CE", "|||"];
        var stage = new CockpitStage(sim, 90, info => info with { Drivers = [.. info.Drivers.Select((driver, i) => driver is null ? null : driver with { Name = names[i % names.Length], ClassName = i % 2 == 0 ? "" : names[^(1 + (i % 5))] })] });
        for (var car = 0; car < stage.Info.Drivers.Count; car++)
        {
            var list = stage.Topic(NowTopic.None with { Kind = NowKind.FasterBehind, Car = car, Count = 12, Seconds = 11, Place = new Place(PlaceKind.StraightAfterTurn, 19, "", 0.6f), Value = 1 }).Draw(new NowOverlay());
            Assert.Empty(CockpitStage.CutOff(list));
            stage.Game = frame => frame.Flags = TrackFlags.Blue;
            Assert.Empty(CockpitStage.CutOff(stage.Run(0.4).Draw(new AlertsOverlay())));
        }
    }

    /// <summary>White letters over a white sky are no letters: whatever is written has something dark or coloured of ours behind it.</summary>
    [Fact]
    public void A_see_through_overlay_can_be_read_over_a_bright_sky()
    {
        foreach (var (title, overlay, stage, settings) in All())
        {
            var list = stage.Draw(overlay, 15, new OverlaySettings { SeeThrough = true, Options = settings?.Options ?? [] });
            Assert.Equal(0, list.Background.A);
            var grounds = new List<Box>();
            foreach (var command in list.Commands.ToArray())
            {
                if (command.Kind == DrawKind.Fill) grounds.Add(command.Box);
                var middle = new Box(command.Box.X + (command.Box.Width / 2), command.Box.Y + (command.Box.Height / 2), 1, 1);
                if (command.Kind == DrawKind.Text) Assert.True(grounds.Exists(ground => ground.Intersect(middle) == middle), $"{title}: {list.TextOf(command)}");
            }
        }
    }

    /// <summary>What rivals could read on the stream: the plan is only for the driver, a nearly empty tank not for them.</summary>
    [Fact]
    public void The_plan_stays_with_the_driver()
    {
        Assert.Equal(Audience.DriverOnly, new NowOverlay().Spec.Audience);
        Assert.Equal(Audience.NotRivals, new AlertsOverlay().Spec.Audience);
        Assert.All((Overlay[])[new DeltaOverlay(), new RadarOverlay(), new InputsOverlay(), new WindOverlay(), new RpmOverlay()], overlay => Assert.Equal(Audience.Everybody, overlay.Spec.Audience));
    }

    [Fact]
    public void While_he_arranges_his_screen_each_one_shows_an_example()
    {
        foreach (var overlay in (Overlay[])[new NowOverlay(), new AlertsOverlay(), new RadarOverlay()])
        {
            var stage = new CockpitStage().Topic(NowTopic.None);
            Assert.Equal(0, stage.Draw(overlay).Count);
            stage.Context.Example = true;
            Assert.True(stage.Draw(overlay).Count > 0, overlay.Spec.Id);
        }
        Assert.Equal(4, new CockpitStage().Draw(new DeltaOverlay(), 15, Everything).Commands.ToArray().Count(command => command.Kind == DrawKind.Text) - 1);
    }
}
