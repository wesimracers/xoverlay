using Wsr.Core.Games;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

public sealed class LmuReaderTests
{
    private static FakeGame Game(params FakeCar[] cars)
    {
        var game = new FakeGame(Sim.LeMansUltimate);
        game.Cars.AddRange(cars);
        return game;
    }

    private static FakeCar Me(double distance = 1000, double speed = 50) => new() { Slot = 3, Driver = "Me", Vehicle = "Mine 2026 #7:LM", IsPlayer = true, Control = 0, Distance = distance, Laps = 4, Speed = speed, Fuel = 60, Place = 2 };

    private static FakeCar Rival(int slot = 200, string name = "Rival", double distance = 1100) => new() { Slot = slot, Driver = name, Vehicle = $"{name} Racing 2026 #{slot}:LM", Distance = distance, Laps = 4, Speed = 50, Fuel = 50 };

    // ---- who is who ----

    [Fact]
    public void Who_loses_the_connection_finds_his_laps_again_in_another_slot()
    {
        var (me, rival) = (Me(), Rival(slot: 12));
        var game = Game(rival, me);
        game.Step();
        var (index, entry) = (game.IndexOf("Rival"), game.Reader.Info.Drivers[game.IndexOf("Rival")]!.EntryId);
        game.Cars.Remove(rival);
        for (var i = 0; i < 50; i++) game.Step();
        Assert.False(game.Frame.Cars[index].InWorld);
        rival.Slot = 77;
        game.Cars.Insert(0, new FakeCar { Slot = 12, Driver = "Newcomer", Vehicle = "Somebody 2026 #99:LM" });
        game.Cars.Add(rival);
        game.Step();
        Assert.Equal((index, entry), (game.IndexOf("Rival"), game.Reader.Info.Drivers[index]!.EntryId));
        Assert.True(game.Frame.Cars[index].InWorld);
        Assert.NotEqual(index, game.IndexOf("Newcomer"));
        Assert.NotEqual(entry, game.Reader.Info.Drivers[game.IndexOf("Newcomer")]!.EntryId);
    }

    [Fact]
    public void A_driver_swap_keeps_the_car_and_its_history()
    {
        var car = Rival(name: "First");
        var game = Game(Me(), car);
        game.Step();
        var before = game.Reader.Info;
        car.Driver = "Second";
        game.Step();
        var after = game.Reader.Info;
        Assert.Equal((before.Drivers[1]!.EntryId, "First", "Second"), (after.Drivers[1]!.EntryId, before.Drivers[1]!.Name, after.Drivers[1]!.Name));
        Assert.True(after.Version > before.Version && after.SessionId == before.SessionId);
    }

    [Fact]
    public void A_second_row_of_the_same_car_is_not_counted()
    {
        var game = Game(Me(), Me(), Rival());
        game.Step();
        Assert.Equal((2, 2), (game.Frame.CarCount, game.Reader.Info.Drivers.Count));
        Assert.Equal(game.IndexOf("Me"), game.Frame.PlayerIndex);
    }

    [Fact]
    public void More_drivers_than_places_in_an_evening_never_mix_two_who_are_here()
    {
        var game = Game(Me());
        for (var i = 0; i < 160; i++)
        {
            if (game.Cars.Count > 60) game.Cars.RemoveAt(1);
            game.Cars.Add(Rival(slot: 5 + (i % 90), name: $"Guest {i}"));
            game.Step();
            var here = game.Cars.Select(car => game.IndexOf(car.Driver)).ToArray();
            Assert.Equal((here.Length, true), (here.Distinct().Count(), here.All(index => index >= 0 && game.Frame.Cars[index].InWorld)));
        }
        Assert.Equal(game.IndexOf("Me"), game.Frame.PlayerIndex);
    }

    [Fact]
    public void An_entry_is_taken_apart_into_team_number_and_class()
    {
        var car = Rival();
        (car.Vehicle, car.Class, car.Model, car.Control) = ("Racing Spirit of Léman 2026 #59:ELMS", "LMP2_ELMS", "Aston Martin Vantage AMR LMGT", 1);
        var game = Game(Me(), car, new FakeCar { Slot = 9, Driver = "Jürgen Žukov-Ćosić de la Fuenteé", Vehicle = "BMW GT3 Custom Team #397" });
        game.Step();
        var entry = game.Reader.Info.Drivers[1]!;
        Assert.Equal(("Racing Spirit of Léman", "59", "Aston Martin Vantage AMR LMGT3", 75, true), (entry.TeamName, entry.CarNumber, entry.CarName, entry.ClassSpeed, entry.IsAi));
        // The game has 32 bytes for a name and cuts it in the middle of a letter.
        Assert.Equal(("Jürgen Žukov-Ćosić de la Fue", "BMW GT3 Custom Team", "397"), (game.Reader.Info.Drivers[2]!.Name, game.Reader.Info.Drivers[2]!.TeamName, game.Reader.Info.Drivers[2]!.CarNumber));
        Assert.Equal("1.5.0.2", game.Reader.Info.GameBuild);
    }

    // ---- where a car is ----

    [Fact]
    public void A_car_never_jumps_a_lap_at_the_line()
    {
        var car = Rival(distance: 4900);
        var game = Game(Me(distance: 100, speed: 0), car);
        game.Step();
        // Laguna Seca: the lap counts 1.6 m before the distance starts again.
        (car.Laps, car.Distance) = (5, -0.6);
        game.Step();
        Assert.Equal(5 - (0.6 / 5000), game.Car("Rival").RaceDistance, 0.00001);
        car.Distance = 9;
        game.Step();
        Assert.Equal(5 + (9 / 5000.0), game.Car("Rival").RaceDistance, 0.00001);
        // The other way round: the distance starts again, and the lap is counted one update later.
        car.Distance = 4990;
        game.Step();
        (car.Distance, car.Laps) = (3, 5);
        game.Step();
        Assert.InRange(game.Car("Rival").RaceDistance, 5.998, 6);
        car.Laps = 6;
        game.Step();
        Assert.InRange(game.Car("Rival").RaceDistance, 6, 6.002);
        // Counted, but the distance has not started again yet.
        car.Distance = 4995;
        game.Step();
        car.Laps = 7;
        game.Step();
        Assert.InRange(game.Car("Rival").RaceDistance, 6.998, 7);
    }

    [Fact]
    public void In_the_pit_lane_the_distance_stops_below_the_lap()
    {
        var car = Rival(distance: 4950);
        var game = Game(Me(), car);
        game.Step();
        (car.InPits, car.Distance) = (true, 5124);
        for (var i = 0; i < 20; i++) game.Step();
        Assert.Equal((4, true), (game.Car("Rival").LapsCompleted, game.Car("Rival").LapFraction is > 0.99f and < 1));
    }

    [Fact]
    public void Before_the_line_at_the_green_flag_nobody_has_done_a_lap()
    {
        var (me, leader) = (Me(distance: 3000, speed: 40), Rival(distance: 3100));
        (me.Laps, leader.Laps, me.Grid, leader.Grid) = (0, 0, 2, 1);
        var game = Game(leader, me);
        (game.Phase, game.TimeLeft) = (3, 0);
        game.Step();
        Assert.Equal((SessionPhase.Formation, -1, 0), (game.Frame.Phase, game.Car("Me").LapsCompleted, game.Car("Me").Lap));
        Assert.True(double.IsNaN(game.Frame.TimeRemaining));
        (me.Distance, leader.Distance, me.LapStart, leader.LapStart) = (-60, 20, game.Clock, game.Clock);
        (game.Phase, game.TimeLeft) = (5, 3599.8f);
        game.Step();
        Assert.Equal((SessionPhase.Racing, -1, 0), (game.Frame.Phase, game.Car("Me").LapsCompleted, game.Car("Rival").LapsCompleted));
        Assert.True(game.Car("Rival").RaceDistance > game.Car("Me").RaceDistance);
        Assert.Equal(3600, game.Reader.Info.Sessions[0].TimeLimit);
        Assert.Equal(1, game.Reader.Info.QualifyingClassPosition[game.IndexOf("Rival")]);
    }

    [Fact]
    public void Every_class_can_have_its_own_green_flag()
    {
        var me = Me(distance: -300);
        (me.Laps, me.Phase) = (0, 3);
        var game = Game(me);
        game.Step();
        Assert.Equal(SessionPhase.Formation, game.Frame.Phase);
        me.Phase = 9;
        game.Step();
        Assert.Equal(SessionPhase.Racing, game.Frame.Phase);
    }

    [Fact]
    public void The_players_car_moves_on_between_two_timing_tables_and_never_back()
    {
        var me = Me(distance: 4950, speed: 70);
        var game = Game(me, Rival());
        game.Step();
        var last = game.Frame.PlayerCar.RaceDistance;
        for (var i = 1; i <= 100; i++)
        {
            // The table is a little behind what the speed promises, as in a corner.
            var table = i % 20 == 0;
            if (table)
            {
                var driven = (4 * 5000) + 4950 + (i * 0.01 * 70 * 0.98);
                (me.Laps, me.Distance) = ((short)(driven / 5000), driven % 5000);
            }
            Assert.Equal(ReadResult.Fresh, game.Step(0.01, timing: table));
            ref var car = ref game.Frame.PlayerCar;
            Assert.True(car.RaceDistance >= last);
            Assert.Equal(4.99 + (i * 0.01 * 70 / 5000), car.RaceDistance, 0.0003);
            Assert.Equal(game.Clock, car.SeenAt, 1e-9);
            last = car.RaceDistance;
        }
        Assert.Equal(5, game.Frame.PlayerCar.LapsCompleted);
    }

    [Fact]
    public void A_lost_connection_shows_in_the_age_of_the_car()
    {
        var car = Rival();
        var game = Game(Me(), car);
        game.Step();
        Assert.Equal(game.Clock, game.Car("Rival").SeenAt);
        car.Late = 3;
        game.Step();
        Assert.Equal(game.Clock - 3, game.Car("Rival").SeenAt, 1e-9);
    }

    [Fact]
    public void A_car_in_its_garage_is_not_on_the_track()
    {
        var (me, car) = (Me(), Rival());
        (car.InGarage, car.InPits, car.Speed) = (true, true, 0);
        var game = Game(me, car);
        game.Session = 1;
        game.Step();
        Assert.False(game.Car("Rival").InWorld);
        (me.InGarage, me.InPits, me.Speed, me.Control, game.Driving) = (true, true, 0, 1, false);
        game.Step();
        var player = game.Frame.Player;
        Assert.Equal((true, true, false), (player.InGarage, player.GarageScreenVisible, player.Driving));
        Assert.True(float.IsNaN(player.FuelLitres) && float.IsNaN(player.Speed));
        Assert.False(game.Reader.Info.Drivers[game.IndexOf("Me")]!.IsAi);
    }

    [Fact]
    public void The_pit_limit_is_learned_from_whoever_drives_there()
    {
        var car = Rival();
        var game = Game(Me(), car);
        game.Step();
        Assert.True(float.IsNaN(game.Reader.Info.Track.PitSpeedLimit));
        for (var stop = 0; stop < 2; stop++)
        {
            (car.InPits, car.Speed) = (true, 59.7 / 3.6);
            for (var i = 0; i < 12; i++) game.Step();
            (car.Speed, car.PitState) = (0, 3);
            for (var i = 0; i < 12; i++) game.Step();
            car.PitState = 0;
        }
        Assert.Equal(60 / 3.6f, game.Reader.Info.Track.PitSpeedLimit, 0.001f);
    }

    // ---- numbers that lie ----

    [Fact]
    public void Where_the_game_writes_nothing_nothing_is_known()
    {
        var (me, car) = (Me(), Rival());
        (me.Inner, me.Skin, me.Pressure, me.BrakeTemp, me.Tread) = (new double[4], [-1, -1, -1, -1], new double[4], new double[4], new double[4]);
        (me.Water, me.Oil, me.FrontTyre, me.RearTyre) = (0, 0, "", "");
        (car.Fuel, car.FuelShare) = (0, 128);
        var game = Game(me, car);
        for (var i = 0; i < 20; i++) game.Step();
        var player = game.Frame.Player;
        Assert.All((float[])[player.CarcassTemp[0], player.TyrePressure[1], player.BrakeTemp[2], player.TyreWear[5], player.WaterTemp, player.OilTemp, player.BatteryFraction, player.EnergyFraction, player.DeltaToBest,
            player.Control(InCarControl.BrakeBias), player.Control(InCarControl.TractionControl), game.Frame.Weather.WindSpeed, game.Car("Rival").EnergyFraction, game.Car("Rival").FuelFraction, game.Car("Rival").LastLap], value => Assert.True(float.IsNaN(value)));
        Assert.Equal(TyreMark.Unknown, game.Frame.PlayerCar.Tyre);
        Assert.False(game.Frame.Known.HasFlag(KnownFacts.PitRequest));
    }

    [Fact]
    public void Energy_that_was_there_once_may_be_empty_later()
    {
        var car = Rival();
        car.Energy = 0.4f;
        var game = Game(Me(), car);
        game.Step();
        Assert.Equal(0.4f, game.Car("Rival").EnergyFraction);
        car.Energy = 0;
        game.Step();
        Assert.Equal(0, game.Car("Rival").EnergyFraction);
    }

    [Fact]
    public void Kelvin_tread_left_and_added_sectors_are_turned_into_ours()
    {
        var me = Me();
        (me.BrakeTemp[0], me.Inner[0], me.Skin[0], me.Tread[0]) = (773.15, 363.15, 353.15, 0.8);
        (me.Sector, me.Sector1, me.Sector2, me.LastSector1, me.LastSector2) = (0, 30, 70.5, 31, 71);
        me.Dials = [6, 11, 7, 11, 5, 11, 9, 9, 1, 1, 0, 0, 3, 7, 1, 7];
        var game = Game(me);
        game.Step();
        var player = game.Frame.Player;
        Assert.Equal((500, 90, 80, 0.8f), (player.BrakeTemp[0], player.CarcassTemp[0], player.SurfaceTemp[0], player.TyreWear[0]));
        var car = game.Frame.PlayerCar;
        Assert.Equal((2, new Splits(30, 40.5f), new Splits(31, 40)), (car.Sector, car.RunningSectors, car.LastSectors));
        Assert.Equal((52f, 6f, 11f, 5f, 7f), (player.Control(InCarControl.BrakeBias), player.Control(InCarControl.TractionControl), player.ControlMax[(int)InCarControl.TractionControl], player.Control(InCarControl.TractionControl2), player.Control(InCarControl.TractionControl3)));
        Assert.True(float.IsNaN(player.Control(InCarControl.BrakeBiasMigration)));
    }

    [Fact]
    public void One_reading_with_an_empty_tank_is_a_slip_of_the_game()
    {
        var me = Me();
        var game = Game(me);
        game.Step();
        me.Fuel = 0;
        game.Step(0.02, timing: false);
        Assert.Equal(60, game.Frame.Player.FuelLitres);
        me.Fuel = 59.9;
        game.Step(0.02, timing: false);
        Assert.Equal(59.9f, game.Frame.Player.FuelLitres);
        me.Fuel = 0;
        for (var i = 0; i < 40; i++) game.Step(0.02, timing: false);
        Assert.Equal(0, game.Frame.Player.FuelLitres);
    }

    [Fact]
    public void Fuel_of_others_counts_only_when_it_moves()
    {
        var car = Rival();
        (car.Fuel, car.FuelShare) = (0, 255);
        var game = Game(Me(), car);
        for (var i = 0; i < 100; i++) game.Step();
        Assert.True(float.IsNaN(game.Car("Rival").FuelFraction));
        car.FuelShare = 250;
        game.Step();
        Assert.Equal(250 / 255f, game.Car("Rival").FuelFraction);
    }

    [Theory]
    [InlineData(new byte[] { 1, 1, 1, 1 }, 'M')]
    [InlineData(new byte[] { 1, 2, 1, 1 }, 'M')]
    [InlineData(new byte[] { 1, 1, 2, 2 }, 'H')]
    [InlineData(new byte[] { 1, 2, 1, 2 }, 'M')]
    [InlineData(new byte[] { 3, 3, 3, 3 }, 'W')]
    [InlineData(new byte[] { 0, 0, 0, 2 }, 'S')]
    public void A_car_on_two_compounds_gets_the_letter_of_most_wheels(byte[] wheels, char mark)
    {
        var car = Rival();
        car.Compounds = wheels;
        var game = Game(Me(), car);
        game.Step();
        Assert.Equal(mark, game.Car("Rival").Tyre);
    }

    [Theory]
    [InlineData(new byte[] { 11, 11, 11 }, 1, false)]
    [InlineData(new byte[] { 3, 3, 3 }, 1, false)]
    [InlineData(new byte[] { 1, 11, 11 }, 1, true)]
    [InlineData(new byte[] { 11, 1, 11 }, 1, true)]
    [InlineData(new byte[] { 11, 11, 1 }, 1, false)]
    [InlineData(new byte[] { 1, 11, 11 }, 0, true)]
    public void Only_a_flag_here_or_in_the_next_sector_is_a_yellow(byte[] flags, sbyte sector, bool yellow)
    {
        var me = Me();
        me.Sector = sector;
        var game = Game(me);
        game.Flags = flags;
        game.Step();
        Assert.Equal(yellow ? TrackFlags.Yellow : TrackFlags.Green, game.Frame.Flags);
    }

    [Fact]
    public void Damage_flags_and_blue_flags_come_through()
    {
        var me = Me();
        (me.Dents[3], me.PartLost, me.Overheating, me.Flat[2], me.Flag, me.LapInvalid, me.Steps, me.PitState) = (2, true, true, true, 6, true, 5, 1);
        me.Surfaces = [2, 4, 2, 0];
        var game = Game(me);
        game.Step();
        Assert.Equal(CarTrouble.BodyDamage | CarTrouble.HeavyBodyDamage | CarTrouble.PartLost | CarTrouble.WaterHot | CarTrouble.FlatLeftRear, game.Frame.Player.Trouble);
        Assert.Equal((TrackFlags.Blue, TrackSpot.OffTrack, 1.25f), (game.Frame.Flags, game.Frame.PlayerCar.Spot, game.Frame.PlayerCar.TrackLimitPoints));
        Assert.Equal(CarFlags.LapInvalid | CarFlags.PitRequested, game.Frame.PlayerCar.Flags);
        Assert.Equal(3, game.Reader.Info.Rules.TrackLimitAt);
    }

    [Fact]
    public void What_only_LMU_says_about_our_car_comes_through()
    {
        var me = Me();
        (me.LimiterOn, me.Battery, me.DeltaBest, me.BestLap, me.Penalties, me.Abs, me.Energy, me.InLane) = (true, 0.6, -0.31, 105.5, 1, true, 0.75f, true);
        var game = Game(me);
        game.FixedSetup = true;
        game.Step();
        var player = game.Frame.Player;
        Assert.Equal((true, 0.6f, -0.31f, 0.75f), (player.PitLimiter, player.BatteryFraction, player.DeltaToBest, player.EnergyFraction));
        Assert.Equal((true, true, TrackSpot.PitLane, CarFlags.Black), (player.AbsActive, game.Frame.PlayerCar.OnPitRoad, game.Frame.PlayerCar.Spot, game.Frame.PlayerCar.Flags));
        Assert.Equal((true, 120f, 8000f, 6), (game.Reader.Info.Rules.FixedSetup, game.Reader.Info.PlayerCar.TankLitres, game.Reader.Info.PlayerCar.RedlineRpm, game.Reader.Info.PlayerCar.ForwardGears));
        // ABS flickers while it works; an empty battery is a number once there was a full one.
        (me.Abs, me.TractionControl, me.Battery) = (false, true, 0);
        game.Step(0.02, timing: false);
        Assert.Equal((true, true, 0f), (player.AbsActive, player.TractionControlActive, player.BatteryFraction));
        for (var i = 0; i < 4; i++) game.Step(0.02, timing: false);
        Assert.False(player.AbsActive);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.05, 3)]
    [InlineData(0.125, 4)]
    [InlineData(0.4, 5)]
    [InlineData(0.6, 6)]
    [InlineData(1, 7)]
    public void The_games_steps_of_a_wet_track_find_theirs_among_ours(double wetness, byte step)
    {
        var game = Game(Me());
        (game.Wetness, game.Rain) = (wetness, 0.15);
        game.Step();
        Assert.Equal((step, 0.15f, 0.5f), (game.Frame.Weather.Wetness, game.Frame.Weather.Rain, game.Frame.Weather.Rubber));
    }

    [Fact]
    public void Forces_and_angles_have_our_signs()
    {
        // Heading east in a left turn on the brakes, wheel half to the left.
        var me = Me();
        (me.Heading, me.YawRate, me.PushLeft, me.PushForward, me.SideSpeed, me.Steering, me.Brake, me.Throttle, me.Clutch) = (Math.PI / 2, 0.5, 12, -9, 0.8, -0.5, 0.7, 0.1, 0.2);
        me.BrakePressure = [0.5, 0.25, 0.4, 0.4];
        me.WheelRange = 480;
        var game = Game(me);
        game.Step();
        var player = game.Frame.Player;
        float[] expected = [MathF.PI / 2, 0.5f, 12, -9, 9.81f, 0.8f, 50, float.DegreesToRadians(120), float.DegreesToRadians(240), 0.7f, 0.1f, 0.2f, 1, 0.5f];
        float[] seen = [player.Heading, player.YawRate, player.LatAccel, player.LongAccel, player.VertAccel, player.SideSpeed, player.ForwardSpeed, player.Steering, player.SteeringLock, player.Brake, player.Throttle, player.ClutchPedal, player.BrakePressure[0], player.BrakePressure[1]];
        for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], seen[i], 0.0001f);
    }

    // ---- who is beside us ----

    [Theory]
    [InlineData(0, -2.3, 0, SideBySide.Left)]
    [InlineData(0, 2.3, 0, SideBySide.Right)]
    [InlineData(4.6, 2.3, 0, SideBySide.Right)]
    [InlineData(5.2, 2.3, 0, SideBySide.Clear)]
    [InlineData(-4.6, -3.5, 0, SideBySide.Left)]
    [InlineData(0, -5.8, 0, SideBySide.Clear)]
    [InlineData(0, 3.5, 1.5, SideBySide.Clear)]
    public void A_car_beside_us_is_seen_from_bumper_to_bumper(double ahead, double right, double turned, SideBySide expected)
    {
        // Heading 0.6 to the right of north; both cars are 4.75 m long and 2.05 m wide.
        const double heading = 0.6;
        var (me, car) = (Me(), Rival());
        (me.Heading, me.X, me.Z, me.Speed) = (heading, 500, -300, 60);
        (car.Heading, car.Speed) = (heading + turned, 60);
        car.X = me.X + (ahead * Math.Sin(heading)) + (right * Math.Cos(heading));
        car.Z = me.Z + (ahead * Math.Cos(heading)) - (right * Math.Sin(heading));
        // Its instruments are 12 ms older than ours: 0.7 m on the road.
        car.Late = 0.012;
        var game = Game(me, car, Rival(slot: 40, name: "Far"));
        game.Cars[2].X = 5000;
        game.Step();
        Assert.Equal(expected, game.Frame.Player.Beside);
    }

    [Theory]
    [InlineData(new[] { -2.3, 2.4 }, SideBySide.Both)]
    [InlineData(new[] { -2.3, -4.8 }, SideBySide.TwoLeft)]
    [InlineData(new[] { 2.3, 4.8 }, SideBySide.TwoRight)]
    public void Two_cars_beside_us_are_told_apart(double[] right, SideBySide expected)
    {
        var game = Game(Me());
        foreach (var place in right) game.Cars.Add(Rival(slot: 100 + game.Cars.Count, name: $"Rival {game.Cars.Count}"));
        for (var i = 0; i < right.Length; i++) game.Cars[i + 1].X = right[i];
        game.Step();
        Assert.Equal(expected, game.Frame.Player.Beside);
        game.Cars[0].Speed = 5;
        game.Step();
        Assert.Equal(SideBySide.Unknown, game.Frame.Player.Beside);
    }

    [Fact]
    public void A_car_that_falls_back_stays_beside_us_until_there_is_a_gap()
    {
        var game = Game(Me(), Rival());
        game.Cars[1].X = 2.4;
        game.Step();
        (float Gap, SideBySide Seen)[] steps = [(-0.1f, SideBySide.Right), (0.3f, SideBySide.Right), (0.6f, SideBySide.Clear), (0.3f, SideBySide.Clear), (-0.1f, SideBySide.Right)];
        foreach (var (gap, seen) in steps)
        {
            game.Cars[1].Z = -4.75 - gap;
            game.Step(0.02, timing: false);
            Assert.Equal(seen, game.Frame.Player.Beside);
        }
    }

    // ---- sessions ----

    [Fact]
    public void Only_a_real_change_is_a_new_session()
    {
        var me = Me();
        var game = Game(me, Rival());
        game.Step();
        var first = game.Frame.SessionId;
        Assert.NotEqual(0, first);
        // The game crashes in the race, starts again, and shows the race before it knows our car.
        game.Reader.Close();
        (game.Clock, game.Now, me.IsPlayer) = (game.Clock + 180, game.Now + 180, false);
        game.Step();
        Assert.Equal((first, -1), (game.Frame.SessionId, game.Frame.PlayerIndex));
        me.IsPlayer = true;
        game.Step();
        Assert.Equal((first, first), (game.Frame.SessionId, game.Reader.Info.SessionId));
        // A small step back is a hiccup.
        game.Step(-3);
        Assert.Equal(first, game.Frame.SessionId);
        foreach (Action change in (Action[])[() => game.Clock -= 30, () => game.Session = 11, () => game.Track = "Fuji Speedway", () => game.Server = "Another server", () => me.Model = "Porsche 963"])
        {
            change();
            game.Step();
            Assert.NotEqual(first, game.Frame.SessionId);
            Assert.Equal(game.Frame.SessionId, game.Reader.Info.SessionId);
            first = game.Frame.SessionId;
        }
        Assert.Equal(("lmu-fuji-speedway", "Porsche 963", SessionKind.Race), (game.Reader.Info.Track.Key, game.Reader.Info.PlayerCar.Path, game.Reader.Info.Sessions[0].Kind));
    }

    [Fact]
    public void A_paused_game_says_nothing_and_in_the_menus_there_is_no_game()
    {
        var game = Game(Me());
        game.Step();
        var clock = game.Frame.SessionTime;
        for (var i = 0; i < 5; i++) Assert.Equal(ReadResult.Nothing, game.Step(0));
        Assert.Equal(clock, game.Frame.SessionTime);        // the last reading stays as it was
        var session = game.Frame.SessionId;
        game.Track = "";
        for (var i = 0; i < 3; i++) Assert.Equal(ReadResult.NoGame, game.Step());
        (game.Track, game.Clock) = ("Circuit de la Sarthe", clock + 20);
        Assert.Equal((ReadResult.Fresh, session, null), (game.Step(), game.Frame.SessionId, game.Reader.Problem));
    }

    [Fact]
    public void In_front_of_the_garage_screens_the_setup_can_be_seen_even_before_our_car_is_known()
    {
        var me = Me();
        var game = Game(me, Rival());
        game.Step();
        Assert.False(game.Frame.Player.GarageScreenVisible);
        (game.Driving, me.IsPlayer) = (false, false);
        game.Step();
        Assert.Equal((-1, true), (game.Frame.PlayerIndex, game.Frame.Player.GarageScreenVisible));
        (me.IsPlayer, me.Control) = (true, 3);
        game.Step();
        Assert.Equal((true, false), (game.Frame.Player.InReplay, game.Frame.Player.GarageScreenVisible));
    }

    [Fact]
    public void Instruments_left_over_from_another_session_are_not_ours()
    {
        var me = Me();
        me.Late = 400;
        var game = Game(me);
        Assert.Equal(ReadResult.Fresh, game.Step());
        Assert.True(float.IsNaN(game.Frame.Player.FuelLitres) && float.IsNaN(game.Frame.Player.Throttle));
        Assert.Equal((game.Clock, true), (game.Frame.SessionTime, game.Frame.PlayerCar.InWorld));
    }

    // ---- the memory ----

    [Fact]
    public void While_somebody_holds_the_lock_we_wait_for_the_next_look()
    {
        var game = Game(Me());
        game.Step();
        game.Locked = true;
        Assert.Equal(ReadResult.Nothing, game.Step());
        game.Locked = false;
        Assert.Equal(ReadResult.Fresh, game.Reader.Read(game.Frame));
        Assert.Equal(game.Clock, game.Frame.SessionTime);
        // A program that died with the lock in its hand must not blind us for ever.
        game.Locked = true;
        var seen = 0;
        for (var i = 0; i < 20; i++)
            if (game.Step() == ReadResult.Fresh) seen++;
        Assert.InRange(seen, 13, 15);
    }

    [Fact]
    public void Without_data_the_driver_reads_what_to_do()
    {
        var game = Game(Me());
        game.Running = false;
        for (var i = 0; i < 50; i++) Assert.Equal(ReadResult.Nothing, game.Step(1));
        Assert.Null(game.Reader.Problem);           // it may still be starting
        for (var i = 0; i < 20; i++) game.Step(1);
        Assert.Contains("Enable Plugins", game.Reader.Problem);
        game.Running = true;
        game.Step(1);
        Assert.Equal((ReadResult.Fresh, null), (game.Step(1), game.Reader.Problem));
        // Another layout after an update of the game: no wrong numbers, but a reason.
        game.Length = -7e300;
        for (var i = 0; i < 12; i++) Assert.Equal(ReadResult.Nothing, game.Step());
        Assert.Contains("update", game.Reader.Problem);
    }

    [Fact]
    public void An_ordinary_reading_leaves_no_garbage()
    {
        var game = Game(Me(speed: 30));
        for (var i = 0; i < 103; i++) game.Cars.Add(Rival(slot: 10 + i, name: $"Rival {i}", distance: 1000 + i));
        for (var i = 0; i < 60; i++) game.Step(0.02, timing: i % 10 == 0);
        Assert.Equal(104, game.Frame.CarCount);
        // While other tests run, .NET sometimes enlarges a table of its own on this thread. Garbage of the reader comes in every round.
        Assert.Contains(0, Enumerable.Range(0, 3).Select(_ => GarbageOf(30)).ToArray());

        long GarbageOf(int readings)
        {
            var garbage = 0L;
            for (var i = 0; i < readings; i++)
            {
                game.Clock += 0.02;
                game.Now += 0.02;
                if (i % 10 == 0) game.WriteTiming();
                game.WriteInstruments();
                var before = GC.GetAllocatedBytesForCurrentThread();
                game.Reader.Read(game.Frame);
                garbage += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            return garbage;
        }
    }
}
