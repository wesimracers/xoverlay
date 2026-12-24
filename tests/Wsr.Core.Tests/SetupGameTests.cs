using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>Whole test evenings, from the memory of the game to the verdict, with the real readers.</summary>
public sealed class SetupGameTests
{
    [Fact]
    public void An_evening_in_iRacing_ends_with_the_right_answer()
    {
        using var game = new IRacingGarage();
        var (fixedOne, mine) = (Gt3("Fixed 26S4", 2) with { Origin = SetupOrigin.Series }, Gt3("race_v3", 1, ("Chassis/Rear/RearWingAngle", "6 degrees"), ("Chassis/Rear/ArbBlades", "5"), ("Chassis/FrontBrakes/ArbBlades", "2"), ("Chassis/GearsDifferential/DiffPreload", "80 Nm")));
        var evening = Drive(fixedOne, mine, Sim.IRacing, game.Pass);
        Check(evening, "Fixed 26S4", "race_v3");
        Assert.Equal([SetupOrigin.Series, SetupOrigin.Unknown], evening.View.Setups.Select(entry => entry.Origin));
    }

    [Fact]
    public void An_evening_in_LMU_ends_with_the_right_answer()
    {
        using var game = new LmuGarage();
        // He has saved the first one. On the second he has only turned the wing.
        var (saved, turned) = (Lmu("race_v3"), Lmu("", 2, ("REARWING/RW", "7.9 deg", 19)));
        game.Save("Demo Park/race_v3.svm", saved);
        Check(Drive(saved, turned, Sim.LeMansUltimate, game.Pass), "race_v3", "race_v3, rear wing 7.9 deg");
    }

    /// <summary>Until the game writes it anew, LMU's file holds the setup of the session before. In a fixed session that must not open a bought one.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]     // seconds after the car has left the garage: the app has already read the old one
    public void In_LMU_the_setup_of_a_series_is_the_one_that_was_written_in_that_session(double writesAfter)
    {
        using var game = new LmuGarage();
        var (shop, series) = (Lmu("shop"), Lmu("", 2, ("REARWING/RW", "7.9 deg", 19), ("SUSPENSION/FrontAntiSway", "P5", 5), ("DRIVELINE/DiffPreload", "80 Nm", 16)));
        game.Save("Demo Park/shop.svm", shop);
        var evening = new SetupEvening(shop, sim: Sim.LeMansUltimate, through: game.Pass);
        evening.Drive(2);
        Assert.Equal(("shop", SetupOrigin.Unknown), Assert.Single(evening.View.Setups) is var before ? (before.Title, before.Origin) : default);

        game.WasHoursAgo();
        game.WritesAfter = writesAfter;
        evening.NewSession(evening.Stage.Info with { Setup = series, Rules = evening.Stage.Info.Rules with { FixedSetup = true } });
        Assert.True(evening.View.IsFixed);
        Assert.Equal(("shop", true), Assert.Single(evening.View.Setups) is var still ? (still.Title, still.Restricted) : default);
        evening.Drive(2);
        evening.Drive(2);
        Assert.Equal([SetupOrigin.Series, SetupOrigin.Unknown], evening.View.Setups.Select(entry => entry.Origin));
        Assert.Equal(["Setup without a name", "shop"], evening.View.Setups.Select(entry => entry.Title));
    }

    [Fact]
    public void LMU_does_not_say_which_file_is_on_the_car_but_its_content_does()
    {
        using var game = new LmuGarage();
        var (saved, turned) = (Lmu(), Lmu(changes: ("REARWING/RW", "7.9 deg", 19)));
        Assert.Equal("", game.NameOf(saved));                                // no folder yet
        game.Save("Demo Park/race_v3.svm", saved, day: 1);
        game.Save("Demo Park/of another car.svm", saved, day: 9, car: "McLaren_720S_LMGT3_Evo");
        game.Save("Demo Park/something else.svm", Lmu(changes: [("REARWING/RW", "9.1 deg", 22), ("SUSPENSION/FrontAntiSway", "P5", 5), ("SUSPENSION/RearAntiSway", "P4", 4), ("CONTROLS/RearBrake", "53:47", 12)]), day: 2);
        Assert.Equal("race_v3", game.NameOf(saved));
        Assert.Equal("race_v3", game.NameOf(turned));                        // nearly the same: he has turned the wing since
        game.Save("Demo Park/race_v4.svm", turned, day: 3);
        Assert.Equal(("race_v3", "race_v4"), (game.NameOf(saved), game.NameOf(turned)));
        game.Save("Another Track/copy.svm", saved, day: 4);
        Assert.Equal("copy", game.NameOf(saved));                            // twice the same: the one he saved last
        // The setup of a series is like his own in most things, and still another one.
        Assert.Equal("", game.NameOf(Lmu(changes: [("REARWING/RW", "4.3 deg", 12), ("SUSPENSION/RearAntiSway", "P4", 4), ("DRIVELINE/DiffPreload", "80 Nm", 16)])));
    }

    /// <summary>With the first setup the car is slow in the fourth bend. The track, its corners and how they were driven come from the real modules.</summary>
    [Fact]
    public void A_setup_that_helps_in_one_corner_is_found_there()
    {
        // With a small tank the car comes in after some laps, and leaves with the other setup.
        var script = TrackEvening.Alone(DemoScript.Gt3 with { Tank = 16 }) with { Noise = 0.002f, RaceSeconds = 3000 };
        var (without, bend) = (new RaceSimulator(script), new Plant(PlantKind.SlowPlace, 0, 0, 0, Place: 0.32f, Length: 0.04f, Strength: 0.1f));
        without.RunUntil(3000, 0.25, new Frame(), _ => { });
        double[] leaves = [0, .. without.PitVisits(0).Select(stop => stop.Out)];
        var slow = leaves.Zip(leaves.Skip(1)).Where((_, stint) => stint % 2 == 0).Select(stint => bend with { From = (float)stint.First, Until = (float)stint.Second });
        var evening = new TrackEvening(script with { Plants = [.. slow] });
        var (lab, setups) = (new SetupLab(new MemoryKnowledge(), new StageCars(), RunAtOnce.Instance), new[] { Gt3("first"), Gt3("second", 2, ("Chassis/Rear/ArbBlades", "5")) });
        evening.Info = evening.Info with { Sessions = [evening.Info.Sessions[0] with { Kind = SessionKind.Testing }], Setup = setups[0] };
        // While the car stands he sits in the garage.
        evening.Edit = frame => frame.Player.Driving &= frame.PlayerCar.Spot != TrackSpot.PitStall;
        while (evening.Truth.Time < 3000 && (evening.Truth.Stops(0) < 4 || evening.Race.Frame.Player.Driving)) evening.Run(evening.Truth.Time + 1, _ =>
        {
            var setup = setups[evening.Truth.Stops(0) % 2];
            if (evening.Info.Setup != setup) evening.Info = evening.Info with { Setup = setup, Version = evening.Info.Version + 1 };
            lab.Follow(evening.Race);
        });

        var (view, truth) = (lab.View, without.PerLap(0, bend).Seconds);
        var time = Assert.Single(view.Results).Time;
        Assert.True(time.Verdict is Verdict.LikelyBetter or Verdict.ProvenBetter, time.ToString());
        Assert.InRange(truth, time.Low, time.High);
        Assert.Equal(evening.Race.Track.Corners.Count, time.Corners.Count);
        Assert.All(time.Corners, corner => Assert.Equal(corner.Corner == 4 ? truth : 0, corner.Gain, 0.05f));
        Assert.Contains("Mostly here: Turn 4 (0.", new SetupWindow(lab).Click("Results").Click("second", right: -42).Sentences, StringComparison.Ordinal);     // the arrow before the name
    }

    /// <summary>Over to the second setup and back, twice. It is 0.6 s faster.</summary>
    private static SetupEvening Drive(SetupSheet first, SetupSheet second, Sim sim, Func<LapsStage, RaceState> through)
    {
        var evening = new SetupEvening(first, sim: sim, through: through);
        for (var i = 0; i < 5; i++)
        {
            evening.Load(i % 2 == 0 ? first : second);
            evening.Drive(3, i % 2 == 0 ? 60 : 59.4);
        }
        return evening;
    }

    private static void Check(SetupEvening evening, string first, string second)
    {
        var view = evening.View;
        Assert.Equal([9, 6], view.Setups.Select(entry => entry.LapsHere));
        var result = Assert.Single(view.Results);
        Assert.Equal((first, second), (view.Entry(view.Reference)!.Title, view.Entry(result.Setup.Print)!.Title));
        Assert.Equal((Verdict.ProvenBetter, 15), (result.Time.Verdict, result.Time.Laps));
        Assert.InRange(0.6f, result.Time.Low, result.Time.High);
    }
}

/// <summary>What stands on the stage, written into iRacing's memory and text and read by our reader.</summary>
internal sealed class IRacingGarage : IDisposable
{
    private readonly FakeIRacing _game = new(cars: 4) { LapMetres = LapsStage.Length };
    private readonly IRacingReader _reader;
    private readonly Frame _frame = new();
    private RaceInfo? _written;

    public IRacingGarage() => _reader = new IRacingReader(_game, NoCars.Instance, RunAtOnce.Instance);

    public RaceState Race { get; } = new(NoKnowledge.Instance);

    public RaceState Pass(LapsStage stage)
    {
        _game.Take(stage.Frame, row =>
        {
            // In the garage there is no car on the track.
            if (stage.Frame.Player.Driving) return;
            row.Set("CarIdxTrackSurface", -1);
            row.Set("CarIdxLapDistPct", -1);
            row.Set("PlayerTrackSurface", -1);
            row.Set("IsInGarage", 1);
        });
        if (!ReferenceEquals(_written, stage.Info)) _game.WriteText(TextOf(_written = stage.Info, stage.Frame));
        _game.Publish();
        if (_reader.Read(_frame) != ReadResult.Fresh) return Race;
        _frame.Clock = stage.Clock;
        Race.Update(_frame, _reader.Info);
        return Race;
    }

    private static string TextOf(RaceInfo info, Frame frame)
    {
        var (car, setup) = (info.PlayerCar, info.Setup!);
        info = info with { PlayerCar = car with { SetupName = setup.Name + ".sto" }, Drivers = [info.Drivers[0]! with { CarPath = car.Path, CarName = car.Name }] };
        var text = FakeIRacing.Describe(info, frame, 0);
        text = text[..text.IndexOf("CarSetup:", StringComparison.Ordinal)].Replace(" DriverSetupIsModified:", $" DriverSetupLoadTypeName: {setup.Origin switch { SetupOrigin.Series => "fixed", SetupOrigin.Game => "iracing", _ => "user" }}\n DriverSetupIsModified:", StringComparison.Ordinal);
        var garage = new StringBuilder(text).Append("CarSetup:\n UpdateCount: ").Append(setup.UpdateCount).Append('\n');
        string[] before = [];
        foreach (var (path, value) in setup.Values)
        {
            var parts = path.Split('/');
            for (var depth = 1; depth < parts.Length; depth++)
                if (!parts.Take(depth).SequenceEqual(before.Take(depth))) garage.Append(' ', depth).Append(parts[depth - 1]).Append(":\n");
            garage.Append(' ', parts.Length).Append(parts[^1]).Append(": ").Append(value).Append('\n');
            before = parts;
        }
        return garage.Append("\n...\n").ToString();
    }

    public void Dispose() => _reader.Dispose();
}

/// <summary>The same for LMU: the setup is in a file that the game writes when the car leaves the garage.</summary>
internal sealed class LmuGarage : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wsr-setup");
    private readonly SavedSetups _saved = new();
    private readonly FakeGame _game;
    private readonly string _file;
    private int _steps;
    private double _writesAt = double.PositiveInfinity;

    /// <summary>Seconds from leaving the garage until the file is there.</summary>
    public double WritesAfter { get; set; }

    public LmuGarage()
    {
        _file = Path.Combine(_folder.CreateSubdirectory("player").FullName, "TempModFile.svm");
        _game = new FakeGame(Sim.LeMansUltimate) { UserData = _folder.FullName, Session = 1, Length = LapsStage.Length, Driving = false };
        _game.Cars.Add(new FakeCar { Slot = 4, Driver = "Me", Vehicle = "Mine #1:LM", IsPlayer = true, Control = 0, Fuel = 40 });
    }

    public RaceState Race { get; } = new(NoKnowledge.Instance);

    public RaceState Pass(LapsStage stage)
    {
        var (car, me, drives) = (_game.Cars[0], stage.Frame.Cars[0], stage.Frame.Player.Driving);
        (_game.Session, _game.FixedSetup) = ((int)stage.Info.SessionId, stage.Info.Rules.FixedSetup);
        if (drives && !_game.Driving) _writesAt = stage.Clock + WritesAfter;
        if (stage.Clock >= _writesAt)
        {
            File.WriteAllText(_file, TextOf(stage.Info.Setup!));
            _writesAt = double.PositiveInfinity;
        }
        (_game.Driving, _game.Clock, _game.Now) = (drives, stage.Time, stage.Clock);
        (car.InGarage, car.InPits, car.InLane) = (!drives, me.OnPitRoad, me.OnPitRoad);
        (car.Laps, car.Distance, car.Speed) = ((short)me.LapsCompleted, me.LapFraction * LapsStage.Length, me.Speed);
        car.Sector = me.LapFraction switch { < 0.33f => 1, < 0.66f => 2, _ => 0 };
        car.LastLap = float.IsNaN(me.LastLap) ? -1 : me.LastLap;
        car.LapStart = stage.Time - (me.LapFraction * stage.Cars[0].LapTime);
        // The timing table comes five times per second.
        if (_steps++ % 2 == 0) _game.WriteTiming();
        _game.WriteInstruments();
        if (_game.Reader.Read(_game.Frame) != ReadResult.Fresh) return Race;
        _game.Frame.Clock = stage.Clock;
        Race.Update(_game.Frame, _game.Reader.Info);
        return Race;
    }

    public void Save(string name, SetupSheet setup, int day = 1, string car = Ferrari)
    {
        var file = new FileInfo(Path.Combine(Settings.FullName, name));
        file.Directory!.Create();
        File.WriteAllText(file.FullName, TextOf(setup, car));
        file.LastWriteTimeUtc = new DateTime(2026, 12, day, 20, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>The file on the car is from another evening.</summary>
    public void WasHoursAgo() => File.SetLastWriteTimeUtc(_file, DateTime.UtcNow.AddHours(-3));

    public string NameOf(SetupSheet onCar) => _saved.NameOf(SvmFile.Read(Encoding.UTF8.GetBytes(TextOf(onCar)), "")!, Settings);

    private const string Ferrari = "Ferrari_296_LMGT3_Evo";

    private DirectoryInfo Settings => new(Path.Combine(_folder.FullName, "player", "Settings"));

    private static string TextOf(SetupSheet setup, string car = Ferrari)
    {
        var text = new StringBuilder($"VehicleClassSetting=\"GT3 {car} WEC2025\"\r\nUpgradeSetting=(0,0,0,0)\r\n");
        foreach (var section in setup.Values.GroupBy(line => line.Key.Split('/')[0]))
        {
            text.Append("\r\n[").Append(section.Key).Append("]\r\n");
            foreach (var (path, value) in section) text.Append(path.Split('/')[1]).Append("Setting=").Append(setup.Positions[path].Now).Append("//").Append(value).Append("\r\n");
        }
        return text.ToString();
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
