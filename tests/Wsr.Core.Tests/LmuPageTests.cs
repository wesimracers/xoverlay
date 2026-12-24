using Wsr.Core.Games.Lmu;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class LmuPageTests
{
    private const string Weather = "http://127.0.0.1:6397/rest/sessions/weather", Stops = "http://127.0.0.1:6397/rest/garage/UIScreen/RepairAndRefuel";

    /// <summary>In the garage of a race of one hour that is under way, with the page switched on.</summary>
    private static FakeGame Garage(bool on = true)
    {
        var game = new FakeGame(Sim.LeMansUltimate) { Driving = false, End = 3700 };
        game.Cars.Add(new FakeCar { Slot = 4, Driver = "Me", Vehicle = "Mine #1:LM", IsPlayer = true, Control = 1, LapStart = 100 });
        game.Page.On = on;
        return game;
    }

    /// <summary>Lets the game run, and waits for the answers, which come on other threads.</summary>
    private static async Task Run(FakeGame game, double seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            if (game.Page.Question is { } question) await question;
            game.Step(1);
        }
    }

    private static readonly string[] Points = ["START", "NODE_25", "NODE_50", "NODE_75", "FINISH"];

    /// <summary>The answer has the points in the order of the alphabet, not of the race.</summary>
    private static string WeekendAnswer(params int[] raceChances)
    {
        return $$$"""{"PRACTICE":{{{Part([0, 0, 0, 0, 0])}}},"QUALIFY":{},"RACE":{{{Part(raceChances)}}}}""";

        static string Part(int[] chances) => "{" + string.Join(",", Points.Order(StringComparer.Ordinal).Select(name =>
        {
            var i = Array.IndexOf(Points, name);
            return $$$"""
                "{{{name}}}":{"WNV_HUMIDITY":{"currentValue":46,"stringValue":"46%"},"WNV_RAIN_CHANCE":{"currentValue":{{{chances[i]}}},"stringValue":"x"},"WNV_SKY":{"currentValue":{{{(chances[i] > 0 ? 7 : 1)}}},"stringValue":"曇り"},"WNV_TEMPERATURE":{"currentValue":{{{20 - i}}},"stringValue":"22 °"},"WNV_STARTTIME":{"currentValue":null}}
                """;
        })) + "}";
    }

    private const string StopsAnswer = """
        {"teamInfo":{"driverNames":["Somebody Private"]},"pitStopTimes":{"times":{"BrakeChange":120.0,"DriverChange":25.0,"FixAeroDamage":30.0,"FixAllDamage":30.0,"FixRandomDelay":5.0,"FourTireChange":12.0,"TwoTireChange":4.5,
         "FuelFillRate":3.4,"FuelInsert":1.0,"FuelRandomDelay":2.0,"FuelRemove":1.0,"RandomTireDelay":1.0,"TireTimeConcurrent":0.0,"OnTheFlyPressure":false,"virtualEnergyFillRate":0.025,"virtualEnergyInsert":0.0,"virtualEnergyRemove":0.0}},
         "weatherForecast":{"nodes":{"RainChance":[0,0,0,60,60],"Sky":[0,1,1,8,8],"Temperature":[18,17,16,16,16],"StartTime":[0,0,0,0,0]}}}
        """;

    [Fact]
    public async Task In_the_garage_both_questions_are_asked_once()
    {
        var game = Garage();
        game.Web.On(Weather, 200, WeekendAnswer(0, 0, 80, 0, 0)).On(Stops, 200, StopsAnswer);
        await Run(game, 9);
        Assert.Empty(game.Web.Calls);               // the session is still loading
        await Run(game, 60);
        Assert.Equal([Weather, Stops], game.Web.Calls.Select(call => call.Address));
        Assert.All(game.Web.Calls, call => Assert.Equal(("GET", 0), (call.Method, call.Body.Length)));
        // The green flag was at 100, rain is planned for the middle of the hour: half way to it, minus 30 percent of the hour.
        Assert.Equal([new RainPoint(100, 370, 0, 0, false), new RainPoint(370, 1270, 0.8f, 0.15f, false), new RainPoint(1270, 3700, 0, 0, false)], game.Reader.Info.Forecast);
        Assert.Equal((12f, 4.5f), (game.Reader.Info.PitTimes!.FourTyres, game.Reader.Info.PitTimes.TwoTyres));
        Assert.StartsWith("Forecast and pit times read at ", game.Page.State);
        Assert.True(game.Page.Works);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Switched_off_or_on_track_nothing_is_ever_asked(bool on, bool driving)
    {
        var game = Garage(on);
        game.Driving = driving;
        await Run(game, 60);
        Assert.Empty(game.Web.Calls);
        Assert.Empty(game.Reader.Info.Forecast);
    }

    [Fact]
    public async Task A_car_that_still_rolls_is_not_in_the_garage()
    {
        var game = Garage();
        game.Cars[0].Speed = 30;
        await Run(game, 40);
        Assert.Empty(game.Web.Calls);
    }

    [Fact]
    public async Task What_was_read_in_practice_serves_the_race_and_is_not_asked_again()
    {
        var game = Garage();
        (game.Session, game.End) = (1, 3600);
        game.Web.On(Weather, 200, WeekendAnswer(80, 80, 80, 80, 80)).On(Stops, 200, StopsAnswer);
        await Run(game, 30);
        Assert.Equal([new RainPoint(0, 3600, 0, 0, false)], game.Reader.Info.Forecast);
        // The game loads the race for two minutes. Then the driver goes straight to his car, and before the green flag nobody knows when it ends.
        game.Track = "";
        for (var i = 0; i < 120; i++) game.Step(1);
        game.Track = "Circuit de la Sarthe";
        (game.Session, game.Clock, game.End, game.Phase, game.Driving, game.Cars[0].LapStart) = (10, 0, int.MinValue, 3, true, -1);
        await Run(game, 30);
        Assert.Empty(game.Reader.Info.Forecast);
        Assert.NotNull(game.Reader.Info.PitTimes);
        (game.Phase, game.Cars[0].LapStart, game.End) = (5, 31, 1831);
        await Run(game, 30);
        Assert.Equal([new RainPoint(31, 1831, 0.8f, 0.15f, false)], game.Reader.Info.Forecast);
        var forecast = game.Reader.Info.Forecast;
        game.Cars.Add(new FakeCar { Slot = 9, Driver = "Late guest", Vehicle = "His #2:LM" });
        (game.Driving, game.Cars[0].Speed) = (false, 0);
        await Run(game, 30);
        Assert.Same(forecast, game.Reader.Info.Forecast);       // still the same one, so its age goes on counting
        Assert.Equal(2, game.Web.Calls.Count);
        // Another track is another weekend, and so is the same track an hour later.
        (game.Track, game.Clock) = ("Fuji Speedway", 0);
        await Run(game, 5);
        Assert.Empty(game.Reader.Info.Forecast);
        Assert.Null(game.Reader.Info.PitTimes);
        game.Web.On(Weather, 200, WeekendAnswer(0, 0, 0, 0, 0)).On(Stops, 200, StopsAnswer);
        await Run(game, 30);
        Assert.NotNull(game.Reader.Info.PitTimes);
        (game.Now, game.Session, game.Clock) = (game.Now + 3600, 11, 0);
        game.Step();
        Assert.Null(game.Reader.Info.PitTimes);
    }

    [Fact]
    public async Task Other_cars_in_one_session_do_not_bring_more_questions()
    {
        var game = Garage();
        game.Session = 1;
        game.Web.On(Weather, 200, WeekendAnswer(0, 0, 80, 0, 0)).On(Stops, 200, StopsAnswer);
        foreach (var model in (string[])["Ferrari 296 LMGT3 Evo", "Porsche 963", "BMW M4 LMGT3 Evo"])
        {
            game.Cars[0].Model = model;
            await Run(game, 30);
        }
        Assert.Equal(2, game.Web.Calls.Count);
        Assert.Equal((1, null), (game.Reader.Info.Forecast.Count, game.Reader.Info.PitTimes));       // the times are those of the Ferrari
    }

    [Fact]
    public async Task The_plan_survives_a_race_whose_number_comes_before_its_clock()
    {
        var game = Garage();
        (game.Session, game.End) = (1, 3600);
        game.Web.On(Weather, 200, WeekendAnswer(80, 80, 80, 80, 80)).On(Stops, 200, StopsAnswer);
        await Run(game, 30);
        game.Session = 10;
        game.Step();
        (game.Clock, game.End, game.Cars[0].LapStart, game.Driving) = (0, 1800, 0.2, true);
        game.Step();
        Assert.Equal(0.8f, Assert.Single(game.Reader.Info.Forecast).Chance);
    }

    [Fact]
    public async Task The_warm_up_has_no_forecast_but_asks_for_that_of_the_race()
    {
        var game = Garage();
        game.Session = 9;
        game.Web.On(Weather, 200, WeekendAnswer(80, 80, 80, 80, 80)).On(Stops, 200, StopsAnswer);
        await Run(game, 30);
        Assert.Equal((2, 0), (game.Web.Calls.Count, game.Reader.Info.Forecast.Count));
        game.Session = 10;
        await Run(game, 30);
        Assert.Equal((2, 1), (game.Web.Calls.Count, game.Reader.Info.Forecast.Count));
    }

    [Fact]
    public async Task A_failed_first_question_is_made_good_by_the_second()
    {
        var game = Garage();
        game.Web.On(Weather, 503, "").On(Stops, 200, StopsAnswer);
        await Run(game, 40);
        Assert.Equal(2, game.Web.Calls.Count);
        Assert.Equal((0.6f, 0.3f, 12f), (game.Reader.Info.Forecast[^1].Chance, game.Reader.Info.Forecast[^1].Rain, game.Reader.Info.PitTimes!.FourTyres));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"RACE":{"START":{}}}""")]
    [InlineData("""{"RACE":{"START":{"WNV_RAIN_CHANCE":{"currentValue":"80"}}}}""")]
    [InlineData("""{"RACE":7,"pitStopTimes":{"times":{"FourTireChange":-1}},"weatherForecast":{"nodes":{"RainChance":[0,0,0,60],"Sky":[0,1,1,8,8],"Temperature":[18,17,16,16,900]}}}""")]
    public async Task Nonsense_from_the_page_is_no_forecast(string answer)
    {
        var game = Garage();
        game.Web.On(Weather, 200, answer).On(Stops, 200, answer);
        await Run(game, 40);
        Assert.Equal(2, game.Web.Calls.Count);
        Assert.Empty(game.Reader.Info.Forecast);
        Assert.Null(game.Reader.Info.PitTimes);
        Assert.Equal(("LMU gave no forecast and no pit times.", false), (game.Page.State, game.Page.Works));
    }

    [Fact]
    public async Task A_page_that_hangs_delays_nothing_and_is_left_alone()
    {
        var game = Garage();
        game.Web.On(Weather, _ => new WebAnswer(200, [], new Silence())).On(Stops, _ => new WebAnswer(200, [], new Silence()));
        for (var i = 0; game.Page.Question is null; i++) game.Step(1);
        var first = game.Page.Question;
        for (var i = 0; i < 20; i++) game.Step(0.02);
        Assert.False(first.IsCompleted);                // the game was read twenty times meanwhile
        await Run(game, 40);
        Assert.Contains("too slow", game.Page.State);
        Assert.False(game.Page.Works);
        (game.Session, game.Clock) = (11, 0);
        await Run(game, 40);
        Assert.Equal(2, game.Web.Calls.Count);
    }

    /// <summary>An answer that begins and then never comes.</summary>
    private sealed class Silence : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
        {
            await Task.Delay(Timeout.Infinite, stop);
            return 0;
        }
    }

    [Fact]
    public async Task A_new_forecast_reaches_the_race_state_and_the_drivers_own_words_stay()
    {
        var game = Garage();
        game.Web.On(Weather, 200, WeekendAnswer(0, 0, 80, 0, 0)).On(Stops, 200, StopsAnswer);
        var race = new RaceState(NoKnowledge.Instance);
        for (var i = 0; i < 40; i++)
        {
            await Run(game, 1);
            game.Frame.Clock = game.Now;
            race.Update(game.Frame, game.Reader.Info);
        }
        Assert.Same(game.Reader.Info.Forecast, race.Weather.Forecast);
        Assert.InRange(race.Now - race.Weather.ForecastAt, 5, 40);
        IReadOnlyList<RainPoint> spoken = [new RainPoint(200, 900, 0.5f, float.NaN, FromDriver: true)];
        race.Weather.Take(spoken);
        game.Cars.Add(new FakeCar { Slot = 9, Driver = "Late guest", Vehicle = "His #2:LM" });
        await Run(game, 2);
        race.Update(game.Frame, game.Reader.Info);
        Assert.Same(spoken, race.Weather.Forecast);
    }

    // ---- what the plan means ----

    [Theory]
    [InlineData(1205, new[] { 0f, 0, 0, 0.8f, 0.7f }, 391.6)]
    [InlineData(900, new[] { 0f, 0, 0, 1, 1 }, 292.5)]
    [InlineData(3600, new[] { 0f, 0, 0, 0, 0.9f }, 2070)]
    [InlineData(4505, new[] { 0f, 0.7f, 0.7f, 0.7f, 0.7f }, 0)]
    [InlineData(10800, new[] { 0f, 0, 0.8f, 0.8f, 0.8f }, 2550)]
    public void Rain_comes_earlier_than_its_point_says(double seconds, float[] chances, double from)
    {
        var pieces = new WeatherPlan(chances, [.. chances.Select(chance => chance > 0 ? (byte)8 : (byte)2)]).At(500, seconds);
        Assert.Equal(500 + from, pieces.First(piece => piece.Chance > 0).From, 0.1);
        Assert.Equal((500.0, 500 + seconds), (pieces[0].From, pieces[^1].To));
        for (var i = 1; i < pieces.Count; i++) Assert.Equal(pieces[i - 1].To, pieces[i].From);
    }

    [Fact]
    public void A_chance_of_rain_without_a_rainy_sky_has_no_strength() => Assert.True(float.IsNaN(Assert.Single(new WeatherPlan([0.3f, 0.3f, 0.3f, 0.3f, 0.3f], [4, 4, 4, 4, 4]).At(0, 3600)).Rain));

    [Fact]
    public void The_crew_needs_as_long_as_the_game_says()
    {
        var times = new PitTimes { TwoTyres = 4.5f, FourTyres = 12, LitresPerSecond = 3.4f, FuelHose = 2, EnergyPerSecond = 0.025f, DriverChange = 25, Brakes = 120 };
        Assert.Equal(34.8f, times.Stand(new StopWork(Energy: 0.57f, Tyres: 4)), 0.01f);             // 43 to 100 percent, four tyres
        Assert.Equal(107.2534f, times.Stand(new StopWork(Tyres: 1, Repair: 102.7534f)), 0.001f);     // one tyre costs as much as two
        Assert.Equal(25, times.Stand(new StopWork(Litres: 34, DriverChange: true)));                // side by side
        Assert.Equal(2.42067f, times.Stand(new StopWork(Litres: 1.4303f)), 0.0002f);                // from a recording of the game
        Assert.Equal(0, times.Stand(new StopWork()));
    }
}
