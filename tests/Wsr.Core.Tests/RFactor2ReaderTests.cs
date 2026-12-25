using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

/// <summary>What Le Mans Ultimate and rFactor 2 have in common, and rFactor 2 itself.</summary>
public sealed class RFactor2ReaderTests
{
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void A_whole_race_comes_through_the_games_memory_unchanged(Sim sim)
    {
        var game = new FakeGame(sim);
        var race = new RaceSimulator(DemoScript.Dry with { Sim = sim, RaceSeconds = 420, FuelAtStart = 0.12f });
        var truth = new Frame();
        var (index, laps, stops, crew) = (new int[race.CarCount], 0, 0, false);
        while (race.Time < 600)
        {
            // Every other timing table is enough here, and a little more: then the simulator shows every car anew each time.
            race.Step(0.41, truth);
            game.Show(race, truth);
            game.Now += 0.41;
            game.WriteTiming();
            game.WriteInstruments();
            Assert.Equal(ReadResult.Fresh, game.Reader.Read(game.Frame));
            if (index[^1] == 0) index = [.. game.Cars.Select(car => game.IndexOf(car.Driver))];
            if (race.Phase == SessionPhase.Formation) continue;
            for (var i = 0; i < race.CarCount; i++)
            {
                ref readonly var seen = ref game.Frame.Cars[index[i]];
                if (Difference(truth.Cars[i], seen, i == truth.PlayerIndex) is { } text) Assert.Fail($"car {i} at {race.Time:F2}: {text}");
                Assert.True(sim == Sim.LeMansUltimate ? MathF.Abs(truth.Cars[i].EnergyFraction - seen.EnergyFraction) < 0.001f : float.IsNaN(seen.EnergyFraction));
                (laps, stops) = (Math.Max(laps, seen.LapsCompleted), Math.Max(stops, seen.PitStops));
            }
            Assert.Equal((race.Phase, truth.CarCount, index[truth.PlayerIndex]), (game.Frame.Phase, game.Frame.CarCount, game.Frame.PlayerIndex));
            Assert.Equal((truth.Cars[truth.PlayerIndex].Spot == TrackSpot.PitStall, truth.Player.PitServiceActive), (game.Frame.Player.InPitStall, game.Frame.Player.PitServiceActive));
            crew |= game.Frame.Player.PitServiceActive;
            if (laps > 1) Assert.Equal(truth.Player.CurrentLapTime, game.Frame.Player.CurrentLapTime, 0.001f);
        }
        Assert.Equal((true, true, true, SessionPhase.Checkered), (laps >= 4, stops > 0, crew, game.Frame.Phase));
        Assert.Equal(race.Info.Sessions[0].TimeLimit, game.Reader.Info.Sessions[0].TimeLimit);
    }

    /// <summary>Null when both say the same.</summary>
    private static string? Difference(in CarSample truth, in CarSample seen, bool isPlayer)
    {
        if (Math.Abs(truth.RaceDistance - seen.RaceDistance) > (isPlayer ? 0.0001 : 1e-6)) return $"distance {truth.RaceDistance} {seen.RaceDistance}";
        if (truth.Position != seen.Position || truth.ClassPosition != seen.ClassPosition) return $"place {truth.Position} {seen.Position}, in class {truth.ClassPosition} {seen.ClassPosition}";
        if (truth.PitStops != seen.PitStops || truth.OnPitRoad != seen.OnPitRoad || (truth.Spot == TrackSpot.PitStall) != (seen.Spot == TrackSpot.PitStall)) return $"pits {truth.Spot} {seen.Spot}";
        if (truth.Sector != seen.Sector || truth.Tyre != seen.Tyre || truth.Outcome != seen.Outcome) return $"sector {truth.Sector} {seen.Sector}, tyre {truth.Tyre} {seen.Tyre}, {truth.Outcome} {seen.Outcome}";
        if (!truth.LastLap.Equals(seen.LastLap) || !truth.BestLap.Equals(seen.BestLap) || MathF.Abs(truth.Speed - seen.Speed) > 0.001f) return $"laps {truth.LastLap} {seen.LastLap}, {truth.BestLap} {seen.BestLap}, speed {truth.Speed} {seen.Speed}";
        return Same(truth.RunningSectors, seen.RunningSectors) && Same(truth.LastSectors, seen.LastSectors) && Same(truth.BestLapSectors, seen.BestLapSectors) ? null : $"sectors {truth.RunningSectors} {seen.RunningSectors}, {truth.LastSectors} {seen.LastSectors}";

        static bool Same(Splits one, Splits two) => one.One.Equals(two.One) && (one.Two.Equals(two.Two) || MathF.Abs(one.Two - two.Two) < 0.0001f);
    }

    private static FakeGame Game(params FakeCar[] cars)
    {
        var game = new FakeGame(Sim.RFactor2) { Track = "Mills Metropark" };
        game.Cars.AddRange(cars);
        return game;
    }

    private static FakeCar Me() => new() { Slot = 1, Driver = "Me", Vehicle = "Corvette C8.R #63", Class = "GTE", IsPlayer = true, Control = 0, Distance = 1000, Laps = 2, Speed = 50, Fuel = 40 };

    [Fact]
    public void A_table_the_plugin_is_writing_is_not_used()
    {
        var game = Game(Me());
        game.Step();
        game.Clock += 0.2;
        game.WriteTiming();
        game.Writing = true;
        Assert.Equal(ReadResult.Nothing, game.Reader.Read(game.Frame));
        game.Writing = false;
        Assert.Equal(ReadResult.Fresh, game.Reader.Read(game.Frame));
        Assert.Equal(game.Clock, game.Frame.SessionTime, 0.21);
    }

    [Fact]
    public void Without_the_plugin_the_driver_reads_what_is_missing()
    {
        var game = Game(Me());
        game.Running = false;
        for (var i = 0; i < 70; i++) game.Step(1);
        Assert.Contains("rFactor2SharedMemoryMapPlugin64.dll", game.Reader.Problem);
    }

    [Fact]
    public void A_safety_car_is_a_caution_but_not_before_a_rolling_start()
    {
        var game = Game(Me());
        (game.SafetyCar, game.Phase) = (true, 3);
        game.Step();
        Assert.Equal((TrackFlags.None, true), (game.Frame.Flags, game.Reader.Info.Rules.FullCourseCautions));
        game.Phase = 5;
        game.Step();
        Assert.Equal(TrackFlags.Caution, game.Frame.Flags);
        (game.SafetyCar, game.Yellow) = (false, 2);
        game.Step();
        Assert.Equal((TrackFlags.Caution, false), (game.Frame.Flags, game.Frame.PitsOpen));
    }

    [Fact]
    public void Classes_are_ranked_by_their_best_laps_once_all_have_one()
    {
        var (me, fast) = (Me(), new FakeCar { Slot = 2, Driver = "Fast", Vehicle = "Oreca #9", Class = "LMP2" });
        me.BestLap = 95;
        var game = Game(me, fast);
        game.Step();
        Assert.All(game.Reader.Info.Drivers, driver => Assert.Equal(0, driver!.ClassSpeed));
        fast.BestLap = 88;
        game.Step();
        Assert.True(game.Reader.Info.Drivers[game.IndexOf("Fast")]!.ClassSpeed > game.Reader.Info.Drivers[game.IndexOf("Me")]!.ClassSpeed);
        Assert.Equal(("Corvette C8.R", "63"), (game.Reader.Info.PlayerCar.Path, game.Reader.Info.Drivers[game.IndexOf("Me")]!.CarNumber));
    }

    [Fact]
    public void A_knock_is_reported_once_and_with_the_car_that_gave_it()
    {
        var (me, other) = (Me(), new FakeCar { Slot = 2, Driver = "Other", Vehicle = "Oreca #9", Class = "GTE", Speed = 50, X = 2.4 });
        (me.ImpactAt, me.Impact) = (12, 900);           // an old one from before we looked
        var game = Game(me, other);
        game.Step();
        Assert.Equal(0, game.Frame.ReportCount);
        (me.ImpactAt, me.Impact) = (game.Clock, 450);
        game.Step(0.02, timing: false);
        Assert.Equal(new GameReport(GameReportKind.Contact, game.IndexOf("Me"), game.IndexOf("Other"), 450), Assert.Single(game.Frame.Reports[..game.Frame.ReportCount]));
        game.Step(0.02, timing: false);
        Assert.Equal(0, game.Frame.ReportCount);
        other.X = 40;
        game.Step();
        (me.ImpactAt, me.Impact) = (game.Clock, 3000);
        game.Step();
        Assert.Equal(-1, Assert.Single(game.Frame.Reports[..game.Frame.ReportCount]).Other);
    }

    [Theory]
    [InlineData("Soft", 'S')]
    [InlineData("Medium Slick", 'M')]
    [InlineData("HARD", 'H')]
    [InlineData("Rain", 'W')]
    [InlineData("Intermediate", 'W')]
    [InlineData("P255", 'D')]
    [InlineData("", '\0')]
    public void Tyres_are_known_by_the_name_the_mod_gave_them(string name, char mark)
    {
        var me = Me();
        (me.FrontTyre, me.RearTyre) = (name, name);
        var game = Game(me);
        game.Step();
        Assert.Equal(mark, game.Frame.PlayerCar.Tyre);
    }

    [Fact]
    public void Brakes_that_were_seen_below_250_are_in_Celsius()
    {
        var me = Me();
        me.BrakeTemp = [600, 600, 600, 600];
        var game = Game(me);
        game.Step();
        Assert.Equal(326.85f, game.Frame.Player.BrakeTemp[0], 0.01f);
        me.BrakeTemp = [240, 600, 600, 600];
        game.Step();
        Assert.Equal((240, 600), (game.Frame.Player.BrakeTemp[0], game.Frame.Player.BrakeTemp[1]));
        Assert.False(game.Frame.Known.HasFlag(KnownFacts.Abs));
    }
}
