using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>States of the cars and events: each one true, and told once.</summary>
public sealed class LapsNewsTests
{
    [Fact]
    public void Weather_that_wavers_is_told_once()
    {
        var stage = LapsStage.Started(1);
        stage.Run(20, () => stage.Weather = stage.Weather with { Wetness = (byte)(1 + ((int)stage.Time / 2 % 2)), Rain = (int)stage.Time % 2 * 0.1f });
        Assert.Equal(0, stage.Count(RaceEventKind.WetnessChanged) + stage.Count(RaceEventKind.RainStarted));
        stage.Weather = stage.Weather with { Wetness = 2, Rain = 0.1f, DeclaredWet = true };
        stage.Run(40);
        stage.Weather = stage.Weather with { Rain = 0 };
        stage.Run(30);
        stage.Weather = stage.Weather with { Rain = 0.05f };
        stage.Run(30);
        stage.Weather = stage.Weather with { Rain = 0, DeclaredWet = false };
        stage.Run(70);
        Assert.Equal((1, 1, 1, 1, 1), (stage.Count(RaceEventKind.WetnessChanged), stage.Count(RaceEventKind.RainStarted), stage.Count(RaceEventKind.RainStopped), stage.Count(RaceEventKind.DeclaredWet), stage.Count(RaceEventKind.DeclaredDry)));
        var change = stage.Events.Single(happened => happened.Kind == RaceEventKind.WetnessChanged);
        Assert.Equal((2, 1), (change.Value, change.Before));
    }

    [Fact]
    public void The_cockpit_tells_every_change_once()
    {
        var stage = LapsStage.Started(1);
        var (traction, mark) = (4f, false);
        stage.Cockpit = player => (player.Controls[(int)InCarControl.TractionControl], player.DriverMark) = (traction, mark);
        stage.Run(40);
        for (; traction < 8; traction++) stage.Run(0.4);
        stage.Run(3);
        mark = true;
        stage.Run(0.5);
        mark = false;
        stage.Run(40, () => stage.Flags = (int)(stage.Time * 2) % 3 > 0 ? TrackFlags.Blue : TrackFlags.None);
        stage.Flags = TrackFlags.None;
        stage.Run(20);
        stage.Flags = TrackFlags.Blue;
        stage.Run(3);
        var change = stage.Events.Single(happened => happened.Kind == RaceEventKind.ControlChanged);
        Assert.Equal(((int)InCarControl.TractionControl, 8, 4), (change.Other, change.Value, change.Before));
        Assert.Equal((1, 2), (stage.Count(RaceEventKind.DriverMark), stage.Count(RaceEventKind.BlueFlag)));
    }

    [Fact]
    public void A_penalty_told_by_text_and_counter_is_one_penalty()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.Cars[1].Penalties = 0;
        stage.RunTo(2.5);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyGiven, 1, -1, 10, Penalty: PenaltyKind.StopAndGo, Reason: PenaltyReason.PitSpeeding));
        stage.Run(0.1);
        stage.Cockpit = null;
        stage.Run(0.2);
        stage.Cars[1].Penalties = 1;
        stage.Run(30);
        Assert.Equal((1, CarStatus.Penalty, 1), (stage.Count(RaceEventKind.PenaltyGiven), stage.Race.Status[1], stage.Race.Status.OpenPenalties(1)));
        Assert.Equal(new PenaltyNote(PenaltyKind.StopAndGo, PenaltyReason.PitSpeeding, stage.Race.Status.LastPenalty(1).At, false), stage.Race.Status.LastPenalty(1));
        Assert.Equal(10, stage.Events.Single(happened => happened.Kind == RaceEventKind.PenaltyGiven).Value);
        Assert.True(double.IsNaN(stage.Race.Status.LastPenalty(0).At));
        stage.Cars[1].Penalties = 0;
        stage.Run(0.2);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyServed, 1));
        stage.Run(0.1);
        stage.Cockpit = null;
        stage.Run(5);
        Assert.Equal((1, true, CarStatus.None), (stage.Count(RaceEventKind.PenaltyServed), stage.Race.Status.LastPenalty(1).Served, stage.Race.Status[1]));
    }

    [Fact]
    public void Contacts_that_LMU_reports_are_counted_not_guessed()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.Contact, 1, 0, 800));
        stage.Run(1);       // rubbing along: the game reports it ten times
        stage.Cockpit = null;
        stage.Run(20);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.Contact, 1, -1, 300));
        stage.Run(0.1);
        Assert.Equal((2f, Trust.Measured), (stage.Race.Status.Incidents(1).Value, stage.Race.Status.Incidents(1).Trust));
        Assert.Equal((0f, Trust.Measured), (stage.Race.Status.Incidents(0).Value, stage.Race.Status.Incidents(0).Trust));
    }

    [Fact]
    public void Leaving_with_a_black_flag_is_not_serving_it()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(2.5);
        stage.Cars[1].Flags = CarFlags.Black;
        stage.Run(20);
        stage.Cars[1].Away = true;
        stage.Run(30);
        (stage.Cars[1].Away, stage.Cars[1].Flags) = (false, CarFlags.None);
        stage.Run(20);
        Assert.Equal((1, 0), (stage.Count(RaceEventKind.PenaltyGiven), stage.Count(RaceEventKind.PenaltyServed)));
        // Neither does the end of the race.
        stage.Cars[0].Flags = CarFlags.Black;
        stage.RunTo(4.95);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(5.1);
        stage.Cars[0].Flags = CarFlags.None;
        stage.Run(10);
        Assert.Equal((2, 0), (stage.Count(RaceEventKind.PenaltyGiven), stage.Count(RaceEventKind.PenaltyServed)));
    }

    [Fact]
    public void The_most_important_state_wins()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(1.5);
        var car = stage.Cars[1];
        CarStatus With(CarFlags flags)
        {
            car.Flags = flags;
            stage.Run(1.2);
            return stage.Race.Status[1];
        }
        car.Spot = TrackSpot.OffTrack;
        stage.Run(1);
        Assert.Equal(CarStatus.OffTrack, stage.Race.Status[1]);
        Assert.Equal(CarStatus.CutWarning, With(CarFlags.Warning));
        Assert.Equal(CarStatus.MustRepair, With(CarFlags.Warning | CarFlags.Repair));
        Assert.Equal(CarStatus.Penalty, With(CarFlags.Warning | CarFlags.Repair | CarFlags.Black));
        Assert.Equal(CarStatus.Disqualified, With(CarFlags.Warning | CarFlags.Repair | CarFlags.Black | CarFlags.Disqualified));
        stage.Run(5);
        car.Away = true;
        stage.Run(200);
        Assert.Equal(CarStatus.Disqualified, stage.Race.Status[1]);
    }

    [Fact]
    public void Who_leaves_has_retired_after_two_minutes_and_may_come_back()
    {
        var stage = LapsStage.Started(3);
        stage.Cars[2].Away = true;      // never started
        stage.RunTo(1.5);
        stage.Cars[1].Away = true;
        stage.Run(5);
        Assert.Equal(CarStatus.None, stage.Race.Status[1]);         // it blinks
        stage.Run(20);
        Assert.Equal((CarStatus.Gone, 0), (stage.Race.Status[1], stage.Count(RaceEventKind.Retired)));
        stage.Run(300);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.Retired, 1), stage.Count(RaceEventKind.Retired)));
        stage.Cars[1].Away = false;
        stage.Run(3);
        Assert.Equal((1, CarStatus.None), (stage.Count(RaceEventKind.BackUnderway, 1), stage.Race.Status[1]));
        Assert.False(stage.Pits(1).Complete);       // five minutes unseen: a stop is possible
        Assert.Equal(-1, stage.Pits(1).StintLaps);
        stage.RunTo(8.95);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(9.1);
        stage.Cars[0].Away = true;
        stage.Run(200);
        Assert.Equal((CarStatus.Finished, 0), (stage.Race.Status[0], stage.Count(RaceEventKind.Retired, 0)));
    }

    [Fact]
    public void A_car_that_stands_on_the_track_is_told_once_but_not_the_grid()
    {
        var stage = new LapsStage(20, at: -0.001);
        foreach (var car in stage.Cars) car.Stands = true;
        stage.Run(30);
        stage.Phase = SessionPhase.Racing;
        stage.Run(3);
        foreach (var car in stage.Cars) car.Stands = false;
        stage.RunTo(1.5);
        Assert.Equal(0, stage.Count(RaceEventKind.CarStopped));
        stage.Cars[7].Stands = true;
        stage.Run(12);
        Assert.Equal((CarStatus.Stopped, 1, 1), (stage.Race.Status[7], stage.Count(RaceEventKind.CarStopped, 7), stage.Count(RaceEventKind.CarStopped)));
        Assert.Equal((2f, Trust.Estimated), (stage.Race.Status.Incidents(7).Value, stage.Race.Status.Incidents(7).Trust));
        stage.Cars[7].Stands = false;
        stage.Run(5);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.BackUnderway, 7), stage.Count(RaceEventKind.CarStopped)));
    }

    [Fact]
    public void Two_penalties_at_once_are_two()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.Cars[1].Penalties = 0;
        stage.RunTo(2.5);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyGiven, 1, -1, 10, Penalty: PenaltyKind.StopAndGo, Reason: PenaltyReason.PitSpeeding));
        stage.Run(0.1);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyGiven, 1, -1, 0, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.TrackLimits));
        stage.Run(0.1);
        stage.Cockpit = null;
        stage.Run(0.2);
        stage.Cars[1].Penalties = 2;
        stage.Run(30);
        Assert.Equal((2, 2), (stage.Count(RaceEventKind.PenaltyGiven), stage.Race.Status.OpenPenalties(1)));
        Assert.Equal(PenaltyReason.TrackLimits, stage.Race.Status.LastPenalty(1).Reason);
    }

    [Fact]
    public void Another_setup_and_another_driver_are_told_once()
    {
        var stage = LapsStage.Started(2);
        stage.Run(10);
        void Show(int count, string driver) => stage.Info = stage.Info with
        {
            Version = stage.Info.Version + 1, Setup = new SetupSheet("car", "race", count, new Dictionary<string, string>()), Drivers = [stage.Info.Drivers[0], stage.Info.Drivers[1]! with { Name = driver }],
        };
        Show(3, "Driver 1");        // the first sheet is no change
        stage.Run(5);
        Assert.Equal(0, stage.Count(RaceEventKind.SetupChanged) + stage.Count(RaceEventKind.DriverChanged));
        Show(4, "Somebody else");
        stage.Run(5);
        Show(4, "Somebody else");
        stage.Run(5);
        Assert.Equal((1, 1, 1), (stage.Count(RaceEventKind.SetupChanged), stage.Count(RaceEventKind.DriverChanged), stage.Count(RaceEventKind.DriverChanged, 1)));
    }

    [Fact]
    public void A_setting_changed_in_the_garage_is_no_turn_of_a_dial()
    {
        var stage = new LapsStage(1, SessionKind.Practice, at: 0.2, phase: SessionPhase.Racing);
        var (driving, bias) = (true, 52f);
        stage.Cockpit = player => (player.Driving, player.Controls[(int)InCarControl.BrakeBias]) = (driving, bias);
        stage.Run(60);
        driving = false;
        stage.Run(60);
        (driving, bias) = (true, 54);
        stage.Run(60);
        Assert.Equal(0, stage.Count(RaceEventKind.ControlChanged));
        bias = 55;
        stage.Run(5);
        Assert.Equal(1, stage.Count(RaceEventKind.ControlChanged));
    }

    [Fact]
    public void A_car_that_limps_home_stays_slow()
    {
        var stage = LapsStage.Started(4);
        stage.RunTo(5.3);
        stage.Cars[1].Slower = 1.7;
        stage.Run(12);
        var (slow, all) = (0, 0);
        stage.Run(120, () => (slow, all) = (slow + (stage.Race.Status[1] == CarStatus.Slow ? 1 : 0), all + 1));
        Assert.Equal(1, slow / (double)all, 0.02);
        Assert.Equal(CarStatus.None, stage.Race.Status[2]);
        stage.Cars[1].Slower = 1;
        stage.Run(12);
        Assert.Equal(CarStatus.None, stage.Race.Status[1]);
    }

    /// <summary>In his race of four classes on an oval, prototypes and GT cars that sat behind a Mazda for some corners were marked SLOW. They had nothing.</summary>
    [Fact]
    public void Who_is_stuck_behind_a_slower_class_is_not_slow()
    {
        var stage = LapsStage.Started(4);
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select(static driver => driver! with { ClassId = driver.CarIndex == 3 ? 2 : 1 })] };
        stage.Cars[3].LapTime = 80;
        stage.RunTo(6.3);
        stage.Cars[1].Slower = 1.42;
        stage.Run(100, () => Assert.Equal(CarStatus.None, stage.Race.Status[1]));
        // Slower than even that class would be here: now it is his own trouble.
        stage.Cars[1].Slower = 1.75;
        stage.Run(12);
        Assert.Equal(CarStatus.Slow, stage.Race.Status[1]);
    }

    /// <summary>Three percent slower from the ninth lap on: with a free road ahead that is damage, right behind a slower class it is only traffic.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_who_is_slow_on_a_free_road_is_damaged(bool isStuck)
    {
        var stage = LapsStage.Started(3);
        stage.Info = stage.Info with { Version = 2, Drivers = [.. stage.Info.Drivers.Select(static driver => driver! with { ClassId = driver.CarIndex == 2 ? 2 : 1, ReferenceLap = 60 })] };
        stage.Cars[2].Distance = stage.Cars[1].Distance + (isStuck ? 0.01 : 0.4);
        stage.RunTo(8.3);
        stage.Cars[1].Slower = stage.Cars[2].Slower = 1.03;
        var damaged = false;
        stage.Run(600, () => damaged |= stage.Race.Strategy.PlanOf(1).Damaged);
        Assert.True(stage.Race.Pace[1].Shift > 1);
        Assert.Equal(!isStuck, damaged);
    }

    [Fact]
    public void A_connection_that_hangs_makes_no_news()
    {
        var stage = LapsStage.Started(3, Sim.LeMansUltimate);
        stage.PublishAfter = 0.1;
        stage.RunTo(2.4, 1);
        // The other computer is silent for eight seconds: the game goes on guessing the place, the reader keeps the old time.
        var since = stage.Time;
        stage.Cars[1].Twist = sample => sample with { SeenAt = Math.Min(sample.SeenAt, since) };
        stage.Run(8);
        stage.Cars[1].Twist = null;
        stage.RunTo(4.2, 1);
        Assert.Equal([1, 2, 3, 4], stage.Laps(1).All.ToArray().Select(lap => lap.Number));
        Assert.True(stage.Pits(1).Complete);
        Assert.Equal(0, stage.Count(RaceEventKind.CarStopped) + stage.Count(RaceEventKind.Retired) + stage.Count(RaceEventKind.BackUnderway));
    }
}
