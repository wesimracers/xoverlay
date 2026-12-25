using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the panel chooses. The player drives the lap of 4000 metres in 60 seconds, the faster class in 50, the fastest in 45, the slower one in 75.</summary>
public sealed class CockpitNowTests
{
    private const int Mine = 1, Faster = 2, Fastest = 3, Slower = 4;

    private static double LapOf(int classId) => classId switch { Faster => 50, Fastest => 45, Slower => 75, _ => 60 };

    /// <summary>A race with some clean laps behind it, and the cars so many laps in front of the player as the test wants. He is car 0.</summary>
    private static LapsStage Running(params (int Class, double Ahead)[] cars)
    {
        const double formation = 12, laps = 162;
        var stage = new LapsStage(cars.Length + 1, at: -0.3);
        stage.Race.WithoutStrategist();
        for (var i = 0; i < cars.Length; i++)
        {
            var lapTime = LapOf(cars[i].Class);
            (stage.Cars[i + 1].Distance, stage.Cars[i + 1].LapTime) = (stage.Cars[0].Distance + cars[i].Ahead - ((formation + laps) * ((1 / lapTime) - (1 / LapOf(Mine)))), lapTime);
        }
        stage.Info = stage.Info with
        {
            Drivers = [.. Enumerable.Range(0, cars.Length + 1).Select(i => (Index: i, Class: i == 0 ? Mine : cars[i - 1].Class)).Select(car => new DriverEntry
            {
                CarIndex = car.Index, EntryId = car.Index + 1, ClassId = car.Class, ClassSpeed = (int)(6000 / LapOf(car.Class)), ReferenceLap = (float)LapOf(car.Class),
            })],
            PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = 100 },
        };
        stage.Cockpit = player => player.Speed = SpeedOf(stage);
        stage.Run(formation);
        stage.Phase = SessionPhase.Racing;
        stage.Run(laps);
        return stage;
    }

    private static float SpeedOf(LapsStage stage) => stage.Cars[0].Stands ? 0 : (float)(LapsStage.Length / stage.Cars[0].LapTime / stage.Cars[0].Slower);

    private static NowTopic Now(LapsStage stage) => stage.Race.Moment.Topic;

    [Fact]
    public void Of_two_topics_the_more_important_one_is_shown()
    {
        var stage = Running((Faster, -0.03));
        stage.Run(1);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
        stage.Cars[0].Flags = CarFlags.Repair;
        stage.Run(0.3);
        Assert.Equal(NowKind.Penalty, Now(stage).Kind);
        // An order that does not hold any more goes at once.
        stage.Cars[0].Flags = CarFlags.None;
        stage.Run(0.3);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
    }

    [Fact]
    public void A_faster_car_comes_with_seconds_that_run_down_once_a_second()
    {
        var stage = Running((Faster, -0.08));       // side by side in 24 seconds
        var (shown, changes) = (new List<NowTopic>(), new List<double>());
        while (stage.Cars[1].Distance < stage.Cars[0].Distance + 0.02) stage.Run(0.1, () =>
        {
            if (shown.Count > 0 && Now(stage) == shown[^1]) return;
            shown.Add(Now(stage));
            changes.Add(stage.Time);
        });
        Assert.Equal([NowKind.None, NowKind.FasterBehind, NowKind.None], shown.Select(topic => topic.Kind).Where((kind, i) => i == 0 || kind != shown[i - 1].Kind));
        var seconds = shown.Where(topic => topic.Kind == NowKind.FasterBehind).Select(topic => topic.Seconds).ToList();
        Assert.Equal(12, seconds[0]);
        Assert.InRange(seconds[^1], 0, 1);
        Assert.Equal(seconds.OrderDescending(), seconds);
        Assert.All(changes.Zip(changes.Skip(1)).Skip(1), pair => Assert.True(pair.Second - pair.First > 0.95));
    }

    /// <summary>Half of every lap is corners. Whoever brakes sees nothing move, whoever only turns sees every other second and no old number.</summary>
    [Theory]
    [InlineData(0, 0.3f, 1.9, 2.4)]
    [InlineData(0.8f, 0, 99, 99)]
    public void In_corners_the_numbers_go_on_more_slowly_and_while_he_brakes_not_at_all(float brake, float throttle, double least, double most)
    {
        var stage = Running((Faster, -0.045));      // side by side in 13 seconds
        stage.Run(3);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
        stage.Cockpit = player => (player.Speed, player.Brake, player.Throttle) = (SpeedOf(stage), brake, throttle);
        var (shown, changes, began) = (Now(stage), new List<double> { stage.Time }, stage.Time);
        stage.Run(8, () =>
        {
            if (Now(stage) == shown) return;
            shown = Now(stage);
            changes.Add(stage.Time);
        });
        if (most > 10) Assert.Single(changes);
        else Assert.All(changes.Zip(changes.Skip(1)).Skip(1), pair => Assert.InRange(pair.Second - pair.First, least, most));
        // A car that has gone into the pits comes back into nobody's mirror: what he has to do goes through at once.
        stage.Cars[0].Flags = CarFlags.Repair;
        stage.Run(0.5);
        Assert.Equal(NowKind.Penalty, Now(stage).Kind);
    }

    [Fact]
    public void Cars_of_two_classes_are_one_group_but_have_no_common_name()
    {
        // The fastest car is farther behind and arrives together with the faster one.
        var stage = Running((Faster, -0.03), (Fastest, -0.05));
        stage.Run(1);
        Assert.Equal((NowKind.FasterBehind, 2, 2f), (Now(stage).Kind, Now(stage).Count, Now(stage).Value));
    }

    [Fact]
    public void A_duel_is_told_once_it_has_lasted_and_with_the_same_car_only_much_later()
    {
        var stage = Running((Mine, 0.012));         // 0.7 seconds in front, at the same pace
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (3, 4);
        var seen = new List<(double At, NowTopic Topic)>();
        stage.Run(600, () =>
        {
            if (Now(stage).Kind == NowKind.Fight && (seen.Count == 0 || stage.Time - seen[^1].At > 1)) seen.Add((stage.Time, Now(stage)));
        });
        // For the whole of ten minutes he was there. The gap itself is in the Relative.
        var starts = seen.Where((moment, i) => i == 0 || moment.At - seen[i - 1].At > 5).Select(moment => moment.At).ToList();
        Assert.InRange(starts.Count, 3, 4);
        Assert.All(starts.Zip(starts.Skip(1)), pair => Assert.True(pair.Second - pair.First > 180));
        Assert.InRange(seen[0].Topic.Seconds, 0.65f, 0.8f);
        Assert.Equal((1, 3f), (seen[0].Topic.Car, seen[0].Topic.Value));
        Assert.True(seen.Count(moment => moment.At < starts[1]) is >= 18 and <= 21);
    }

    /// <summary>
    /// "You are strongest in turn six" was said for the best of forty places on the last laps, and in one of four cases in his recorded races it was luck: on the next laps
    /// he was no quicker there.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0.1, true)]
    public void Where_he_is_strongest_is_told_only_when_it_is_no_luck(double slowerThere, bool isTold)
    {
        var stage = Running((Mine, 0.012));
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (3, 4);
        var random = new Random(7);
        var (parts, ways) = (new int[2], new double[2][]);
        var places = new List<Place>();
        stage.Run(900, () =>
        {
            for (var car = 0; car < 2; car++)
            {
                // Every twentieth of every lap is a little quicker or slower, and the whole lap is the same. In one of them the other is always slower, and quicker in the rest.
                var part = (int)(stage.Cars[car].Distance * 20) % 20;
                if (ways[car] is null || part < parts[car]) ways[car] = [.. Enumerable.Range(0, 20).Select(_ => random.NextDouble() * 0.06)];
                parts[car] = part;
                stage.Cars[car].Slower = 1 + ways[car][part] - ways[car].Average() + (car == 0 ? 0 : part == 8 ? slowerThere : -slowerThere / 19);
            }
            if (Now(stage).Kind == NowKind.Fight) places.Add(Now(stage).Place);
        });
        Assert.NotEmpty(places);
        Assert.Equal(isTold, places.Exists(place => place.Kind != PlaceKind.Unknown));
        Assert.All(places.Where(place => place.Kind != PlaceKind.Unknown), place => Assert.InRange(place.Fraction, 0.4f, 0.45f));
    }

    /// <summary>Three cars in a row: once the one ahead is within a second, then the one behind, and so on for a quarter of an hour.</summary>
    [Fact]
    public void Between_two_rivals_who_take_turns_each_one_is_told_as_rarely_as_alone()
    {
        var stage = Running((Mine, 0.012), (Mine, -0.04));
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace, stage.Cars[2].ClassPlace) = (3, 4, 5);
        var told = new List<(double At, int Car)>();
        for (var turn = 0; turn < 20; turn++)
        {
            var (ahead, behind) = turn % 2 == 0 ? (0.012, 0.04) : (0.04, 0.012);
            (stage.Cars[1].Distance, stage.Cars[2].Distance) = (stage.Cars[0].Distance + ahead, stage.Cars[0].Distance - behind);
            stage.Run(40, () =>
            {
                if (Now(stage).Kind == NowKind.Fight && (told.Count == 0 || told[^1].Car != Now(stage).Car)) told.Add((stage.Time, Now(stage).Car));
            });
        }
        foreach (var car in (int[])[1, 2])
        {
            var times = told.Where(moment => moment.Car == car).Select(moment => moment.At).ToList();
            Assert.NotEmpty(times);
            Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 180, $"car {car} again after {pair.Second - pair.First:F0} s"));
        }
    }

    /// <summary>In a recorded race "P six, a lap down. Not your race" was told with 54 laps to go, and at the flag P six was in front of him. When the flag is near, or with two laps between them, it holds.</summary>
    [Theory]
    [InlineData(-0.988, 3600, NowKind.None)]
    [InlineData(-0.988, 1800, NowKind.NotYourRace)]
    [InlineData(1.012, 3600, NowKind.None)]
    [InlineData(2.012, 3600, NowKind.NotYourRace)]
    public void Nobody_says_of_a_car_a_lap_away_that_it_is_not_his_race_long_before_the_flag(double ahead, double seconds, NowKind expected)
    {
        var stage = Running((Mine, ahead));
        stage.Info = stage.Info with { Version = 2, Sessions = [new SessionItem(0, SessionKind.Race, "RACE", seconds, -1)] };
        var zero = stage.Time + seconds - 160;
        stage.Cockpit += _ => stage.Left = zero - stage.Time;
        var seen = new HashSet<NowKind>();
        // With the same car it is news again only after three minutes.
        stage.Run(240, () => seen.Add(Now(stage).Kind));
        Assert.Equal(expected, seen.Max());
    }

    [Fact]
    public void A_neighbour_on_the_road_who_is_nobody_for_the_place_is_not_called_a_fight()
    {
        var stage = Running((Mine, 0.012));
        // There are cars between the two in the race: he has a stop less.
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (3, 9);
        stage.Run(30, () => Assert.Equal(NowKind.None, Now(stage).Kind));
    }

    [Fact]
    public void A_tank_that_does_not_last_another_lap_calls_him_in_while_there_is_time()
    {
        var stage = Running();
        var fuel = 20f;
        stage.Cockpit = player => (player.Speed, player.FuelLitres) = (SpeedOf(stage), fuel -= 3f / 600);   // three litres a lap
        var calls = new List<(double Lap, float Seconds)>();
        stage.Run(60 * 6.5, () =>
        {
            if (Now(stage).Kind == NowKind.BoxThisLap) calls.Add((stage.Cars[0].Distance, Now(stage).Seconds));
        });
        // With 6.6 laps in the tank at the start he has to come in at the end of the sixth lap from there, not one earlier.
        var last = fuel / 3;
        Assert.NotEmpty(calls);
        Assert.Equal(40, calls[0].Seconds, 1.0);
        // Nobody has shown where the way into the pits is: it is looked for a tenth of the lap before the line, on the panel as in the engineer's calls.
        Assert.InRange(calls[0].Lap % 1, 0.2, 0.26);
        Assert.True(last > -0.1 && last < 1.2, $"{last} laps left at the end");
        Assert.True(calls.Select(call => Math.Floor(call.Lap)).Distinct().Count() <= 2);
    }

    /// <summary>Seen in a recorded race: half a lap before the flag the tank lasted a third of a lap, and the panel said "BOX THIS LAP, 1 L". He rolled home with a tenth of a litre.</summary>
    [Fact]
    public void On_the_last_lap_nobody_is_called_into_the_pits()
    {
        var stage = LapsStage.Started(1);
        (stage.LapLimit, stage.Info) = (6, stage.Info with { PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = 100 } });
        var (fuel, calls) = (16.5f, new HashSet<int>());
        stage.Cockpit = player => (player.Speed, player.FuelLitres) = (SpeedOf(stage), fuel = Math.Max(0, fuel - (3f / 600)));
        stage.Run(60 * 6, () =>
        {
            if (Now(stage).Kind == NowKind.BoxThisLap) calls.Add(stage.Frame.PlayerCar.Lap);
        });
        // It is over some hundred metres before the line. He is told on the lap before, and not when nothing can be done any more.
        Assert.True(stage.Race.Fuel.LapsAtMost < 0.1f && stage.Race.Finish.LapsTotal == 6, $"{stage.Race.Fuel.LapsAtMost:F2} laps left in a race of {stage.Race.Finish.LapsTotal}");
        Assert.Equal([5], calls);
    }

    /// <summary>
    /// In qualifying the tank is nearly empty on purpose: a call at the end of his fast lap would cost him just that lap. And who
    /// watches the stream may be a rival: flags are for everybody, the tank is not.
    /// </summary>
    [Theory]
    [InlineData(SessionKind.Practice, false, true)]
    [InlineData(SessionKind.Practice, true, false)]
    [InlineData(SessionKind.Qualifying, false, false)]
    public void Little_fuel_is_told_to_the_driver_but_not_in_qualifying(SessionKind kind, bool hidden, bool told)
    {
        var stage = new LapsStage(1, kind, at: 0.1, phase: SessionPhase.Racing);
        stage.Info = stage.Info with { PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = 100 } };
        var (fuel, alerts, calls, warnings) = (16f, new AlertsOverlay(), 0, 0);
        var (context, style) = (new OverlayContext(stage.Race) { HidesPlans = hidden }, CockpitStage.Dress(alerts, stage.Info));
        stage.Cockpit = player => (player.Speed, player.FuelLitres) = (SpeedOf(stage), fuel -= 3f / 600);
        stage.Run(60 * 5, () =>
        {
            calls += Now(stage).Kind == NowKind.BoxThisLap ? 1 : 0;
            warnings += CockpitStage.TextsOf(CockpitStage.Draw(context, alerts, style, new DisplayList())).StartsWith("LOW FUEL", StringComparison.Ordinal) ? 1 : 0;
        });
        Assert.True(stage.Race.Fuel.LapsLeft < 1);
        Assert.Equal((kind != SessionKind.Qualifying, told), (calls > 0, warnings > 0));
        stage.Flags = TrackFlags.Red;
        stage.Run(1);
        CockpitStage.Draw(context, alerts, style, new DisplayList());
        stage.Run(1);
        Assert.Equal("RED FLAG", CockpitStage.TextsOf(CockpitStage.Draw(context, alerts, style, new DisplayList())));
        Assert.Equal(Audience.Everybody, alerts.Spec.Audience);
    }

    /// <summary>Under a full-course yellow the lane is closed for a while, and whoever comes in then gets a penalty.</summary>
    [Fact]
    public void Nobody_is_called_into_a_closed_pit_lane()
    {
        var (stage, open) = (Running(), false);
        stage.Cockpit = player => (player.Speed, stage.Frame.PitsOpen) = (SpeedOf(stage), open);
        stage.RunTo(3.2);
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(stage.Frame.PlayerCar.Lap, 62, float.NaN, 'D')] });
        stage.RunTo(3.6);
        Assert.Equal(NowKind.None, Now(stage).Kind);
        open = true;
        stage.Run(0.5);
        Assert.Equal(NowKind.BoxThisLap, Now(stage).Kind);
        open = false;
        stage.Run(0.5);
        Assert.Equal(NowKind.None, Now(stage).Kind);
    }

    [Fact]
    public void The_plan_calls_him_in_with_its_litres_and_not_when_it_is_too_late()
    {
        var stage = Running();
        var lap = stage.Frame.PlayerCar.Lap;
        // The plan changes when he is two seconds from the pits.
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.96);
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(stage.Frame.PlayerCar.Lap, 62, float.NaN, 'D')] });
        stage.Run(2, () => Assert.Equal(NowKind.None, Now(stage).Kind));
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(lap + 1, 62, float.NaN, 'D')] });
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.5);
        Assert.Equal((NowKind.BoxThisLap, 62f), (Now(stage).Kind, Now(stage).Value));
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.01);
        Assert.Equal(NowKind.None, Now(stage).Kind);
    }

    /// <summary>Six laps long any lap is as good as the other: that is news once, not ten minutes.</summary>
    [Fact]
    public void The_stop_window_is_told_when_it_opens()
    {
        var (stage, lit) = (Running(), 0);
        var lap = stage.Frame.PlayerCar.Lap;
        Window(stage.Race.Strategy, (lap + 1, lap + 4));
        stage.Run(60 * 6, () =>
        {
            if (Now(stage).Kind != NowKind.StopWindow) return;
            lit++;
            Assert.Equal((lap + 1, lap + 4f), (Now(stage).Before, Now(stage).Value));
            Assert.Equal(lap + 1, stage.Frame.PlayerCar.Lap);
        });
        Assert.InRange(lit * stage.Step, 19, 21);
    }

    /// <summary>"Any lap" means that he may choose. With one lap left the tank says box, and two answers on one screen are none.</summary>
    [Fact]
    public void On_the_last_lap_of_the_window_nobody_says_any_lap()
    {
        var stage = Running();
        var lap = stage.Frame.PlayerCar.Lap;
        Window(stage.Race.Strategy, (lap + 1, lap + 1));
        stage.Run(60 * 4, () => Assert.NotEqual(NowKind.StopWindow, Now(stage).Kind));
    }

    /// <summary>The plan has taken the first lap of the window. Beside "box this lap" on the strategy overlay stood here that any lap will do.</summary>
    [Fact]
    public void On_the_lap_of_his_stop_nobody_says_any_lap()
    {
        var stage = Running();
        var lap = stage.Frame.PlayerCar.Lap;
        Window(stage.Race.Strategy, (lap + 1, lap + 4));
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(lap + 1, 62, float.NaN, 'D')] });
        stage.Run(60, () => Assert.NotEqual(NowKind.StopWindow, Now(stage).Kind));
        Assert.Equal((lap + 1, true), (stage.Frame.PlayerCar.Lap, stage.Race.Strategy.CallsIn));
    }

    /// <summary>He may have good reasons to stay out until his stop. Whoever hears the same for half an hour does not listen any more.</summary>
    [Fact]
    public void Better_tyres_are_told_once_and_again_when_they_pay_clearly_more()
    {
        var stage = Running();
        NextLook(stage.Race.Weather) = double.MaxValue;
        Assert.InRange(LitWith(1.2f), 19, 21);
        Assert.Equal(0, LitWith(0.1f));
        Assert.Equal(0, LitWith(2));
        Assert.InRange(LitWith(2.3f), 19, 21);
        // His own tyres are the better ones for a while: the next time it is news again.
        Assert.Equal(0, LitWith(-0.5f));
        Assert.InRange(LitWith(0.6f), 19, 21);

        double LitWith(float gain)
        {
            var lit = 0;
            Tyres(stage.Race.Weather, new Crossover { Better = gain > 0 ? TyreKind.Wet : TyreKind.Dry, Gain = gain, Cars = 5, Trust = Trust.Measured });
            stage.Run(180, () => lit += Now(stage).Kind == NowKind.OtherTyres ? 1 : 0);
            return lit * stage.Step;
        }
    }

    /// <summary>The first one on slicks was slower for some laps in a recorded race, and three laps later all the others had them: wets that are faster on a drying track are so only for the moment.</summary>
    [Theory]
    [InlineData(TrackTrend.Drying, 'D', false)]
    [InlineData(TrackTrend.Drying, 'W', true)]
    [InlineData(TrackTrend.Steady, 'D', true)]
    public void Tyres_that_are_better_only_for_the_moment_are_not_told(TrackTrend track, char planned, bool isTold)
    {
        var (stage, lit) = (Running(), 0);
        NextLook(stage.Race.Weather) = double.MaxValue;
        Track(stage.Race.Weather, track);
        Tyres(stage.Race.Weather, new Crossover { Better = TyreKind.Wet, Gain = 1.2f, Cars = 5, Trust = Trust.Measured });
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(40, 40, float.NaN, planned)] });
        stage.Run(120, () => lit += Now(stage).Kind == NowKind.OtherTyres ? 1 : 0);
        Assert.Equal(isTold, lit > 0);
    }

    /// <summary>The stop window opens, and three seconds later a faster car comes.</summary>
    [Fact]
    public void What_a_faster_car_has_covered_is_told_when_it_has_passed()
    {
        var stage = Running((Faster, -0.05));
        Window(stage.Race.Strategy, (stage.Frame.PlayerCar.Lap, stage.Frame.PlayerCar.Lap + 4));
        var seen = new List<NowKind>();
        stage.Run(90, () => seen.Add(Now(stage).Kind));
        var car = seen.IndexOf(NowKind.FasterBehind);
        Assert.InRange(seen[..car].Count(kind => kind == NowKind.StopWindow) * stage.Step, 1, 5);
        Assert.InRange(seen[car..].Count(kind => kind == NowKind.StopWindow) * stage.Step, 19, 21);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nextLook")]
    private static extern ref double NextLook(WeatherTrend weather);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Crossover")]
    private static extern void Tyres(WeatherTrend weather, Crossover crossover);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Track")]
    private static extern void Track(WeatherTrend weather, TrackTrend track);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Window")]
    private static extern void Window(StrategyDesk desk, (int, int) window);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Plan")]
    private static extern void Plan(StrategyDesk desk, StopOption? plan);

    [Fact]
    public void After_a_stop_he_sees_what_it_has_cost_and_who_has_stopped_too()
    {
        var stage = Running((Mine, 0.2), (Mine, -0.1));
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace, stage.Cars[2].ClassPlace) = (1, 2, 3);
        stage.Run(1);
        // The leader is almost a lap ahead and comes in soon after the player.
        stage.Cars[1].Distance = stage.Cars[0].Distance + 0.97;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.95);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.RunTo(Math.Floor(stage.Cars[1].Distance) + 0.95, 1);
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 4);
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.02);
        stage.Cars[0].Stands = true;
        stage.Run(20);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        (stage.Cars[1].ClassPlace, stage.Cars[2].ClassPlace, stage.Cars[0].ClassPlace) = (1, 2, 3);
        stage.Cars[0].Stands = false;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.05);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.OnTrack, false, 1);
        stage.Run(0.5);
        Assert.Equal((NowKind.Changed, 2f, 3f, 1), (Now(stage).Kind, Now(stage).Before, Now(stage).Value, Now(stage).Car));
        stage.Run(9);
        Assert.NotEqual(NowKind.Changed, Now(stage).Kind);
    }

    [Fact]
    public void In_the_lane_a_repair_flag_does_not_hide_the_way_to_the_box()
    {
        var stage = Running();
        stage.Info = stage.Info with { Version = 2, Track = stage.Info.Track with { PitStallFraction = 0.02f } };
        stage.Cars[0].Flags = CarFlags.Repair;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.95);
        Assert.Equal(NowKind.Penalty, Now(stage).Kind);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.Run(1);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        // In steps of five metres.
        Assert.Equal(0, Now(stage).Value % 5);
        Assert.InRange(Now(stage).Value, 230, 260);
    }

    [Theory]
    [InlineData(SessionKind.Race, NowKind.PitLane)]
    [InlineData(SessionKind.Practice, NowKind.None)]
    public void Only_where_time_counts_he_is_sent_out_of_his_box(SessionKind kind, NowKind expected)
    {
        var stage = new LapsStage(1, kind, at: 0.1, phase: SessionPhase.Racing);
        stage.Cockpit = player => (player.Speed, player.InPitStall, player.StallStatus) = (SpeedOf(stage), stage.Cars[0].Stands, stage.Cars[0].Stands ? PitStallStatus.Complete : PitStallStatus.None);
        stage.RunTo(1.95);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.RunTo(2.02);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        (stage.Cars[0].Stands, stage.Cars[0].Spot) = (true, TrackSpot.PitStall);
        stage.Run(10);
        Assert.Equal((StopStep.Go, expected), (stage.Race.Pits.Mine.Step, Now(stage).Kind));
    }

    [Fact]
    public void After_his_flag_nothing_matters_any_more()
    {
        var stage = Running((Faster, -0.03));
        stage.Run(1);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
        (stage.Phase, stage.Cars[1].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.1);
        stage.Run(6);
        Assert.Equal(NowKind.None, Now(stage).Kind);
    }

    /// <summary>Ten minutes of a GT3 car among twenty prototypes, eighteen LMP2 cars and 25 others of its class.</summary>
    [Fact]
    public void The_panel_is_calm_in_a_busy_race()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 45, Incidents = [] });
        var frame = new Frame();
        simulator.RunUntil(300, 0.2, frame, _ => race.Update(frame, simulator.Info));
        var (last, since, shortest, changes, whileBraking, kinds) = (race.Moment.Topic, race.Moment.Since, double.PositiveInfinity, 0, 0, new HashSet<NowKind>());
        simulator.RunUntil(900, 0.1, frame, _ =>
        {
            race.Update(frame, simulator.Info);
            var topic = race.Moment.Topic;
            kinds.Add(topic.Kind);
            if (topic == last) return;
            changes++;
            if (race.Track.Load == 3 && topic.Kind is not (NowKind.Penalty or NowKind.PitLane or NowKind.BoxThisLap)) whileBraking++;
            if (race.Moment.Since != since && last.Kind != NowKind.None && topic.Kind is NowKind.None or > NowKind.FasterBehind) shortest = Math.Min(shortest, race.Moment.Since - since);
            (last, since) = (topic, race.Moment.Since);
        });
        Assert.Contains(NowKind.FasterBehind, kinds);
        Assert.Equal(0, whileBraking);
        Assert.True(shortest >= 4.99, $"a topic was gone after {shortest:F1} s");
        Assert.InRange(changes / 10.0, 1, 30);
    }

    [Fact]
    public void Choosing_costs_no_memory()
    {
        var stage = Running((Faster, -0.03), (Mine, 0.012), (Slower, 0.05));
        stage.Run(10);
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                stage.Frame.Clock += 0.3;
                stage.Race.Moment.Update();
            }
        }));
    }
}
