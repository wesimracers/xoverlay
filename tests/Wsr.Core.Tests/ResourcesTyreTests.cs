using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ResourcesTyreTests
{
    private const PitService Left = PitService.LeftFront | PitService.LeftRear;

    private static TyreBook TyresOf(ResourcesStage stage) => stage.Race.Tyres;

    [Fact]
    public void Between_stops_the_tread_is_worked_out_from_what_the_crew_has_measured()
    {
        var stage = new ResourcesStage(80).Start();
        stage.RunTo(9.5);
        // Nothing learned yet: that they were new nine laps ago says nothing about them.
        Assert.Equal((Reading.Unknown, Reading.Unknown), (TyresOf(stage).Tread(Wheel.LeftRear), TyresOf(stage).LapsLeft));
        Assert.Equal((Reading.Unknown, -1), (TyresOf(stage).Temperature(Wheel.LeftRear, TyreZone.Left), TyresOf(stage).LapsSinceReading));
        stage.Temp = 90;
        stage.Stop(20, PitService.AllTyres);
        stage.RunTo(15.5);
        // The game still shows the set that came in. The new one has done five and a half laps.
        Assert.Equal(0.9, stage.Shown[0], 0.01);
        var tread = TyresOf(stage).Tread(Wheel.LeftRear);
        Assert.Equal((stage.Tread[2], Trust.Estimated), (tread.Value, tread.Trust), new Near(0.004f));
        Assert.Equal(0.01, TyresOf(stage).WearPerLap(Wheel.LeftRear).Value, 0.0005);
        Assert.Equal((stage.Tread[2] - 0.5) / 0.01, TyresOf(stage).LapsLeft.Value, 1.5);
        Assert.Equal((5, 5), (TyresOf(stage).LapsSinceReading, TyresOf(stage).Laps));       // the box is behind the line
        var heat = TyresOf(stage).Temperature(Wheel.RightFront, TyreZone.Middle);
        Assert.Equal((91f, Trust.Old), (heat.Value, heat.Trust));
        Assert.InRange(heat.AgeSeconds, 330, 420);
        // The next stop puts it right.
        stage.Wear[2] = 0.02f;
        stage.RunTo(19.5);
        stage.Stop(20);
        Assert.Equal(stage.Tread[2], TyresOf(stage).Tread(Wheel.LeftRear).Value, 0.004);
    }

    [Fact]
    public void A_stop_for_fuel_only_keeps_the_tyres_and_their_age()
    {
        var stage = new ResourcesStage(80).Start();
        stage.RunTo(9.5);
        stage.Stop(20);
        stage.RunTo(14.5);
        Assert.Equal(14, TyresOf(stage).Laps);
        Assert.Equal(stage.Tread[0], TyresOf(stage).Tread(Wheel.LeftFront).Value, 0.004);
        Assert.Equal(0.853, stage.Tread[0], 0.004);
    }

    /// <summary>As for a change of drivers: he gets out before the crew begins, and in again when only the fuel is still missing.</summary>
    [Theory]
    [InlineData(PitService.AllTyres, true)]
    [InlineData(PitService.None, true)]
    [InlineData(PitService.AllTyres, false)]        // a team mate drives on; then the time in the box tells it
    public void New_tyres_are_noticed_when_the_driver_gets_out_during_the_stop(PitService tyres, bool comesBack)
    {
        var stage = new ResourcesStage(80).Start();
        stage.RunTo(9.94);
        stage.Wishes = tyres | PitService.Fuel;
        stage.Stage.Stop(0, 4, () =>
        {
            stage.Tread.CopyTo(stage.Shown, 0);
            stage.Stage.Run(2);
            (stage.InTheCar, stage.Stage.Known) = (false, KnownFacts.None);
            if (tyres != PitService.None) Array.Fill(stage.Tread, 1);
            stage.Stage.Run(22);
            (stage.InTheCar, stage.Stage.Known) = (comesBack, comesBack ? KnownFacts.PitRequest : KnownFacts.None);
            (stage.Wishes, stage.Service) = (PitService.Fuel, true);
            stage.Stage.Run(10);
            stage.Wishes = PitService.None;
            stage.Stage.Run(2);
            stage.Service = false;
        });
        stage.RunTo(14.5);
        Assert.Equal(tyres == PitService.None ? 14 : 4, TyresOf(stage).Laps);
        Assert.Equal(stage.Tread[0], TyresOf(stage).Tread(Wheel.LeftFront).Value, 0.005);
    }

    /// <summary>LMU and rFactor 2 show nothing of the tyres while a teammate drives at his own PC.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Laps_of_a_teammate_are_not_laps_without_wear(Sim sim)
    {
        var stage = new ResourcesStage(90, sim: sim).Start();
        stage.RunTo(6.5);
        stage.InTheCar = false;
        stage.RunTo(15.94);
        stage.Stop(20, PitService.AllTyres);
        stage.RunTo(18.5);
        stage.InTheCar = true;
        stage.RunTo(21.5);
        Assert.Equal(0.01, TyresOf(stage).WearPerLap(Wheel.LeftFront).Value, 0.0003);
        Assert.Equal(stage.Tread[0], TyresOf(stage).Tread(Wheel.LeftFront).Value, 0.001);
    }

    /// <summary>A stop for fuel only looks from outside like one with new tyres.</summary>
    [Fact]
    public void A_set_that_nobody_here_has_seen_being_fitted_teaches_nothing()
    {
        var stage = new ResourcesStage(90).Start();
        stage.RunTo(6.94);
        stage.Stage.Stop(0, 40, () => (stage.InTheCar, stage.Stage.Known) = (false, KnownFacts.None));
        stage.RunTo(14.94);
        stage.Stage.Stop(0, 40, () =>
        {
            (stage.InTheCar, stage.Stage.Known) = (true, KnownFacts.PitRequest);
            stage.Tread.CopyTo(stage.Shown, 0);
        });
        stage.RunTo(17.2);
        Assert.True(!TyresOf(stage).WearPerLap(Wheel.LeftFront).IsKnown || TyresOf(stage).WearPerLap(Wheel.LeftFront).Value is > 0.009f and < 0.011f);
        // Of the next sets everything is seen.
        stage.Fuel = 60;
        stage.Stop(20, PitService.AllTyres);
        stage.RunTo(24.5);
        stage.Stop(20, PitService.AllTyres);
        stage.RunTo(26.2);
        Assert.Equal(0.01, TyresOf(stage).WearPerLap(Wheel.LeftFront).Value, 0.0003);
        Assert.Equal(stage.Tread[0], TyresOf(stage).Tread(Wheel.LeftFront).Value, 0.004);
    }

    [Fact]
    public void Two_new_tyres_are_two_new_tyres()
    {
        var stage = new ResourcesStage(80).Start();
        stage.RunTo(9.5);
        stage.Stop(20, Left);
        stage.RunTo(12.5);
        foreach (var wheel in Enum.GetValues<Wheel>()) Assert.Equal(stage.Tread[(int)wheel], TyresOf(stage).Tread(wheel).Value, 0.004);
        Assert.True(TyresOf(stage).Tread(Wheel.LeftRear).Value > 0.95f && TyresOf(stage).Tread(Wheel.RightRear).Value < 0.9f);
        // The worst one decides how long they last.
        Assert.Equal((stage.Tread[1] - 0.5) / 0.01, TyresOf(stage).LapsLeft.Value, 1.5);
    }

    [Fact]
    public void What_the_game_shows_when_we_come_is_from_before()
    {
        var stage = new ResourcesStage(80) { ShownTemp = 104 };
        Array.Fill(stage.Shown, 0.61f);
        stage.Start().RunTo(4.5);
        Assert.Equal((Reading.Unknown, Reading.Unknown), (TyresOf(stage).Temperature(Wheel.LeftFront, TyreZone.Left), TyresOf(stage).Tread(Wheel.LeftFront)));
        // Whoever joins a running race does not know which set is on the car.
        var late = new ResourcesStage(80);
        late.Stage.Cars[0].Distance = 12.4;
        (late.Stage.Phase, late.Stage.Left) = (SessionPhase.Racing, 2000);
        late.RunTo(14.2);
        Assert.Equal((Trust.Unknown, -1), (TyresOf(late).Tread(Wheel.LeftFront).Trust, TyresOf(late).Laps));
        late.Stop(10, PitService.AllTyres);
        late.Stage.Run(20);
        Assert.Equal((1f, Trust.Old, 0), (TyresOf(late).Tread(Wheel.LeftFront).Value, TyresOf(late).Tread(Wheel.LeftFront).Trust, TyresOf(late).Laps));
        late.RunTo(17.2);
        Assert.Equal((Reading.Unknown, 2), (TyresOf(late).Tread(Wheel.LeftFront), TyresOf(late).Laps));
    }

    [Fact]
    public void Wear_is_remembered_by_compound_and_by_how_wet_it_was()
    {
        var notes = new KeptKnowledge();
        var evening = new ResourcesStage(80, knowledge: notes).Start();
        evening.RunTo(10.5);
        evening.Stop(20, PitService.AllTyres);
        evening.Stage.Weather = evening.Stage.Weather with { Wetness = 3 };
        Array.Fill(evening.Wear, 0.02f);
        evening.RunTo(20.5);
        evening.Stop(20, PitService.AllTyres);
        evening.Race.End();

        var next = new ResourcesStage(80, knowledge: notes).Start();
        next.RunTo(2.2);
        Assert.Equal(0.01, TyresOf(next).WearPerLap(Wheel.RightFront).Value, 0.0005);
        Assert.Equal(next.Tread[1], TyresOf(next).Tread(Wheel.RightFront).Value, 0.004);
        next.Stage.Weather = next.Stage.Weather with { Wetness = 3 };
        next.Stage.Run(1);
        Assert.Equal(0.02, TyresOf(next).WearPerLap(Wheel.RightFront).Value, 0.001);
        // On a really wet track nobody has driven them: the longest experience stands in.
        next.Stage.Weather = next.Stage.Weather with { Wetness = 6 };
        next.Stage.Run(1);
        Assert.InRange(TyresOf(next).WearPerLap(Wheel.RightFront).Value, 0.009f, 0.021f);
        next.Stage.Cars[0].Tyre = 'W';
        next.RunTo(2.9);
        next.Stage.Stop(0, 30);
        next.Stage.Run(1);
        Assert.Equal(TyreKind.Dry, TyresOf(next).Kind(0));      // it was already shown before the stop
        var wet = new ResourcesStage(80, knowledge: notes);
        wet.Stage.Cars[0].Tyre = 'W';
        wet.Start().RunTo(1.5);
        Assert.Equal(Trust.Unknown, TyresOf(wet).WearPerLap(Wheel.RightFront).Trust);
    }

    [Fact]
    public void Tread_that_a_damp_track_has_cost_does_not_come_back_when_it_dries()
    {
        var notes = new KeptKnowledge();
        var evening = new ResourcesStage(80, knowledge: notes).Start();
        evening.RunTo(10.5);
        evening.Stop(20, PitService.AllTyres);
        evening.Stage.Weather = evening.Stage.Weather with { Wetness = 3 };
        Array.Fill(evening.Wear, 0.02f);
        evening.RunTo(20.5);
        evening.Stop(20, PitService.AllTyres);
        evening.Race.End();

        var next = new ResourcesStage(80, knowledge: notes);
        next.Stage.Weather = next.Stage.Weather with { Wetness = 3 };
        Array.Fill(next.Wear, 0.02f);
        next.Start().RunTo(8);
        var before = TyresOf(next).Tread(Wheel.LeftFront).Value;
        Assert.Equal(next.Tread[0], before, 0.006);
        next.Stage.Weather = next.Stage.Weather with { Wetness = 1 };
        Array.Fill(next.Wear, 0.01f);
        next.Stage.Run(5);
        Assert.InRange(TyresOf(next).Tread(Wheel.LeftFront).Value, before - 0.002f, before);
        next.RunTo(14);
        Assert.Equal(next.Tread[0], TyresOf(next).Tread(Wheel.LeftFront).Value, 0.006);
    }

    [Fact]
    public void A_used_set_from_the_garage_is_no_wear()
    {
        var stage = new ResourcesStage(80, sim: Sim.LeMansUltimate, kind: SessionKind.Practice).Start();
        stage.RunTo(4.9);
        var car = stage.Stage.Cars[0];
        car.Away = true;
        stage.Stage.Run(60);
        Array.Fill(stage.Tread, 0.7f);
        (car.Away, car.Spot, car.OnPitRoad, car.Distance) = (false, TrackSpot.PitStall, true, 5.02);
        stage.Stage.Run(5);
        (car.Spot, car.OnPitRoad) = (TrackSpot.OnTrack, false);
        stage.RunTo(8.5);
        Assert.Equal(0.01, TyresOf(stage).WearPerLap(Wheel.LeftFront).Value, 0.0005);
        Assert.Equal(20, TyresOf(stage).LapsLeft.Value, 6.0);
    }

    [Fact]
    public void A_race_without_a_stop_teaches_too()
    {
        // iRacing measures the tyres when the driver gets out after the flag.
        var notes = new KeptKnowledge();
        var race = new ResourcesStage(80, knowledge: notes).Start();
        race.RunTo(20.2);
        race.Stage.Phase = SessionPhase.Checkered;
        race.RunTo(21.1);
        (race.InTheCar, race.Stage.Cars[0].Away) = (false, true);
        race.Tread.CopyTo(race.Shown, 0);
        race.Stage.Run(3);
        race.Race.End();
        var next = new ResourcesStage(80, knowledge: notes).Start();
        next.RunTo(5);
        Assert.Equal(0.01, TyresOf(next).WearPerLap(Wheel.LeftRear).Value, 0.0005);
    }

    [Fact]
    public void Live_tyres_are_simply_shown()
    {
        var stage = new ResourcesStage(80, sim: Sim.LeMansUltimate).Start();
        stage.RunTo(6.3);
        var tread = TyresOf(stage).Tread(Wheel.LeftFront);
        Assert.Equal((stage.Tread[0], Trust.Measured, 0f), (tread.Value, tread.Trust, tread.AgeSeconds), new Near(0.0001f));
        Assert.Equal((0.01, 0), (Math.Round(TyresOf(stage).WearPerLap(Wheel.LeftFront).Value, 4), TyresOf(stage).LapsSinceReading));
        stage.Stop(0, PitService.AllTyres);
        stage.RunTo(12.3);
        Assert.Equal(stage.Tread[0], TyresOf(stage).Tread(Wheel.LeftFront).Value, 0.0001);
        Assert.Equal(0.01, TyresOf(stage).WearPerLap(Wheel.LeftFront).Value, 0.0005);       // the new set is no negative wear
        Assert.Equal((stage.Tread[0] - 0.5) / 0.01, TyresOf(stage).LapsLeft.Value, 2.5);
    }

    [Fact]
    public void Tyres_that_come_to_their_end_are_told_once_per_set()
    {
        var stage = new ResourcesStage(80, sim: Sim.LeMansUltimate).Start();
        Array.Fill(stage.Tread, 0.6f);
        stage.RunTo(12.5);
        Assert.Equal(1, stage.Stage.Count(RaceEventKind.TyresAging));
        stage.Stop(0, PitService.AllTyres);
        Array.Fill(stage.Tread, 0.56f);
        stage.RunTo(18);
        Assert.Equal(2, stage.Stage.Count(RaceEventKind.TyresAging));
    }

    /// <summary>The same race in two games: LMU shows the tread all the time, iRacing only at stops. After the first stop both say the same.</summary>
    [Fact]
    public void In_a_whole_race_the_estimate_follows_the_truth()
    {
        var script = new DemoScript
        {
            Track = SmallTracks.SmallPark(2200),
            Field = [(DemoScript.Gtp, 2)], Formation = 10, RaceSeconds = 1300, FuelAtStart = 0.5f, Player = 1, Seed = 31,
        };
        var (guess, truth) = (new RaceState(NoKnowledge.Instance), new RaceState(NoKnowledge.Instance));
        var (iRacing, lmu) = (new RaceSimulator(script), new RaceSimulator(script with { Sim = Sim.LeMansUltimate }));
        var (one, two) = (new Frame(), new Frame());
        var (worst, checks) = (0f, 0);
        while (iRacing.Time < 1300)
        {
            iRacing.Step(0.2, one);
            guess.Update(one, iRacing.Info);
            lmu.Step(0.2, two);
            truth.Update(two, lmu.Info);
            if (guess.Pits[1].Stops.Length == 0 || guess.Pits[1].InLane) continue;
            Assert.Equal(Trust.Measured, truth.Tyres.Tread(Wheel.LeftFront).Trust);
            (worst, checks) = (Math.Max(worst, MathF.Abs(guess.Tyres.Tread(Wheel.LeftFront).Value - truth.Tyres.Tread(Wheel.LeftFront).Value)), checks + 1);
        }
        Assert.True(checks > 1000 && worst < 0.01f, $"{checks} checks, worst {worst:P1}");
        Assert.Equal(0.006, guess.Tyres.WearPerLap(Wheel.LeftFront).Value, 0.0004);
        Assert.Equal(0.006, truth.Tyres.WearPerLap(Wheel.LeftFront).Value, 0.0004);
    }

    // ---- the compound of every car ----

    [Fact]
    public void A_compound_that_changes_on_the_track_is_not_believed()
    {
        // iRacing, recorded: a GT3 showed wets from the sixth lap after its stop to the end of the race, at full dry pace.
        var stage = LapsStage.Started(2);
        stage.RunTo(3.5);
        stage.Cars[1].Tyre = 'W';
        stage.RunTo(6.5);
        Assert.Equal('D', stage.Race.Tyres.Mark(1));
        // It goes on lying through a stop. Three laps at the pace of the others are enough.
        stage.Stop(1, 30);
        stage.RunTo(11.2, 1);
        Assert.Equal('D', stage.Race.Tyres.Mark(1));
    }

    [Fact]
    public void A_compound_that_changes_during_a_stop_is_believed_at_the_exit()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(3.5);
        stage.Stop(1, 30, () => stage.Cars[1].Tyre = 'W');
        stage.Run(3);
        Assert.Equal(('W', TyreKind.Wet, 0), (stage.Race.Tyres.Mark(1), stage.Race.Tyres.Kind(1), stage.Race.Tyres.LapsOf(1)));
        stage.RunTo(6.2, 1);
        Assert.Equal((2, 6), (stage.Race.Tyres.LapsOf(1), stage.Race.Tyres.LapsOf(0)));
    }

    /// <summary>iRacing only sends the nearest cars. Whoever changed far away was counted with his old tyres for the rest of the race, and wets became "faster" on a dry track.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]      // it was last seen in its box, already with the other number, and got the first tyres back
    public void A_car_that_changed_its_tyres_out_of_sight_is_believed_when_it_comes_back(bool seenInTheBox)
    {
        var stage = LapsStage.Started(4);
        var car = stage.Cars[2];
        stage.RunTo(5.5);
        car.Away = true;
        stage.Run(60);
        car.Tyre = 'W';
        if (seenInTheBox)
        {
            (car.Away, car.Spot, car.OnPitRoad, car.Stands, car.Distance) = (false, TrackSpot.PitStall, true, true, 6.02);
            stage.Run(30);
            Assert.Equal('D', stage.Race.Tyres.Mark(2));        // in the box nothing is decided yet
            (car.Away, car.Stands, car.Tyre) = (true, false, 'D');
            stage.Run(60);
        }
        (car.Away, car.Spot, car.OnPitRoad, car.Distance) = (false, TrackSpot.OnTrack, false, stage.Cars[0].Distance - 1.3);
        stage.Run(8);
        Assert.Equal(car.Tyre, stage.Race.Tyres.Mark(2));
        Assert.Equal(-1, stage.Race.Tyres.LapsOf(2));
    }

    [Fact]
    public void A_wrong_number_does_not_become_true_out_of_sight()
    {
        var stage = LapsStage.Started(4);
        stage.RunTo(3.5);
        stage.Cars[2].Tyre = 'W';
        stage.RunTo(5.5);
        stage.Cars[2].Away = true;
        stage.Run(60);
        stage.Cars[2].Away = false;
        stage.Run(30);
        Assert.Equal('D', stage.Race.Tyres.Mark(2));
        // And when it shows the truth again after a stop, nobody has changed from wets to dry tyres.
        stage.RunTo(stage.Cars[2].Distance + 0.1, 2);
        stage.Stop(2, 30, () => stage.Cars[2].Tyre = 'D');
        stage.Run(5);
        Assert.Equal(('D', 0), (stage.Race.Tyres.Mark(2), stage.Count(RaceEventKind.TyreKindChanged)));
    }

    [Fact]
    public void A_flicker_at_the_start_or_at_the_exit_changes_nothing()
    {
        var stage = new LapsStage(1, at: -0.3);
        stage.Run(7);
        stage.Cars[0].Tyre = 'W';
        stage.Run(3);
        stage.Cars[0].Tyre = 'D';
        stage.Run(2);
        stage.Phase = SessionPhase.Racing;
        stage.RunTo(2.5);
        Assert.Equal('D', stage.Race.Tyres.Mark(0));
        stage.RunTo(2.94);
        stage.Stop(0, 20);
        stage.Cars[0].Tyre = 'W';
        stage.Run(2);
        stage.Cars[0].Tyre = 'D';
        stage.Run(20);
        Assert.Equal('D', stage.Race.Tyres.Mark(0));
    }

    [Fact]
    public void Coming_late_the_pace_shows_who_is_not_on_wets()
    {
        var stage = new LapsStage(6, at: 20.4, phase: SessionPhase.Racing) { Left = 2000, Time = 2000, Weather = WeatherSample.Unknown with { Wetness = 2, Rain = 0 } };
        (stage.Cars[2].Tyre, stage.Cars[4].Tyre) = ('W', 'W');
        stage.Cars[4].LapTime = 66;     // this one really is on wets
        stage.Run(10);
        Assert.Equal(('W', 'W'), (stage.Race.Tyres.Mark(2), stage.Race.Tyres.Mark(4)));
        stage.RunTo(25.4, 4);
        Assert.Equal(('D', 'W'), (stage.Race.Tyres.Mark(2), stage.Race.Tyres.Mark(4)));
    }

    [Fact]
    public void A_game_that_knows_its_compounds_is_believed_at_once()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        stage.Cars[0].Tyre = 'S';
        stage.Run(1);
        Assert.Equal(('S', TyreKind.Dry), (stage.Race.Tyres.Mark(0), stage.Race.Tyres.Kind(0)));
        Assert.Equal((TyreMark.Unknown, -1), (stage.Race.Tyres.Mark(-1), stage.Race.Tyres.LapsOf(-1)));
    }

    // ---- fade ----

    /// <summary>A lap of 60 s that costs 0.012 s per litre and 0.02 s per lap of age, on a track that gets slower for all by 0.01 s per lap.</summary>
    private static ResourcesStage Fading(PitService tyres, float drift, int laps)
    {
        var stage = new ResourcesStage(60, cars: 8);
        var (age, luck) = (0, new Random(5));
        stage.Start();
        for (var lap = 0; lap < laps; lap++)
        {
            if (lap == 16)
            {
                stage.RunTo(15.5);
                stage.Stop(45, tyres);
                if (tyres != PitService.None) age = 0;
            }
            stage.RunTo(lap);
            stage.Stage.Cars[0].LapTime = 60 + (0.012 * stage.Fuel) + (0.02 * age++) + (drift * lap) + (0.1 * luck.NextDouble());
            foreach (var car in stage.Stage.Cars[1..]) car.LapTime = 60.5 + (drift * lap) + (0.1 * luck.NextDouble());
        }
        stage.Stage.Run(5);
        return stage;
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.01f)]
    public void Fade_is_found_after_a_stop_for_fuel_only(float drift)
    {
        var stage = Fading(PitService.None, drift, 34);
        Assert.Equal(Trust.Estimated, TyresOf(stage).Fade.Trust);
        Assert.Equal(0.02, TyresOf(stage).Fade.Value, 0.006);
    }

    [Fact]
    public void As_long_as_fuel_and_tyres_age_together_nothing_is_claimed()
    {
        Assert.Equal(Trust.Unknown, TyresOf(Fading(PitService.None, 0, 15)).Fade.Trust);
        Assert.Equal(Trust.Unknown, TyresOf(Fading(PitService.AllTyres, 0, 34)).Fade.Trust);
    }

    /// <summary>Tuples with numbers that are only nearly the same.</summary>
    private sealed class Near(float within) : IEqualityComparer<(float, Trust)>, IEqualityComparer<(float, Trust, float)>
    {
        public bool Equals((float, Trust) a, (float, Trust) b) => MathF.Abs(a.Item1 - b.Item1) <= within && a.Item2 == b.Item2;
        public bool Equals((float, Trust, float) a, (float, Trust, float) b) => MathF.Abs(a.Item1 - b.Item1) <= within && a.Item2 == b.Item2 && MathF.Abs(a.Item3 - b.Item3) <= within;
        public int GetHashCode((float, Trust) obj) => 0;
        public int GetHashCode((float, Trust, float) obj) => 0;
    }
}
