using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class TimingStandingsTests
{
    /// <summary>iRacing's way: places change at the line, and the time behind the leader comes 2.5 seconds after it.</summary>
    private sealed class Scoring(LapsStage stage)
    {
        private readonly List<double> _first = [];
        private readonly (int Laps, double At, float Behind)[] _cars = new (int, double, float)[stage.Cars.Length];

        public void Step()
        {
            for (var i = 0; i < _cars.Length; i++)
            {
                var car = stage.Cars[i];
                var laps = (int)Math.Floor(car.Distance);
                if (laps > _cars[i].Laps)
                {
                    var at = stage.Time - ((car.Distance - laps) * car.LapTime * car.Slower);
                    while (_first.Count < laps) _first.Add(at);
                    _cars[i] = (laps, at, (float)(at - _first[laps - 1]));
                }
                if (_cars[i].Laps > 0 && stage.Time - _cars[i].At > 2.5) car.Behind = _cars[i].Behind;
            }
            var order = Enumerable.Range(0, _cars.Length).Where(i => _cars[i].Laps > 0).OrderByDescending(i => _cars[i].Laps).ThenBy(i => _cars[i].At).ToList();
            for (var i = 0; i < order.Count; i++)
            {
                var place = order[i];
                stage.Cars[place].Place = i + 1;
                stage.Cars[place].ClassPlace = order.Take(i + 1).Count(other => stage.Info.Driver(other)!.ClassId == stage.Info.Driver(place)!.ClassId);
            }
        }
    }

    private static StandingRow Row(LapsStage stage, int car)
    {
        Assert.True(stage.Race.Standings.TryRow(car, out var row));
        return row;
    }

    private static int[] Order(ClassTable table) => [.. table.Rows.ToArray().Select(row => row.Car)];

    /// <summary>iRacing tells what a normal lap is, so there are gaps in the first lap too.</summary>
    private static LapsStage WithReferenceLaps(LapsStage stage)
    {
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select(static driver => driver! with { ReferenceLap = 60 })] };
        return stage;
    }

    /// <summary>The leader of a slower class starts his next lap while the car behind him still finishes this one: their newest times belong to different laps.</summary>
    [Fact]
    public void A_slower_class_is_compared_on_the_same_lap()
    {
        var stage = LapsStage.Started(3);
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select((driver, i) => driver! with { ClassId = i == 0 ? 1 : 2, ClassSpeed = i == 0 ? 90 : 70 })] };
        stage.Cars[0].LapTime = 50;
        stage.Cars[2].Distance = stage.Cars[1].Distance - (5 / 60.0);
        var scoring = new Scoring(stage);
        stage.Run(140, scoring.Step);
        var mixed = false;
        stage.Run(300, () =>
        {
            scoring.Step();
            mixed |= stage.Cars[2].Behind - stage.Cars[1].Behind < 0;
            var row = Row(stage, 2);
            Assert.Equal(5, row.GapToLeader, 0.02);
            Assert.Equal(5, row.Interval, 0.02);
            Assert.Equal(0, row.LapsDown);
        });
        Assert.True(mixed);
        Assert.Equal([1, 2], stage.Race.Standings.Classes.ToArray().Select(table => table.ClassId));
    }

    [Fact]
    public void Lapped_cars_keep_their_laps_when_the_winner_cruises_home()
    {
        var stage = LapsStage.Started(3);
        (stage.Cars[1].LapTime, stage.Cars[2].LapTime) = (61, 100);
        var scoring = new Scoring(stage);
        stage.Run(6 + 420, scoring.Step);
        Assert.Equal(0, Row(stage, 1).LapsDown);
        Assert.Equal(2, Row(stage, 2).LapsDown);
        // The flag comes five seconds before the leader has done his eighth lap.
        stage.Run(55, scoring.Step);
        stage.Phase = SessionPhase.Checkered;
        stage.Run(145, scoring.Step);
        Assert.True(stage.Race.Laps[2].Finished);
        Assert.Equal(0, Row(stage, 1).LapsDown);
        Assert.Equal(3, Row(stage, 2).LapsDown);
        Assert.Equal(8.71, Row(stage, 1).GapToLeader, 0.02);
    }

    [Fact]
    public void In_qualifying_the_best_lap_decides()
    {
        var stage = new LapsStage(4, SessionKind.Qualifying, at: 0.5, phase: SessionPhase.Racing);
        (stage.Cars[0].BestLap, stage.Cars[1].BestLap, stage.Cars[3].BestLap) = (60.5f, 59.9f, 61.2f);
        stage.Run(8);
        Assert.Equal([1, 0, 3, 2], Order(stage.Race.Standings.Mine!));
        Assert.Equal([1, 2, 3, 4], stage.Race.Standings.Mine!.Rows.ToArray().Select(row => row.ClassPosition));
        Assert.Equal(0.6, Row(stage, 0).GapToLeader, 0.001);
        Assert.Equal(0.7, Row(stage, 3).Interval, 0.001);
        Assert.True(float.IsNaN(Row(stage, 1).GapToLeader) && float.IsNaN(Row(stage, 2).GapToLeader));
        Assert.Null(Row(stage, 0).PlacesGained);
    }

    [Fact]
    public void Before_the_first_lap_the_grid_decides_and_a_car_placed_by_the_game_comes_first()
    {
        var stage = new LapsStage(4);
        (stage.Cars[1].Distance, stage.Cars[2].Distance) = (stage.Cars[2].Distance, stage.Cars[1].Distance);
        stage.Run(8);
        Assert.Equal([0, 2, 1, 3], Order(stage.Race.Standings.Mine!));
        Assert.True(float.IsNaN(Row(stage, 3).GapToLeader));
        // iRacing places the cars one after the other.
        (stage.Cars[1].ClassPlace, stage.Cars[1].Place) = (1, 1);
        stage.Run(1);
        Assert.Equal([1, 0, 2, 3], Order(stage.Race.Standings.Mine!));
    }

    [Fact]
    public void A_class_of_one_car_has_no_gaps()
    {
        var stage = LapsStage.Started(3);
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select((driver, i) => driver! with { ClassId = i == 2 ? 9 : 1, ClassName = $"Class {i}", Rating = 2000 })] };
        stage.Run(80);
        var table = Assert.Single(stage.Race.Standings.Classes.ToArray(), table => table.ClassId == 9);
        var row = Assert.Single(table.Rows.ToArray());
        Assert.Equal((2, 1, 0), (row.Car, row.ClassPosition, row.LapsDown));
        Assert.True(float.IsNaN(row.GapToLeader) && float.IsNaN(row.Interval));
        Assert.Equal(2000, table.StrengthOfField);
        Assert.Equal(1, stage.Race.Standings.Mine!.ClassId);
    }

    /// <summary>Three drivers: 1500, 2500 and 5000. The plain mean would be 3000.</summary>
    [Fact]
    public void Weak_drivers_count_more_for_the_strength_of_the_field()
    {
        var stage = LapsStage.Started(3);
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select((driver, i) => driver! with { Rating = i == 0 ? 1500 : i == 1 ? 2500 : 5000 })] };
        stage.Run(10);
        Assert.Equal(2594, stage.Race.Standings.Mine!.StrengthOfField);
    }

    [Fact]
    public void Places_are_counted_from_qualifying_or_from_the_grid_but_never_invented()
    {
        var qualified = new LapsStage(3, at: -0.3);
        qualified.Info = qualified.Info with { QualifyingClassPosition = new Dictionary<int, int> { [0] = 3, [1] = 1, [2] = 2 } };
        var plain = new LapsStage(3, at: -0.3);
        var late = new LapsStage(3, at: 5.4, phase: SessionPhase.Racing);
        foreach (var stage in new[] { qualified, plain, late })
        {
            if (stage != late) stage.Run(12);
            stage.Phase = SessionPhase.Racing;
            stage.Cars[2].LapTime = 55;
            stage.Run(200);
            Assert.Equal([2, 0, 1], Order(stage.Race.Standings.Mine!));
        }
        Assert.Equal([1, 1, -2], qualified.Race.Standings.Mine!.Rows.ToArray().Select(row => row.PlacesGained!.Value));
        Assert.Equal([2, -1, -1], plain.Race.Standings.Mine!.Rows.ToArray().Select(row => row.PlacesGained!.Value));
        Assert.All(late.Race.Standings.Mine!.Rows.ToArray(), row => Assert.Null(row.PlacesGained));
    }

    /// <summary>
    /// Seen in a race against AI cars: he waited in his box, which lies just before the line, while the others drove the formation lap. The table said first of eleven, iRacing's own Relative said seventh, and
    /// so did iRacing's list of the grid, which we had all the time.
    /// </summary>
    [Fact]
    public void On_the_way_to_the_green_flag_the_places_are_those_of_the_grid()
    {
        var stage = new LapsStage(4, at: -0.6);
        stage.Info = stage.Info with { QualifyingClassPosition = new Dictionary<int, int> { [0] = 7, [1] = 2, [2] = 1 } };
        (stage.Cars[0].Distance, stage.Cars[0].Stands, stage.Cars[0].OnPitRoad, stage.Cars[0].Spot) = (-0.05, true, true, TrackSpot.PitStall);
        stage.Run(12);
        // Car 3 was not in qualifying. It comes behind everybody who was.
        Assert.Equal([2, 1, 0, 3], Order(stage.Race.Standings.Mine!));
        Assert.Equal([1, 2, 7, 8], stage.Race.Standings.Mine!.Rows.ToArray().Select(row => row.ClassPosition));
        Assert.Equal((7, 7), (stage.Race.Standings.PlaceOf(0), stage.Race.Standings.Shown[0].Rows.ToArray().Single(row => row.Car == 0).ClassPosition));
        // From the green flag on it is the road, and he is still in the pits.
        stage.Phase = SessionPhase.Racing;
        stage.Run(30);
        Assert.Equal([1, 2, 3, 0], Order(stage.Race.Standings.Mine!));
    }

    /// <summary>iRacing says the places of the grid two seconds after the green flag. By then two rows have changed places on the road: that is a place won, and not where they have started.</summary>
    [Fact]
    public void Who_has_won_places_before_the_game_says_the_first_ones_has_won_them()
    {
        var stage = LapsStage.Started(4);
        (stage.Cars[2].Distance, stage.Cars[1].Distance) = (stage.Cars[1].Distance, stage.Cars[2].Distance);
        stage.Run(2);
        for (var i = 0; i < 4; i++) stage.Cars[i].ClassPlace = stage.Cars[i].Place = i + 1;
        stage.Run(5);
        Assert.Equal([0, 2, 1, 3], Order(stage.Race.Standings.Mine!));
        Assert.Equal([0, 1, -1, 0], stage.Race.Standings.Mine!.Rows.ToArray().Select(row => row.PlacesGained!.Value));
    }

    /// <summary>
    /// Seen at a real start: he is hit in the first row, rolls back over the line and still has the lap he has just begun. For the table he led
    /// the race by a lap, all others were ninety seconds behind, and everybody had lost a place.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing, 0)]
    [InlineData(Sim.IRacing, 2)]
    [InlineData(Sim.LeMansUltimate, 0)]     // our reader of LMU goes by the place and takes the lap back itself: then there is nothing left to put right
    [InlineData(Sim.LeMansUltimate, 2)]
    public void Who_rolls_back_over_the_line_does_not_lead_by_a_lap(Sim sim, int laps)
    {
        var stage = WithReferenceLaps(LapsStage.Started(4, sim));
        stage.RunTo(laps + 0.05);
        // Backwards, as fast as one runs.
        (stage.Cars[1].Distance, stage.Cars[1].Laps, stage.Cars[1].Slower) = (laps + 0.002, sim == Sim.IRacing ? laps : null, -20);
        stage.Run(6);
        Assert.Equal((sim == Sim.IRacing ? laps : laps - 1, laps - 0.003), (stage.Race.Frame.Cars[1].LapsCompleted, Math.Round(stage.Race.Frame.Cars[1].RaceDistance, 3)));
        Assert.Equal([0, 2, 3, 1], Order(stage.Race.Standings.Mine!));
        Assert.True(Row(stage, 3).GapToLeader < 3, $"{Row(stage, 3).GapToLeader:F1} s behind the first car");
        Assert.Equal(0, stage.Race.Relative.Ahead.ToArray().Concat(stage.Race.Relative.Behind.ToArray()).Single(row => row.Car == 1).LapsApart);
        // He gets going again: over the line, and the lap he has begun is the same one.
        (stage.Cars[1].Slower, stage.Cars[1].Laps) = (1, null);
        stage.Run(10);
        Assert.InRange(stage.Race.Frame.Cars[1].RaceDistance, laps + 0.1, laps + 0.2);
        Assert.Equal([0, 2, 3, 1], Order(stage.Race.Standings.Mine!));
    }

    /// <summary>The green flag falls when the first rows are over the line, and iRacing counts their lap a second later. Who starts from the pits behind the line has none until he drives.</summary>
    [Theory]
    [InlineData(0.004)]
    [InlineData(0.04)]      // his box is farther on than the whole grid: that does not make him the leader
    public void Who_is_over_the_line_before_his_lap_is_counted_is_not_a_lap_behind(double box)
    {
        var stage = WithReferenceLaps(LapsStage.Started(4));
        stage.RunTo(0.015);
        (stage.Cars[0].Laps, stage.Cars[1].Laps) = (-1, -1);
        (stage.Cars[3].Distance, stage.Cars[3].Laps, stage.Cars[3].Stands, stage.Cars[3].OnPitRoad, stage.Cars[3].Spot) = (box, -1, true, true, TrackSpot.PitStall);
        stage.Run(1);
        Assert.Equal([0, 1, 2, 3], Order(stage.Race.Standings.Mine!));
        Assert.All(stage.Race.Standings.Mine!.Rows.ToArray()[1..], row => Assert.True(row.GapToLeader < 3 || (row.Car == 3 && box > 0.02 && float.IsNaN(row.GapToLeader)), $"{row.GapToLeader:F1} s"));
    }

    /// <summary>
    /// Seen at real starts: who comes after the green flag stands in his box before the line, and a second later iRacing says that he is on his first lap. With the place of
    /// his box that was nearly a lap: he led his class for forty seconds, with 21 places won, and all others were 95 seconds behind. The cars of a class that starts later
    /// are counted like that too, while they still roll towards the line.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_counted_on_his_first_lap_before_he_was_over_the_line_has_not_driven_it(bool inHisBox)
    {
        var stage = WithReferenceLaps(LapsStage.Started(4));
        var late = stage.Cars[3];
        (late.Distance, late.Laps, late.Slower) = (-0.1, -1, 5);
        if (inHisBox) (late.Distance, late.Stands, late.OnPitRoad, late.Spot) = (-0.02, true, true, TrackSpot.PitStall);
        stage.RunTo(0.1);
        late.Laps = 0;
        stage.Run(8, () => Assert.InRange(late.Distance, -0.1, -0.001));
        IsLast(late.Distance);
        // Over the line iRacing gives him another lap and takes it back five seconds later.
        late.Stands = false;
        stage.RunTo(0.001, 3);
        late.Laps = 1;
        stage.Run(5, () => IsLast(late.Distance));
        late.Laps = null;
        stage.Run(5);
        IsLast(late.Distance);
        // From the next time at the line on its count is right.
        stage.RunTo(1.1, 3);
        IsLast(late.Distance);

        void IsLast(double distance)
        {
            if (!double.IsNaN(stage.Race.Frame.Cars[3].RaceDistance)) Assert.Equal(distance, stage.Race.Frame.Cars[3].RaceDistance, 0.03);
            Assert.Equal([0, 1, 2, 3], Order(stage.Race.Standings.Mine!));
            Assert.True(Row(stage, 2).GapToLeader < 3, $"{Row(stage, 2).GapToLeader:F1} s behind the first car");
            Assert.Equal(0, Row(stage, 0).PlacesGained);
        }
    }

    /// <summary>Seen in a public race: a car was gone when the green flag came and back seven seconds later, still before the line and on "its first lap". It led its class for eight seconds, everybody else 94 seconds behind.</summary>
    [Fact]
    public void Who_comes_back_before_the_line_just_after_the_green_flag_has_not_driven_a_lap()
    {
        var stage = WithReferenceLaps(LapsStage.Started(4));
        var late = stage.Cars[3];
        (late.Distance, late.Laps, late.Slower, late.Away) = (-0.045, -1, 4, true);
        stage.Run(7);
        (late.Away, late.Laps) = (false, 0);
        stage.Run(0.5);
        stage.Run(3, IsLast);
        Assert.InRange(late.Distance, -0.04, -0.001);
        // Over the line iRacing gives him one more and takes it back.
        stage.RunTo(0.001, 3);
        late.Laps = 1;
        stage.Run(5, IsLast);
        late.Laps = null;
        stage.Run(5, IsLast);

        void IsLast()
        {
            if (!double.IsNaN(stage.Race.Frame.Cars[3].RaceDistance)) Assert.Equal(late.Distance, stage.Race.Frame.Cars[3].RaceDistance, 0.03);
            Assert.Equal([0, 1, 2, 3], Order(stage.Race.Standings.Mine!));
            Assert.True(Row(stage, 2).GapToLeader < 3, $"{Row(stage, 2).GapToLeader:F1} s behind the first car");
        }
    }

    /// <summary>A towed car stands in its box at once. Where the boxes lie before the line it had won most of a lap: it led its class until everybody had come past, again and again in the three hours.</summary>
    [Fact]
    public void Who_is_towed_to_a_box_before_the_line_has_not_won_places()
    {
        var stage = WithReferenceLaps(LapsStage.Started(4));
        stage.RunTo(2.3);
        var towed = stage.Cars[1];
        (towed.Distance, towed.Stands, towed.OnPitRoad, towed.Spot) = (2.98, true, true, TrackSpot.PitStall);
        GetsOut(1.5);
        IsLast();
        GetsOut(4);
        IsLast();
        // He drives on: over the line he has the lap that he was on, as the game counts it.
        (towed.Stands, towed.Spot) = (false, TrackSpot.PitLane);
        stage.RunTo(3.02, 1);
        Assert.Equal(towed.Distance, stage.Race.Frame.Cars[1].RaceDistance, 0.001);

        void GetsOut(double seconds)
        {
            towed.Away = true;
            stage.Run(seconds);
            towed.Away = false;
            stage.Run(0.5);
        }

        void IsLast()
        {
            Assert.Equal([0, 2, 3, 1], Order(stage.Race.Standings.Mine!));
            Assert.True(Row(stage, 3).GapToLeader < 3, $"{Row(stage, 3).GapToLeader:F1} s behind the first car");
        }
    }

    [Fact]
    public void A_car_that_left_keeps_its_place_and_its_gap()
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(200, scoring.Step);
        var before = Row(stage, 1).GapToLeader;
        Assert.Equal(0.6, before, 0.02);
        stage.Cars[1].Away = stage.Cars[1].Reported = true;
        stage.Run(1);
        Assert.Equal(before, Row(stage, 1).GapToLeader);
        // iRacing says nothing about it until the list of results arrives.
        stage.Cars[1].Reported = false;
        stage.Run(1);
        Assert.False(stage.Race.Standings.TryRow(1, out _));
        stage.Cars[1].Reported = true;
        stage.Run(1);
        Assert.Equal(before, Row(stage, 1).GapToLeader);
    }

    /// <summary>As in all recorded races: some seconds after he has left his car behind the line iRacing has neither cars nor places any more. "Where did we finish?" "I don't have your position yet."</summary>
    [Fact]
    public void The_last_table_of_a_race_is_the_result_when_the_game_shows_nobody_any_more()
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(400, scoring.Step);
        stage.Phase = SessionPhase.Checkered;
        stage.Run(140, scoring.Step);
        Assert.True(stage.Race.Laps[2].Finished);
        var before = Enumerable.Range(0, 3).Select(car => (Row(stage, car).ClassPosition, Row(stage, car).GapToLeader)).ToList();
        // One of them still drives home.
        foreach (var car in stage.Cars) (car.Away, car.Reported, car.Place, car.ClassPlace) = (car != stage.Cars[1], false, 0, 0);
        stage.Run(30);
        Assert.Equal(before, Enumerable.Range(0, 3).Select(car => (Row(stage, car).ClassPosition, Row(stage, car).GapToLeader)));
        Assert.Equal([1, 2, 3], Enumerable.Range(0, 3).Select(stage.Race.Standings.PlaceOf));
        // The next session begins with nobody.
        stage.NextSession(SessionKind.Race, SessionPhase.Garage);
        stage.Run(2);
        Assert.False(stage.Race.Standings.TryRow(1, out _));
    }

    /// <summary>iRacing gives the places four seconds after the line. In a recorded race somebody passed two cars on the last lap and was sixteenth when he took the flag. He was fourteenth.</summary>
    [Theory]
    [InlineData(58, 2)]
    [InlineData(58.5, 2)]     // by a tenth of a second
    [InlineData(59, 3)]     // a tenth of a second too late
    public void Who_passes_somebody_on_the_last_lap_has_his_place_at_the_flag(double lapTime, int place)
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(6 + 333, scoring.Step);
        stage.Phase = SessionPhase.Checkered;
        Assert.Equal((2, 3), (stage.Race.Standings.PlaceOf(1), stage.Race.Standings.PlaceOf(2)));
        stage.Cars[2].LapTime = lapTime;
        while (!stage.Race.Laps[1].Finished || !stage.Race.Laps[2].Finished) stage.Run(0.1);
        stage.Run(3, () => Assert.Equal((5 - place, place), (stage.Race.Standings.PlaceOf(1), stage.Race.Standings.PlaceOf(2))));
        stage.Run(12, scoring.Step);
        Assert.Equal((5 - place, place), (stage.Race.Standings.PlaceOf(1), stage.Race.Standings.PlaceOf(2)));
    }

    [Fact]
    public void Who_passes_a_car_of_another_class_on_the_last_lap_has_his_place_among_all_at_the_flag()
    {
        var stage = LapsStage.Started(3);
        stage.Info = stage.Info with { Version = 2, Drivers = [stage.Info.Drivers[0], stage.Info.Drivers[1], stage.Info.Drivers[2]! with { ClassId = 2 }] };
        var scoring = new Scoring(stage);
        stage.Run(6 + 333, scoring.Step);
        stage.Phase = SessionPhase.Checkered;
        Assert.Equal((2, 3), (stage.Race.Standings.PlaceInAll(1), stage.Race.Standings.PlaceInAll(2)));
        stage.Cars[2].LapTime = 58;
        while (!stage.Race.Laps[1].Finished || !stage.Race.Laps[2].Finished) stage.Run(0.1);
        stage.Run(3, () => Assert.Equal((3, 2, 1), (stage.Race.Standings.PlaceInAll(1), stage.Race.Standings.PlaceInAll(2), stage.Race.Standings.PlaceOf(2))));
    }

    /// <summary>In the same race a car had gone home on the last lap. For the game it was still fifteenth when the others took the flag, and five of them heard a place too low.</summary>
    [Fact]
    public void Who_has_gone_home_on_the_last_lap_is_behind_all_who_take_the_flag()
    {
        var stage = LapsStage.Started(4);
        var scoring = new Scoring(stage);
        stage.Run(6 + 313, scoring.Step);
        stage.Cars[1].Away = stage.Cars[1].Reported = true;
        // The game counts one lap less than he has begun.
        stage.Cars[1].Laps = 5;
        stage.Run(20);
        Assert.Equal((2, 3), (stage.Race.Standings.PlaceOf(1), stage.Race.Standings.PlaceOf(2)));
        stage.Phase = SessionPhase.Checkered;
        while (!stage.Race.Laps[3].Finished) stage.Run(0.1);
        stage.Run(3, () => Assert.Equal((4, 2, 3), (stage.Race.Standings.PlaceOf(1), stage.Race.Standings.PlaceOf(2), stage.Race.Standings.PlaceOf(3))));
    }

    /// <summary>What was remembered eight laps ago for another lap must not come back for one that nobody saw.</summary>
    [Fact]
    public void Laps_out_of_sight_leave_no_wrong_gap()
    {
        var stage = LapsStage.Started(3);
        stage.Cars[2].LapTime = 62;
        var scoring = new Scoring(stage);
        stage.Run(6 + (60 * 9), scoring.Step);
        stage.Cars[1].Away = true;
        stage.Run(62 * 3, scoring.Step);
        (stage.Cars[1].Away, stage.Cars[1].Distance) = (false, stage.Cars[0].Distance - 0.02);
        stage.Run(130, () =>
        {
            scoring.Step();
            if (stage.Race.Standings.TryRow(1, out var row)) Assert.True(float.IsNaN(row.GapToLeader) || Math.Abs(row.GapToLeader - 1.2) < 0.15, $"{row.GapToLeader}");
        });
        Assert.Equal(1.2, Row(stage, 1).GapToLeader, 0.02);
    }

    /// <summary>iRacing measures the gap at the line. In a recorded race it was 45 seconds too small for a whole lap after every stop.</summary>
    [Fact]
    public void Who_has_stopped_is_as_far_behind_as_he_is_on_the_road()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript { Field = [(DemoScript.Gt3, 8)], Player = 1, FuelAtStart = 0.15f });
        var frame = new Frame();
        var (off, stands) = (new List<float>(), new List<float>());
        simulator.RunUntil(1500, 0.25, frame, now =>
        {
            race.Update(now, simulator.Info);
            if (race.Standings.Mine is not { Count: > 1 } table) return;
            var leader = table.Rows[0].Car;
            foreach (ref readonly var row in table.Rows[1..])
            {
                var pits = race.Pits[row.Car];
                if (race.Pits[leader].InLane || row.LapsDown > 0) continue;
                if (pits.LaneSeconds > 20 && !pits.InLane && now.SessionTime - pits.LeftAt is > 5 and < 60) off.Add(MathF.Abs(row.GapToLeader - simulator.TrueGap(row.Car, leader)));
                if (pits.LaneSeconds > 20 && pits.InLane) stands.Add(MathF.Abs(row.GapToLeader - simulator.TrueGap(row.Car, leader)));
            }
        });
        Assert.True(off.Count > 1000 && stands.Count > 500, $"{off.Count} and {stands.Count} looks");
        Assert.True(off.Max() < 3, $"{off.Max():F1} s off after a stop");
        Assert.True(stands.Max() < 3, $"{stands.Max():F1} s off in the pits");
    }

    /// <summary>On the line both say the same. In between the live gap goes on: here the car behind loses six seconds a lap.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gaps_stand_still_between_the_lines_or_go_on_as_the_driver_likes_it(bool live)
    {
        var stage = LapsStage.Started(2);
        stage.Race.Settings = new RaceSettings { LiveGaps = live };
        stage.Cars[1].Slower = 1.1;
        var scoring = new Scoring(stage);
        while (stage.Cars[1].Distance < 3.2) stage.Run(0.1, scoring.Step);
        var (atLine, off) = (Row(stage, 1).GapToLeader, 0f);
        Assert.Equal(Truth() - (live ? 0 : 1.2f), atLine, 0.15);
        while (stage.Cars[1].Distance < 3.95) stage.Run(0.1, () =>
        {
            scoring.Step();
            off = Math.Max(off, Math.Abs(Row(stage, 1).GapToLeader - (live ? Truth() : atLine)));
        });
        Assert.True(off < 0.15, $"{off:F2} s off");
        // Over the line, and as soon as the game has said it.
        while (stage.Cars[1].Distance < 4) stage.Run(0.1, scoring.Step);
        var measured = Truth();
        stage.Run(0.2);
        if (live) Assert.Equal(measured, Row(stage, 1).GapToLeader, 0.1);
        stage.Run(4, scoring.Step);
        Assert.Equal(measured + (live ? 0.4 : 0), Row(stage, 1).GapToLeader, 0.1);

        float Truth() => (float)((stage.Cars[0].Distance - stage.Cars[1].Distance) * 60);
    }

    /// <summary>
    /// His word: "only update when cross the finish line, it is static", places, GAP and INT. In a race with three classes nothing in his table moves
    /// except in the moment in which HIS car is at the line, and then every class is measured in that same moment.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void His_table_stands_still_until_his_car_comes_over_the_line(Sim sim)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { Sim = sim, Player = 19 });
        var frame = new Frame();
        var (before, laps, changes, wrong) = ("", -1, 0, new List<string>());
        simulator.RunUntil(900, 0.1, frame, now =>
        {
            race.Update(now, simulator.Info);
            if (!race.Session.Racing) return;
            var table = TextOf(race);
            var crossed = Math.Floor(simulator.Distance(race.Me)) != laps;
            laps = (int)Math.Floor(simulator.Distance(race.Me));
            // The look at the line comes up to a seventh of a second after it, and LMU tells the places of the cars five times a second.
            if (crossed) _lineAt = simulator.Time;
            if (table != before && before.Length > 0)
            {
                changes++;
                if (simulator.Time - _lineAt > 0.5) wrong.Add($"{simulator.Time:F1}");
                Fits(race, simulator);
            }
            before = table;
        });
        Assert.True(wrong.Count == 0, $"moved at {string.Join(", ", wrong.Take(9))}");
        Assert.InRange(changes, laps, laps + 3);
        // Outside of the table everything goes on.
        Assert.NotEqual(before, string.Join('\n', race.Standings.Classes.ToArray().Select(LineOf)));
    }

    private double _lineAt;

    private static string TextOf(RaceState race) => string.Join('\n', race.Standings.Shown.ToArray().Select(LineOf));

    private static string LineOf(ClassTable table) => table.LeaderLap + ": " + string.Join(' ', table.Rows.ToArray().Select(row => $"{row.ClassPosition}/{row.Car}/{row.LapsDown}/{row.GapToLeader:F2}/{row.IntervalLaps}/{row.Interval:F2}"));

    /// <summary>What the driver adds up in his head: 23.9 behind the leader and the car ahead has 0.6, so it is 23.3 to that one. He saw 24.5, and "3L" beside "2L".</summary>
    private static void Fits(RaceState race, RaceSimulator simulator)
    {
        foreach (var table in race.Standings.Shown)
        {
            var rows = table.Rows;
            Assert.True(rows.Length == 0 || (rows[0].Car == table.Leader && float.IsNaN(rows[0].GapToLeader) && float.IsNaN(rows[0].Interval)));
            for (var i = 1; i < rows.Length; i++)
            {
                Assert.InRange(rows[i].LapsDown, rows[i - 1].LapsDown, 99);
                Assert.InRange(rows[i].IntervalLaps, 0, rows[i].LapsDown);
                Assert.Equal(simulator.Distance(rows[0].Car) - simulator.Distance(rows[i].Car), rows[i].LapsDown + 0.5, 0.6);
                if (rows[i].LapsDown == 0) Assert.Equal(rows[i].GapToLeader, (i == 1 ? 0 : rows[i - 1].GapToLeader) + rows[i].Interval, 0.06);
            }
        }
    }

    /// <summary>In the pits, or when he only watches, he never comes to the line. The table of the start would stand there until the end of the race.</summary>
    [Fact]
    public void While_he_stands_in_the_pits_the_first_car_of_his_class_sets_the_beat()
    {
        var stage = WithReferenceLaps(LapsStage.Started(3));
        stage.Run(70);
        stage.Cars[1].Slower = 1e6;
        var (before, changes) = (TextOf(stage.Race), new List<double>());
        stage.Run(400, () =>
        {
            var now = TextOf(stage.Race);
            if (now != before) changes.Add(stage.Cars[0].Distance - Math.Floor(stage.Cars[0].Distance));
            before = now;
        });
        // As soon as it is clear that this is no pit stop, then with every lap of the leader.
        Assert.InRange(changes.Count, 5, 6);
        Assert.All(changes, place => Assert.InRange(place, 0, 0.01));
        Assert.InRange(stage.Race.Standings.Shown[0].Rows.ToArray().Single(row => row.Car == 1).LapsDown, 5, 7);
    }

    /// <summary>Who likes it better may have it move all the time. In practice the best laps count, those come when they come.</summary>
    [Fact]
    public void Live_gaps_and_practice_do_not_wait_for_the_line()
    {
        foreach (var isRace in new[] { true, false })
        {
            var stage = WithReferenceLaps(LapsStage.Started(3));
            stage.Race.Settings = new RaceSettings { LiveGaps = isRace };
            if (!isRace) stage.Info = stage.Info with { Version = 3, Sessions = [.. stage.Info.Sessions.Select(static session => session with { Kind = SessionKind.Practice })] };
            stage.Cars[1].Slower = 1.1;
            stage.Run(150, () => Assert.Equal(string.Join('\n', stage.Race.Standings.Classes.ToArray().Select(LineOf)), TextOf(stage.Race)));
        }
    }

    /// <summary>On the grid of his race he still sat in the garage, and his class had ten of eleven cars: without him.</summary>
    [Fact]
    public void He_is_in_his_own_table_before_he_sits_in_the_car()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 19 });
        var frame = new Frame();
        for (var i = 0; i < 150; i++)
        {
            simulator.Step(0.1, frame);
            frame.Cars[19] = CarSample.Unknown;
            race.Update(frame, simulator.Info);
        }
        Assert.Contains(race.Standings.Shown.ToArray().Single(table => table.ClassId == simulator.Info.Driver(19)!.ClassId).Rows.ToArray(), row => row.Car == 19);
    }

    /// <summary>
    /// Places are those on the road, the game's times those of the line. In every fourth look at recorded races a car was closer to the leader than the one
    /// in front of it: P2 at 2.8 seconds and P3 at 0.7.
    /// </summary>
    [Fact]
    public void Nobody_is_closer_to_the_leader_than_the_car_in_front_of_him()
    {
        var stage = WithReferenceLaps(LapsStage.Started(4));
        var scoring = new Scoring(stage);
        foreach (var car in stage.Cars[1..]) car.Slower = 1.05;     // three seconds a lap
        while (stage.Cars[3].Distance < 3.2) stage.Run(0.1, scoring.Step);
        var worst = 0f;
        while (stage.Cars[3].Distance < 6.5)
        {
            // Between two lines the last one goes past both.
            stage.Cars[3].Slower = stage.Cars[3].Distance > stage.Cars[1].Distance + 0.01 ? 1.05 : 1;
            stage.Run(0.1, () =>
            {
                scoring.Step();
                var rows = stage.Race.Standings.Mine!.Rows;
                for (var i = 2; i < rows.Length; i++) worst = Math.Max(worst, rows[i - 1].GapToLeader - rows[i].GapToLeader);
                Assert.Equal(rows[1].GapToLeader, rows[1].Interval);
            });
        }
        Assert.Equal([0, 3, 1, 2], Order(stage.Race.Standings.Mine!));
        // As close as two cars may be that have not changed places yet.
        Assert.True(worst < 0.1, $"{worst:F1} s closer");
    }

    /// <summary>The game tells only at the next line what a spin has cost. In a recorded race somebody stood in the table for 47 seconds with his old gap of 9.6, and was 38 behind.</summary>
    [Fact]
    public void Who_has_spun_is_as_far_behind_as_he_is_on_the_road()
    {
        var stage = LapsStage.Started(3);
        stage.Cars[1].Distance = stage.Cars[0].Distance - (6 / 60.0);
        stage.Cars[2].Distance = stage.Cars[0].Distance - (30 / 60.0);
        var scoring = new Scoring(stage);
        while (stage.Cars[1].Distance < 4.4) stage.Run(0.1, scoring.Step);
        Assert.Equal(6, Row(stage, 1).GapToLeader, 0.02);

        stage.Cars[1].Stands = true;
        stage.Run(3, scoring.Step);
        stage.Run(9, Check);
        stage.Cars[1].Stands = false;
        // Over the line, and through the seconds in which the game still shows the time of the lap before.
        stage.Run(50, Check);
        Assert.Equal(18, Row(stage, 1).GapToLeader, 0.02);
        Assert.Equal(12, Row(stage, 2).Interval, 0.02);

        void Check()
        {
            scoring.Step();
            var (gap, truth) = (Row(stage, 1).GapToLeader, (stage.Cars[0].Distance - stage.Cars[1].Distance) * 60);
            Assert.True(Math.Abs(gap - truth) < 0.4, $"{gap:F1} instead of {truth:F1}");
            // The one behind him has done nothing wrong: he keeps his gap and comes closer.
            Assert.Equal(30, Row(stage, 2).GapToLeader, 0.05);
            // At first nobody can tell a spin from a slow corner.
            Assert.True(Row(stage, 2).Interval - (30 - truth) is > -0.4 and < 1.5, $"{Row(stage, 2).Interval:F1} instead of {30 - truth:F1}");
        }
    }

    /// <summary>The game still lists him behind the car that is in the pits, but he has long passed it.</summary>
    [Fact]
    public void Who_passes_a_car_in_the_pits_has_its_place_at_once()
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(200, scoring.Step);
        var (behind, before) = (Row(stage, 2).Interval, Row(stage, 2).GapToLeader);
        Assert.Equal(0.6, behind, 0.02);
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 4);
        stage.Run(12, scoring.Step);
        Assert.Equal((3, 2), (stage.Race.Frame.Cars[2].ClassPosition, Row(stage, 2).ClassPosition));
        Assert.Equal((3, 2), (Row(stage, 1).ClassPosition, stage.Race.Standings.PlaceOf(2)));
        // His own gap to the leader is as good as before, and nobody is between them any more.
        Assert.Equal(before, Row(stage, 2).GapToLeader, 0.05);
        Assert.Equal(before, Row(stage, 2).Interval, 0.05);
    }

    /// <summary>The game lists him first for up to another lap. By then he is third, everybody else races against the one who leads now, and no gap jumps when that one takes over.</summary>
    [Theory]
    [InlineData(TrackSpot.PitStall, 0.4)]
    [InlineData(TrackSpot.OffTrack, 2.4)]
    public void When_the_leader_stops_all_gaps_are_counted_from_the_one_who_is_in_front_now(TrackSpot spot, double jump)
    {
        var stage = LapsStage.Started(4);
        stage.Cars[1].Distance = stage.Cars[0].Distance - (6 / 60.0);
        stage.Cars[2].Distance = stage.Cars[0].Distance - (9 / 60.0);
        stage.Cars[3].Distance = stage.Cars[0].Distance - (20 / 60.0);
        var scoring = new Scoring(stage);
        stage.Run(200, scoring.Step);
        var table = stage.Race.Standings.Mine!;
        Assert.Equal(0, table.Leader);
        Assert.Equal([9, 20], Gaps(2, 3), Near(0.05f));
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands) = (spot, spot == TrackSpot.PitStall, true);
        var (last, largest) = (20f, 0f);
        stage.Run(15, () =>
        {
            scoring.Step();
            (largest, last) = (Math.Max(largest, Math.Abs(Gaps(3)[0] - last)), Gaps(3)[0]);
        });
        Assert.True(largest < jump, $"The gap jumped by {largest:F1} s.");
        Assert.Equal((1, 3), (stage.Race.Frame.Cars[0].ClassPosition, stage.Race.Standings.PlaceOf(0)));
        Assert.Equal([1, 2, 0, 3], Order(table));
        Assert.Equal(1, table.Leader);
        Assert.Equal([3, 14, 9], Gaps(2, 3, 0), Near(0.15f));
        Assert.True(float.IsNaN(Gaps(1)[0]) && float.IsNaN(Row(stage, 1).Interval));

        float[] Gaps(params int[] cars) => [.. cars.Select(car => Row(stage, car).GapToLeader)];
        static EqualityComparer<float> Near(float by) => EqualityComparer<float>.Create((a, b) => MathF.Abs(a - b) <= by);
    }

    [Fact]
    public void A_new_place_is_told_once_and_only_when_it_lasts()
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(100, scoring.Step);
        var second = stage.Cars[1].Distance;
        // Past him, and he comes back.
        stage.Cars[2].Distance = second + 0.005;
        stage.Run(1);
        stage.Cars[2].Distance = stage.Cars[1].Distance - 0.005;
        stage.Run(10);
        Assert.Equal(0, stage.Count(RaceEventKind.PositionGained) + stage.Count(RaceEventKind.PositionLost));
        stage.Cars[2].Distance = stage.Cars[1].Distance + 0.005;
        stage.Run(10);
        Assert.Equal(1, stage.Count(RaceEventKind.PositionGained, 2));
        var lost = Assert.Single(stage.Events, told => told.Kind == RaceEventKind.PositionLost);
        Assert.Equal((1, 2f, 3f), (lost.Car, lost.Before, lost.Value));
    }

    /// <summary>In 6,000 recorded crossings of the line this was seen 42 times: the place has begun again, the lap is not counted yet, or the other way round.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void A_lap_that_is_counted_a_moment_late_or_early_moves_nobody(int off)
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(100, scoring.Step);
        for (var lap = 0; lap < 3; lap++)
        {
            stage.Run(40, scoring.Step);
            stage.Cars[off < 0 ? 0 : 2].Distance += off;
            stage.Run(0.3);
            Assert.Equal([0, 1, 2], Order(stage.Race.Standings.Mine!));
            stage.Cars[off < 0 ? 0 : 2].Distance -= off;
            stage.Run(1);
            Assert.Equal([0, 1, 2], Order(stage.Race.Standings.Mine!));
        }
    }

    /// <summary>Side by side for half a lap: whose nose is in front changes ten times a second, but the table must stand still.</summary>
    [Fact]
    public void Two_cars_side_by_side_do_not_change_places_all_the_time()
    {
        var stage = LapsStage.Started(3);
        var scoring = new Scoring(stage);
        stage.Run(100, scoring.Step);
        var (changes, last, side) = (0, stage.Race.Standings.PlaceOf(2), 1);
        stage.Run(30, () =>
        {
            stage.Cars[2].Distance = stage.Cars[1].Distance + (0.001 * side);
            side = -side;
            var now = stage.Race.Standings.PlaceOf(2);
            if (now != last) changes++;
            last = now;
        });
        Assert.Equal((0, 3), (changes, last));
    }

    /// <summary>Nobody has driven a lap yet, and these games do not say how long one takes. At Le Mans the table had no gaps for four minutes, although every car is seen all the way.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void There_are_gaps_in_the_first_lap_of_every_game(Sim sim)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 5)], Player = 6, Sim = sim });
        var (errors, unknown) = (new List<float>(), 0);
        simulator.RunUntil(130, 0.1, new Frame(), now =>
        {
            race.Update(now, simulator.Info);
            if (simulator.Time < 70) return;
            foreach (var table in race.Standings.Classes)
                foreach (ref readonly var row in table.Rows[1..])
                {
                    if (float.IsNaN(row.GapToLeader) || float.IsNaN(row.Interval)) unknown++;
                    else errors.Add(MathF.Abs(row.GapToLeader - simulator.TrueGap(row.Car, table.Leader)));
                }
        });
        errors.Sort();
        Assert.InRange(unknown, 0, errors.Count / 50);
        Assert.True(errors[errors.Count * 9 / 10] < 0.2, $"9 of 10 within {errors[errors.Count * 9 / 10]:F2} s");
    }

    /// <summary>Cars are measured five times per second, frames come sixty times.</summary>
    [Fact]
    public void Gaps_in_LMU_follow_the_road_without_jitter()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript { Track = SmallTracks.SmallPark(2600), Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 4)], Sim = Sim.LeMansUltimate, RaceSeconds = 900, Player = 5, Formation = 10 });
        var frame = new Frame();
        simulator.RunUntil(220, 0.1, frame, now => race.Update(now, simulator.Info));
        var (errors, steps, before, checkedAt) = (new List<float>(), new List<float>(), new float[8], 0.0);
        simulator.RunUntil(280, 1 / 60.0, frame, now =>
        {
            race.Update(now, simulator.Info);
            foreach (var table in race.Standings.Classes)
                for (var i = 1; i < table.Count; i++)
                {
                    var row = table.Rows[i];
                    if (before[row.Car] > 0 && row.Interval != before[row.Car]) steps.Add(MathF.Abs(row.Interval - before[row.Car]));
                    before[row.Car] = row.Interval;
                    if (simulator.Time > checkedAt) errors.Add(MathF.Abs(row.Interval - simulator.TrueGap(row.Car, table.Rows[i - 1].Car)));
                }
            if (simulator.Time > checkedAt) checkedAt = simulator.Time + 2;
        });
        errors.Sort();
        steps.Sort();
        Assert.True(errors[errors.Count * 9 / 10] < 0.3, $"9 of 10 within {errors[errors.Count * 9 / 10]:F2} s");
        // 60 seconds with six gaps: about five new values per second for each, and none of them jumps.
        Assert.InRange(steps.Count, 60 * 6 * 3, 60 * 6 * 5.2);
        Assert.True(steps[steps.Count * 99 / 100] < 0.1, $"99 of 100 steps below {steps[steps.Count * 99 / 100]:F2} s");
    }
}
