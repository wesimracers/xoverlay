using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Scratch: every test here must fail on the code as it was handed over, if I am right.</summary>
public sealed class ViewsAttackTests
{
    private readonly ViewsStage _stage = new(150);
    private static readonly TrackPoint[] Circle = [.. Enumerable.Range(0, 400).Select(i => new TrackPoint(159 - (159 * MathF.Cos(i * MathF.Tau / 400)), 159 * MathF.Sin(i * MathF.Tau / 400)))];

    private DisplayList Map(IReadOnlyList<Corner>? corners = null, string shape = "map")
    {
        var overlay = new MapOverlay();
        return _stage.Draw(overlay, _stage.Style(overlay, settings: new OverlaySettings { Options = { ["shape"] = shape } }), (style, list) => overlay.Draw(new TrackView { Outline = Circle, Corners = corners ?? [] }, _stage.Context, style, list));
    }

    private static int Warnings(DisplayList list) => list.Commands.ToArray().Count(command => command.Kind == DrawKind.Shape && command.Resource == Shapes.TriangleUp && command.Color == Theme.Standard.Caution);

    private DisplayList Strategy(Outlook now, float pixels = 15) => _stage.Draw(new StrategyOverlay(), _stage.Style(new StrategyOverlay(), pixels), (chosen, list) => StrategyOverlay.Draw(now, _stage.Race, chosen, list));

    private static StopOption Plan(params PlannedStop[] stops) => new() { Stops = stops };

    [Fact]
    public void The_safety_car_that_waits_in_the_pit_lane_is_no_warning()
    {
        var car = _stage.Frame.CarCount;
        _stage.Others = _stage.Info with { Version = 99, Drivers = [.. _stage.Info.Drivers, new DriverEntry { CarIndex = car, EntryId = 77, Name = "Pace Car", CarNumber = "0", IsPaceCar = true, ClassId = 11 }] };
        _stage.Edit = frame =>
        {
            frame.CarCount = car + 1;
            frame.Cars[car] = CarSample.Unknown with { Spot = TrackSpot.PitLane, OnPitRoad = true, LapFraction = 0.05f, SeenAt = frame.SessionTime, Lap = 1, LapsCompleted = 0 };
        };
        _stage.Run(_stage.Frame.SessionTime + 5);
        Assert.Equal(0, Warnings(Map()));
        Assert.Equal(0, Warnings(Map(shape: "strip")));
    }

    [Fact]
    public void A_wreck_with_a_repair_flag_is_a_warning()
    {
        var other = Enumerable.Range(0, _stage.Frame.CarCount).First(car => !_stage.Race.SameClass(car, _stage.Race.Me));
        var stands = _stage.Frame.Cars[other].LapFraction;
        _stage.Edit = frame => (frame.Cars[other].LapFraction, frame.Cars[other].Flags) = (stands, CarFlags.Repair);
        _stage.Run(_stage.Frame.SessionTime + 10);
        Assert.Equal(CarStatus.MustRepair, _stage.Race.Status[other]);
        Assert.Equal(1, Warnings(Map()));
    }

    [Fact]
    public void A_turn_number_stands_there_once()
    {
        Corner[] corners = [new() { Number = 1, Official = 3, BrakingStart = 0.1f, Entry = 0.11f, Apex = 0.12f, Exit = 0.13f }, new() { Number = 2, Official = 3, BrakingStart = 0.2f, Entry = 0.21f, Apex = 0.22f, Exit = 0.23f }, new() { Number = 3, Official = 4, BrakingStart = 0.6f, Entry = 0.61f, Apex = 0.62f, Exit = 0.63f }];
        ViewsStage.Put(_stage.Race.Track, "Corners", (IReadOnlyList<Corner>)corners);
        foreach (var shape in new[] { "map", "strip" })
        {
            var list = Map(corners, shape);
            Assert.Equal(["3", "4"], list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && command.Color == Theme.Standard.Label).Select(command => list.TextOf(command).ToString()));
        }
    }

    [Fact]
    public void A_number_is_not_half_hidden_behind_the_driver()
    {
        var (ahead, me) = (_stage.CarAt(_stage.Frame.PlayerCar.ClassPosition - 1), _stage.Race.Me);
        _stage.Frame.Cars[ahead].LapFraction = _stage.Frame.Cars[me].LapFraction + 0.008f;
        var list = Map();
        var ring = list.Commands[^3].Box;
        foreach (var command in list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual($"{_stage.Frame.Cars[ahead].ClassPosition}")))
            Assert.False(command.Box.Inset(3).Overlaps(ring), $"{command.Box} below {ring}");
    }

    [Fact]
    public void A_chance_that_is_gone_is_not_offered_for_this_lap()
    {
        var rows = ViewsStage.Texts(Strategy(new Outlook(22, -1, -1) { Plan = Plan(new PlannedStop(24, 62, float.NaN, 'M')), Doors = [new(DoorKind.SkipAStop, 21, 22, 0.03f, -1)] }));
        Assert.DoesNotContain("SKIP A STOP", rows);
    }

    [Fact]
    public void Nobody_knows_which_tyres_are_on_so_nobody_says_which_are_the_others()
    {
        _stage.Edit = frame => frame.Cars[frame.PlayerIndex].Tyre = TyreMark.Unknown;
        var fresh = new ViewsStage(40) { };
        fresh.Edit = frame => { for (var i = 0; i < frame.CarCount; i++) frame.Cars[i].Tyre = TyreMark.Unknown; };
        fresh.Run(60);
        var kind = fresh.Race.Tyres.Kind(fresh.Race.Me);
        var overlay = new StrategyOverlay();
        var texts = ViewsStage.Texts(fresh.Draw(overlay, null, (chosen, list) => StrategyOverlay.Draw(new Outlook(3, -1, -1) { Doors = [new(DoorKind.OtherTyres, 8, 22, float.NaN, -1)] }, fresh.Race, chosen, list)));
        Assert.True(kind != TyreKind.Unknown || !texts.Contains("WET TYRES"), kind.ToString() + " " + string.Join("|", texts));
        Assert.Equal(TyreKind.Unknown, kind);
    }

    [Fact]
    public void The_letter_stays_with_the_idea_while_laps_and_litres_move()
    {
        StopOption a = Plan(new PlannedStop(24, 62, float.NaN, 'M')), now = Plan(new PlannedStop(25, 61.4f, float.NaN, 'M'));
        var texts = ViewsStage.Texts(Strategy(new Outlook(20, -1, -1) { Plan = now, Letters = [('A', a), ('B', Plan(new PlannedStop(17, 62, float.NaN, 'M'), new PlannedStop(33, 62, float.NaN, 'M')))] }));
        Assert.Equal("A", texts[0]);
        Assert.Equal(1, texts.Count(text => text == "A"));
    }

    [Fact]
    public void Behind_an_lmp2_does_not_read_like_behind_the_second()
    {
        var lmp2 = _stage.Race.Info.Drivers.First(driver => driver?.ClassName == "LMP2")!.CarIndex;
        var texts = ViewsStage.Texts(Strategy(new Outlook(20, -1, -1) { Plan = Plan(new PlannedStop(24, 62, float.NaN, 'M')), Rejoin = [new RejoinForecast { ClassPosition = 5, CarAhead = lmp2, GapAhead = 0.8f, TrafficCost = 2, Trust = Trust.Measured }] }));
        Assert.DoesNotContain(texts, text => text.EndsWith("behind P2", StringComparison.Ordinal));
    }

    [Fact]
    public void Lap_1140_of_a_race_on_a_short_track_can_be_read()
    {
        var list = Strategy(new Outlook(1140, -1, -1) { Plan = Plan(new PlannedStop(1144, 62, float.NaN, 'M')), Window = (1142, 1149) });
        Assert.Empty(_stage.Faults(list));
    }

    [Fact]
    public void In_the_garage_the_heading_belongs_to_the_sentence_below_it()
    {
        _stage.Context.Garage = true;
        _stage.Context.Card = new EngineerCard("Two clicks more wing.", "", false, false, "", [], ["gap 6.4 s"], _stage.Race.Now);
        Assert.Equal("ENGINEER", ViewsStage.Texts(_stage.Draw(new EngineerOverlay()))[0]);
    }

    [Fact]
    public void Every_lap_that_can_still_come_is_on_the_strip()
    {
        var race = _stage.Race;
        ViewsStage.Put(race.Finish, "LapsTotal", 9);
        ViewsStage.Put(race.Finish, "LapsTotalOther", 9);
        ViewsStage.Put(race.Finish, "LapsTotalSafe", 10);
        Assert.Equal(10, Outlook.Of(race).MostLaps);
    }

    [Fact]
    public void A_warning_is_not_hidden_below_cars_that_drive_past()
    {
        var other = Enumerable.Range(0, _stage.Frame.CarCount).First(car => !_stage.Race.SameClass(car, _stage.Race.Me));
        var mate = Enumerable.Range(0, _stage.Frame.CarCount).First(car => car != _stage.Race.Me && _stage.Race.SameClass(car, _stage.Race.Me));
        var stands = _stage.Frame.Cars[other].LapFraction;
        _stage.Edit = frame => frame.Cars[other].LapFraction = stands;
        _stage.Run(_stage.Frame.SessionTime + 10);
        _stage.Frame.Cars[mate].LapFraction = stands;
        var commands = Map().Commands.ToArray();
        var sign = Array.FindIndex(commands, command => command.Kind == DrawKind.Shape && command.Resource == Shapes.TriangleUp && command.Color == Theme.Standard.Caution);
        var above = commands[(sign + 1)..^4].Where(command => command.Kind == DrawKind.Fill && command.Box.Overlaps(commands[sign].Box.Inset(2))).ToArray();
        Assert.True(sign >= 0);
        Assert.Empty(above);
    }
}
