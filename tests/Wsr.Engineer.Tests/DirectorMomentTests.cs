using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>When he opens his mouth, and when he closes it.</summary>
public sealed class DirectorMomentTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1);

    private static void TellEveryLap(DirectorRace race, params string[] topics)
    {
        race.Run(70);
        foreach (var topic in topics) Assert.True(race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 1, topic, ForLaps: 10)));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void He_talks_after_a_corner_plus_the_delay_and_is_done_before_the_next_braking(float delay)
    {
        var (starts, ends) = (new List<(float SinceExit, float ToBraking)>(), new List<float>());
        var race = new DirectorRace(set: settings => settings.Engineer.SpeakDelay = delay);
        TellEveryLap(race, "gap-leader", "fuel", "laps");
        var spoke = false;
        race.Then = state =>
        {
            var speaks = race.Line.State == LineState.Speaking;
            if (speaks) Assert.True(state.Track.Load < 3, $"load {state.Track.Load} on lap {state.Frame.PlayerCar.Lap} at {state.Frame.PlayerCar.LapFraction:0.00}");
            if (speaks && !spoke) starts.Add((state.Track.SecondsSinceExit, state.Track.SecondsToBraking));
            if (!speaks && spoke) ends.Add(state.Track.SecondsToBraking);
            spoke = speaks;
        };
        race.Run(500, 0.05);
        Assert.True(starts.Count is >= 10 and <= 15, race.Story());
        Assert.All(starts, start => Assert.True(start.SinceExit >= delay, $"{start.SinceExit:0.0} s after the corner"));
        Assert.All(ends, left => Assert.True(left is > 0.8f or float.NaN, $"only {left:0.0} s before braking"));
        Assert.All(race.Line.Heard, heard => Assert.True(heard.Until - heard.From <= 5.5));
        Assert.DoesNotContain(race.Director.Calls.All, remark => remark.Fate == Fate.CutOff);
    }

    [Fact]
    public void Where_nobody_knows_the_corners_only_something_short_is_said_right_after_one()
    {
        // No turning and no steering reaches us, as in recordings of the old app.
        var race = new DirectorRace(knowledge: new KeptKnowledge()) { Game = frame => (frame.Player.YawRate, frame.Player.Steering, frame.Player.Heading) = (0, 0, 0) };
        TellEveryLap(race, "gap-leader", "fuel", "laps");
        var spoke = false;
        race.Then = state =>
        {
            var speaks = race.Line.State == LineState.Speaking;
            if (speaks && !spoke) Assert.InRange(state.Track.SecondsSinceExit, 1, 2.1f);
            spoke = speaks;
        };
        race.Run(500, 0.05);
        Assert.Empty(race.Race.Track.Corners);
        Assert.True(race.Line.Heard.Count > 3, race.Story());
        Assert.All(race.Line.Heard, heard => Assert.True(heard.Until - heard.From < 3.5));
    }

    [Fact]
    public void A_car_beside_him_and_the_word_of_the_spotter_come_first()
    {
        var race = new DirectorRace();
        race.To(4, 0.3f);
        race.Goal = Push;
        race.Game = frame => frame.Player.Beside = SideBySide.Left;
        race.Run(110);
        Assert.Empty(race.Said);
        Assert.Contains("beside him", race.Director.Calls.All[^1].Why);
        race.Game = frame => frame.Player.Beside = SideBySide.Clear;
        var clear = race.Race.Now;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking), race.Story());
        Assert.True(race.Race.Now - clear >= 0.7);
    }

    [Fact]
    public void He_stops_when_the_driver_has_to_brake_and_says_what_is_over_soon_once_more_in_short()
    {
        var race = new DirectorRace { Window = (6, 12) }.Stops(12);
        race.To(5, 0.05f);
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking), race.Story());
        race.Run(0.8);
        race.Game = frame => frame.Player.Brake = 1;
        race.Run(0.3);
        Assert.Equal(LineState.Silent, race.Line.State);
        Assert.Single(race.Line.Heard);
        Assert.False(race.Line.Last!.Whole);
        race.Run(2);
        race.Game = null;
        Assert.True(race.Until(() => race.Line.Heard.Count == 2));
        Assert.Equal(["window.any", "window.any"], race.Said);
        Assert.True(race.Line.Last!.Whole);
        Assert.Equal(Fate.Said, Assert.Single(race.Director.Calls.All, remark => remark.Call == "window.any").Fate);
    }

    [Fact]
    public void What_is_only_useful_is_not_said_again_when_he_had_to_stop()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking), race.Story());
        race.Run(0.8);
        race.Game = frame => frame.Player.Brake = 1;
        race.Run(1);
        race.Game = null;
        race.Run(200);
        Assert.Equal(["goal.push"], race.Said);
        Assert.Equal((Fate.CutOff, "he had to brake"), (race.Director.Calls.All[^1].Fate, race.Director.Calls.All[^1].Why));
    }

    [Fact]
    public void The_call_to_the_box_ends_before_the_pit_entry_whatever_the_driver_does()
    {
        var race = new DirectorRace();
        race.To(5, 0.6f);
        // He brakes and turns all the way: there is no quiet place.
        race.Game = frame => frame.Player.Brake = 0.5f;
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1, 60));
        Assert.Equal("Box this lap. Box.", Assert.Single(race.Line.Heard).Text);
        // Nobody has shown him yet where the pit lane begins: at 95.5% of the lap.
        Assert.InRange(race.Race.Curves.Seconds(race.Race.Me, race.Race.Frame.PlayerCar.LapFraction, 0.955f).Value, 3, 12);
    }

    [Fact]
    public void Behind_the_safety_car_he_has_time_after_the_instruction()
    {
        var race = new DirectorRace();
        race.To(4, 0.3f);
        race.Goal = Push;
        race.Game = frame => frame.Flags |= TrackFlags.Caution;
        Assert.True(race.Until(() => race.Line.Heard.Count == 1, 5));
        race.Stops(12).Window = (4, 12);
        var began = race.Line.Heard[0].Until;
        Assert.True(race.Until(() => race.Line.Heard.Count == 2, 60));
        Assert.Equal(["flag.caution", "window.any"], race.Said);
        Assert.True(race.Line.Heard[1].From - began is > 15 and < 30, race.Story());
    }

    [Fact]
    public void On_the_grid_there_is_time_and_on_the_formation_lap_there_is_none()
    {
        // A third of the tank for a race that needs two of them and no stop.
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.33f, Formation = 200, RaceSeconds = 2400 });
        race.Game = frame =>
        {
            if (race.Truth.Time > 60) return;
            frame.Phase = SessionPhase.WarmUp;
            frame.Player.Speed = 0;
        };
        Assert.True(race.Until(() => race.Line.Heard.Count == 1, 60));
        Assert.Matches("^Only twenty-seven litres in the tank. The first stint needs seventy-[a-z]+ litres.$", Assert.Single(race.Line.Heard).Text);
        race.Run(130);
        Assert.Single(race.Said);
    }

    [Fact]
    public void In_the_last_two_laps_only_what_is_over_soon_is_said()
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 8 });
        race.To(7, 0.05f);
        var before = race.Said.Count();
        race.Goal = Push;
        Assert.True(race.Until(() => race.Race.Laps[race.Race.Me].Finished));
        race.Run(30);
        Assert.Equal(["flag.last-lap", "flag.finish"], race.Said.Skip(before));
    }

    /// <summary>"Your best yet, thirty-five seven", and two laps later again "thirty-five seven": he hears tenths, so a hundredth less is no news.</summary>
    [Theory]
    [InlineData(1, "lap.best", 4)]
    [InlineData(5, "lap.class-best", 2)]
    public void A_best_lap_is_praised_only_when_he_hears_another_time(int seed, string call, int times)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Seed = seed });
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Practice }] };
        race.To(2, 0.05f);
        race.Run(2400);
        var told = race.Line.Heard.Where(heard => heard.Call.Name == call).Select(heard => MathF.Round(heard.Call.Facts.Facts.First(fact => fact.Path == "me.best_lap_time").Value, 1)).ToList();
        Assert.Equal(told.Distinct().OrderDescending(), told);
        Assert.Equal(times, told.Count);
    }

    [Fact]
    public void In_practice_nobody_fights_and_he_may_talk_beside_another_car()
    {
        var race = new DirectorRace();
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Practice }] };
        race.To(5, 0.05f);
        var near = race.Race.Relative.Ahead.ToArray().Concat(race.Race.Relative.Behind.ToArray()).Take(4).Select(row => row.Car).ToList();
        var rival = Enumerable.Range(0, race.Race.Frame.CarCount).First(car => car != race.Race.Me && race.Race.SameClass(car, race.Race.Me) && !near.Contains(car));
        race.Game = frame =>
        {
            ref var me = ref frame.PlayerCar;
            var place = me.LapFraction + 0.007f;
            (frame.Cars[rival].LapFraction, frame.Cars[rival].LapsCompleted, frame.Cars[rival].Lap) = (place - MathF.Floor(place), me.LapsCompleted + (int)MathF.Floor(place), me.Lap + (int)MathF.Floor(place));
            (frame.Cars[rival].Spot, frame.Cars[rival].OnPitRoad) = (TrackSpot.OnTrack, false);
        };
        race.Run(6);
        race.Modules = state => Planted.Set(state.Weather, nameof(WeatherTrend.Track), TrackTrend.Drying);
        race.Race.Events.Add(RaceEventKind.PersonalBest, race.Race.Me, value: 95, before: 96);
        race.Run(45);
        Assert.DoesNotContain(race.Director.Calls.All, remark => remark.Why == "he was in a fight");
    }
}
