using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What a stop costs: the start values, what the own crew has shown, and the lane that every car measures.</summary>
public sealed class StrategyPitsTests
{
    private static LapsStage Stage(Sim sim, string tag, string car, float tank, IKnowledge? knowledge = null, PitTimes? told = null)
    {
        var stage = LapsStage.Started(3, sim, knowledge);
        stage.Info = stage.Info with
        {
            Rules = new EventRules { SeriesTag = tag }, PlayerCar = new PlayerCarInfo { Path = car, TankLitres = tank }, PitTimes = told,
            Drivers = [.. stage.Info.Drivers.Select(driver => driver! with { CarPath = car })],
        };
        return stage;
    }

    private static StrategyPits Crew(LapsStage stage)
    {
        stage.Run(1);
        var pits = new StrategyPits(stage.Race);
        pits.Begin();
        pits.FindCrew();
        return pits;
    }

    /// <summary>As seen in races and on the pages of the game: a tank in 40 seconds, four tyres in 20, one after the other unless the series says otherwise.</summary>
    [Theory]
    [InlineData("IMSA", "porsche963gtp", 90, 87.5f, 40.2f)]
    [InlineData("", "porsche963gtp", 90, 87.5f, 60.2f)]
    [InlineData("SOMETHING NEW", "porsche963gtp", 90, 87.5f, 60.2f)]
    [InlineData("NEC", "porsche992rgt3", 100, 100, 121.3f)]
    [InlineData("DTM", "porsche992rgt3", 100, 50, 21.3f)]
    [InlineData("", "bmwm4gt4", 100, 0, 36.3f)]
    public void A_stop_in_iRacing_takes_what_the_rules_of_the_series_make_of_it(string tag, string car, float tank, float litres, float seconds) =>
        Assert.Equal(seconds, Crew(Stage(Sim.IRacing, tag, car, tank)).Stand(new StopWork(litres, 0, 4)), 0.5f);

    [Fact]
    public void In_LMU_the_tyres_come_on_top_of_the_energy() => Assert.Equal(34.8f, Crew(Stage(Sim.LeMansUltimate, "", "porsche_963", 90)).Crew.Stand(new StopWork(0, 0.57f, 4)), 0.1f);

    [Fact]
    public void What_the_game_tells_itself_wins()
    {
        var told = new PitTimes { LitresPerSecond = 5, FourTyres = 9 };
        Assert.Same(told, Crew(Stage(Sim.LeMansUltimate, "", "porsche_963", 90, told: told)).Crew);
    }

    /// <summary>The player stops for 40 litres in 20 seconds, or for as many as are said, and four tyres in 24. iRacing takes tyres off the list of wishes when the crew begins with them, and the fuel when it is in.</summary>
    /// <param name="together">The crew works on the tyres while the fuel runs in.</param>
    /// <param name="late">Seconds he stands longer than the work takes.</param>
    private static void Stop(LapsStage stage, bool together, double late = 2, double filling = 20)
    {
        const double tyres = 24;
        var (work, began) = (together ? tyres : filling + tyres, double.NaN);
        stage.Known = KnownFacts.PitRequest;
        stage.Cockpit = player =>
        {
            player.InPitStall = stage.Cars[0].Stands;
            if (player.InPitStall && double.IsNaN(began)) began = stage.Time;
            var gone = double.IsNaN(began) ? -1 : stage.Time - began;
            player.PitServiceActive = gone >= 0 && gone < work;
            player.FuelLitres = 30 + (2 * (float)Math.Clamp(gone, 0, filling));
            player.PitRequest = gone < filling ? PitService.Fuel : PitService.None;
            for (var tyre = 0; tyre < 4; tyre++)
                if (gone < (together ? 0 : filling) + (tyre * tyres / 4) + 0.5) player.PitRequest |= (PitService)(1 << tyre);
        };
        stage.Stop(0, work + late);
        stage.Run(3);
    }

    [Theory]
    [InlineData("IMSA", false)]     // the rules promise both at once, the league has set it otherwise
    [InlineData("", true)]
    public void What_the_own_crew_has_shown_beats_the_rules_of_the_series_and_is_remembered(string tag, bool together)
    {
        var notes = new Notebook();
        var stage = Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes);
        stage.RunTo(2.5);
        Stop(stage, together);
        // On the next evening the first look knows it, to a second or two.
        var pits = Crew(Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes));
        Assert.Equal(together, pits.Crew.TyresBesideFuel);
        Assert.Equal(together ? 26 : 46, pits.Stand(new StopWork(40, 0, 4)), 2.5f);
        // Another series has other rules.
        Assert.Equal(20, Crew(Stage(Sim.IRacing, "NEC", "porsche963gtp", 90, notes)).Crew.FourTyres);
    }

    [Theory]
    [InlineData("IMSA", 0)]
    [InlineData("IMSA", 2)]     // four litres
    [InlineData("", 2)]
    public void A_stop_with_hardly_any_fuel_does_not_tell_whether_both_go_together(string tag, double filling)
    {
        var notes = new Notebook();
        var stage = Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes);
        stage.RunTo(2.5);
        Stop(stage, together: tag.Length > 0, filling: filling);
        var pits = Crew(Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes));
        Assert.Equal(tag.Length > 0, pits.Crew.TyresBesideFuel);
        Assert.Equal(24, pits.Crew.FourTyres, 2.5f);
    }

    [Fact]
    public void The_seconds_that_he_loses_in_the_box_himself_belong_to_his_stop()
    {
        var notes = new Notebook();
        var stage = Stage(Sim.IRacing, "IMSA", "porsche963gtp", 90, notes);
        for (var lap = 2; lap < 14; lap += 3)
        {
            stage.RunTo(lap + 0.5);
            Stop(stage, together: true, late: 6);
        }
        var pits = Crew(Stage(Sim.IRacing, "IMSA", "porsche963gtp", 90, notes));
        Assert.Equal(30, pits.Stand(new StopWork(40, 0, 4)), 1.5f);
    }

    [Fact]
    public void The_lane_is_learned_from_everybody_and_remembered_for_the_track()
    {
        var notes = new Notebook();
        var stage = Stage(Sim.IRacing, "", "car", 90, notes);
        stage.RunTo(3.5);
        var before = stage.Race.Strategy.PitLoss;
        // A tenth of a lap of 60 seconds at half speed: 12 seconds. Without the stop it would have taken 6.
        for (var car = 1; car < 3; car++) stage.Stop(car, 30);
        stage.RunTo(6.2);
        var today = stage.Race.Strategy.PitLoss;
        Assert.Equal((Trust.Estimated, Trust.Measured), (before.Trust, today.Trust));
        Assert.True(today.Value < before.Value - 8, $"{before.Value} {today.Value}");
        stage.Race.Keep();
        var tomorrow = Stage(Sim.IRacing, "", "car", 90, notes);
        tomorrow.Run(3);
        Assert.Equal(today.Value, tomorrow.Race.Strategy.PitLoss.Value, 1.5f);
        Assert.Equal(Trust.Measured, tomorrow.Race.Strategy.PitLoss.Trust);
    }
}
