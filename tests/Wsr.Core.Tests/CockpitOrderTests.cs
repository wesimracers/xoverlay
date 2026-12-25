using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Three cars of one class, 60 seconds a lap: car 1 leads, the player is car 0, car 2 follows.</summary>
public sealed class CockpitOrderTests
{
    private readonly LapsStage _stage;
    private readonly List<(double At, Order Order)> _due = [];

    public CockpitOrderTests()
    {
        _stage = new LapsStage(3, at: -0.3);
        (_stage.Cars[1].Distance, _stage.Cars[2].Distance) = (-0.25, -0.34);
        (_stage.Cars[1].ClassPlace, _stage.Cars[0].ClassPlace, _stage.Cars[2].ClassPlace) = (1, 2, 3);
        Run(12);
        _stage.Phase = SessionPhase.Racing;
        Run(150);
    }

    private OrderBook Orders => _stage.Race.Orders;

    private void Run(double seconds)
    {
        for (var steps = (int)Math.Round(seconds / _stage.Step); steps > 0; steps--)
        {
            _stage.Run(_stage.Step);
            foreach (var order in Orders.Due) _due.Add((_stage.Time, order));
        }
    }

    private bool Ask(OrderWhen when, float value = 0, Side side = Side.Unsaid, int forLaps = 0) => Orders.Add(new Order(when, value, "", side, forLaps));

    [Fact]
    public void Each_order_comes_once_at_its_moment_and_is_gone()
    {
        // The player is on lap 3 and crosses the line every 60 seconds.
        var line = _stage.Time + ((3 - _stage.Cars[0].Distance) * 60);
        Assert.True(Ask(OrderWhen.OnLap, 5));
        Assert.True(Ask(OrderWhen.InLaps, 1));
        Assert.True(Ask(OrderWhen.InMinutes, 1.5f));
        var asked = _stage.Time;
        Run(300);
        Assert.Equal([OrderWhen.InLaps, OrderWhen.InMinutes, OrderWhen.OnLap], _due.Select(due => due.Order.When));
        Assert.InRange(_due[0].At, line, line + 5);
        Assert.Equal(asked + 90, _due[1].At, 0.2);
        Assert.InRange(_due[2].At, line + 60, line + 60.2);
        Assert.Empty(Orders.Open);
        Assert.Equal(3, _stage.Count(RaceEventKind.OrderDue, 0));
    }

    [Fact]
    public void An_order_for_every_lap_waits_for_the_lap_time_and_ends_after_ten_times()
    {
        _stage.PublishAfter = 2.5;
        Assert.True(Ask(OrderWhen.EveryLaps, 1));
        Run(60 * 12);
        Assert.Equal(10, _due.Count);
        Assert.All(_due, due => Assert.InRange((due.At - _due[0].At) % 60, 0, 0.2));
        // The game tells a time two and a half seconds after the line, and four is as long as anybody waits for it.
        Assert.InRange(_due[0].At - _stage.Laps(0).All.ToArray()[2].EndedAt, 2.4, 4.2);
        Assert.Empty(Orders.Open);
    }

    [Fact]
    public void Every_two_laps_for_four_laps_are_two_times()
    {
        Assert.True(Ask(OrderWhen.EveryLaps, 2, forLaps: 4));
        Run(60 * 7);
        Assert.Equal(2, _due.Count);
        Assert.Equal(120, _due[1].At - _due[0].At, 0.5);
        Assert.Empty(Orders.Open);
    }

    [Fact]
    public void The_lap_of_an_order_is_known_as_long_as_it_waits()
    {
        var later = new Order(OrderWhen.InLaps, 2);
        Orders.Add(later);
        Orders.Add(new Order(OrderWhen.CanDrink));
        Assert.Equal(_stage.Frame.PlayerCar.Lap + 2, Orders.LapOf(later));
        Assert.Equal(-1, Orders.LapOf(Orders.Open[1]));
        Assert.True(Orders.Remove(later));
        Assert.False(Orders.Remove(later));
        Assert.Equal(-1, Orders.LapOf(later));
        Assert.Equal(OrderWhen.CanDrink, Assert.Single(Orders.Open).When);
    }

    [Fact]
    public void A_gap_is_told_when_it_has_really_passed_its_limit()
    {
        // The car in front loses a second per lap: from 3 to 2 seconds in one lap.
        _stage.Cars[1].LapTime = 61;
        Assert.True(Ask(OrderWhen.GapUnder, 2, Side.Ahead));
        Assert.True(Ask(OrderWhen.GapOver, 7, Side.Behind));
        Run(120);
        var due = Assert.Single(_due);
        Assert.Equal((OrderWhen.GapUnder, Side.Ahead), (due.Order.When, due.Order.Side));
        Assert.True(_stage.Race.Relative.TryRow(1, out var ahead));
        // A minute until the limit, and two seconds to be sure.
        Assert.Equal(1, ahead.Interval, 0.2);
        Assert.InRange(_stage.Time - due.At, 45, 60);
        Assert.Equal(OrderWhen.GapOver, Assert.Single(Orders.Open).When);
    }

    [Fact]
    public void What_he_wants_to_hear_in_every_race_is_watched_from_its_start_and_comes_again()
    {
        _stage.Race.Settings = new RaceSettings { TellMe = [new() { Kind = TellMeKind.AheadWithin, Value = 2 }, new() { Kind = TellMeKind.BehindEvery, Value = 2 }, new() { Kind = TellMeKind.BehindWithin, Value = 5 }] };
        // The car behind is within five seconds from the start on, which is no news. The one ahead goes from 3 seconds to 1 and back again, twice.
        for (var i = 0; i < 2; i++)
        {
            _stage.Cars[1].LapTime = 61;
            Run(120);
            _stage.Cars[1].LapTime = 59;
            Run(120);
        }
        Assert.Equal(2, _due.Count(due => due.Order is { When: OrderWhen.GapUnder, Side: Side.Ahead, Topic: "gap-ahead" }));
        Assert.Equal(4, _due.Count(due => due.Order is { When: OrderWhen.EveryLaps, Side: Side.Behind, Topic: "gap-behind" }));
        Assert.Equal(6, _due.Count);
        // They take no place away from what he orders while he drives.
        Assert.Null(Orders.Newest);
        for (var lap = 50; lap < 50 + OrderBook.Most; lap++) Assert.True(Ask(OrderWhen.OnLap, lap));
        Assert.True(Orders.IsFull);
        Assert.False(Ask(OrderWhen.OnLap, 60));
        Assert.Equal(55, Orders.Newest!.Value);
        // The app falls over and comes back: all of them are there again.
        var kept = RaceInputs.FromText(RaceInputs.Of(_stage.Race).ToText());
        Orders.Reset();
        kept.GiveTo(_stage.Race, before: null, withSettings: false);
        Run(1);
        Assert.Equal((3 + OrderBook.Most, true, 55), (Orders.Open.Count, Orders.IsFull, Orders.Newest!.Value));
    }

    [Fact]
    public void One_that_he_has_stopped_stays_away_until_the_next_race_also_when_he_changes_another()
    {
        TellMe ahead = new() { Kind = TellMeKind.AheadWithin, Value = 2 }, fuel = new() { Kind = TellMeKind.FuelBelow, Value = 3 };
        _stage.Race.Settings = new RaceSettings { TellMe = [ahead, fuel] };
        Run(1);
        Assert.True(Orders.Remove(Orders.Open[0]));
        _stage.Race.Settings = new RaceSettings { TellMe = [ahead, new() { Kind = TellMeKind.FuelBelow, Value = 5 }] };
        Run(1);
        Assert.Equal((OrderWhen.FuelUnder, 5), (Assert.Single(Orders.Open).When, Orders.Open[0].Value));
        _stage.Race.Settings = new RaceSettings();
        Run(1);
        Assert.Empty(Orders.Open);
        _stage.Race.Settings = new RaceSettings { TellMe = [ahead, fuel] };
        Orders.Reset();
        Run(1);
        Assert.Equal(2, Orders.Open.Count);
    }

    [Fact]
    public void Only_a_race_has_them_and_after_a_restart_of_the_app_none_is_there_twice()
    {
        _stage.Race.Settings = new RaceSettings { TellMe = [new() { Kind = TellMeKind.AheadEvery, Value = 5 }] };
        Assert.True(Orders.Add(new Order(OrderWhen.EveryLaps, 5, "gap-ahead", Side.Ahead, OrderBook.WholeRace)));
        Run(1);
        Assert.Single(Orders.Open);

        var practice = new LapsStage(3, at: -0.3, kind: SessionKind.Practice) { Phase = SessionPhase.Racing };
        practice.Race.Settings = _stage.Race.Settings;
        practice.Run(100);
        Assert.Empty(practice.Race.Orders.Open);
    }

    [Fact]
    public void Under_yellow_and_in_the_pits_a_gap_says_nothing()
    {
        _stage.Cars[1].LapTime = 61;
        Assert.True(Ask(OrderWhen.GapUnder, 2, Side.Ahead));
        _stage.Flags = TrackFlags.Caution;
        Run(120);
        Assert.Empty(_due);
        _stage.Flags = TrackFlags.None;
        Run(3);
        Assert.Single(_due);
    }

    [Fact]
    public void Somebody_pits_who_was_ahead_when_he_turned_in()
    {
        Assert.True(Ask(OrderWhen.RivalPits, side: Side.Ahead));
        Assert.True(Ask(OrderWhen.RivalPits, side: Side.Behind));
        _stage.RunTo(Math.Floor(_stage.Cars[1].Distance) + 0.95, 1);
        (_stage.Cars[1].Spot, _stage.Cars[1].OnPitRoad, _stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 2);
        Run(2);
        // The game puts the others in front of him before anybody can be sure that it is no flicker.
        (_stage.Cars[1].ClassPlace, _stage.Cars[0].ClassPlace) = (2, 1);
        Run(10);
        Assert.Equal(Side.Ahead, Assert.Single(_due).Order.Side);
        Assert.Equal(Side.Behind, Assert.Single(Orders.Open).Side);
    }

    [Fact]
    public void Rain_and_the_last_lap_are_told_when_they_begin()
    {
        Assert.True(Ask(OrderWhen.RainStarts));
        Assert.True(Ask(OrderWhen.LastLap));
        Run(20);
        Assert.Empty(_due);
        _stage.Weather.Rain = 0.3f;
        Run(20);
        Assert.Equal(OrderWhen.RainStarts, Assert.Single(_due).Order.When);
        _stage.LapLimit = _stage.Frame.PlayerCar.LapsCompleted + 2;
        Run(70);
        Assert.Equal(OrderWhen.LastLap, _due[^1].Order.When);
        Assert.Equal(2, _due.Count);
    }

    [Fact]
    public void How_much_is_left_is_told_once_whether_he_counts_in_laps_or_in_minutes()
    {
        Assert.False(Ask(OrderWhen.MinutesLeft, 5));    // this race has no clock
        // He is on lap 3 of 9 and crosses the line every 60 seconds.
        _stage.LapLimit = 9;
        var end = _stage.Time + ((9 - _stage.Cars[0].Distance) * 60);
        _stage.Left = 440;
        Run(1);
        Assert.True(Ask(OrderWhen.LapsLeft, 4));
        Assert.True(Ask(OrderWhen.MinutesLeft, 7));
        for (var i = 0; i < 300; i++)
        {
            _stage.Left--;
            Run(1);
        }
        Assert.Equal([OrderWhen.MinutesLeft, OrderWhen.LapsLeft], _due.Select(due => due.Order.When));
        Assert.InRange(_due[1].At, end - 240, end - 236);
        // When there are fewer already he hears it at once.
        Assert.True(Ask(OrderWhen.LapsLeft, 5));
        Run(4);
        Assert.Equal(3, _due.Count);
        Assert.Empty(Orders.Open);
    }

    [Fact]
    public void Orders_without_sense_and_a_seventh_one_are_refused()
    {
        Assert.False(Ask(OrderWhen.OnLap, 2));      // gone
        Assert.False(Ask(OrderWhen.InLaps));
        Assert.False(Ask(OrderWhen.GapUnder, 2));   // to whom?
        _stage.Weather.Rain = float.NaN;
        Run(1);
        Assert.False(Ask(OrderWhen.RainStarts));    // this game does not tell
        for (var i = 1; i <= OrderBook.Most; i++) Assert.True(Ask(OrderWhen.InLaps, i + 10));
        Assert.False(Ask(OrderWhen.InLaps, 5));
        Assert.Equal(OrderBook.Most, Orders.Open.Count);
    }

    [Fact]
    public void At_his_flag_all_orders_end_and_nothing_comes_any_more()
    {
        Assert.True(Ask(OrderWhen.EveryLaps, 1));
        Run(70);
        Assert.Single(_due);
        (_stage.Phase, _stage.Cars[1].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        Run(70);
        Assert.True(_stage.Laps(0).Finished);
        Assert.Empty(Orders.Open);
        Assert.InRange(_due.Count, 1, 2);
    }

    [Fact]
    public void Waiting_orders_cost_no_memory()
    {
        Ask(OrderWhen.EveryLaps, 5);
        Ask(OrderWhen.GapUnder, 0.1f, Side.Ahead);
        Ask(OrderWhen.FuelUnder, 1);
        Ask(OrderWhen.AtTurn, 5);
        Ask(OrderWhen.CanDrink);
        Ask(OrderWhen.RivalPits);
        Run(5);
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 100; i++) Orders.Update();
        }));
    }

    /// <summary>A prototype on the invented track, whose turns are known after some laps.</summary>
    [Fact]
    public void A_turn_comes_seconds_before_he_brakes_for_it_and_drinking_waits_for_a_free_straight()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 5)], Player = 0 });
        var frame = new Frame();
        simulator.RunUntil(400, 0.1, frame, _ => race.Update(frame, simulator.Info));
        Assert.True(race.Track.Ready);
        var turn = race.Track.PlaceAt(race.Track.Corners[2].Apex).Turn;
        Assert.True(turn > 0);
        Assert.False(race.Orders.Add(new Order(OrderWhen.AtTurn, 77)));
        Assert.True(race.Orders.Add(new Order(OrderWhen.AtTurn, turn)));
        // The same corner by its place: it can have a name of the driver's and no number.
        Assert.True(race.Orders.Add(new Order(OrderWhen.AtTurn, race.Track.Corners[2].Apex, Words: "lift")));
        Assert.True(race.Orders.Add(new Order(OrderWhen.CanDrink)));
        var told = new List<OrderWhen>();
        simulator.RunUntil(700, 0.1, frame, _ =>
        {
            race.Update(frame, simulator.Info);
            foreach (var due in race.Orders.Due)
            {
                told.Add(due.When);
                if (due.When == OrderWhen.AtTurn) Assert.InRange(race.Curves.Seconds(race.Me, frame.PlayerCar.LapFraction, race.Track.Corners[2].BrakingStart).Value, 4.7f, 5);
                else
                {
                    Assert.True(race.Track.SecondsToBraking >= 6);
                    Assert.True(race.Relative.Ahead.IsEmpty || race.Relative.Ahead[0].Interval >= 1.5f);
                    Assert.True(race.Relative.Behind.IsEmpty || race.Relative.Behind[0].Interval <= -1.5f);
                }
            }
        });
        Assert.Equal([OrderWhen.AtTurn, OrderWhen.AtTurn, OrderWhen.CanDrink], told.Order());
    }
}
