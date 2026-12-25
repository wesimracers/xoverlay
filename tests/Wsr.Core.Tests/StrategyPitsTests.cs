using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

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

    /// <summary>Many races allow only half a tank. The hose is as quick as ever: in six recorded ones 32 litres took 13.1 s, 33 took 13.2 and 47 took 19.</summary>
    [Theory]
    [InlineData("chevroletcorvettec8rgte", 97, 32, 13.1f)]
    [InlineData("porsche992rgt3", 108, 47, 19)]
    public void Where_half_a_tank_is_allowed_the_fuel_flows_as_fast_as_ever(string car, float whole, float litres, float seconds)
    {
        var stage = Stage(Sim.IRacing, "", car, whole / 2);
        stage.Info = stage.Info with { PlayerCar = stage.Info.PlayerCar with { WholeTankLitres = whole } };
        Assert.Equal(seconds, Crew(stage).Stand(new StopWork(litres, 0)), 0.8f);
    }

    /// <summary>In a recorded race with half a tank the others stood 20 seconds for fuel alone. New tyres then seemed to be free, and he was asked to take some that would have cost him 20 more.</summary>
    [Theory]
    [InlineData("", 90, 41, false)]
    [InlineData("", 45, 21, false)]
    [InlineData("IMSA", 90, 41, true)]
    [InlineData("IMSA", 90, 61, false)]     // a host has other rules than the series
    public void Only_long_stands_of_the_class_prove_how_the_crews_work(string tag, float tank, float stand, bool together)
    {
        var stage = Stage(Sim.IRacing, tag, "porsche992rgt3", tank);
        stage.Info = stage.Info with { PlayerCar = stage.Info.PlayerCar with { WholeTankLitres = 90 } };
        var pits = Crew(stage);
        for (var i = 0; i < 6; i++) pits.TakeStop(1 + (i % 2), new PitStop(20 + i, 2000 + i, stand + 30, stand, 'D', 'D', false, float.NaN, float.NaN, false, float.NaN, float.NaN), wasFull: true);
        pits.FindCrew();
        Assert.Equal(together, pits.Crew.TyresBesideFuel);
    }

    /// <summary>Two minutes for a tank under the rules of the NEC, a minute and a half for fuel and tyres of a Clio: such stops teach the lane like any other. A repair does not.</summary>
    [Theory]
    [InlineData("NEC", "porsche992rgt3", 121, 6)]
    [InlineData("", "renaultcliocup", 92, 6)]
    [InlineData("IMSA", "porsche992rgt3", 121, 0)]
    public void How_long_a_stop_may_take_depends_on_the_crew(string tag, string car, float stand, int known)
    {
        var pits = Crew(Stage(Sim.IRacing, tag, car, 100));
        for (var i = 0; i < 6; i++) pits.TakeStop(1 + (i % 2), new PitStop(20 + i, 2000 + i, stand + 40, stand, 'D', 'D', false, float.NaN, float.NaN, false, float.NaN, float.NaN), wasFull: true);
        Assert.Equal((known, known == 0 ? float.NaN : stand), (pits.Known, pits.UsualStand(1)));
    }

    [Fact]
    public void In_LMU_the_tyres_come_on_top_of_the_energy() => Assert.Equal(34.8f, Crew(Stage(Sim.LeMansUltimate, "", "porsche_963", 90)).Crew.Stand(new StopWork(0, 0.57f, 4)), 0.1f);

    [Fact]
    public void What_the_game_tells_itself_wins_and_what_it_leaves_out_is_as_usual()
    {
        var told = new PitTimes { LitresPerSecond = 5, FourTyres = 9, EnergyPerSecond = float.NaN, FuelDelay = float.NaN, TyreDelay = float.NaN };
        var pits = Crew(Stage(Sim.LeMansUltimate, "", "porsche_963", 90, told: told));
        Assert.Equal(9 + (0.5f / 0.025f), pits.Crew.Stand(new StopWork(0, 0.5f, 4)));
        Assert.InRange(pits.Loss(new StopWork(50, 0.5f, 4)), 50, 80);
    }

    [Fact]
    public void Before_the_game_has_said_which_car_it_is_a_stop_costs_what_is_usual() => Assert.InRange(Crew(Stage(Sim.IRacing, "", "", 90)).Loss(new StopWork(85, 0, 4)), 70, 110);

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
        var notes = new KeptKnowledge();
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
        var notes = new KeptKnowledge();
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
        var notes = new KeptKnowledge();
        var stage = Stage(Sim.IRacing, "IMSA", "porsche963gtp", 90, notes);
        for (var lap = 2; lap < 14; lap += 3)
        {
            stage.RunTo(lap + 0.5);
            Stop(stage, together: true, late: 6);
        }
        var pits = Crew(Stage(Sim.IRacing, "IMSA", "porsche963gtp", 90, notes));
        Assert.Equal(30, pits.Stand(new StopWork(40, 0, 4)), 1.5f);
    }

    /// <summary>He has slept: the crew was done long before he drove off.</summary>
    [Theory]
    [InlineData("IMSA", true)]
    [InlineData("", false)]
    public void Who_waits_in_his_box_does_not_make_the_crew_slow(string tag, bool together)
    {
        var notes = new KeptKnowledge();
        var stage = Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes);
        stage.RunTo(2.5);
        Stop(stage, together, late: 14);
        var pits = Crew(Stage(Sim.IRacing, tag, "porsche963gtp", 90, notes));
        Assert.Equal((together, 24), (pits.Crew.TyresBesideFuel, MathF.Round(pits.Crew.FourTyres)));
        Assert.InRange(pits.Stand(new StopWork(40, 0, 4)), together ? 24 : 44, together ? 29 : 49);
    }

    /// <summary>Forty seconds for the energy, and twelve for four tyres on top.</summary>
    [Fact]
    public void In_LMU_the_time_for_the_energy_is_not_taken_for_that_of_the_tyres()
    {
        var notes = new KeptKnowledge();
        var (stage, began) = (Stage(Sim.LeMansUltimate, "", "porsche_963", 90, notes), double.NaN);
        float Gone() => double.IsNaN(began) ? 0 : (float)(stage.Time - began);
        stage.Cars[0].Twist = sample =>
        {
            if (sample.Spot == TrackSpot.PitStall && double.IsNaN(began)) began = stage.Time;
            return sample with { EnergyFraction = 0.05f + (0.025f * Math.Min(Gone(), 38)) };
        };
        stage.Cockpit = player =>
        {
            player.FuelLitres = 10 + (4 * Math.Min(Gone(), 15));
            player.PitServiceActive = player.InPitStall = Gone() is > 0 and < 50;
            Array.Fill(player.TyreWear, Gone() > 50 ? 1 : 0.6f);
        };
        stage.RunTo(2.5);
        stage.Stop(0, 52);
        stage.Run(3);
        var pits = Crew(Stage(Sim.LeMansUltimate, "", "porsche_963", 90, notes));
        Assert.Equal((12, false), (pits.Crew.FourTyres, pits.Crew.TyresBesideFuel));
        Assert.Equal(52, pits.Stand(new StopWork(60, 0.95f, 4)), 1.5f);
    }

    [Fact]
    public void The_lane_is_learned_from_everybody_and_remembered_for_the_track()
    {
        var notes = new KeptKnowledge();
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
