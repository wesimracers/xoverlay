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
    private Outlook Moment => new(20, 57)
    {
        Plan = Plan(Stop(24)), Window = (22, 27), Rejoin = [Back(5, 2.2f, 4), Back(5, 1.4f), Back(4, 0.6f), Back(4, 0.6f), Back(3, 0.2f, trust: Trust.Estimated)],
    };

    private DisplayList Draw(Outlook now, OverlayStyle? style = null) => _stage.Draw(Overlay, style, (chosen, list) => StrategyOverlay.Draw(now, _stage.Race, chosen, list));

    private string[] Rows(Outlook now) => ViewsStage.Rows(Draw(now));

    [Fact]
    public void Before_anything_is_known_there_are_only_the_lap_numbers()
    {
        var rows = Rows(new Outlook(3, -1));
        Assert.Equal(["NO PLAN YET", "It needs a few clean laps", "3|4|5|6|7|8|9|10|11|12|13|14|15|16|17"], rows);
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
        Assert.Equal("ANY LAP 22–27", rows[0]);
        Assert.Equal("L24|~P3|clean air|62 L|M", Joined(rows[1]));
        Assert.Equal("NOW|P5|behind 4 GT3", rows[2]);
    }

    [Fact]
    public void An_estimate_carries_its_sign_and_of_an_unknown_place_nothing_is_said()
    {
        Assert.Contains("~", Rows(Moment)[1]);
        Assert.DoesNotContain("~", Rows(Moment)[2]);
        // Nobody can look at a lap so far away: then it helps to know how far.
        Assert.Equal(["L24|in 4 laps|62 L|M", "20|21|22|23|24|25|26|27|28|29|30|31|32|33|34"], Rows(Moment with { Rejoin = [] })[1..]);
        Assert.Equal("L24|next lap|62 L|M", Rows(Moment with { Lap = 23, Rejoin = [] })[1]);
        Assert.Equal("62 L|M", Rows(Moment with { Lap = 24, Rejoin = [] })[1]);
    }

    /// <summary>"Behind P2" would be behind the second one in the race.</summary>
    [Fact]
    public void A_class_does_not_look_like_a_place()
    {
        var lmp2 = _stage.Race.Info.Drivers.First(driver => driver?.ClassName == "LMP2")!.CarIndex;
        Assert.EndsWith("|0.8 s behind LMP2", Rows(Moment with { Rejoin = [Back(5, 2) with { CarAhead = lmp2 }] })[2]);
        Assert.EndsWith("|behind 3 LMP2", Rows(Moment with { Rejoin = [Back(5, 2, 3) with { CarAhead = lmp2 }] })[2]);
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
        Assert.Equal("ANY LAP 23–27", Rows(Moment with { Lap = 23 })[0]);
        Assert.Equal("BOX THIS LAP", Rows(Moment with { Lap = 24 })[0]);
        Assert.Equal("BOX L24", Rows(Moment with { Window = (24, 24) })[0]);
        // Now and the next lap are compared then.
        var rows = Rows(Moment with { Lap = 24 });
        Assert.StartsWith("NOW|P5|behind 4 GT3", rows[1]);
        Assert.StartsWith("L25|P5|0.8 s behind GT3", rows[2]);
    }

    /// <summary>He has pulled the panel high. The rows get air, and a sign with a word stays a sign: "BOX THIS LAP" was a yellow block, half as high as wide.</summary>
    [Fact]
    public void In_high_rows_the_yellow_sign_of_the_call_keeps_its_shape()
    {
        Assert.Equal(Sign(1).Height, Sign(3).Height);
        Assert.True(Sign(3).Y > Sign(1).Y);

        Box Sign(float high) => Draw(Moment with { Lap = 24 }, _stage.Style(Overlay, settings: new OverlaySettings { High = high })).Commands.ToArray().First(command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Caution).Box;
    }

    /// <summary>The engineer waits twenty seconds with such a call, and what stands here on yellow is his.</summary>
    [Fact]
    public void A_stop_that_the_plan_has_only_just_thought_of_is_no_call_yet()
    {
        var now = Moment with { Lap = 24, CallsIn = false };
        Assert.Equal("ANY LAP 24\u201327", Rows(now)[0]);
        Assert.Equal("BOX L24", Rows(now with { Window = (24, 24) })[0]);
        Assert.DoesNotContain(Draw(now).Commands.ToArray(), command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Caution && command.Box.Y < 20);
    }

    /// <summary>In the first laps of a full-course yellow a stop would cost a penalty, and the voice says "stay out".</summary>
    [Fact]
    public void Nobody_is_called_into_a_closed_pit_lane()
    {
        int Calls(Outlook now) => Draw(now).Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Caution);
        var last = Moment with { Lap = 24 };
        Assert.Equal(("BOX THIS LAP", 2), (Rows(last)[0], Calls(last)));
        Assert.Equal(("PITS CLOSED", 0), (Rows(last with { PitsClosed = true })[0], Calls(last with { PitsClosed = true })));
        // Behind a closed lane the strategist calls nobody in, see StrategyDesk.CallsIn.
        Assert.Equal("PITS CLOSED", Rows(last with { PitsClosed = true, CallsIn = false })[0]);
        // It only matters on the lap of the stop.
        Assert.Equal("ANY LAP 22–27", Rows(Moment with { PitsClosed = true })[0]);
    }

    [Fact]
    public void A_stop_that_was_missed_is_grey_until_there_is_a_new_plan()
    {
        var missed = Draw(Moment with { Lap = 25 });
        Assert.Equal("BOX L24", ViewsStage.Texts(missed)[0]);
        Assert.Equal(Theme.Standard.Off, missed.Commands.ToArray().First(command => command.Kind == DrawKind.Text).Color);
        Assert.Contains("40 L|no tyres", Rows(Moment with { Plan = Plan(Stop(26, 40, '\0')) })[1]);
        // The order on the card takes them, and the engineer says so.
        Assert.Contains("40 L|new tyres", Rows(Moment with { Plan = Plan(Stop(26, 40, '\0')), TyresAreFree = true })[1]);
        Assert.Equal("TO THE FLAG", Rows(Moment with { Plan = Plan() })[0]);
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
        var rows = Rows(Moment with { Plan = Plan(new PlannedStop(24, 30, 64, 'M')) });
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
        var rows = Rows(Moment with { Lap = 52, Plan = Plan(), Next = [new(NextKind.LastLap, 56, 56, -1)] });
        Assert.Contains("52|53|54|55|56", rows);
        // Not sure enough for a flag: the lap that may come is there.
        Assert.Contains("52|53|54|55|56|57", Rows(Moment with { Lap = 52, Plan = Plan() }));
        // The forecast can be wrong. The running lap is always there.
        Assert.Contains("58", Rows(Moment with { Lap = 58, Plan = Plan() }));
    }

    [Fact]
    public void A_chance_says_what_it_is_worth_and_until_when_and_leaves_when_it_is_gone()
    {
        Door[] doors = [new(DoorKind.SkipAStop, 20, 22.4f, 0.031f), new(DoorKind.LongerStint, 21, 9, float.NaN), new(DoorKind.OtherTyres, 28, 14, float.NaN)];
        var list = Draw(Moment with { Doors = doors });
        // Minus is faster, as in every table.
        Assert.Equal(["SKIP A STOP|save 3%|~−22 s|this lap", "LONGER STINT|~−9 s|until L21", "WET TYRES|~−14 s|decide by L28"], ViewsStage.Rows(list)[^3..].Select(Joined));
        // The last two laps stand on a plate of the colour that says "now".
        Assert.Equal(2, list.Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Caution));
        Assert.Equal((Theme.Standard.Panel, Theme.Standard.Panel, Theme.Standard.Text), (ColorOf("this lap", list), ColorOf("until L21", list), ColorOf("decide by L28", list)));
        // At the line the strategist needs a moment: until then nobody is offered what he cannot have any more.
        Assert.Equal(["LONGER STINT|~−9 s|this lap", "WET TYRES|~−14 s|decide by L28"], Rows(Moment with { Lap = 21, Doors = doors })[^2..].Select(Joined));
    }

    [Fact]
    public void Who_does_not_know_what_is_on_does_not_name_the_other_tyres()
    {
        var stage = new ViewsStage(0) { Edit = frame => Array.ForEach(Enumerable.Range(0, frame.CarCount).ToArray(), car => frame.Cars[car].Tyre = TyreMark.Unknown) };
        stage.Run(40);
        Assert.Contains("OTHER TYRES", ViewsStage.Texts(stage.Draw(Overlay, compose: (style, list) => StrategyOverlay.Draw(Moment with { Doors = [new(DoorKind.OtherTyres, 28, 14, float.NaN)] }, stage.Race, style, list))));
    }

    /// <summary>The sign of an estimate may be a text of its own.</summary>
    private static string Joined(string row) => row.Replace("~|", "~");

    private static Rgba ColorOf(string text, DisplayList list) => list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual(text)).Color;

    [Fact]
    public void Free_rows_show_the_other_plans_and_then_what_he_wants_to_be_told()
    {
        // The strategist works everything out anew with every lap: laps, litres and even a set of tyres can move, the idea stays.
        var (inUse, other) = (Plan(Stop(24, 61.3f)), Plan(Stop(22), Stop(38, 40, '\0')) with { Cost = 4.4f });
        var now = Moment with
        {
            Plan = inUse, Options = [inUse, other, Plan(Stop(21), Stop(30), Stop(40)) with { Cost = 9 }], Letters = [('A', Plan(Stop(25))), ('B', Plan(Stop(19), Stop(36)))],
            Orders = [new(OrderWhen.OnLap, 31, "gap-ahead"), new(OrderWhen.GapUnder, 2, Side: Side.Behind), new(OrderWhen.RainStarts)],
        };
        var rows = Rows(now);
        Assert.StartsWith("A|ANY LAP", rows[0]);
        // Nobody has agreed on three stops, so there is no letter for it and no row.
        Assert.Equal(["B|2 stops, L22|~+4 s", "gap behind under 2.0 s, rain"], rows[^2..].Select(Joined));
        // The same words as for a button that asks for it.
        Assert.Contains("gap ahead", rows);
    }

    [Fact]
    public void A_reminder_in_some_laps_stands_on_its_lap()
    {
        var stage = new ViewsStage(150);
        Assert.True(stage.Race.Orders.Add(new Order(OrderWhen.InLaps, 3, "fuel")));
        Assert.True(stage.Race.Orders.Add(new Order(OrderWhen.InMinutes, 5, "tyres")));
        var list = stage.Draw(Overlay);
        Box Of(string text) => list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual(text)).Box;
        var bell = list.Commands.ToArray().First(command => command.Kind == DrawKind.Shape && command.Color == Theme.Standard.Text).Box;
        Assert.InRange(bell.X, Of($"{stage.Frame.PlayerCar.Lap + 3}").X, Of($"{stage.Frame.PlayerCar.Lap + 3}").Right);
        Assert.Equal(bell.Y - 2, Of("fuel").Y, 2.0);
        // Nobody knows on which lap five minutes are over.
        Assert.Equal("reminder", ViewsStage.Rows(list)[^1]);
    }

    [Theory]
    [InlineData("24M 40M", 0, 'A')]
    [InlineData("41M", 1, 'A')]
    [InlineData("41", 1, 'A')]
    [InlineData("41W", 1, 'C')]
    [InlineData("30M", 0, 'D')]
    [InlineData("28M 44M", 1, 'B')]
    [InlineData("", 2, 'A')]
    [InlineData("", 3, 'B')]
    [InlineData("", 4, '\0')]
    [InlineData("41M", -1, '\0')]
    public void The_letter_stays_with_the_idea_after_every_stop(string plan, int made, char letter)
    {
        static StopOption Read(string text) => Plan([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(stop => Stop(int.Parse(stop.TrimEnd('M', 'W')), tyres: char.IsLetter(stop[^1]) ? stop[^1] : '\0'))]);
        (char, StopOption)[] agreed = [('A', Read("22M 41M")), ('B', Read("14M 28M 43M")), ('C', Read("22M 41W")), ('D', Read("30M"))];
        Assert.Equal(letter, StrategyDesk.LetterOf(Read(plan), agreed, made));
    }

    [Fact]
    public void What_the_strategist_says_in_a_race_arrives_with_the_stops_that_were_made()
    {
        var stage = new ViewsStage(150);
        var (desk, finish) = (stage.Race.Strategy, stage.Race.Finish);
        var lap = stage.Frame.PlayerCar.Lap;
        ViewsStage.Put(desk, nameof(desk.Plan), Plan(Stop(lap + 9)));
        ViewsStage.Put<IReadOnlyList<(char, StopOption)>>(desk, nameof(desk.Letters), [('A', Plan(Stop(5), Stop(20))), ('B', Plan(Stop(12)))]);
        Assert.StartsWith("B|BOX L", ViewsStage.Rows(stage.Draw(Overlay))[0]);
        // He has made his first stop, so the one that is left is the second one of plan A.
        ViewsStage.Put(stage.Race.Pits[stage.Race.Me], nameof(CarPits.Count), 1);
        Assert.StartsWith("A|BOX L", ViewsStage.Rows(stage.Draw(Overlay))[0]);
        stage.Frame.PitsOpen = false;
        Assert.True(Outlook.Of(stage.Race).PitsClosed);
        // A lap that comes with a chance of one in ten is still there.
        ViewsStage.Put(finish, nameof(finish.LapsTotal), lap + 3);
        ViewsStage.Put(finish, nameof(finish.LapsTotalSafe), lap + 4);
        Assert.Contains(string.Join('|', Enumerable.Range(lap, 5)), ViewsStage.Rows(stage.Draw(Overlay)));
    }

    [Fact]
    public void The_driver_sees_how_hard_to_drive_and_why()
    {
        string First(GoalKind kind, GoalReason why, int car = -1, float ahead = 35, float behind = 53, float amount = float.NaN) => Rows(Moment with { Goal = new(kind, why, car, ahead, behind, amount, 18) })[0];
        Assert.Equal("ANY LAP 22–27|HOLD|35 s / 53 s", First(GoalKind.Hold, GoalReason.NobodyNear));
        Assert.Equal("ANY LAP 22–27|HOLD|53 s behind", First(GoalKind.Hold, GoalReason.NobodyNear, ahead: float.NaN));
        Assert.Equal("ANY LAP 22–27|PUSH|P2 is in reach", First(GoalKind.Push, GoalReason.CarAheadIsInReach, _stage.CarAt(2)));
        Assert.Equal("ANY LAP 22–27|SAVE|0.12 L a lap", First(GoalKind.Save, GoalReason.SavingSkipsAStop, amount: 0.12f));
        Assert.Equal("ANY LAP 22–27|SAVE", First(GoalKind.Save, GoalReason.SavingSkipsAStop));
        Assert.Equal("ANY LAP 22–27|HOLD|avoid contact", First(GoalKind.Hold, GoalReason.PointsNearlyGone));
    }

    private static Box PanelOf(DisplayList list) => list.Commands[0].Box;

    /// <summary>A dark block without a word in it was half of the panel, most of the time. Where nothing stands he sees the road now, and what comes later has its place kept.</summary>
    [Fact]
    public void The_panel_ends_where_nothing_more_is_to_be_said()
    {
        Door[] doors = [new(DoorKind.SkipAStop, 26, 22, 0.03f), new(DoorKind.LongerStint, 27, 9, float.NaN), new(DoorKind.OtherTyres, 28, 14, float.NaN)];
        var (little, one, all, marked) = (Draw(Moment), Draw(Moment with { Doors = doors[..1] }), Draw(Moment with { Doors = doors }), Draw(Moment with { Next = [new(NextKind.LowSun, 22, 25, -1)] }));
        Assert.Equal(new Box(0, 0, all.Width, all.Height), PanelOf(all));
        Assert.InRange(PanelOf(little).Height, 0.4f * all.Height, 0.5f * all.Height);
        Assert.InRange(PanelOf(marked).Height, PanelOf(little).Height + 1, PanelOf(one).Height - 1);
        Assert.InRange(PanelOf(one).Height, PanelOf(marked).Height + 1, all.Height - 1);
        // What has gone at the line takes its row with it.
        Assert.Equal(PanelOf(little), PanelOf(Draw(Moment with { Lap = 27, Plan = Plan(Stop(31)), Doors = doors[..1] })));
        // Nothing moves when more comes: the first row of the choices stands where it stood.
        Assert.Equal(PlaceOf("SKIP A STOP", one), PlaceOf("SKIP A STOP", all));

        static Box PlaceOf(string text, DisplayList list) => list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual(text)).Box;
    }

    /// <summary>Whatever the strategist says, in every size and with letters that are wider: nothing covers anything, nothing is cut off, and everything stands on the panel.</summary>
    [Fact]
    public void Nothing_covers_or_cuts_anything_in_a_thousand_moments()
    {
        var random = new Random(5);
        var cars = Enumerable.Range(0, _stage.Frame.CarCount).ToArray();
        var faults = new List<string>();
        var looks = Enumerable.Range(0, 8).Select(look => new OverlaySettings { Options = { ["strip"] = look < 4 ? "on" : "off", ["choices"] = $"{look % 4}" } }).ToArray();
        // foreach (var pixels in new[] { 11, 15, 19, 34 })  // 261226-153942 CLA
        foreach (var (pixels, look) in new[] { 11, 15, 19, 34 }.SelectMany(pixels => looks.Select(look => (pixels, look))))  // 261226-153942 CLA
        {
            // var style = _stage.Style(Overlay, pixels);  // 261226-153942 CLA
            var style = _stage.Style(Overlay, pixels, settings: look);  // 261226-153942 CLA
            // for (var i = 0; i < 250; i++)  // 261226-153942 CLA
            for (var i = 0; i < 32; i++)  // 261226-153942 CLA
            {
                var lap = random.Next(10) == 0 ? random.Next(980, 1800) : random.Next(1, 180);
                var list = Draw(Anything(lap), style);
                faults.AddRange(_stage.Faults(list).Select(fault => $"{pixels} px, lap {lap}: {fault}"));
                var texts = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => (Text: list.TextOf(command).ToString(), Ink: Ink(command, list))).ToArray();
                for (var one = 0; one < texts.Length; one++)
                    for (var two = one + 1; two < texts.Length; two++)
                        if (texts[one].Ink.Overlaps(texts[two].Ink)) faults.Add($"{pixels} px, lap {lap}: {texts[one]} covers {texts[two]}");
                if (list.Commands.ToArray().Any(command => command.Box.Bottom > PanelOf(list).Bottom)) faults.Add($"{pixels} px, lap {lap}: something stands below the panel");
                if (PanelOf(list).Bottom - texts.Max(text => text.Ink.Bottom) is var free && free > 3 * style.RowHeight) faults.Add($"{pixels} px, lap {lap}: {free} pixels of the panel are empty");
            }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults.Distinct().Take(20)));

        Outlook Anything(int lap)
        {
            // Nobody plans stops in two laps one after the other.
            StopOption Some(int stops) => Plan([.. Enumerable.Range(0, stops).Select(i => new PlannedStop(lap + (i * 12) + random.Next(0, 10), random.Next(0, 120), random.Next(3) == 0 ? random.Next(1, 101) : float.NaN, "\0SMHWD"[random.Next(6)]))]) with { Cost = random.Next(0, 90) };
            var plan = random.Next(8) == 0 ? null : Some(random.Next(0, 4));
            var others = new[] { Some(2), Some(1), Some(0) };
            return new Outlook(lap, random.Next(3) == 0 ? -1 : lap + random.Next(0, 40))
            {
                Plan = plan, Options = plan is null ? [] : [plan, .. others], Window = random.Next(3) == 0 ? (-1, -1) : (lap + random.Next(-4, 12), lap + random.Next(0, 25)), NetPosition = random.Next(0, 61),
                Rejoin = [.. Enumerable.Range(0, random.Next(0, 9)).Select(_ => Back(random.Next(0, 61), random.NextSingle() * 2, random.Next(0, 13), (Trust)random.Next(0, 4)) with { GapAhead = random.Next(40) == 0 ? float.PositiveInfinity : random.NextSingle() * 60 })],
                Next = [.. Enumerable.Range(0, random.Next(0, 9)).Select(_ => lap + random.Next(-6, 18)).Select(first => new NextMark((NextKind)random.Next(0, 6), first, first + random.Next(-1, 12), cars[random.Next(cars.Length)]))],
                Doors = [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => new Door((DoorKind)random.Next(0, 3), lap + random.Next(0, 16), random.Next(5, 200), random.Next(2) == 0 ? float.NaN : random.NextSingle() * 0.08f))],
                Letters = plan is null ? [] : [('A', plan), ('B', others[0]), ('C', others[1]), ('D', others[2])],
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
        var now = Moment with { Doors = [new(DoorKind.LongerStint, 21, 9, 0.03f)], Next = [new(NextKind.RivalStop, 21, 23, 3)], Orders = [new(OrderWhen.GapUnder, 2)], Goal = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, 0, 1) };
        _stage.AssertNoGarbage(Overlay, (style, list) => StrategyOverlay.Draw(now, _stage.Race, style, list));
        _stage.AssertNoGarbage(Overlay);
    }
}
