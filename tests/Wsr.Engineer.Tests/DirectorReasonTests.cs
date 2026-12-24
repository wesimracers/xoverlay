using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>Every reason to speak has its sentence, comes once, and at its time.</summary>
public sealed class DirectorReasonTests
{
    private const int Lap = 5;
    private static readonly StopOption OneStop = new() { Stops = [new PlannedStop(20, 40, float.NaN, 'D')] }, TwoStops = new() { Stops = [new PlannedStop(12, 40, float.NaN, 'D'), new PlannedStop(24, 40, float.NaN, 'D')] };

    /// <summary>Nobody of his class is near: no fight gets in between.</summary>
    private static readonly Wsr.Core.Demo.DemoScript Lonely = DirectorRace.Calm with { Field = [(Wsr.Core.Demo.DemoScript.Gtp, 3), (Wsr.Core.Demo.DemoScript.Lmp2, 2), (Wsr.Core.Demo.DemoScript.Gt3, 1)], Player = 5 };

    /// <summary>What a module says from lap five on, and what he makes of it.</summary>
    public static TheoryData<string, string> Reasons => new()
    {
        { "skip a stop", "door.skip-stop" }, { "other tyres", "door.tyres" }, { "undercut", "door.undercut" }, { "cover", "door.cover" }, { "far door", "" }, { "cheap door", "" },
        { "too dear", "saving.too-dear" }, { "not known", "saving.unknown" }, { "where", "goal.save saving.where" }, { "low sun", "sun.low" }, { "free tyres", "tyres.free" },
        { "points go", "points.budget" }, { "points gone", "limits.count" }, { "slicks", "tyres.switch" }, { "slicks maybe", "tyres.maybe" }, { "one car on slicks", "" },
        { "drying", "track.drying" }, { "rain soon", "rain.coming" }, { "last race", "last-race" }, { "damage", "answer.damage" },
        { "another plan", "plan.changed" }, { "another letter", "plan.letter" }, { "tomorrow", "box.next pit.ask" },
    };

    private static void Plant(DirectorRace race, string reason)
    {
        var state = race.Race;
        var (strategy, weather, points) = (state.Strategy, state.Weather, state.Incidents);
        switch (reason)
        {
            case "skip a stop": Open(DoorKind.SkipAStop, Lap + 2, 20); break;
            case "other tyres": Open(DoorKind.OtherTyres, Lap + 2, 20); break;
            case "undercut": Open(DoorKind.Undercut, Lap + 2, 20); break;
            case "cover": Open(DoorKind.CoverRival, Lap + 2, 20); break;
            case "far door": Open(DoorKind.SkipAStop, Lap + 12, 20); break;
            case "cheap door": Open(DoorKind.SkipAStop, Lap + 2, 3); break;
            case "too dear": Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(2, 10, 30, 8, 6, float.NaN, [], Trust.Measured)); break;
            case "not known": Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(float.NaN, float.NaN, 30, 6, 0, float.NaN, [], Trust.Unknown)); break;
            case "where":
                Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(0.1f, 1, 30, 8, 6, 50, [1, 7], Trust.Measured));
                race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 9, 9, 0.1f, Lap);
                break;
            case "low sun": Planted.Set(strategy, nameof(StrategyDesk.Next), new[] { new NextMark(NextKind.LowSun, Lap + 2, Lap + 9, -1) }); break;
            case "free tyres":
                race.Plan = new StopOption { Stops = [new PlannedStop(Lap + 2, 40, float.NaN, TyreMark.Unknown)] };
                Planted.Set(strategy, nameof(StrategyDesk.FreeTyres), 4);
                break;
            case "points go": Points(8, 0.7f); break;
            case "points gone": Points(22, 0.95f); break;
            case "slicks": Cross(4, Trust.Measured); break;
            case "slicks maybe": Cross(2, Trust.Estimated); break;
            case "one car on slicks": Cross(1, Trust.Unknown, active: false); break;
            case "drying": Planted.Set(weather, nameof(WeatherTrend.Track), TrackTrend.Drying); break;
            case "rain soon":
                Planted.Set(weather, nameof(WeatherTrend.Forecast), new[] { new RainPoint(state.Frame.SessionTime + 700, state.Frame.SessionTime + 2000, 0.8f, 0.5f, false) });
                Planted.Set(weather, nameof(WeatherTrend.ForecastAt), state.Now);
                break;
            case "last race":
                Planted.Set(state.Delta, nameof(DeltaBoard.AgainstLastRace), Reading.Measured(14));
                Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), 3f);
                break;
            case "damage":
                race.Plan = new StopOption { Stops = [new PlannedStop(Lap + 3, 40, float.NaN, 'D')] };
                Planted.Set(Planted.Inside(state.Driving, "_health"), "Check", new CarCheck(3, 4, 1.2f, 0, 0.3f, Trust.Measured));
                break;
            case "another plan": race.Plan = OneStop with { Stops = [OneStop.Stops[0] with { Lap = 11 }] }; break;
            case "another letter": race.Plan = TwoStops; break;
            case "tomorrow": race.Plan = OneStop with { Stops = [OneStop.Stops[0] with { Lap = Lap + 1 }] }; break;
        }

        void Open(DoorKind kind, int last, float worth) => Planted.Set(strategy, nameof(StrategyDesk.Doors), new[] { new Door(kind, last, worth, 0.03f, -1) });

        void Points(int gone, float chance)
        {
            Planted.Set(points, nameof(IncidentBook.Points), gone);
            Planted.Set(points, nameof(IncidentBook.NextPenaltyAt), 25);
            Planted.Set(points, nameof(IncidentBook.PenaltyChance), chance);
            Planted.Set(points, nameof(IncidentBook.GoneAtLap), Reading.Estimated(30));
        }

        void Cross(int cars, Trust trust, bool active = true) => Planted.Set(weather, nameof(WeatherTrend.Crossover), new Crossover { Active = active, Better = TyreKind.Wet, Gain = 1.2f, Cars = cars, Trust = trust });
    }

    [Theory]
    [MemberData(nameof(Reasons))]
    public void A_reason_becomes_one_sentence(string reason, string calls)
    {
        var race = new DirectorRace(Lonely, settings => settings.Engineer.TalkLevel = TalkLevel.Talkative) { Plan = OneStop };
        race.Modules = state =>
        {
            if (reason.StartsWith("another", StringComparison.Ordinal)) Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', OneStop), ('B', TwoStops) });
            if (state.Me >= 0 && state.Frame.PlayerCar.Lap >= Lap && state.Frame.PlayerCar.Lap < Lap + 3) Plant(race, reason);
        };
        race.Game = frame =>
        {
            frame.Weather.Wetness = 3;
            // It stands low, right behind the first corner.
            if (reason == "low sun" && race.Race.Track.Corners is [var first, ..]) (frame.Weather.SunHeight, frame.Weather.SunFrom) = (0.1f, race.Race.Track.DirectionAt(first.BrakingStart));
        };
        race.To(Lap, 0.02f);
        race.Run(300);
        var said = race.Said.Where(call => !call.StartsWith("lap.", StringComparison.Ordinal) && !call.StartsWith("praise.", StringComparison.Ordinal)).ToList();
        // With a stop so near the calls to the box follow by themselves.
        if (calls.Length == 0) Assert.Empty(said);
        else Assert.StartsWith(calls, string.Join(" ", said), StringComparison.Ordinal);
        Assert.All(calls.Split(' ', StringSplitOptions.RemoveEmptyEntries), call => Assert.Single(said, one => one == call));
    }

    // ---- the car that is close ----

    private static Action<RaceState> Topic(NowKind kind, int car, Place place = default) => race =>
        Planted.Set(race.Moment, nameof(NowBoard.Topic), new NowTopic(kind, car, 1, 0.8f, place, 4, kind == NowKind.NotYourRace ? 1 : 0, Trust.Measured));

    [Theory]
    [InlineData(NowKind.NotYourRace, true, "race.not-yours")]
    [InlineData(NowKind.Fight, true, "race.yours")]
    // "You are strongest at sixty percent of the lap" helps nobody.
    [InlineData(NowKind.Fight, false, "")]
    public void The_car_that_is_close_is_told_once(NowKind kind, bool named, string call)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var rival = race.Race.Relative.Ahead[0].Car;
        race.Game = frame => Follow(frame, rival);
        race.Modules = Topic(kind, rival, new Place(named ? PlaceKind.Turn : PlaceKind.Share, named ? 5 : 0, "", 0.3f));
        race.Run(600);
        Assert.Equal(call.Length > 0 ? [call] : [], race.Said);
    }

    [Fact]
    public void In_a_fight_he_speaks_of_the_fight_and_of_nothing_else()
    {
        // Somebody of his class who was far away has just caught him.
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var near = race.Race.Relative.Ahead.ToArray().Concat(race.Race.Relative.Behind.ToArray()).Take(4).Select(row => row.Car).ToList();
        var rival = race.Race.Standings.Mine!.Rows.ToArray().First(row => row.Car != race.Race.Me && !near.Contains(row.Car)).Car;
        race.Game = frame => Follow(frame, rival, lapsAhead: 0);
        race.Run(6);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, Lap);
        race.Modules = Topic(NowKind.Fight, rival, new Place(PlaceKind.Turn, 5, "", 0.3f));
        race.Run(48);
        Assert.Equal(["race.yours"], race.Said);
        Assert.Contains(race.Director.Calls.All, remark => remark is { Call: "goal.hold", Fate: Fate.Waits, Why: "he was in a fight" });
    }

    [Fact]
    public void He_speaks_of_close_cars_at_most_three_times_an_hour()
    {
        var race = new DirectorRace();
        race.To(3, 0.02f);
        var cars = Enumerable.Range(0, race.Race.Frame.CarCount).Where(car => car != race.Race.Me).ToArray();
        var now = 0;
        race.Game = frame => Follow(frame, cars[now]);
        race.Modules = state => Topic(NowKind.NotYourRace, cars[now])(state);
        for (; now < cars.Length - 1; now++) race.Run(150);
        Assert.Equal(3, race.Times("race.not-yours"));
    }

    /// <summary>This car drives just in front of him.</summary>
    private static void Follow(Frame frame, int car, int lapsAhead = 1)
    {
        ref var me = ref frame.PlayerCar;
        var place = me.LapFraction + 0.007f;
        (frame.Cars[car].LapFraction, frame.Cars[car].LapsCompleted, frame.Cars[car].Lap) = (place - MathF.Floor(place), me.LapsCompleted + lapsAhead + (int)MathF.Floor(place), me.Lap + lapsAhead + (int)MathF.Floor(place));
        (frame.Cars[car].Spot, frame.Cars[car].OnPitRoad) = (TrackSpot.OnTrack, false);
    }
}
