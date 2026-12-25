using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class IRacingReaderTests
{
    // ---- the numbers ----

    [Fact]
    public void What_the_game_writes_is_what_arrives()
    {
        var evening = new IRacingEvening(DemoScript.Busy).StartAt(200);
        for (var i = 0; i < 100; i++)
        {
            Assert.Equal(ReadResult.Fresh, evening.Step());
            var (truth, frame) = (evening.Truth, evening.Frame);
            Assert.Equal((truth.SessionTime, truth.Phase, truth.PlayerIndex, truth.CarCount, truth.LapLimit), (frame.SessionTime, frame.Phase, frame.PlayerIndex, frame.CarCount, frame.LapLimit));
            Assert.Equal(truth.TimeRemaining, frame.TimeRemaining, 6);
            for (var car = 0; car < truth.CarCount; car++)
            {
                var (was, now) = (truth.Cars[car], frame.Cars[car]);
                Assert.Equal((was.Position, was.ClassPosition, was.Lap, was.LapsCompleted, was.LapFraction), (now.Position, now.ClassPosition, now.Lap, now.LapsCompleted, now.LapFraction));
                Assert.Equal((was.Spot, was.OnPitRoad, was.LastLap, was.BestLap, was.Tyre), (now.Spot, now.OnPitRoad, now.LastLap, now.BestLap, now.Tyre));
                Assert.Equal(truth.SessionTime, now.SeenAt);
            }
            var (driver, player) = (truth.Player, frame.Player);
            Assert.Equal((driver.Throttle, driver.Brake, driver.Steering, driver.SteeringLock, driver.Gear, driver.Speed), (player.Throttle, player.Brake, player.Steering, player.SteeringLock, player.Gear, player.Speed));
            Assert.Equal((driver.YawRate, driver.LatAccel, driver.LongAccel, driver.VertAccel, driver.FuelLitres), (player.YawRate, player.LatAccel, player.LongAccel, player.VertAccel, player.FuelLitres));
            Assert.Equal((truth.Weather.Wetness, truth.Weather.TrackTemp, truth.Weather.WindFrom), (frame.Weather.Wetness, frame.Weather.TrackTemp, frame.Weather.WindFrom));
        }
    }

    [Fact]
    public void Overlays_look_the_same_as_with_the_simulated_race_itself()
    {
        var evening = new IRacingEvening(DemoScript.Busy);
        var direct = new RaceState(NoKnowledge.Instance);
        // iRacing gives no rating to the drivers it invents itself.
        evening.Info = evening.Info with { Drivers = [.. evening.Info.Drivers.Select(driver => driver! with { IsAi = false })] };
        // The invented race knows nothing of rubber, the text of the game does.
        var known = evening.Info with { RubberText = new Dictionary<int, string> { [0] = "moderate usage" } };
        evening.Until(200, 0.25, () =>
        {
            evening.Truth.Clock = evening.Truth.SessionTime;
            direct.Update(evening.Truth, known);
        });
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        // Chat, pulse and what the engineer says do not come from the game.
        foreach (var overlay in AllOverlays.Create().Where(overlay => overlay is not (ChatOverlay or HeartOverlay or EngineerOverlay)))
        {
            var (read, original) = (Draw(overlay, evening.Race), Draw(overlay, direct));
            // These are empty as long as there is nothing to say.
            Assert.True(read.Count > 2 || overlay is NowOverlay or AlertsOverlay or RadarOverlay);
            Assert.Equal(TextsOf(original), TextsOf(read));
            Assert.True(original.Commands.ToArray().Select(command => command.Hash).SequenceEqual(read.Commands.ToArray().Select(command => command.Hash)), overlay.Spec.Id);
        }

        DisplayList Draw(Overlay overlay, RaceState race)
        {
            // Turn numbers come from our list of circuits, and iRacing has no number for an invented one.
            var settings = new OverlaySettings { Options = { ["corners"] = "off" } };
            var (list, context, style) = (new DisplayList(), new OverlayContext(race), new OverlayStyle(overlay.Spec, settings, new LookSettings(), race.Info, fonts, 15));
            var (width, height) = overlay.Measure(context, style);
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            return list;
        }

        static string[] TextsOf(DisplayList list) => [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => list.TextOf(command).ToString())];
    }

    [Fact]
    public void Laps_and_stops_are_the_same_as_with_the_simulated_race_itself()
    {
        // Short laps and little fuel: everybody stops within a few minutes.
        var track = new DemoTrack("Little Park", 1500, new Bend(0.15f, 110, -45), new Bend(0.45f, 90, 60), new Bend(0.7f, 130, -55));
        var evening = new IRacingEvening(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 4)], Player = 2, FuelAtStart = 0.22f, Formation = 10 });
        var direct = new RaceState(NoKnowledge.Instance);
        evening.Until(330, 0.2, () =>
        {
            (evening.Truth.Clock, evening.Truth.Known) = (evening.Truth.SessionTime, evening.Frame.Known);
            direct.Update(evening.Truth, evening.Info);
        });
        for (var car = 0; car < evening.Truth.CarCount; car++)
        {
            Assert.True(evening.Race.Laps[car].All.Length > 6);
            Assert.Equal(direct.Laps[car].All.ToArray(), evening.Race.Laps[car].All.ToArray());
            Assert.Equal(evening.Simulator.Stops(car), evening.Race.Pits[car].Stops.Length);
            Assert.Equal(direct.Pits[car].Stops.ToArray(), evening.Race.Pits[car].Stops.ToArray());
        }
        Assert.Contains(Enumerable.Range(0, evening.Truth.CarCount), car => evening.Simulator.Stops(car) > 0);
    }

    [Fact]
    public void A_car_a_hair_before_the_line_is_there_and_its_lap_is_whole()
    {
        // In two recorded races one crossing in twenty had a row like this: the lap counts already, the place is still below 0.
        var track = new DemoTrack("Little Park", 1500, new Bend(0.15f, 110, -45), new Bend(0.45f, 90, 60), new Bend(0.7f, 130, -55));
        var evening = new IRacingEvening(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 3)], Player = 1, Formation = 5 });
        evening.Also = game =>
        {
            for (var car = 0; car < 3; car++)
                if (evening.Truth.Cars[car].LapFraction < evening.Truth.Cars[car].Speed / 15 / 1500) game.Set("CarIdxLapDistPct", -0.00003, car);
        };
        evening.Until(76, 1 / 15.0, () =>
        {
            for (var car = 0; car < 3; car++) Assert.True(evening.Frame.Cars[car] is { InWorld: true, LapFraction: >= 0 });
        });
        for (var car = 0; car < 3; car++)
        {
            Assert.True(evening.Race.Laps[car].All.Length >= 2);
            Assert.All(evening.Race.Laps[car].All.ToArray(), lap => Assert.Equal(LapMarks.None, lap.Marks & LapMarks.Incomplete));
        }
    }

    [Fact]
    public void A_lap_that_does_not_count_has_no_time_and_not_that_of_the_lap_before()
    {
        var evening = new IRacingEvening().StartAt(400);
        var (car, text) = (evening.Truth.Cars[7], evening.Text());
        Assert.True(car.LastLap > 0);
        evening.Game.WriteText(text);
        evening.Also = game =>
        {
            game.Set("CarIdxLapCompleted", car.LapsCompleted + 1, 7);
            game.Set("CarIdxLastLapTime", -1, 7);
        };
        evening.Wait(5);
        Assert.True(float.IsNaN(evening.Frame.Cars[7].LastLap));
        // Somebody we have only just met: the text knows his last lap.
        evening.Also = game => game.Set("CarIdxLastLapTime", -1, 7);
        evening.Wait(1);
        Assert.Equal(car.LastLap, evening.Frame.Cars[7].LastLap, 0.0001f);
    }

    [Fact]
    public void A_lap_that_does_not_count_is_nobodys_best()
    {
        // In recorded races one car in ten had a lap that was quicker than what the game calls its best.
        var track = new DemoTrack("Little Park", 1500, new Bend(0.15f, 110, -45), new Bend(0.45f, 90, 60), new Bend(0.7f, 130, -55));
        var evening = new IRacingEvening(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 3)], Player = 1, Formation = 5, Noise = 0 });
        var best = new float[3];
        evening.Also = game =>
        {
            for (var car = 0; car < 3; car++)
            {
                ref var truth = ref evening.Truth.Cars[car];
                if (truth.LapsCompleted < 3 || car == 2) best[car] = truth.BestLap;
                if (truth.LapsCompleted < 3 || car == 2) continue;
                // The third lap of one car is quicker than all others and leaves its best lap as it was, that of another has no time.
                game.Set("CarIdxBestLapTime", best[car], car);
                game.Set("CarIdxLastLapTime", car == 0 ? truth.LastLap - 1.5f : -1, car);
            }
        };
        evening.Until(112, 1 / 10.0);
        for (var car = 0; car < 3; car++)
        {
            var laps = evening.Race.Laps[car];
            Assert.Equal((3, car < 2), (laps.All[2].Number, laps.All[2].Marks.HasFlag(LapMarks.Invalid)));
            Assert.Equal(best[car], laps.Best, 0.001f);
        }
        Assert.Equal(best.Min(), evening.Race.Laps.ClassBest(evening.Info.Driver(0)!.ClassId), 0.001f);
    }

    [Fact]
    public void Out_of_the_car_nothing_of_the_own_car_is_known()
    {
        var evening = new IRacingEvening().StartAt(100);
        Assert.True(evening.Frame.Player.FuelLitres > 10);
        evening.Wait(3, truth => truth.Player.Driving = false);
        var player = evening.Frame.Player;
        Assert.False(player.Driving);
        Assert.True(float.IsNaN(player.FuelLitres) && float.IsNaN(player.Speed) && float.IsNaN(player.Throttle) && float.IsNaN(player.ShockDeflection[0]));
        Assert.True(player.CarcassTemp[0] > 20 && player.TyreWear[0] > 0.5f);       // measured last, and still there
        Assert.True(evening.Frame.Cars[2].InWorld);
        // The first row back in the car still says nonsense: a stop is not made of it.
        Assert.Equal(ReadResult.Fresh, evening.Step());
        Assert.False(evening.Frame.Player.Driving);
        evening.Step();
        Assert.True(evening.Frame.Player is { Driving: true, FuelLitres: > 10 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_gets_out_in_his_box_still_sees_the_crew_work_until_a_teammate_sits_in_the_car(bool teammate)
    {
        var evening = new IRacingEvening(new DemoScript { Field = [(DemoScript.Gtp, 2)], Player = 0, Formation = 3 }).StartAt(60);
        evening.Game.PitServices = 0x1F;
        while (!evening.Truth.Player.PitServiceActive) evening.Step(0.2);
        evening.Wait(3);
        var before = evening.Frame.Player.FuelLitres;
        Assert.True(evening.Race.Pits.CrewAtWork);
        if (teammate)
        {
            evening.Info = evening.Info with { Drivers = [.. evening.Info.Drivers.Select(driver => driver?.CarIndex == evening.Truth.PlayerIndex ? driver with { DriverId = 777, Name = "Somebody else" } : driver)] };
            evening.Game.WriteText(evening.Text());
        }
        evening.Wait(120, truth => truth.Player.Driving = false);
        var player = evening.Frame.Player;
        Assert.False(player.Driving);
        Assert.Equal(teammate, float.IsNaN(player.FuelLitres));
        Assert.Equal(teammate, (evening.Frame.Known & KnownFacts.PitRequest) == 0);
        Assert.Equal(!teammate, player.PitServiceActive && player.FuelLitres > before + 0.5f);
    }

    [Fact]
    public void A_car_out_of_range_keeps_place_and_laps()
    {
        var evening = new IRacingEvening().StartAt(400);
        var before = evening.Truth.Cars[7];
        Assert.True(before.LapsCompleted >= 2);
        evening.Game.WriteText(evening.Text());
        evening.Also = game =>
        {
            foreach (var name in new[] { "CarIdxLap", "CarIdxLapCompleted", "CarIdxTrackSurface", "CarIdxLapDistPct", "CarIdxLastLapTime", "CarIdxBestLapTime" }) game.Set(name, -1, 7);
        };
        evening.Wait(5);
        var car = evening.Frame.Cars[7];
        Assert.False(car.InWorld);
        Assert.Equal((before.Position, before.ClassPosition, before.LapsCompleted), (car.Position, car.ClassPosition, car.LapsCompleted));
        Assert.Equal(before.BestLap, car.BestLap, 0.0001f);
        Assert.True(float.IsNaN(car.Speed));
    }

    [Fact]
    public void Places_stay_when_the_game_forgets_them_for_the_whole_field()
    {
        var evening = new IRacingEvening().StartAt(300);
        evening.Also = game =>
        {
            for (var car = 0; car < game.Cars; car++) (_, _) = (Set(game, "CarIdxPosition", car), Set(game, "CarIdxClassPosition", car));
        };
        evening.Wait(20);
        Assert.All(Enumerable.Range(0, evening.Truth.CarCount), car => Assert.Equal(evening.Truth.Cars[car].Position, evening.Frame.Cars[car].Position));

        static int Set(FakeIRacing game, string name, int car)
        {
            game.Set(name, -1, car);
            return car;
        }
    }

    [Fact]
    public void Later_places_from_the_results_text_count_while_the_live_ones_are_missing()
    {
        var evening = new IRacingEvening().StartAt(120);
        evening.Also = game =>
        {
            for (var car = 0; car < game.Cars; car++) game.Set("CarIdxPosition", -1, car);
        };
        evening.Wait(3);
        (evening.Truth.Cars[0].Position, evening.Truth.Cars[1].Position) = (14, 13);
        evening.Game.WriteText(evening.Text());
        evening.Wait(4);
        Assert.Equal((14, 13), (evening.Frame.Cars[0].Position, evening.Frame.Cars[1].Position));
    }

    [Fact]
    public void Lists_longer_than_64_and_several_pace_cars_are_read()
    {
        var evening = new IRacingEvening(DemoScript.Busy, new FakeIRacing(96));
        var paceCar = new DriverEntry { Name = "Pace Car", CarNumber = "0", CarPath = "safety pcporsche911cup", IsPaceCar = true, ClassId = 11 };
        evening.Info = evening.Info with { Drivers = [.. evening.Info.Drivers, paceCar with { CarIndex = 64 }, paceCar with { CarIndex = 65 }, .. new DriverEntry?[14], evening.Info.Drivers[3]! with { CarIndex = 80, DriverId = 4711 }] };
        evening.Also = game =>
        {
            foreach (var car in new[] { 64, 80 })
            {
                game.Set("CarIdxTrackSurface", 3, car);
                game.Set("CarIdxLapDistPct", 0.25, car);
            }
        };
        evening.Wait(10);
        var info = evening.Reader.Info;
        Assert.Equal(81, evening.Frame.CarCount);
        Assert.True(info.Driver(64)!.IsPaceCar && info.Driver(65)!.IsPaceCar && info.Driver(66) is null && !info.Driver(80)!.IsPaceCar);
        Assert.Equal(0.25f, evening.Frame.Cars[80].LapFraction);
    }

    [Fact]
    public void The_own_lap_clock_starts_at_the_line()
    {
        var evening = new IRacingEvening().StartAt(60);
        while (evening.Truth.PlayerCar.LapsCompleted < 1 || evening.Truth.PlayerCar.LapFraction < 0.98f) evening.Simulator.Step(0.25, evening.Truth);
        var checks = 0;
        evening.Until(evening.Simulator.Time + 5, 0.05, () =>
        {
            Assert.Equal(evening.Truth.Player.CurrentLapTime, evening.Frame.Player.CurrentLapTime, 0.06f);
            if (evening.Truth.Player.CurrentLapTime < 1.5f) checks++;
        });
        Assert.True(checks > 20);
    }

    [Fact]
    public void The_speed_of_the_others_is_worked_out_from_their_places()
    {
        var evening = new IRacingEvening().StartAt(200);
        var errors = new List<float>();
        evening.Until(202.5, each: () =>
        {
            for (var car = 0; car < evening.Frame.CarCount; car++)
                if (car != evening.Frame.PlayerIndex && evening.Truth.Cars[car].Spot == TrackSpot.OnTrack) errors.Add(MathF.Abs(evening.Frame.Cars[car].Speed - evening.Truth.Cars[car].Speed));
        });
        errors.Sort();
        Assert.InRange(errors[errors.Count / 2], 0, 0.5f);
        Assert.InRange(errors[errors.Count * 95 / 100], 0, 4f);
    }

    [Fact]
    public void A_car_that_is_towed_has_no_speed()
    {
        var evening = new IRacingEvening().StartAt(100);
        evening.Wait(60);
        evening.Also = game => game.Set("CarIdxLapDistPct", 0.4, 3);
        evening.Step();
        Assert.True(float.IsNaN(evening.Frame.Cars[3].Speed));
        evening.Wait(60);
        Assert.Equal(0, evening.Frame.Cars[3].Speed);
    }

    [Fact]
    public void Points_and_what_happened_become_one_report()
    {
        var evening = new IRacingEvening().StartAt(100);
        var reports = new List<GameReport>();
        // First the word for a single row, the points 100 ms later. Then the points first. Then a light touch without points.
        Play(row => row == 5 ? 0x0408 : 0, row => row >= 11 ? 4 : 0);
        Assert.Equal(new GameReport(GameReportKind.Incident, evening.Truth.PlayerIndex, -1, 4, IncidentCause.CarContact), Assert.Single(reports));
        Play(row => row == 7 ? 0x0202 : 0, row => row >= 5 ? 5 : 4);
        Assert.Equal(new GameReport(GameReportKind.Incident, evening.Truth.PlayerIndex, -1, 1, IncidentCause.OffTrack), Assert.Single(reports));
        Play(row => row == 5 ? 0x0107 : 0, _ => 5);
        Assert.Equal((GameReportKind.Contact, IncidentCause.CarContact), (Assert.Single(reports).Kind, reports[0].Cause));
        Play(_ => 0, row => row >= 5 ? 7 : 5);
        Assert.Equal((2f, IncidentCause.Unknown), (Assert.Single(reports).Value, reports[0].Cause));
        // One row that makes no sense costs nothing.
        Play(_ => 0, row => row == 5 ? int.MaxValue : 7);
        Assert.Empty(reports);

        void Play(Func<int, int> word, Func<int, int> points)
        {
            reports.Clear();
            for (var row = 0; row < 60; row++)
            {
                evening.Also = game =>
                {
                    game.Set("PlayerIncidents", word(row));
                    game.Set("PlayerCarMyIncidentCount", points(row));
                    game.Set("PlayerCarTeamIncidentCount", points(row));
                };
                evening.Step();
                reports.AddRange(evening.Frame.Reports.Take(evening.Frame.ReportCount));
            }
        }
    }

    [Fact]
    public void Clear_is_only_said_when_the_game_really_looks()
    {
        var evening = new IRacingEvening().StartAt(59).Until(62);
        Assert.Equal(SideBySide.Unknown, Say(1));       // just after the start it says "clear" whatever is there
        evening.Until(80, 0.1);
        Assert.Equal(SideBySide.Left, Say(2));
        Assert.Equal(SideBySide.TwoRight, Say(6));
        evening.Also = game =>
        {
            game.Set("CarLeftRight", 1);
            for (var car = 0; car < game.Cars; car++) game.Set("CarIdxLapDistPct", car == evening.Truth.PlayerIndex ? 0.5 : 0.1, car);
        };
        evening.Wait(2);
        Assert.Equal(SideBySide.Clear, evening.Frame.Player.Beside);
        evening.Also += game => game.Set("CarIdxLapDistPct", 0.5 + (3 / evening.Info.Track.LengthMetres), 0);
        evening.Wait(2);
        Assert.Equal(SideBySide.Unknown, evening.Frame.Player.Beside);      // a car three metres away, and it says "clear"

        SideBySide Say(int word)
        {
            evening.Also = game => game.Set("CarLeftRight", word);
            evening.Wait(2);
            return evening.Frame.Player.Beside;
        }
    }

    [Fact]
    public void Names_of_controls_follow_the_car_library()
    {
        var car = new CarFacts { Paths = ["demogtp"], Class = "GTP", Wheelbase = 3.15f, RebuiltIn = "2026.12", ControlNames = new Dictionary<string, InCarControl> { ["dcABS"] = InCarControl.BrakeBiasMigration } };
        var evening = new IRacingEvening(cars: new StageCars(car)) { Also = game => game.Set("dcABS", 3) };
        evening.Wait(10);
        var player = evening.Frame.Player;
        Assert.Equal((3f, 52.5f), (player.Control(InCarControl.BrakeBiasMigration), player.Control(InCarControl.BrakeBias)));
        Assert.True(float.IsNaN(player.Control(InCarControl.Abs)));
        Assert.True((evening.Frame.Known & KnownFacts.Abs) == 0);
        Assert.Equal((3.15f, "2026.12"), (evening.Reader.Info.PlayerCar.Wheelbase, evening.Reader.Info.PlayerCar.RebuiltIn));
    }

    [Fact]
    public void A_pit_order_that_shows_for_a_single_row_is_none()
    {
        var evening = new IRacingEvening();
        evening.Game.PitServices = 0x13;
        evening.Wait(10);
        var wanted = PitService.LeftFront | PitService.RightFront | PitService.Fuel;
        Assert.Equal(wanted, evening.Frame.Player.PitRequest);
        evening.Game.PitServices = 0x7F;
        evening.Step();
        evening.Game.PitServices = 0x13;
        Assert.Equal(wanted, evening.Frame.Player.PitRequest);
        evening.Wait(3);
        Assert.Equal(wanted, evening.Frame.Player.PitRequest);
    }

    [Fact]
    public void A_replay_tells_which_moment_it_shows_but_the_view_from_the_garage_is_none()
    {
        var evening = new IRacingEvening().StartAt(100);
        evening.Wait(3, truth => truth.Player.Driving = false);
        Assert.False(evening.Frame.Player.InReplay);
        Assert.True(double.IsNaN(evening.Frame.ReplayTime) && evening.Frame.WatchedCar == -1);
        Assert.Equal(ReplayMoment.None, evening.Reader.Replay);
        evening.Also = game =>
        {
            game.Set("ReplayFrameNumEnd", 3600);
            game.Set("ReplaySessionTime", 40.5);
            game.Set("CamCarIdx", 6);
        };
        evening.Wait(3, truth => truth.Player.Driving = false);
        Assert.True(evening.Frame.Player.InReplay);
        Assert.Equal((40.5, 0, 6), (evening.Frame.ReplayTime, evening.Frame.ReplaySession, evening.Frame.WatchedCar));
        Assert.Equal(new ReplayMoment(evening.Reader.Info.EventKey, 40.5, 6), evening.Reader.Replay);
        Assert.True(evening.Frame.Cars[2].InWorld);
    }

    [Fact]
    public void Sun_shift_lights_and_repairs_arrive()
    {
        var evening = new IRacingEvening
        {
            Also = game =>
            {
                game.Set("SolarAltitude", 0.17);
                game.Set("SolarAzimuth", 4.4);
                game.Set("PlayerCarSLShiftRPM", 6450);
                game.Set("EngineWarnings", 0x181);
                game.Set("PitRepairLeft", 12.5);
                game.Set("FastRepairAvailable", 255);
            },
        };
        evening.Wait(10);
        var (weather, player) = (evening.Frame.Weather, evening.Frame.Player);
        Assert.Equal((0.17f, 4.4f, 6450f, 12.5f), (weather.SunHeight, weather.SunFrom, player.ShiftRpm, player.RepairSeconds));
        Assert.True(player is { RepairNeeded: true, OptionalRepairNeeded: true, Trouble: CarTrouble.WaterHot });
        Assert.Equal(-1, player.FastRepairsLeft);       // 255 = no limit
    }

    [Fact]
    public void A_tyre_that_rumbles_is_on_a_kerb_whatever_is_under_the_middle_of_the_car()
    {
        var evening = new IRacingEvening(game: new FakeIRacing(72, "TireLF_RumblePitch", "TireRF_RumblePitch", "TireLR_RumblePitch", "TireRR_RumblePitch"))
        {
            Also = game =>
            {
                game.Set("PlayerTrackSurfaceMaterial", 1);
                game.Set("TireRF_RumblePitch", 87);
            },
        };
        evening.Wait(10);
        Assert.Equal([GroundKind.Road, GroundKind.Kerb, GroundKind.Road, GroundKind.Road], evening.Frame.Player.Ground);
        // An older car without these variables: only the ground of the car is known.
        var old = new IRacingEvening { Also = game => game.Set("PlayerTrackSurfaceMaterial", 11) };
        old.Wait(10);
        Assert.All(old.Frame.Player.Ground, ground => Assert.Equal(GroundKind.Kerb, ground));
    }

    // ---- the memory ----

    [Fact]
    public void A_row_the_game_is_still_writing_is_left_alone()
    {
        var evening = new IRacingEvening();
        evening.Wait(10);
        var (time, tick) = (evening.Frame.SessionTime, evening.Frame.Tick);
        evening.Simulator.Step(1, evening.Truth);
        evening.Game.Take(evening.Truth);
        evening.Game.Publish(finish: false);
        Assert.Equal(ReadResult.Nothing, evening.Read());
        Assert.Equal((time, tick), (evening.Frame.SessionTime, evening.Frame.Tick));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_that_changes_while_it_is_read_never_gets_through(bool isOld)
    {
        var evening = new IRacingEvening(game: new FakeIRacing { IsOld = isOld });
        evening.Wait(10);
        var (game, stop) = (evening.Game, false);
        // The first and the last thing in a row say the same number. The writer waits a little after each row, much less than the real game does.
        var writer = new Thread(() =>
        {
            for (var number = 1; !Volatile.Read(ref stop); number++)
            {
                game.Set("SessionTime", 100 + (number / 60.0));
                game.Set("CarIdxLapDistPct", number % 1000 / 1000.0, 3);
                game.Set("SolarAzimuth", number % 1000 / 1000.0);
                game.Publish();
                Thread.SpinWait(3000);
            }
        });
        writer.Start();
        var (fresh, until) = (0, Environment.TickCount64 + 5000);
        var frame = new Frame();
        while (fresh < 200 && Environment.TickCount64 < until)
        {
            if (evening.Reader.Read(frame) != ReadResult.Fresh) continue;
            fresh++;
            if (frame.Cars[3].LapFraction != frame.Weather.SunFrom || (int)Math.Round((frame.SessionTime - 100) * 60) % 1000 != (int)Math.Round(frame.Weather.SunFrom * 1000)) break;
        }
        Volatile.Write(ref stop, true);
        writer.Join();
        Assert.Equal(frame.Weather.SunFrom, frame.Cars[3].LapFraction);
        Assert.True(fresh > 0);
    }

    [Fact]
    public void Versions_that_do_not_announce_a_row_are_read_too()
    {
        var evening = new IRacingEvening(game: new FakeIRacing { IsOld = true });
        evening.Wait(5);
        Assert.Equal(ReadResult.Fresh, evening.Step());
        Assert.Equal(evening.Truth.SessionTime, evening.Frame.SessionTime);
    }

    [Fact]
    public void A_frozen_game_gives_nothing_and_goes_on_later()
    {
        var evening = new IRacingEvening().StartAt(100);
        var id = evening.Frame.SessionId;
        for (var i = 0; i < 100; i++) Assert.Equal(ReadResult.Nothing, evening.Read());
        evening.Simulator.RunUntil(109, 0.1, new Frame(), _ => { });
        Assert.Equal(ReadResult.Fresh, evening.Step());
        Assert.Equal(id, evening.Frame.SessionId);
    }

    [Fact]
    public void Another_list_of_variables_is_understood_at_once()
    {
        var evening = new IRacingEvening();
        evening.Wait(10);
        evening.Game.AddVariable("dcAntiRollFront");
        evening.Also = game => game.Set("dcAntiRollFront", 5);
        evening.Wait(130);
        Assert.Equal(5, evening.Frame.Player.Control(InCarControl.AntiRollFront));
        Assert.Equal(evening.Truth.Player.FuelLitres, evening.Frame.Player.FuelLitres);
    }

    [Fact]
    public void Nothing_is_allocated_while_the_race_runs()
    {
        var evening = new IRacingEvening(DemoScript.Busy, new FakeIRacing(128)).StartAt(100);
        Garbage.AssertNone(() =>
        {
            var used = 0L;
            for (var i = 0; i < 100; i++)
            {
                evening.Simulator.Step(1 / 60.0, evening.Truth);
                evening.Game.Take(evening.Truth);
                evening.Game.Publish();
                var result = ReadResult.Nothing;
                used += Garbage.Of(() => result = evening.Reader.Read(evening.Frame));
                Assert.Equal(ReadResult.Fresh, result);
            }
            return used;
        });
    }
}
