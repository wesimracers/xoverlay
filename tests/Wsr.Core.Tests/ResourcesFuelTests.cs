using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ResourcesFuelTests
{
    private static ResourcePlan FuelOf(ResourcesStage stage) => stage.Race.Fuel;

    [Fact]
    public void Four_point_six_laps_left_means_four_point_six_laps()
    {
        var stage = new ResourcesStage(20).Start();
        stage.RunTo(2.0);
        while (stage.Fuel > 0.5f)
        {
            var (promised, from) = (FuelOf(stage).LapsLeft, stage.Distance);
            Assert.Equal((stage.Fuel - 0.5f) / 3, promised, 0.01);
            stage.RunTo(from + 0.37);
            Assert.Equal(Math.Max(0, promised - 0.37), FuelOf(stage).LapsLeft, 0.02);
        }
        Assert.Equal(0, FuelOf(stage).LapsLeft);
    }

    [Theory]
    [InlineData(5, 50, 0, 3.2)]
    [InlineData(5, 75, 0, 3.3)]
    [InlineData(5, 100, 0, 3.4)]
    [InlineData(3, 50, 0, 3.3)]
    [InlineData(1, 50, 0, 3.4)]
    [InlineData(4, 50, 0, 3.3)]     // between two laps the thirstier one
    [InlineData(5, 50, 10, 3.52)]
    public void The_driver_chooses_which_lap_counts(int laps, int percentile, float margin, float expected)
    {
        var stage = new ResourcesStage(80).Start();
        stage.PerLap = 2.6f;
        stage.RunTo(2);
        foreach (var use in new[] { 3.0f, 3.1f, 3.2f, 3.3f, 3.4f })
        {
            stage.PerLap = use;
            stage.RunTo(Math.Round(stage.Distance) + 1);
        }
        stage.Stage.Run(5);
        stage.Race.Settings = new RaceSettings { FuelLaps = laps, FuelPercentile = percentile, FuelMargin = margin };
        stage.Stage.Run(1);
        Assert.Equal(expected, FuelOf(stage).PerLap, 0.02);
        Assert.Equal(laps, FuelOf(stage).LapsKnown);
        Assert.Equal(3.4, FuelOf(stage).LastLap, 0.02);
    }

    [Fact]
    public void Laps_in_the_pits_and_behind_the_pace_car_say_nothing()
    {
        var stage = new ResourcesStage(40).Start();
        stage.RunTo(3);
        stage.Stage.Flags = TrackFlags.Caution;
        stage.PerLap = 1.2f;
        stage.RunTo(4.5);
        stage.Stage.Flags = TrackFlags.None;
        stage.PerLap = 3;
        stage.RunTo(5);
        stage.PerLap = 2;       // in and out of the pits
        stage.Stop(30);
        stage.RunTo(7);
        stage.PerLap = 3;
        stage.RunTo(8.1);
        Assert.Equal(3, FuelOf(stage).PerLap, 0.02);
        Assert.Equal(3, FuelOf(stage).LastLap, 0.02);
        Assert.Equal((stage.Fuel - 0.5f) / 3, FuelOf(stage).LapsLeft, 0.05);
    }

    [Fact]
    public void What_was_learned_yesterday_counts_until_there_are_enough_laps_of_today()
    {
        var notes = new KeptKnowledge();
        var yesterday = new ResourcesStage(60, knowledge: notes).Start();
        yesterday.RunTo(9);
        yesterday.Race.End();
        yesterday.Race.Keep();      // twice, as when the game closes and then the app

        var today = new ResourcesStage(60, knowledge: notes).Start();
        today.Stage.Run(1);
        Assert.Equal(3, FuelOf(today).PerLap, 0.02);
        Assert.Equal(0, FuelOf(today).LapsKnown);
        // In the crowd of the first laps everybody drives thrifty: no reason to promise more laps than the tank has.
        today.PerLap = 2.8f;
        today.RunTo(2.1);
        Assert.Equal((3f, 2), ((float)Math.Round(FuelOf(today).PerLap, 1), FuelOf(today).LapsKnown));
        today.RunTo(5.2);
        Assert.Equal(2.8, FuelOf(today).PerLap, 0.02);
        Assert.Equal(5, FuelOf(today).LapsKnown);
    }

    [Fact]
    public void Yesterday_is_forgotten_when_today_is_something_else()
    {
        var notes = new KeptKnowledge();
        var yesterday = new ResourcesStage(60, knowledge: notes).Start();
        yesterday.RunTo(9);
        yesterday.Race.End();
        var today = new ResourcesStage(60, knowledge: notes) { PerLap = 2.2f }.Start();
        today.RunTo(2.1);
        Assert.Equal(2.2, FuelOf(today).PerLap, 0.02);
    }

    [Theory]
    [InlineData("other", "GT3", "2026.09.08.01", 3f)]            // a new car, but not a new class
    [InlineData("other", "GTP", "2026.09.08.01", float.NaN)]
    [InlineData("one", "GT3", "2026.12.16.02", 3f)]              // the same car after a new season
    public void Another_car_of_the_class_or_an_older_game_gives_only_the_first_idea(string car, string className, string build, float expected)
    {
        var notes = new KeptKnowledge();
        ResourcesStage Evening(string car, string of, string build)
        {
            var stage = new ResourcesStage(60, knowledge: notes);
            stage.Stage.Info = stage.Stage.Info with { GameBuild = build, PlayerCar = stage.Stage.Info.PlayerCar with { Path = car }, Drivers = [stage.Stage.Info.Drivers[0]! with { ClassName = of }] };
            return stage.Start();
        }
        var yesterday = Evening("one", "GT3", "2026.09.08.01");
        yesterday.RunTo(9);
        yesterday.Race.End();
        var today = Evening(car, className, build);
        today.PerLap = 2.8f;
        today.RunTo(0.5);
        Assert.Equal(expected, MathF.Round(FuelOf(today).PerLap, 2));
        Assert.Equal(0, FuelOf(today).LapsKnown);
        today.RunTo(1.1);
        Assert.Equal(2.8, FuelOf(today).PerLap, 0.02);      // one own lap says more
    }

    [Fact]
    public void A_refill_that_nobody_saw_is_right_at_once()
    {
        var stage = new ResourcesStage(40).Start();
        stage.RunTo(6.2);
        Assert.False(float.IsNaN(FuelOf(stage).Used));
        // The picture stands still for a minute; when it comes back the car is elsewhere with a full tank.
        stage.Stage.Time += 70;
        stage.Stage.Clock += 70;
        stage.Stage.Cars[0].Distance += 0.9;
        stage.Fuel = 88;
        stage.Stage.Run(1);
        Assert.Equal(87.5 / 3, FuelOf(stage).LapsLeft, 0.1);
        Assert.Equal(3, FuelOf(stage).PerLap, 0.02);
        // What it has burnt in that minute nobody saw.
        Assert.True(float.IsNaN(FuelOf(stage).Used));
        stage.RunTo(10.1);
        Assert.Equal(3, FuelOf(stage).PerLap, 0.02);
    }

    [Fact]
    public void While_a_teammate_drives_the_level_is_unknown_and_right_again_afterwards()
    {
        var stage = new ResourcesStage(60).Start();
        stage.RunTo(6.5);
        Assert.Equal(6.8 * 3, FuelOf(stage).Used, 0.4);
        stage.Stop(30);
        stage.InTheCar = false;
        stage.PerLap = 3.6f;
        stage.RunTo(14.5);
        Assert.False(FuelOf(stage).Available);
        Assert.True(float.IsNaN(FuelOf(stage).Level) && float.IsNaN(FuelOf(stage).LapsLeft) && float.IsNaN(FuelOf(stage).ToAdd));
        stage.InTheCar = true;
        stage.Fuel = 70;
        stage.PerLap = 3;
        stage.Stage.Run(1);
        Assert.True(FuelOf(stage).Available);
        Assert.Equal(69.5 / 3, FuelOf(stage).LapsLeft, 0.1);
        Assert.True(float.IsNaN(FuelOf(stage).Used));     // his litres are not known
    }

    [Fact]
    public void Fuel_that_came_in_while_the_driver_was_out_of_the_car_counts()
    {
        // He gets out as soon as the car stands, and in again before the tank is full.
        var stage = new ResourcesStage(60).Start();
        stage.RunTo(8.94);
        stage.Stage.Stop(0, 4, () =>
        {
            stage.Stage.Run(5, () => stage.Fuel += 1);
            stage.InTheCar = false;
            stage.Stage.Run(10, () => stage.Fuel += 1);
            stage.InTheCar = true;
            stage.Stage.Run(5, () => stage.Fuel += 1);
        });
        stage.RunTo(11.5);
        Assert.Equal(40, stage.Race.Pits[0].Stops[^1].FuelAdded, 0.1);
        Assert.All(stage.Race.Laps[0].All.ToArray(), lap => Assert.Equal(3, lap.FuelUsed, 0.2));
        // Who takes over a filled car does not know what came in.
        stage.InTheCar = false;
        stage.RunTo(15.94);
        stage.Stage.Stop(0, 20, () => stage.InTheCar = true);
        stage.Stage.Run(5);
        Assert.True(float.IsNaN(stage.Race.Pits[0].Stops[^1].FuelAdded));
    }

    [Fact]
    public void Fuel_taken_out_in_the_garage_is_not_used_up()
    {
        // LMU goes on telling the level while the driver sits in front of the setup screen.
        var stage = new ResourcesStage(90, sim: Sim.LeMansUltimate, kind: SessionKind.Practice).Start();
        var me = stage.Stage.Cars[0];
        (me.Stands, me.Spot, me.OnPitRoad) = (true, TrackSpot.PitStall, true);
        var show = stage.Stage.Cockpit!;
        stage.Stage.Cockpit = player =>
        {
            show(player);
            player.Driving = false;
        };
        stage.Stage.Run(5);
        stage.Fuel = 30;
        stage.Stage.Run(5);
        stage.Stage.Cockpit = show;
        (me.Stands, me.Spot, me.OnPitRoad) = (false, TrackSpot.OnTrack, false);
        stage.RunTo(1.2);
        Assert.Equal(30 - stage.Fuel, FuelOf(stage).Used, 0.5);
    }

    /// <summary>The facts about the car come later than the numbers, and a game may write 0 or -1 for what it does not know.</summary>
    [Theory]
    [InlineData(-1f)]
    [InlineData(0f)]
    [InlineData(float.NaN)]
    public void Without_the_size_of_the_tank_the_refill_is_what_is_needed(float share)
    {
        var stage = new ResourcesStage(20) { RaceLaps = 30 };
        stage.Stage.Info = stage.Stage.Info with { PlayerCar = stage.Stage.Info.PlayerCar with { TankLitres = float.NaN } };
        var show = stage.Stage.Cockpit!;
        stage.Stage.Cockpit = player =>
        {
            show(player);
            player.FuelFraction = share;
        };
        stage.Start().RunTo(5.2);
        Assert.True(float.IsNaN(FuelOf(stage).Capacity));
        Assert.InRange(FuelOf(stage).ToAdd - ((30 - stage.Distance) * 3) - 0.5 + stage.Fuel, 0, 1.2);
    }

    [Fact]
    public void Who_comes_late_does_not_claim_to_know_the_total()
    {
        var stage = new ResourcesStage(40);
        stage.Stage.Cars[0].Distance = 12.4;
        (stage.Stage.Phase, stage.Stage.Left) = (SessionPhase.Racing, 2000);
        stage.RunTo(14.2);
        Assert.True(float.IsNaN(FuelOf(stage).Used));
        Assert.Equal(3, FuelOf(stage).PerLap, 0.02);
    }

    /// <summary>The grid is right before the line or, for a short formation lap, far away from it. For some seconds behind the line iRacing counts a lap.</summary>
    [Theory]
    [InlineData(-1.015, 1.015, true)]
    [InlineData(-1.015, 1.015, false)]
    [InlineData(-0.98, 0.98, false)]
    [InlineData(-0.57, 0.57, true)]
    public void Before_the_green_flag_the_rest_of_the_formation_lap_is_planned_too(double grid, double toCome, bool waiting)
    {
        var notes = new KeptKnowledge();
        var yesterday = new ResourcesStage(60, knowledge: notes).Start();
        yesterday.RunTo(9);
        yesterday.Race.End();
        // 20 laps at 3 litres and half a litre in reserve. In LMU and rFactor 2 people drive to the grid before.
        var today = new ResourcesStage(63.5f, knowledge: notes) { RaceLaps = 20, PerLap = 1.7f };
        var me = today.Stage.Cars[0];
        (me.Distance, me.Laps, today.Stage.Phase) = (grid - 0.3, -1, SessionPhase.WarmUp);
        today.RunTo(grid);
        me.Stands = true;
        today.Stage.Run(8);
        if (!waiting)
        {
            (me.Stands, today.Stage.Phase) = (false, SessionPhase.Formation);
            while (today.Distance < -0.9) today.Stage.Run(0.5);
            me.Laps = 0;
            today.Stage.Run(3);
            toCome = -today.Distance;
        }
        Assert.Equal(((today.Fuel - 0.5) / 3) - 20 - (0.6 * toCome), FuelOf(today).Margin, 0.02);
        Assert.Equal(0, FuelOf(today).ToAdd);
    }

    [Fact]
    public void The_refill_is_whole_litres_for_thirsty_laps_and_ends_when_it_is_enough()
    {
        var stage = new ResourcesStage(45) { RaceLaps = 30 }.Start();
        for (var lap = 1; lap <= 12; lap++)
        {
            stage.PerLap = lap % 3 == 0 ? 3.3f : 3;
            stage.RunTo(lap);
        }
        stage.PerLap = 3;
        stage.RunTo(12.2);
        var fuel = FuelOf(stage);
        Assert.Equal(3, fuel.PerLap, 0.02);
        // 17.8 laps at the thirstier use, half a litre at the flag.
        Assert.Equal(MathF.Ceiling((17.8f * 3.3f) + 0.5f - stage.Fuel), fuel.ToAdd, 1.0);
        Assert.False(fuel.ToAddIsFullTank);
        Assert.True(fuel.Margin < 0);
        var told = new List<float>();
        stage.Stage.RunTo(12.94);
        stage.Stage.Stop(0, 4, () => stage.Stage.Run(30, () =>
        {
            stage.Fuel += 1;
            told.Add(fuel.ToAdd);
        }));
        Assert.Equal(told.OrderDescending(), told);
        Assert.All(told, litres => Assert.Equal(MathF.Round(litres), litres));
        stage.RunTo(14);
        Assert.Equal(0, fuel.ToAdd);
        Assert.True(fuel.Margin > 0);
    }

    [Fact]
    public void While_nobody_knows_what_a_lap_takes_nothing_is_said()
    {
        var stage = new ResourcesStage(40) { RaceLaps = 20 }.Start();
        stage.RunTo(0.5);
        var fuel = FuelOf(stage);
        Assert.Equal((true, 0), (fuel.Available, fuel.LapsKnown));
        Assert.All([fuel.PerLap, fuel.LapsLeft, fuel.Margin, fuel.ToAdd, fuel.SaveTarget], value => Assert.True(float.IsNaN(value)));
        Assert.False(fuel.ToAddIsFullTank);
        stage.RunTo(1.1);
        Assert.Equal(Math.Ceiling(((20 - stage.Distance) * 3) + stage.Race.Settings.FuelReserve - stage.Fuel), fuel.ToAdd);
    }

    [Fact]
    public void Never_more_than_fits_and_it_says_that_one_more_stop_is_needed()
    {
        var stage = new ResourcesStage(80) { RaceLaps = 80 }.Start();
        stage.RunTo(6.5);
        Assert.True(FuelOf(stage).ToAddIsFullTank);
        Assert.Equal(90, FuelOf(stage).ToAdd);       // a tank driven down to the reserve
        stage.RunTo(6.94);
        stage.Stage.Stop(0, 4, () =>
        {
            stage.Stage.Run(1);
            Assert.Equal(MathF.Ceiling(90 - stage.Fuel), FuelOf(stage).ToAdd);        // what fits now
        });
    }

    [Fact]
    public void The_number_stands_still_although_fuel_flows_unevenly()
    {
        var stage = new ResourcesStage(50) { RaceLaps = 40, Uneven = 0.04f }.Start();
        stage.RunTo(6);
        var (last, changes) = (FuelOf(stage).ToAdd, 0);
        stage.Stage.Run(300, () =>
        {
            if (FuelOf(stage).ToAdd != last) changes++;
            last = FuelOf(stage).ToAdd;
        });
        Assert.True(changes <= 1, $"{changes} changes in five laps");
    }

    [Fact]
    public void The_refill_stands_still_while_the_finish_is_undecided()
    {
        var stage = new ResourcesStage(50) { RaceLaps = 40 }.Start();
        stage.RunTo(6);
        var told = new List<float>();
        for (var i = 0; i < 20; i++)
        {
            stage.RaceLaps = i % 2 == 0 ? 41 : 40;
            stage.Stage.Run(4, () => told.Add(FuelOf(stage).ToAdd));
        }
        Assert.Equal(told.Order(), told);      // up once, never down
        Assert.Equal(3, told[^1] - told[0], 1.0);
        stage.Stage.Run(20);
        Assert.Equal(3, told[^1] - FuelOf(stage).ToAdd, 1.0);
    }

    [Theory]
    [InlineData(29.3f, true)]     // a tenth less per lap
    [InlineData(24.6f, false)]    // a quarter less: not worth talking about
    [InlineData(34f, false)]      // enough anyway
    public void Saving_is_offered_while_it_is_possible(float fuel, bool offered)
    {
        var stage = new ResourcesStage(60) { RaceLaps = 16 }.Start();
        stage.RunTo(6);
        stage.Fuel = fuel;
        stage.Stage.Run(1);
        var target = FuelOf(stage).SaveTarget;
        Assert.Equal(offered, !float.IsNaN(target));
        if (offered) Assert.Equal((stage.Fuel - 0.5) / (16 - stage.Distance), target, 0.02);
    }

    [Fact]
    public void After_a_change_from_wets_the_dry_laps_of_another_day_count()
    {
        var notes = new KeptKnowledge();
        var dry = new ResourcesStage(60, knowledge: notes).Start();
        dry.RunTo(9);
        dry.Race.End();
        var stage = new ResourcesStage(80, knowledge: notes) { PerLap = 3.6f };
        stage.Stage.Cars[0].Tyre = 'W';
        stage.Start().RunTo(5.9);
        Assert.Equal(3.6, FuelOf(stage).PerLap, 0.02);
        stage.Stage.RunTo(5.94);
        stage.Stage.Stop(0, 30, () => (stage.Stage.Cars[0].Tyre, stage.PerLap) = ('D', 3));
        stage.Stage.Run(3);
        Assert.Equal((3f, 0), ((float)Math.Round(FuelOf(stage).PerLap, 2), FuelOf(stage).LapsKnown));
        // Without that knowledge the wet laps are the better guess than none.
        var stranger = new ResourcesStage(80) { PerLap = 3.6f };
        stranger.Stage.Cars[0].Tyre = 'W';
        stranger.Start().RunTo(5.9);
        stranger.Stage.Stop(0, 30, () => (stranger.Stage.Cars[0].Tyre, stranger.PerLap) = ('D', 3));
        stranger.Stage.Run(3);
        Assert.Equal((3.6f, 0), ((float)Math.Round(FuelOf(stranger).PerLap, 2), FuelOf(stranger).LapsKnown));
        stranger.RunTo(8.2);
        Assert.Equal((3f, 1), ((float)Math.Round(FuelOf(stranger).PerLap, 2), FuelOf(stranger).LapsKnown));
    }

    [Fact]
    public void A_wrong_compound_number_does_not_stop_the_learning()
    {
        // iRacing, recorded: three cars showed wets for hours at full dry pace. One of them could be the driver's.
        var stage = new ResourcesStage(80).Start();
        stage.RunTo(6.5);
        (stage.Stage.Cars[0].Tyre, stage.PerLap) = ('W', 3.4f);
        stage.RunTo(14.2);
        Assert.Equal(TyreKind.Dry, stage.Race.Tyres.Kind(0));
        Assert.Equal(3.4, FuelOf(stage).PerLap, 0.02);
        Assert.Equal((stage.Fuel - 0.5) / 3.4, FuelOf(stage).LapsLeft, 0.05);
    }

    [Fact]
    public void What_was_learned_counts_also_when_the_game_names_the_car_a_moment_later()
    {
        var notes = new KeptKnowledge();
        var yesterday = new ResourcesStage(60, knowledge: notes).Start();
        yesterday.RunTo(9.5);
        yesterday.Stop(10, PitService.AllTyres);
        yesterday.Stage.Run(5);
        yesterday.Race.End();
        var today = new ResourcesStage(60, knowledge: notes);
        var car = today.Stage.Info.PlayerCar;
        today.Stage.Info = today.Stage.Info with { PlayerCar = PlayerCarInfo.Unknown };
        today.Start().Stage.Run(20);
        Assert.True(float.IsNaN(FuelOf(today).PerLap));
        today.Stage.Info = today.Stage.Info with { Version = 2, PlayerCar = car };
        today.Stage.Run(1);
        Assert.Equal(3, FuelOf(today).PerLap, 0.02);
        Assert.Equal(0.01, today.Race.Tyres.WearPerLap(Wheel.LeftFront).Value, 0.0005);
        Assert.Equal(today.Tread[0], today.Race.Tyres.Tread(Wheel.LeftFront).Value, 0.003);
    }

    [Fact]
    public void Energy_runs_by_the_same_rules_and_the_scarcer_one_is_marked()
    {
        var stage = new ResourcesStage(80, sim: Sim.LeMansUltimate);
        var energy = 0.6f;
        stage.Stage.Cars[0].Energy = energy;
        stage.Start();
        var at = stage.Distance;
        stage.Stage.Run(150, Burn);
        // LMU shows the energy of every car, also while a teammate drives.
        stage.InTheCar = false;
        stage.Stage.Run(90, Burn);
        stage.InTheCar = true;
        stage.Stage.Run(60, Burn);
        var plan = stage.Race.Energy;
        Assert.Equal(60 - (energy * 100), plan.Used, 0.1);
        Assert.True(float.IsNaN(stage.Race.Fuel.Used));
        Assert.Equal((true, 100f), (plan.Available, plan.Capacity));
        Assert.Equal(4, plan.PerLap, 0.05);
        Assert.Equal(((energy * 100) - 1) / 4, plan.LapsLeft, 0.05);
        Assert.True(plan.Limiting && !stage.Race.Fuel.Limiting);
        stage.Fuel = 5;
        stage.Stage.Run(1);
        Assert.True(!plan.Limiting && stage.Race.Fuel.Limiting);

        void Burn()
        {
            energy -= 0.04f * (float)(stage.Distance - at);
            at = stage.Distance;
            stage.Stage.Cars[0].Energy = energy;
        }
    }

    [Fact]
    public void A_car_without_energy_has_no_second_plan()
    {
        var stage = new ResourcesStage(40).Start();
        stage.RunTo(3);
        Assert.False(stage.Race.Energy.Available);
        Assert.True(stage.Race.Fuel.Limiting && float.IsNaN(stage.Race.Energy.LapsLeft));
    }

    [Fact]
    public void The_low_tank_is_told_once_and_not_when_it_reaches_the_flag()
    {
        var stage = new ResourcesStage(20) { RaceLaps = 30 }.Start();
        stage.RunTo(6);
        Assert.Equal(1, stage.Stage.Count(RaceEventKind.TankLow));
        Assert.Equal(2, stage.Stage.Events.Single(happened => happened.Kind == RaceEventKind.TankLow).Value, 0.05);
        stage.Stop(20);
        stage.RunTo(13);
        Assert.Equal(2, stage.Stage.Count(RaceEventKind.TankLow));
        var enough = new ResourcesStage(20) { RaceLaps = 6 }.Start();
        enough.RunTo(5.9);
        Assert.Equal(0, enough.Stage.Count(RaceEventKind.TankLow));
    }

    /// <summary>Simulated cars use their fuel by the metre, so the truth is known at every moment.</summary>
    [Fact]
    public void In_a_whole_race_the_promise_holds_at_every_moment()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript
        {
            Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)),
            Field = [(DemoScript.Gtp, 2)], Formation = 10, RaceSeconds = 500, FuelAtStart = 0.25f, Player = 1, Seed = 31,
        });
        var (worst, checks, stops) = (0f, 0, 0);
        var (full, at) = (simulator.Fuel(1), simulator.Distance(1));
        simulator.RunUntil(500, 0.1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            var (distance, fuel) = (simulator.Distance(1), simulator.Fuel(1));
            if (simulator.Stops(1) != stops) (stops, full, at) = (simulator.Stops(1), fuel, distance);
            if (race.Fuel.LapsKnown < 3 || race.Pits[1].InLane || fuel > full - 1) return;
            var truth = (fuel - 0.5f) / ((full - fuel) / (float)(distance - at));
            if (truth > 0) (worst, checks) = (Math.Max(worst, MathF.Abs(race.Fuel.LapsLeft - truth)), checks + 1);
        });
        Assert.True(stops > 0 && checks > 1000 && worst < 0.15f, $"{stops} stops, {checks} checks, worst {worst:F2} laps");
    }

    /// <summary>Fuel and the finish together, over a timed race with one stop.</summary>
    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    public void What_it_asks_for_brings_the_car_home(int seed)
    {
        const int me = 1;
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript
        {
            Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)),
            Field = [(DemoScript.Gtp, 4)], Formation = 10, RaceSeconds = 900, FuelAtStart = 0.5f, Player = me, Seed = seed,
        });
        var claims = new List<(float Used, float Level, float ToAdd)>();
        var (used, level) = (0f, float.NaN);
        simulator.RunUntil(980, 0.1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            if (race.Finish.Finished) return;
            if (frame.Player.FuelLitres < level) used += level - frame.Player.FuelLitres;
            level = frame.Player.FuelLitres;
            if (race.Fuel is { LapsKnown: >= 3, ToAddIsFullTank: false } fuel) claims.Add((used, level, fuel.ToAdd));
        });
        Assert.True(race.Finish.Finished && race.Pits[me].Stops.Length == 1 && claims.Count > 5000);
        var more = claims.Select(claim => claim.ToAdd - Math.Max(0, used - claim.Used + 0.5f - claim.Level)).ToList();
        // One more lap than most likely, and whole litres.
        Assert.InRange(more.Min(), -0.01f, 2);
        Assert.InRange(more.Max(), 0, (2 * race.Fuel.PerLap) + 1);
    }
}
