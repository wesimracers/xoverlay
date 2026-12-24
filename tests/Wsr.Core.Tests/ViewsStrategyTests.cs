using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ViewsStrategyTests : IClassFixture<ViewsStrategyTests.OneRace>
{
    private static readonly StrategyOverlay Overlay = new();
    private readonly ViewsStage _stage;

    public ViewsStrategyTests(OneRace race) => _stage = race.Stage;

    public sealed class OneRace
    {
        internal ViewsStage Stage { get; } = new(150);
    }

    private static StopOption Plan(params PlannedStop[] stops) => new() { Stops = stops };

    private static PlannedStop Stop(int lap, float fuel = 62, char tyres = 'M') => new(lap, fuel, float.NaN, tyres);

    private RejoinForecast Back(int place, float traffic, int train = 0, Trust trust = Trust.Measured) =>
        new() { ClassPosition = place, TrafficCost = traffic, TrainAhead = train, CarAhead = _stage.Race.Info.Drivers.First(driver => driver?.ClassName == "GT3")!.CarIndex, GapAhead = 0.84f, Trust = trust };

    /// <summary>Lap 20 of 57, a stop planned on lap 24, any lap from 22 to 27 costs about the same.</summary>
    private Outlook Moment => new(20, 4, 57)
    {
        Plan = Plan(Stop(24)), Window = (22, 27), Rejoin = [Back(5, 2.2f, 4), Back(5, 1.4f), Back(4, 0.6f), Back(4, 0.6f), Back(3, 0.2f, trust: Trust.Estimated)],
    };

    private DisplayList Draw(Outlook now, OverlayStyle? style = null) => _stage.Draw(Overlay, style, (chosen, list) => StrategyOverlay.Draw(now, _stage.Race, chosen, list));

    private string[] Rows(Outlook now) => ViewsStage.Rows(Draw(now));

    [Fact]
    public void Before_anything_is_known_there_are_only_the_lap_numbers()
    {
        var rows = Rows(new Outlook(3, -1, -1));
        Assert.Equal(["--", "The plan comes after a few laps", "3|4|5|6|7|8|9|10|11|12|13|14|15|16|17"], rows);
        Assert.False(new StrategyOverlay().HasData(new OverlayContext(new RaceState(Knowledge.NoKnowledge.Instance))));
        Assert.True(Overlay.HasData(_stage.Context));
    }

    [Fact]
    public void While_he_arranges_the_overlays_it_shows_an_example_until_there_is_a_plan()
    {
        _stage.Context.Example = true;
        var rows = ViewsStage.Rows(_stage.Draw(Overlay));
        _stage.Context.Example = false;
        Assert.StartsWith("A|ANY LAP", rows[0]);
        Assert.Contains(rows, row => row.Contains("behind 4 "));
        Assert.Contains(rows, row => row.StartsWith("SKIP A STOP"));
    }

    [Fact]
    public void The_lap_of_the_stop_stands_beside_the_present_one_with_what_comes_after_it()
    {
        var rows = Rows(Moment);
        Assert.Equal("ANY LAP 22-27", rows[0]);
        Assert.Equal("L24|~P3|clean air|62 L|M", Joined(rows[1]));
        Assert.Equal("NOW|P5|behind 4 GT3", rows[2]);
    }

    [Fact]
    public void An_estimate_carries_its_sign_and_an_unknown_place_is_no_number()
    {
        Assert.Contains("~", Rows(Moment)[1]);
        Assert.DoesNotContain("~", Rows(Moment)[2]);
        Assert.StartsWith("L24|--|", Rows(Moment with { Rejoin = [] })[1]);
    }

    [Theory]
    [InlineData(0.49f, 4, "clean air")]
    [InlineData(0.6f, 4, "behind 4 GT3")]
    [InlineData(0.6f, 0, "0.8 s behind GT3")]
    [InlineData(float.NaN, 0, "0.8 s behind GT3")]
    public void It_says_how_free_the_road_is_after_the_stop(float cost, int train, string words) => Assert.EndsWith("|" + words, Rows(Moment with { Rejoin = [Back(5, cost, train)] })[2]);

    [Fact]
    public void The_window_shrinks_with_the_laps_and_ends_in_box_this_lap()
    {
        Assert.Equal("ANY LAP 23-27", Rows(Moment with { Lap = 23 })[0]);
        Assert.Equal("BOX THIS LAP", Rows(Moment with { Lap = 24 })[0]);
        Assert.Equal("BOX L24", Rows(Moment with { Window = (24, 24) })[0]);
        // Now and the next lap are compared then.
        var rows = Rows(Moment with { Lap = 24 });
        Assert.StartsWith("NOW|P5|behind 4 GT3", rows[1]);
        Assert.StartsWith("L25|P5|0.8 s behind GT3", rows[2]);
    }

    [Fact]
    public void A_stop_that_was_made_is_over_and_one_that_was_missed_is_grey_until_there_is_a_new_plan()
    {
        var two = Moment with { Plan = Plan(Stop(24), Stop(41, 40, '\0')), Window = (0, 0) };
        // He came in one lap early: the old plan must not send him in again.
        Assert.Equal("BOX L41", Rows(two with { Lap = 24, Stopped = 23 })[0]);
        Assert.Equal("BOX L41", Rows(two with { Lap = 25, Stopped = 24 })[0]);
        Assert.Contains("40 L|no tyres", Rows(two with { Lap = 25, Stopped = 24 })[1]);
        Assert.Equal("TO THE FLAG", Rows(two with { Lap = 42, Stopped = 41 })[0]);
        var missed = Draw(two with { Lap = 25 });
        Assert.Equal("BOX L24", ViewsStage.Texts(missed)[0]);
        Assert.Equal(Theme.Standard.Off, missed.Commands.ToArray().First(command => command.Kind == DrawKind.Text).Color);
    }

    [Fact]
    public void In_the_pit_lane_the_lap_that_ends_there_is_not_over_when_the_line_is_crossed()
    {
        Assert.Equal(24, (Moment with { Lap = 25 }).InTheLane().Lap);
        Assert.Equal(26, (Moment with { Lap = 26 }).InTheLane().Lap);
    }

    [Fact]
    public void Units_follow_the_driver_and_energy_takes_the_place_of_fuel()
    {
        var gallons = _stage.Style(Overlay, look: new LookSettings { MetricUnits = false });
        // 62 L are 16.38 gal: less than what is needed would end the race.
        Assert.Contains("16.4 gal|M", ViewsStage.Rows(Draw(Moment, gallons))[1]);
        Assert.Contains("|63 L|", Rows(Moment with { Plan = Plan(Stop(24, 62.2f)) })[1]);
        var rows = Rows(Moment with { Plan = Plan(new PlannedStop(24, 30, 63.3f, 'M')) });
        Assert.Contains("NRG|64%|M", rows[1]);
        Assert.DoesNotContain(rows, row => row.Contains("30 L"));
    }

    [Fact]
    public void Every_stop_of_the_next_laps_stands_out_in_the_strip()
    {
        var list = Draw(Moment with { Plan = Plan(Stop(24), Stop(33), Stop(45)), Window = (24, 24) });
        var white = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && command.Color == Theme.Standard.Panel).Select(command => list.TextOf(command).ToString());
        Assert.Equal(["24", "33"], white);
    }

    [Fact]
    public void The_strip_ends_with_the_race()
    {
        var rows = Rows(Moment with { Lap = 52, Stopped = 40, Plan = Plan(), Next = [new(NextKind.LastLap, 56, 56, -1)] });
        Assert.Contains("52|53|54|55|56", rows);
        // Not sure enough for a flag: the lap that may come is there.
        Assert.Contains("52|53|54|55|56|57", Rows(Moment with { Lap = 52, Stopped = 40, Plan = Plan() }));
    }

    [Fact]
    public void A_door_says_how_long_it_is_open_and_the_last_two_laps_in_words()
    {
        Door[] doors = [new(DoorKind.SkipAStop, 20, 22.4f, 0.031f, -1), new(DoorKind.CoverRival, 21, 9, float.NaN, _stage.CarAt(2)), new(DoorKind.OtherTyres, 28, 14, float.NaN, -1)];
        var rows = Rows(Moment with { Doors = doors })[^3..];
        Assert.Equal(["SKIP A STOP|save 3%|~22 s|this lap", "COVER P2|~9 s|next lap", "WET TYRES|~14 s|decide by L28"], rows.Select(Joined));
        Assert.Equal(Theme.Standard.Caution, ColorOf("this lap", Draw(Moment with { Doors = doors })));
    }

    /// <summary>The sign of an estimate may be a text of its own.</summary>
    private static string Joined(string row) => row.Replace("~|", "~");

    private static Rgba ColorOf(string text, DisplayList list) => list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual(text)).Color;

    [Fact]
    public void Free_rows_show_the_other_plans_and_then_what_he_wants_to_be_told()
    {
        var now = Moment;
        var other = Plan(Stop(22), Stop(38)) with { Cost = 4.4f };
        // The strategist works everything out anew with every lap: a plan is known by its stops.
        now = now with { Letters = [('A', Plan(Stop(24))), ('B', other)], Orders = [new(OrderWhen.OnLap, 31, "gap-ahead"), new(OrderWhen.GapUnder, 2, Side: Side.Behind), new(OrderWhen.RainStarts)] };
        var rows = Rows(now);
        Assert.StartsWith("A|ANY LAP", rows[0]);
        Assert.Equal("B|2 stops, L22|~+4 s", Joined(rows[^2]));
        Assert.Equal("gap behind under 2.0 s, rain", rows[^1]);
        // The same words as for a button that asks for it.
        Assert.Contains("gap ahead", rows);
    }

    [Fact]
    public void The_driver_sees_how_hard_to_drive_and_why()
    {
        string First(GoalKind kind, GoalReason why, int car = -1, float ahead = 35, float behind = 53, float amount = float.NaN) => Rows(Moment with { Goal = new(kind, why, car, ahead, behind, amount, 18) })[0];
        Assert.Equal("ANY LAP 22-27|HOLD|35 s / 53 s", First(GoalKind.Hold, GoalReason.NobodyNear));
        Assert.Equal("ANY LAP 22-27|HOLD|53 s behind", First(GoalKind.Hold, GoalReason.NobodyNear, ahead: float.NaN));
        Assert.Equal("ANY LAP 22-27|PUSH|P2 is in reach", First(GoalKind.Push, GoalReason.CarAheadIsInReach, _stage.CarAt(2)));
        Assert.Equal("ANY LAP 22-27|SAVE|0.12 L a lap", First(GoalKind.Save, GoalReason.SavingSkipsAStop, amount: 0.12f));
    }

    /// <summary>Whatever the strategist says, in every size and with letters that are wider: nothing covers anything, nothing is cut off.</summary>
    [Fact]
    public void Nothing_covers_or_cuts_anything_in_a_thousand_moments()
    {
        var random = new Random(5);
        var cars = Enumerable.Range(0, _stage.Frame.CarCount).ToArray();
        var faults = new List<string>();
        foreach (var pixels in new[] { 11, 15, 19, 34 })
        {
            var style = _stage.Style(Overlay, pixels);
            for (var i = 0; i < 250; i++)
            {
                var lap = random.Next(1, 180);
                var list = Draw(Anything(lap), style);
                faults.AddRange(_stage.Faults(list).Select(fault => $"{pixels} px, lap {lap}: {fault}"));
                var texts = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => (Text: list.TextOf(command).ToString(), Ink: Ink(command, list))).ToArray();
                for (var one = 0; one < texts.Length; one++)
                    for (var two = one + 1; two < texts.Length; two++)
                        if (texts[one].Ink.Overlaps(texts[two].Ink)) faults.Add($"{pixels} px, lap {lap}: {texts[one]} covers {texts[two]}");
            }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults.Distinct().Take(20)));

        Outlook Anything(int lap)
        {
            PlannedStop Some() => new(lap + random.Next(0, 30), random.Next(0, 120), random.Next(3) == 0 ? random.Next(1, 101) : float.NaN, "\0SMHWD"[random.Next(6)]);
            var plan = random.Next(8) == 0 ? null : Plan([.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => Some()).OrderBy(stop => stop.Lap)]) with { Cost = random.Next(0, 9) };
            return new Outlook(lap, random.Next(-1, lap), random.Next(3) == 0 ? -1 : lap + random.Next(0, 40))
            {
                Plan = plan, Window = random.Next(3) == 0 ? (-1, -1) : (lap + random.Next(-4, 12), lap + random.Next(0, 25)), NetPosition = random.Next(0, 61),
                Rejoin = [.. Enumerable.Range(0, random.Next(0, 9)).Select(_ => Back(random.Next(0, 61), random.NextSingle() * 2, random.Next(0, 13), (Trust)random.Next(0, 4)) with { GapAhead = random.NextSingle() * 60 })],
                Next = [.. Enumerable.Range(0, random.Next(0, 9)).Select(_ => lap + random.Next(-6, 18)).Select(first => new NextMark((NextKind)random.Next(0, 6), first, first + random.Next(-1, 12), cars[random.Next(cars.Length)]))],
                Doors = [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => new Door((DoorKind)random.Next(0, 5), lap + random.Next(0, 16), random.Next(5, 200), random.Next(2) == 0 ? float.NaN : random.NextSingle() * 0.08f, cars[random.Next(cars.Length)]))],
                Letters = plan is null ? [] : [('A', plan), ('B', Plan(Some(), Some()) with { Cost = random.Next(0, 90) }), ('C', Plan(Some()))],
                Goal = new((GoalKind)random.Next(0, 4), (GoalReason)random.Next(1, 7), cars[random.Next(cars.Length)], random.Next(2) == 0 ? float.NaN : random.Next(0, 200), random.Next(0, 200), random.NextSingle(), lap),
                Orders = [.. Enumerable.Range(0, random.Next(0, 3)).Select(_ => new Order((OrderWhen)random.Next(0, 12), lap + random.Next(0, 14), "gap-ahead", (Side)random.Next(0, 4)))],
            };
        }

        Box Ink(DrawCommand command, DisplayList list)
        {
            var font = _stage.Fonts.ById(command.Resource);
            var width = Math.Min(command.Box.Width, (int)font.Measure(list.TextOf(command)));
            var x = command.Align switch { TextAlign.Right => command.Box.Right - width, TextAlign.Center => command.Box.X + ((command.Box.Width - width) / 2), _ => command.Box.X };
            return new Box(x, command.Box.Y + ((command.Box.Height - font.CapHeight) / 2), width, font.CapHeight);
        }
    }

    [Fact]
    public void It_is_painted_once_per_lap_and_leaves_no_garbage()
    {
        var stage = new ViewsStage(60);
        var (pictures, laps, last) = (0, 0, Array.Empty<ulong>());
        var lap = stage.Frame.PlayerCar.Lap;
        stage.Run(460, () =>
        {
            if (stage.Frame.PlayerCar.Lap != lap) (laps, lap) = (laps + 1, stage.Frame.PlayerCar.Lap);
            ulong[] now = [.. stage.Draw(Overlay).Commands.ToArray().Select(command => command.Hash)];
            if (now.SequenceEqual(last)) return;
            (pictures, last) = (pictures + 1, now);
        });
        Assert.InRange(laps, 3, 6);
        Assert.InRange(pictures, laps, laps + 3);
        var now = Moment with { Doors = [new(DoorKind.CoverRival, 21, 9, 0.03f, 2)], Next = [new(NextKind.RivalStop, 21, 23, 3)], Orders = [new(OrderWhen.GapUnder, 2)], Goal = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, 0, 1) };
        _stage.AssertNoGarbage(Overlay, (style, list) => StrategyOverlay.Draw(now, _stage.Race, style, list));
        _stage.AssertNoGarbage(Overlay);
    }
}
