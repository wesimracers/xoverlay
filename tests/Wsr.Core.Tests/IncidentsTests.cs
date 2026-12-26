using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>One player on a lap of 4000 metres in 60 seconds, and things that happen to him.</summary>
public sealed class IncidentsTests
{
    private int _evenings;

    private static string IncidentsIn(KeptKnowledge shelf) => Assert.Single(shelf.Texts, text => text.Key.Topic == "incidents").Value;

    /// <summary>A session with a driver to whom a test can do things.</summary>
    private sealed class Drive
    {
        public readonly LapsStage Stage;
        public readonly List<GameReport> Reports = [];
        public int Points, TeamPoints = -1;
        public float LimitPoints = float.NaN, Throttle = 1, YawRate, Speed = 66.7f, Tank = 0.5f;
        public SideBySide Beside = SideBySide.Clear;
        public GroundKind Ground = GroundKind.Road;
        public bool Driving = true;

        public Drive(Sim sim = Sim.IRacing, SessionKind kind = SessionKind.Race, IKnowledge? knowledge = null, EventRules? rules = null, int cars = 1, double limit = 3600, double at = -0.1)
        {
            Stage = new LapsStage(cars, kind, sim, at, limit: limit, knowledge: knowledge);
            if (sim != Sim.IRacing) Points = -1;
            Stage.Info = Stage.Info with
            {
                Rules = rules ?? new EventRules { IncidentPenaltyAt = 25, IncidentPenaltyEvery = 10 }, GameBuild = "1.2", PlayerCar = new PlayerCarInfo { Path = "car" },
                Drivers = [.. Stage.Info.Drivers.Select(driver => driver! with { ClassName = "GT3" })],
            };
            Stage.Cockpit = player =>
            {
                (player.Driving, player.Speed, player.Throttle, player.Brake, player.YawRate, player.Beside) = (Driving, Speed, Throttle, 0, YawRate, Beside);
                (player.Incidents, player.TeamIncidents, player.FuelFraction, Stage.Frame.Cars[0].TrackLimitPoints) = (Points, TeamPoints < 0 ? Points : TeamPoints, Tank, LimitPoints);
                Array.Fill(player.Ground, Ground);
                foreach (var report in Reports) Stage.Frame.Report(report);
                Reports.Clear();
            };
        }

        public IncidentBook Book => Stage.Race.Incidents;

        public Drive Start(double laps = 0)
        {
            Stage.Run(8);
            Stage.Phase = SessionPhase.Racing;
            Stage.Run((laps * 60) + 8);
            return this;
        }

        /// <summary>iRacing counts points.</summary>
        public void Count(int points, IncidentCause cause = IncidentCause.Unknown)
        {
            Points += points;
            Reports.Add(new GameReport(GameReportKind.Incident, 0, -1, points, cause));
            Stage.Run(Stage.Step);
        }

        public void Report(GameReport report)
        {
            Reports.Add(report);
            Stage.Run(Stage.Step);
        }

        public void GoOff(double seconds)
        {
            Stage.Cars[0].Spot = TrackSpot.OffTrack;
            Stage.Run(seconds);
            Stage.Cars[0].Spot = TrackSpot.OnTrack;
        }

        public void To(double place) => Stage.RunTo(Math.Floor(Stage.Cars[0].Distance) + place + (Stage.Cars[0].Distance % 1 > place ? 1 : 0));
    }

    // ---- points ----

    /// <summary>Some series know no penalty before the end of the race. The page before the race offers a rule for that limit too.</summary>
    [Theory]
    [InlineData(-1, 17, 17)]
    [InlineData(25, 50, 25)]
    [InlineData(-1, -1, 0)]
    public void The_first_limit_is_the_penalty_or_the_end_of_the_race(int penaltyAt, int disqualifyAt, int first)
    {
        var race = new Drive(rules: new EventRules { IncidentPenaltyAt = penaltyAt, IncidentDisqualifyAt = disqualifyAt }).Start().Stage.Race;
        Assert.Equal((first, first == 0 ? -1 : first), (Preparation.Of(race, Remembered.Of(race)).PointsLimit, race.Incidents.NextPenaltyAt));
    }

    [Fact]
    public void The_next_penalty_moves_on_after_each_one()
    {
        var drive = new Drive(rules: new EventRules { IncidentPenaltyAt = 17, IncidentPenaltyEvery = 5, IncidentDisqualifyAt = 25 }).Start();
        foreach (var (points, next, left) in new[] { (0, 17, 17), (16, 17, 1), (17, 22, 5), (21, 22, 1), (22, 25, 3), (24, 25, 1), (30, 25, 0) })
        {
            drive.Points = points;
            drive.Stage.Run(0.1);
            Assert.Equal((points, next, left, 25), (drive.Book.Points, drive.Book.NextPenaltyAt, drive.Book.Left, drive.Book.DisqualifyAt));
        }
    }

    [Fact]
    public void Without_a_limit_or_without_points_nothing_is_left_and_nothing_is_forecast()
    {
        var free = new Drive(rules: new EventRules()).Start();
        for (var i = 0; i < 4; i++)
        {
            free.Count(4);
            free.Stage.Run(20);
        }
        Assert.Equal((16, -1, -1), (free.Book.Points, free.Book.NextPenaltyAt, free.Book.Left));
        Assert.True(float.IsNaN(free.Book.PenaltyChance));
        Assert.False(free.Book.GoneAtLap.IsKnown);
        Assert.Equal((-1, -1), (new Drive(Sim.RFactor2).Start().Book.Points, new Drive(Sim.RFactor2).Start().Book.Left));
    }

    [Fact]
    public void In_team_races_the_points_of_the_team_count()
    {
        var drive = new Drive(rules: new EventRules { TeamRacing = true, IncidentPenaltyAt = 25 }) { Points = 3, TeamPoints = 14 }.Start();
        Assert.Equal((14, 11), (drive.Book.Points, drive.Book.Left));
    }

    // ---- the budget ----

    private static (float Highest, float AtHalfAnHour, float Lap) Budget(double minutes, (double Minute, int Points)[] incidents, Sim sim = Sim.IRacing)
    {
        var drive = new Drive(sim, rules: new EventRules { IncidentPenaltyAt = sim == Sim.IRacing ? 25 : -1, TrackLimitAt = sim == Sim.IRacing ? float.NaN : 3 }, limit: minutes * 60) { LimitPoints = sim == Sim.IRacing ? float.NaN : 0 };
        var stage = drive.Stage;
        stage.Step = 1;
        stage.Run(8);
        stage.Phase = SessionPhase.Racing;
        var (highest, half, lap, next) = (0f, float.NaN, float.NaN, 0);
        for (var second = 0; second < minutes * 60; second++)
        {
            stage.Left = (minutes * 60) - second;
            while (next < incidents.Length && second >= incidents[next].Minute * 60)
            {
                if (sim == Sim.IRacing) drive.Points += incidents[next++].Points;
                else drive.LimitPoints += incidents[next++].Points * 0.25f;
            }
            stage.Run(1);
            highest = Math.Max(highest, float.IsNaN(drive.Book.PenaltyChance) ? 0 : drive.Book.PenaltyChance);
            if (second == 1800) (half, lap) = (drive.Book.PenaltyChance, drive.Book.GoneAtLap.Value);
        }
        return (highest, half, lap);
    }

    [Fact]
    public void Four_incidents_in_eighteen_minutes_of_a_long_race_are_too_many()
    {
        var (_, half, lap) = Budget(170, [(5, 4), (10, 1), (14, 4), (18, 4)]);
        Assert.True(half > 0.6f, $"{half:P0}");
        // Twelve points at that rate last for about another hour, laps of one minute.
        Assert.InRange(lap, 60, 130);
    }

    [Fact]
    public void Three_small_incidents_in_a_short_race_are_no_reason_to_worry() => Assert.True(Budget(78, [(15, 1), (40, 1), (65, 1)]).Highest < 0.2f);

    [Fact]
    public void One_incident_is_no_rate() => Assert.Equal(0, Budget(60, [(1, 4)]).Highest);

    [Fact]
    public void Cut_corners_are_a_budget_too() => Assert.True(Budget(170, [(5, 2), (10, 1), (14, 2), (18, 2)], Sim.LeMansUltimate).AtHalfAnHour > 0.6f);

    [Fact]
    public void Who_joins_a_running_race_with_points_has_a_rate_too()
    {
        var drive = new Drive(limit: 10800, at: 60.4) { Points = 18 };
        (drive.Stage.Phase, drive.Stage.Left) = (SessionPhase.Racing, 7200);
        drive.Stage.Run(20);
        Assert.True(drive.Book.PenaltyChance > 0.8f, $"{drive.Book.PenaltyChance:P0}");
    }

    [Fact]
    public void The_chance_is_exact()
    {
        // One hour gone, one to go, no own incidents: three an hour by default, all of one point.
        float[] ones = [0, 1, 0, 0, 0, 0, 0, 0, 0];
        var none = new int[9];
        // Gamma(3) mixed Poisson with 1 / 2 of an hour's worth: no incident at all with (2/3)^3.
        Assert.Equal(1 - Math.Pow(2 / 3.0, 3), IncidentBudget.Chance(1, 1, 1, none, ones, 3), 1e-9);
        Assert.Equal(1 - (Math.Pow(2 / 3.0, 3) * (1 + (3 / 3.0))), IncidentBudget.Chance(2, 1, 1, none, ones, 3), 1e-9);
        Assert.Equal(1, IncidentBudget.Chance(0, 1, 1, none, ones, 3));
        Assert.Equal(0, IncidentBudget.Chance(5, 1, 0, none, ones, 3));
        var hours = IncidentBudget.HoursLeft(10, 1, none, ones, 3);
        Assert.Equal(0.5, IncidentBudget.Chance(10, 1, hours, none, ones, 3), 0.01);
    }

    // ---- what is kept of an incident ----

    [Fact]
    public void An_incident_is_kept_from_where_it_began()
    {
        var drive = new Drive().Start(1);
        drive.To(0.4);
        drive.Ground = GroundKind.Kerb;
        drive.Stage.Run(0.5);
        drive.Ground = GroundKind.Road;
        (drive.YawRate, drive.Throttle) = (0.3f, 0);
        drive.Stage.Run(0.4);
        var (began, time) = (drive.Stage.Cars[0].Distance % 1, drive.Stage.Time);
        drive.Speed = 50;
        drive.GoOff(2);
        drive.Speed = 9;
        drive.Count(2, IncidentCause.WallContact);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal(began, record.Fraction, 0.003);
        Assert.Equal(time, record.SessionTime, 0.2);
        Assert.Equal((2, 2, IncidentCause.WallContact, false, 50f), (record.Lap, record.Points, record.Cause, record.CloseCall, record.Speed));
        Assert.Equal(["kerb", "lift", "off track", "contact"], record.Chain);
        Assert.True(record.OnKerb);
        Assert.Equal(1, drive.Stage.Count(RaceEventKind.IncidentPoints));
        Assert.Equal(1, drive.Stage.Count(RaceEventKind.OffTrack));
    }

    [Fact]
    public void Off_the_track_and_then_a_contact_is_one_incident_of_four_points()
    {
        var drive = new Drive().Start(1);
        drive.Count(1, IncidentCause.OffTrack);
        drive.Stage.Run(2);
        drive.Count(3, IncidentCause.CarContact);
        drive.Stage.Run(30);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((4, IncidentCause.CarContact), (record.Points, record.Cause));
        // Half a minute later it is another one.
        drive.Count(4, IncidentCause.CarContact);
        Assert.Equal(2, drive.Book.Session.Count);
    }

    [Fact]
    public void A_long_way_through_the_grass_still_began_at_its_beginning()
    {
        var drive = new Drive().Start(1);
        var (place, time) = (drive.Stage.Cars[0].Distance % 1, drive.Stage.Time);
        drive.Stage.Cars[0].Slower = 4;
        drive.GoOff(25);
        drive.Stage.Run(8);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((place, time), (record.Fraction, record.SessionTime), (one, other) => Math.Abs(one.Item1 - other.Item1) < 0.003 && Math.Abs(one.Item2 - other.Item2) < 0.3);
    }

    [Fact]
    public void One_trip_over_the_grass_is_one_story_however_long_and_slow_it_is()
    {
        var drive = new Drive().Start(1);
        drive.Stage.Cars[0].Slower = 4;
        drive.Stage.Cars[0].Spot = TrackSpot.OffTrack;
        foreach (var (speed, seconds) in new[] { (40f, 1), (5f, 3), (15f, 60) })
        {
            drive.Speed = speed;
            drive.Stage.Run(seconds);
        }
        drive.Stage.Cars[0].Spot = TrackSpot.OnTrack;
        drive.Stage.Run(20);
        Assert.Single(drive.Book.Session);
        Assert.Equal((1, 1), (drive.Stage.Count(RaceEventKind.OffTrack), drive.Stage.Count(RaceEventKind.NearMiss)));
    }

    [Fact]
    public void The_chain_leads_to_the_incident_and_ends_with_it()
    {
        var drive = new Drive().Start(1);
        drive.Ground = GroundKind.Kerb;
        drive.Stage.Run(0.5);
        drive.Ground = GroundKind.Road;
        drive.Stage.Run(8);
        drive.GoOff(1);
        drive.Beside = SideBySide.Left;
        drive.Stage.Run(4);
        drive.Beside = SideBySide.Clear;
        drive.Stage.Run(8);
        // The car beside him came after it was over.
        Assert.Equal(["kerb", "off track"], Assert.Single(drive.Book.Session).Chain);
    }

    [Fact]
    public void Warming_the_tyres_and_turning_round_for_fun_are_no_close_calls()
    {
        var drive = new Drive(Sim.LeMansUltimate);
        void Slide(bool spin)
        {
            drive.Book.Take(new Slide(drive.Stage.Clock, 1, 0.2f, 0, SlideCause.Power, 1, spin ? 120 : 10, spin));
            drive.GoOff(1);
            drive.Stage.Run(15);
        }
        drive.Stage.Run(8);
        Slide(false);
        drive.Start(1);
        drive.Stage.Flags = TrackFlags.Caution;
        drive.Stage.Run(1);
        Slide(false);
        drive.Stage.Flags = TrackFlags.None;
        (drive.Stage.Phase, drive.Stage.Cars[0].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        drive.Stage.Run(1);
        Slide(true);
        Assert.Empty(drive.Book.Session);
        Assert.Equal(0, drive.Stage.Count(RaceEventKind.OffTrack) + drive.Stage.Count(RaceEventKind.IncidentPoints));
    }

    [Fact]
    public void The_largest_slide_is_kept_when_the_car_stands_afterwards()
    {
        var tape = new IncidentTape();
        for (var i = 0; i < 60; i++) tape.Note(Moment.Unknown with { At = 10 + (i * 0.04), Slip = i < 19 ? 0.02f : i == 19 ? -0.4f : float.NaN });
        Assert.Equal(0.4f, tape.LargestSlip(9, 13));
        Assert.True(float.IsNaN(tape.LargestSlip(11.5, 13)));
    }

    [Fact]
    public void Wheels_off_without_points_is_a_close_call()
    {
        var drive = new Drive().Start(1);
        var place = drive.Stage.Cars[0].Distance % 1;
        drive.GoOff(1);
        Assert.Empty(drive.Book.Session);
        drive.Stage.Run(6);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((true, 0, IncidentCause.OffTrack), (record.CloseCall, record.Points, record.Cause));
        Assert.Equal(place, record.Fraction, 0.01);
        Assert.Equal(1, drive.Stage.Count(RaceEventKind.NearMiss));
        // A wheel over the line for a moment is nothing.
        drive.GoOff(0.2);
        drive.Stage.Run(8);
        Assert.Single(drive.Book.Session);
    }

    [Fact]
    public void A_run_off_used_on_every_lap_is_a_habit_and_not_ten_close_calls()
    {
        var drive = new Drive().Start(1);
        for (var lap = 0; lap < 10; lap++)
        {
            drive.To(0.3);
            drive.GoOff(1);
        }
        drive.Stage.Run(8);
        Assert.Equal(3, drive.Book.Session.Count);
    }

    [Fact]
    public void A_caught_slide_is_a_close_call_and_a_small_one_is_nothing()
    {
        var drive = new Drive().Start(1);
        drive.Book.Take(new Slide(drive.Stage.Clock, 2, 0.2f, 1, SlideCause.Power, 0.15f, 4, false));
        drive.Stage.Run(8);
        Assert.Empty(drive.Book.Session);
        drive.Book.Take(new Slide(drive.Stage.Clock - 0.5, 2, 0.2f, 1, SlideCause.Power, 0.5f, 9, false));
        drive.Stage.Run(8);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((true, IncidentCause.LossOfControl, 9), (record.CloseCall, record.Cause, record.PeakSlide));
        Assert.Equal(["throttle", "slide"], record.Chain);
    }

    [Fact]
    public void An_incident_begins_where_the_slide_began_also_when_the_game_was_faster()
    {
        var drive = new Drive().Start(1);
        var (began, clock) = (drive.Stage.Cars[0].Distance % 1, drive.Stage.Clock);
        drive.Stage.Run(1.5);
        drive.Count(2, IncidentCause.LossOfControl);
        drive.Stage.Run(1);
        drive.Book.Take(new Slide(clock, 2, (float)began, 1, SlideCause.Kerb, 2, 100, true));
        drive.Stage.Run(20);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((2, IncidentCause.LossOfControl, false), (record.Points, record.Cause, record.CloseCall));
        Assert.Equal(began, record.Fraction, 0.002);
        Assert.Equal(["kerb", "spin"], record.Chain);
    }

    [Fact]
    public void A_spin_counts_at_once_where_the_game_has_no_points()
    {
        var (lmu, iRacing) = (new Drive(Sim.LeMansUltimate).Start(1), new Drive().Start(1));
        foreach (var drive in new[] { lmu, iRacing }) drive.Book.Take(new Slide(drive.Stage.Clock, 2, 0.2f, 1, SlideCause.Power, 2, 90, true));
        var record = Assert.Single(lmu.Book.Session);
        Assert.Equal((false, -1, IncidentCause.LossOfControl), (record.CloseCall, record.Points, record.Cause));
        // iRacing will count it: then it is one incident, not two.
        Assert.Empty(iRacing.Book.Session);
        iRacing.Count(2, IncidentCause.LossOfControl);
        iRacing.Stage.Run(20);
        Assert.Equal((false, 2), (Assert.Single(iRacing.Book.Session).CloseCall, iRacing.Book.Session[0].Points));
    }

    [Fact]
    public void Contacts_in_lmu_count_by_their_strength_whoever_reports_them()
    {
        var drive = new Drive(Sim.LeMansUltimate, cars: 3).Start(1);
        drive.Report(new GameReport(GameReportKind.Contact, 2, 1, 5000));
        drive.Stage.Run(20);
        Assert.Empty(drive.Book.Session);
        drive.Report(new GameReport(GameReportKind.Contact, 1, 0, 1250));
        drive.Stage.Run(20);
        drive.Report(new GameReport(GameReportKind.Contact, 0, -1, 40));
        drive.Stage.Run(20);
        drive.Report(new GameReport(GameReportKind.TrackLimits, 0, Value: 0.25f));
        drive.Stage.Run(20);
        Assert.Equal([(false, IncidentCause.CarContact), (true, IncidentCause.WallContact), (false, IncidentCause.OffTrack)], drive.Book.Session.Select(record => (record.CloseCall, record.Cause)));
        Assert.Equal(1, drive.Stage.Events.Count(happened => happened.Kind == RaceEventKind.IncidentPoints && happened.Other == 1 && float.IsNaN(happened.Value)));
    }

    [Fact]
    public void Scraping_along_a_wall_is_told_once()
    {
        var drive = new Drive(Sim.LeMansUltimate, cars: 2).Start(1);
        for (var touch = 0; touch < 8; touch++)
        {
            drive.Report(new GameReport(GameReportKind.Contact, 0, -1, 900));
            drive.Stage.Run(1.2);
        }
        Assert.Equal(1, drive.Stage.Count(RaceEventKind.IncidentPoints));
        // Another car is worse than a wall.
        drive.Report(new GameReport(GameReportKind.Contact, 1, 0, 900));
        Assert.Equal(2, drive.Stage.Count(RaceEventKind.IncidentPoints));
        Assert.Equal(["contact"], Assert.Single(drive.Book.Session).Chain);
    }

    [Fact]
    public void A_light_touch_that_leaves_damage_is_an_incident()
    {
        var drive = new Drive(Sim.LeMansUltimate, cars: 3).Start(1);
        // LMU may tell the damage long after it happened: alone it has no place.
        drive.Report(new GameReport(GameReportKind.Damage, 0));
        drive.Stage.Run(20);
        Assert.Empty(drive.Book.Session);
        var place = drive.Stage.Cars[0].Distance % 1;
        drive.Report(new GameReport(GameReportKind.Contact, 0, 1, 90));
        drive.Stage.Run(2);
        drive.Report(new GameReport(GameReportKind.Damage, 1));
        Assert.Empty(drive.Book.Session);
        drive.Report(new GameReport(GameReportKind.Damage, 0));
        drive.Report(new GameReport(GameReportKind.Damage, 0));
        drive.Stage.Run(20);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((false, IncidentCause.CarContact), (record.CloseCall, record.Cause));
        Assert.Equal(place, record.Fraction, 0.003);
    }

    [Fact]
    public void What_a_team_mate_does_is_not_the_drivers_incident()
    {
        var drive = new Drive(Sim.LeMansUltimate, cars: 2).Start(1);
        drive.Driving = false;
        drive.Stage.Run(15);
        drive.Report(new GameReport(GameReportKind.Contact, 0, 1, 3000));
        Assert.Empty(drive.Book.Session);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Nearly_hitting_the_car_ahead_is_a_close_call_and_passing_it_is_none(bool behindIt, int expected)
    {
        var drive = new Drive(cars: 2).Start(1);
        var (mine, his) = (drive.Stage.Cars[0], drive.Stage.Cars[1]);
        drive.Stage.Step = 1 / 60.0;
        his.Distance = mine.Distance + (16 / 4000.0);
        drive.Stage.Run(0.5);
        // He brakes, seven metres per second slower.
        his.Slower = 66.7 / 59.7;
        while ((his.Distance - mine.Distance) * 4000 > (behindIt ? 5.8 : -8))
        {
            drive.Beside = !behindIt && Math.Abs(his.Distance - mine.Distance) * 4000 < 5.2 ? SideBySide.Left : SideBySide.Clear;
            drive.Stage.Run(1 / 60.0);
        }
        drive.Beside = SideBySide.Clear;
        if (behindIt) mine.Slower = 1.2;
        drive.Stage.Run(8);
        Assert.Equal(expected, drive.Book.Session.Count(record => record is { CloseCall: true, Cause: IncidentCause.CarContact }));
    }

    [Theory]
    [InlineData(4.7, 0.2, 1)]
    [InlineData(1, 3, 0)]
    public void Closer_than_a_car_is_long_iracing_cannot_say_whether_it_is_beside(double closest, double seconds, int expected)
    {
        var drive = new Drive(cars: 2).Start(1);
        var (stage, mine, his, began) = (drive.Stage, drive.Stage.Cars[0], drive.Stage.Cars[1], drive.Stage.Time);
        stage.Step = 1 / 60.0;
        stage.Run(16, () =>
        {
            var gone = stage.Time - began - 2;
            var metres = closest + (gone < 0 ? -gone * 7 : gone < seconds ? 0 : (gone - seconds) * 4);
            his.Distance = mine.Distance + (metres / LapsStage.Length);
            drive.Beside = metres < 5 ? SideBySide.Unknown : SideBySide.Clear;
        });
        Assert.Equal(expected, drive.Book.Session.Count(record => record is { CloseCall: true, Cause: IncidentCause.CarContact }));
    }

    [Theory]
    [InlineData(5.7, 1)]
    [InlineData(7.5, 0)]
    public void Lmu_measures_the_car_ahead_five_times_a_second_and_a_little_earlier(double closest, int expected)
    {
        // 89 metres per second: in the length of a frame that is a metre and a half.
        const double lap = 45, age = 0.0165;
        var drive = new Drive(Sim.LeMansUltimate, cars: 2) { Speed = (float)(LapsStage.Length / lap) };
        var (stage, mine, his, cockpit) = (drive.Stage, drive.Stage.Cars[0], drive.Stage.Cars[1], drive.Stage.Cockpit!);
        (mine.LapTime, his.LapTime) = (lap, lap);
        drive.Start(1);
        var (held, next, began) = (his.Sample(stage.Time), stage.Time, stage.Time);
        var speed = (float)(LapsStage.Length / lap);
        stage.Step = 1 / 60.0;
        stage.Cockpit = player =>
        {
            cockpit(player);
            if (stage.Time >= next)
            {
                var place = his.Distance - (age / lap);
                (held, next) = (his.Sample(stage.Time - age) with { LapFraction = (float)(place - Math.Floor(place)), Speed = speed }, next + 0.2);
            }
            stage.Frame.Cars[1] = held;
        };
        // Seven metres per second faster, and off the throttle in the last moment.
        stage.Run(4, () => his.Distance = mine.Distance + ((closest + (stage.Time - began < 2 ? (2 - stage.Time + began) * 7 : (stage.Time - began - 2) * 4)) / LapsStage.Length));
        stage.Run(8, () => his.Distance = mine.Distance + (30 / LapsStage.Length));
        Assert.Equal(expected, drive.Book.Session.Count(record => record is { CloseCall: true, Cause: IncidentCause.CarContact }));
    }

    [Fact]
    public void A_car_in_its_box_beside_the_straight_is_no_close_traffic()
    {
        var drive = new Drive(cars: 2);
        drive.Stage.Cars[1].Distance -= 0.4;
        drive.Start(1);
        drive.To(0.02);
        (drive.Stage.Cars[1].Distance, drive.Stage.Cars[1].Stands) = (Math.Floor(drive.Stage.Cars[0].Distance) + 0.035, true);
        (drive.Stage.Cars[1].Spot, drive.Stage.Cars[1].OnPitRoad) = (TrackSpot.PitStall, true);
        drive.Stage.Run(0.4);
        drive.GoOff(0.5);
        drive.Stage.Run(8);
        var record = Assert.Single(drive.Book.Session);
        Assert.Equal((float.NaN, float.NaN, 0), (record.GapAhead, record.GapBehind, record.Conditions & (1 << (int)Condition.CloseTraffic)));
    }

    // ---- places ----

    [Fact]
    public void Luck_is_judged_as_random_draws_do()
    {
        // From 40,000 random draws of twelve incidents: three within half a percent of the lap 1.5%, within one 6%, within two 20%, within five 70%.
        foreach (var (width, chance) in new[] { (0.005, 0.015f), (0.01, 0.06f), (0.02, 0.20f), (0.05, 0.70f) }) Assert.Equal(chance, IncidentPlaces.ByLuck(3, 12, width), 0.012f);
    }

    [Fact]
    public void Random_places_are_hardly_ever_called_hot_spots()
    {
        var (random, wrong) = (new Random(3), 0);
        for (var i = 0; i < 200; i++)
        {
            var places = new IncidentPlaces(new RaceState(NoKnowledge.Instance), new IncidentTape());
            var records = Enumerable.Range(0, 20).Select(n => new IncidentRecord { Fraction = random.NextSingle(), Lap = n, Visit = n % 4 }).ToArray();
            wrong += places.Find(records).Any(spot => spot.Proven) ? 1 : 0;
        }
        Assert.InRange(wrong, 0, 12);
    }

    [Fact]
    public void Three_times_at_one_place_in_two_evenings_is_a_hot_spot()
    {
        var shelf = new KeptKnowledge();
        Evening(shelf, 6, drive => Assert.All(drive.Book.HotSpots, spot => Assert.False(spot.Proven)), 0.302, 0.304, 0.71);
        Evening(shelf, 4, drive =>
        {
            var spot = drive.Book.HotSpots[0];
            Assert.True(spot.Proven, $"{spot}");
            Assert.Equal((3, 12, 2), (spot.Count, spot.Points, spot.Sessions));
            Assert.Equal(0.305f, spot.Fraction, 0.005f);
            Assert.True(spot.ByChance < 0.02f);
            // The others are only places where it happened once.
            Assert.Single(drive.Book.HotSpots);
            // The page before the next race shows it.
            Assert.Equal(("at 1230 m", spot), Assert.Single(Preparation.Of(drive.Stage.Race, Remembered.Of(drive.Stage.Race)).Trouble));
        }, 0.303, 0.05);
        Assert.NotEmpty(IncidentsIn(shelf));
        // Another class has its own memory.
        var other = new Drive(knowledge: shelf);
        other.Stage.Info = other.Stage.Info with { Drivers = [other.Stage.Info.Drivers[0]! with { ClassName = "GTP" }] };
        Assert.Empty(other.Start(1).Book.HotSpots);
    }

    /// <param name="name">LMU gives none.</param>
    [Theory]
    [InlineData("race")]
    [InlineData("")]
    public void A_race_that_is_taken_up_again_does_not_count_twice(string name)
    {
        var shelf = new KeptKnowledge();
        for (var i = 0; i < 2; i++)
            Evening(shelf, 3, static drive => Assert.Equal((2, 1), (Assert.Single(drive.Book.HotSpots).Count, drive.Book.HotSpots[0].Sessions)), name, 0.302, 0.304);
        Assert.Equal(2, JsonSerializer.Deserialize(IncidentsIn(shelf), IncidentJson.Default.IncidentDocument)!.Records.Length);
    }

    [Fact]
    public void A_race_in_which_the_app_was_started_again_is_one_session()
    {
        var shelf = new KeptKnowledge();
        Evening(shelf, 2, static _ => { }, "iracing-1-0", 0.302, 0.304);
        Evening(shelf, 2, static drive => Assert.Equal((3, 1, false), (drive.Book.HotSpots[0].Count, drive.Book.HotSpots[0].Sessions, drive.Book.HotSpots[0].Proven)), "iracing-1-0", 0.05, 0.303);
        Evening(shelf, 2, static drive => Assert.Equal((4, 2, true), (drive.Book.HotSpots[0].Count, drive.Book.HotSpots[0].Sessions, drive.Book.HotSpots[0].Proven)), "iracing-2-0", 0.05, 0.303);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Records":null,"Visits":1,"Seconds":null,"Passes":null,"Event":""}""")]
    public void A_file_with_parts_missing_counts_as_none(string text)
    {
        var shelf = new KeptKnowledge();
        shelf.Texts[new KnowledgeKey("incidents", Sim.IRacing, "stage", "GT3")] = text;
        Evening(shelf, 2, static drive => Assert.Equal(1, drive.Book.Session[0].Visit), 0.302, 0.304);
        Assert.Equal(2, JsonSerializer.Deserialize(IncidentsIn(shelf), IncidentJson.Default.IncidentDocument)!.Records.Length);
    }

    private void Evening(KeptKnowledge shelf, int laps, Action<Drive> atTheEnd, params double[] places) => Evening(shelf, laps, atTheEnd, $"evening {++_evenings}", places);

    /// <summary>A race with an incident of four points at each of these places, on one lap after the other.</summary>
    private void Evening(KeptKnowledge shelf, int laps, Action<Drive> atTheEnd, string name, params double[] places)
    {
        var drive = new Drive(knowledge: shelf);
        drive.Stage.Info = drive.Stage.Info with { EventKey = name };
        drive.Stage.Step = 0.2;
        drive.Start();
        foreach (var place in places)
        {
            drive.To(place);
            drive.Count(4, IncidentCause.LossOfControl);
        }
        drive.Stage.Run(laps * 60);
        atTheEnd(drive);
        drive.Stage.Race.End();
    }

    [Fact]
    public void What_the_moments_have_in_common_is_compared_with_the_other_passes()
    {
        var shelf = new KeptKnowledge();
        // Three evenings: dry most of the time, and every time it is damp the car leaves the road at the same place.
        for (var evening = 0; evening < 3; evening++) Damp(shelf, 12, 2, static _ => { }, 0, 1);
        Damp(shelf, 3, 0, drive =>
        {
            var spot = drive.Book.HotSpots[0];
            Assert.True(spot.Proven);
            Assert.Equal((Condition.Damp, 6, 6, true), (spot.Condition, spot.Count, spot.With, spot.Strong));
            Assert.InRange(spot.Usual, 0, 0.2f);
        });
    }

    [Fact]
    public void A_kerb_that_is_used_on_every_lap_explains_nothing()
    {
        var drive = new Drive().Start();
        drive.Stage.Step = 0.2;
        for (var lap = 0; lap < 40; lap++)
        {
            drive.To(0.585);
            drive.Ground = GroundKind.Kerb;
            drive.To(0.597);
            drive.Ground = GroundKind.Road;
            // Some metres behind it, in the next part of the lap.
            drive.To(0.603);
            if (lap % 7 == 6) drive.Count(4, IncidentCause.LossOfControl);
        }
        var spot = drive.Book.HotSpots[0];
        Assert.Equal((5, Condition.None), (spot.Count, spot.Condition));
        Assert.All(drive.Book.Session, record => Assert.True(record.OnKerb));
    }

    [Fact]
    public void Late_in_the_stint_is_when_most_of_what_was_filled_in_is_gone()
    {
        // A sprint: the tank is a quarter full at the start.
        var drive = new Drive { Tank = 0.25f }.Start();
        drive.Count(1);
        drive.Stage.Run(30);
        drive.Tank = 0.07f;
        drive.Stage.Run(1);
        drive.Count(1);
        // Filled up again.
        for (; drive.Tank < 0.6f; drive.Tank += 0.005f) drive.Stage.Run(0.1);
        drive.Stage.Run(30);
        drive.Count(1);
        Assert.Equal([false, true, false], drive.Book.Session.Select(record => (record.Conditions & (1 << (int)Condition.LateInStint)) != 0));
    }

    /// <summary>iRacing measures the tread only at a stop. On the first evening with a car nobody knows until then how fast it goes.</summary>
    [Fact]
    public void Tyres_that_nobody_has_measured_are_worn_after_many_laps()
    {
        var drive = new Drive { Stage = { Step = 0.2 } }.Start();
        drive.Count(1);
        drive.Stage.Run(16 * 60);
        drive.Count(1);
        Assert.Equal([false, true], drive.Book.Session.Select(record => (record.Conditions & (1 << (int)Condition.WornTyres)) != 0));
    }

    [Fact]
    public void What_is_always_so_explains_nothing()
    {
        var shelf = new KeptKnowledge();
        for (var evening = 0; evening < 3; evening++) Damp(shelf, 0, 12, static _ => { }, 5, 8);
        Damp(shelf, 0, 1, drive =>
        {
            Assert.True(drive.Book.HotSpots[0].Proven);
            Assert.Equal(Condition.None, drive.Book.HotSpots[0].Condition);
        });
    }

    /// <param name="incidents">Damp laps on which the car leaves the road at the same place.</param>
    private void Damp(KeptKnowledge shelf, int dryLaps, int dampLaps, Action<Drive> atTheEnd, params int[] incidents)
    {
        var drive = new Drive(knowledge: shelf);
        // No two evenings are the same to the second.
        (drive.Stage.Time, drive.Stage.Step) = (drive.Stage.Time + (37 * ++_evenings), 0.2);
        drive.Start();
        drive.Stage.Run(dryLaps * 60);
        drive.Stage.Weather.Wetness = 3;
        for (var lap = 0; lap < dampLaps; lap++)
        {
            drive.To(0.6);
            if (incidents.Contains(lap)) drive.Count(4, IncidentCause.LossOfControl);
        }
        drive.Stage.Run(70);
        atTheEnd(drive);
        drive.Stage.Race.End();
    }

    /// <summary>What went wrong there says something about the driver and nothing about the track.</summary>
    [Fact]
    public void How_often_the_first_lap_goes_wrong_is_known_in_the_next_race()
    {
        var shelf = new KeptKnowledge();
        Assert.Equal((0, 0), Race(points: 4));
        // Only a trip over the grass, or later in the race.
        Assert.Equal((1, 1), Race(points: 1));
        Assert.Equal((1, 2), Race(points: 4, laps: 1));
        // Practice is no race, and of a race in which he came late nobody knows how it began.
        Assert.Equal((1, 3), Race(points: 4, kind: SessionKind.Practice));
        Assert.Equal((1, 3), Race(points: 4, at: 5.4));
        Assert.Equal((1, 3), Race(points: 2, name: "7"));
        // The app was started again in the middle of the same race.
        Assert.Equal((1, 3), Race(points: 2, name: "7"));
        Assert.Equal((2, 4), Race(points: 0));

        (int Trouble, int Races) Race(int points, double laps = 0, SessionKind kind = SessionKind.Race, double at = -0.1, string name = "")
        {
            var drive = new Drive(knowledge: shelf, kind: kind, at: at);
            drive.Stage.Info = drive.Stage.Info with { EventKey = name };
            drive.Start(laps);
            if (points > 0) drive.Count(points);
            drive.Stage.Run(70);
            var known = drive.Book.FirstLaps;
            drive.Stage.Race.End();
            return known;
        }
    }

    [Fact]
    public void A_known_place_is_announced_only_when_it_is_like_the_other_times()
    {
        var shelf = new KeptKnowledge();
        for (var evening = 0; evening < 3; evening++) Damp(shelf, 12, 2, static _ => { }, 0, 1);
        var drive = new Drive(knowledge: shelf).Start(1);
        drive.Stage.Run(120, () => Assert.Null(drive.Book.Approaching));
        drive.Stage.Weather.Wetness = 3;
        // In time before the place, on some laps, then it is known.
        var (laps, first) = (new HashSet<int>(), float.NaN);
        drive.Stage.Run(420, () =>
        {
            if (drive.Book.Approaching is not { } spot) return;
            Assert.Equal(0.6f, spot.Fraction, 0.01f);
            var seconds = (float)((((spot.Fraction - drive.Stage.Cars[0].Distance) % 1) + 1) % 1 * 60);
            if (laps.Add((int)drive.Stage.Cars[0].Distance)) first = seconds;
            Assert.True(seconds <= IncidentBook.InTime + 0.2f || seconds > 59.5f, $"{seconds:F1} s before");
        });
        Assert.Equal(5, laps.Count);
        Assert.Equal(IncidentBook.InTime, first, 0.3f);
        // Dry for a while, then damp again: that is news.
        drive.Stage.Weather.Wetness = 1;
        drive.Stage.Run(400, () => Assert.Null(drive.Book.Approaching));
        drive.Stage.Weather.Wetness = 3;
        var again = false;
        drive.Stage.Run(70, () => again |= drive.Book.Approaching is not null);
        Assert.True(again);
    }

    [Fact]
    public void Nothing_is_announced_in_qualifying()
    {
        var shelf = new KeptKnowledge();
        for (var evening = 0; evening < 3; evening++) Damp(shelf, 12, 2, static _ => { }, 0, 1);
        var drive = new Drive(kind: SessionKind.Qualifying, knowledge: shelf);
        drive.Stage.Weather.Wetness = 3;
        drive.Start(1);
        drive.Stage.Run(200, () => Assert.Null(drive.Book.Approaching));
        Assert.True(drive.Book.HotSpots[0].Proven);
    }
}
