using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Setup;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The text in which iRacing describes event, drivers, results and setup.</summary>
public sealed class IRacingTextTests
{
    private const string Weekend = "---\nWeekendInfo:\n Encoding: UTF8\n TrackID: 145\n SubSessionID: 900\n\n";

    private static SessionFacts Read(string text, bool utf8 = true, int session = 0) => new SessionText(NoCars.Instance).Read(utf8 ? Encoding.UTF8.GetBytes(text) : Encoding.Latin1.GetBytes(text), session);

    private static string Drivers(params string[] lines) => $"DriverInfo:\n DriverCarIdx: 1\n Drivers:\n{string.Join('\n', lines)}\n\nSplitTimeInfo:\n Sectors:\n";

    [Fact]
    public void The_whole_text_becomes_facts()
    {
        var (simulator, frame) = (new RaceSimulator(DemoScript.Busy), new Frame());
        simulator.RunUntil(300, 0.25, frame, _ => { });
        var truth = simulator.Info;
        var facts = Read(FakeIRacing.Describe(truth, frame, frame.PlayerIndex));
        var info = facts.Info;
        Assert.Equal((71234567, 0, frame.PlayerIndex, false), (facts.Event, facts.Session, facts.Player, facts.IsReplay));
        Assert.Equal(("2026.12.16.02", "iracing-900", truth.Track.Name, "Full", truth.Track.TurnCount), (info.GameBuild, info.Track.Key, info.Track.Name, info.Track.Layout, info.Track.TurnCount));
        Assert.Equal(truth.Track.LengthMetres, info.Track.LengthMetres, 0.06f);
        Assert.Equal(truth.Track.PitSpeedLimit, info.Track.PitSpeedLimit, 0.002f);
        Assert.Equal(truth.Track.SectorStarts, info.Track.SectorStarts);
        Assert.Equal((truth.Rules.IncidentPenaltyAt, 10, -1, 1, "IMSA", false), (info.Rules.IncidentPenaltyAt, info.Rules.IncidentPenaltyEvery, info.Rules.IncidentDisqualifyAt, info.Rules.FastRepairs, info.Rules.SeriesTag, info.Rules.FullCourseCautions));
        // The game shouts "RACE".
        Assert.Equal(new SessionItem(0, SessionKind.Race, "Race", 3600, -1), info.Session(0));
        Assert.Equal((truth.PlayerCar.TankLitres, 8700f, 7, "demo.sto"), (info.PlayerCar.TankLitres, info.PlayerCar.ShiftRpm, info.PlayerCar.ForwardGears, info.PlayerCar.SetupName));
        // A race with half a tank.
        var half = Read(FakeIRacing.Describe(truth, frame, frame.PlayerIndex).Replace("DriverCarMaxFuelPct: 1.000", "DriverCarMaxFuelPct: 0.500", StringComparison.Ordinal)).Info.PlayerCar;
        Assert.Equal((truth.PlayerCar.TankLitres / 2, truth.PlayerCar.TankLitres), (half.TankLitres, half.WholeTankLitres));
        Assert.Equal(['D', 'W'], info.PlayerCar.TyreMarks);
        Assert.Equal(truth.Drivers.Count, info.Drivers.Count);
        for (var car = 0; car < truth.Drivers.Count; car++)
        {
            var (was, now) = (truth.Driver(car)!, info.Driver(car)!);
            Assert.Equal((was.Name, was.TeamName, was.CarNumber, was.CarPath, was.ClassId, was.ClassName, was.ClassColor, was.ClassSpeed, was.DriverId), (now.Name, now.TeamName, now.CarNumber, now.CarPath, now.ClassId, now.ClassName, now.ClassColor, now.ClassSpeed, now.DriverId));
            Assert.Equal(was.ReferenceLap, now.ReferenceLap, 0.0001f);
            Assert.Equal((frame.Cars[car].Position, frame.Cars[car].ClassPosition, Math.Max(0, frame.Cars[car].LapsCompleted)), (facts.Results[car].Place, facts.Results[car].ClassPlace, facts.Results[car].Laps));
        }
        Assert.Equal(info.Drivers.Count, info.Drivers.Select(driver => driver!.EntryId).Distinct().Count());
        Assert.Equal(("2822 N", "-2.9 deg", "10 deg"), (info.Setup!.Values["Chassis/LeftFront/CornerWeight"], info.Setup.Values["Chassis/LeftFront/Camber"], info.Setup.Values["Chassis/Rear/WingAngle"]));
        Assert.Equal(("demo.sto", 3, 3), (info.Setup.Name, info.Setup.UpdateCount, info.Setup.Values.Count));
    }

    [Theory]
    [InlineData("fixed", 0, 0, SetupOrigin.Series)]
    [InlineData("invalid", 0, 1, SetupOrigin.Series)]      // seen in a real race with a fixed setup
    [InlineData("iracing", 0, 0, SetupOrigin.Game)]
    [InlineData("baseline", 0, 0, SetupOrigin.Game)]
    [InlineData("baseline", 1, 0, SetupOrigin.Unknown)]    // he may have typed in the values of a bought one
    [InlineData("user", 0, 0, SetupOrigin.Unknown)]
    [InlineData("invalid", 0, 0, SetupOrigin.Unknown)]
    public void A_setup_knows_where_iRacing_took_it_from(string type, int isModified, int isFixed, SetupOrigin origin)
    {
        const string garage = "\nCarSetup:\n UpdateCount: 1\n Chassis:\n  Rear:\n   ArbBlades: 3\n\n...\n";
        var weekend = Weekend.TrimEnd() + $"\n WeekendOptions:\n  IsFixedSetup: {isFixed}\n\n";
        var reader = new SessionText(NoCars.Instance);
        Assert.Equal(origin, Read(type, isModified).Info.Setup!.Origin);
        // Another file with the same values: only the first part of the text changes.
        Assert.Equal(isFixed == 1 ? SetupOrigin.Series : SetupOrigin.Unknown, Read("user", 0).Info.Setup!.Origin);

        SessionFacts Read(string loaded, int modified) => reader.Read(Encoding.UTF8.GetBytes($"{weekend}DriverInfo:\n DriverCarIdx: 1\n DriverSetupName: race.sto\n DriverSetupIsModified: {modified}\n DriverSetupLoadTypeName: {loaded}\n Drivers:\n - CarIdx: 1\n   CarPath: demogt3\n{garage}"), 0);
    }

    [Theory]
    [InlineData("? ?")]
    [InlineData(": the 2nd")]
    [InlineData("- dash")]
    [InlineData("Team #7 # not a comment")]
    [InlineData("O'Neil: \"Speedy\"")]
    [InlineData("{a: b}, [c]")]
    [InlineData("CarIdx: 5")]
    [InlineData("Ünal Žukov 山田 \U0001F3CE")]
    [InlineData("&anchor *alias !tag %x @y `z |")]
    [InlineData("true")]
    [InlineData("0123")]
    public void Names_may_look_like_anything(string name)
    {
        // As written since December 2026, in quotes with those inside marked, and bare as before.
        var quoted = Weekend + Drivers(" - CarIdx: 1", $"   UserName: \"{name.Replace("\"", "\\\"", StringComparison.Ordinal)}\"", "   UserID: 7", "   CarNumber: \"012\"", " - CarIdx: 2", "   UserName: \"Next\"");
        var bare = Weekend + Drivers(" - CarIdx: 1", $"   UserName: {name}", "   UserID: 7", "   CarNumber: \"012\"", " - CarIdx: 2", "   UserName: Next");
        foreach (var text in new[] { quoted, bare })
        {
            var info = Read(text).Info;
            Assert.Equal((name, "012", "Next"), (info.Driver(1)!.Name, info.Driver(1)!.CarNumber, info.Driver(2)!.Name));
            Assert.Equal(3, info.Drivers.Count);
        }
    }

    [Fact]
    public void Older_versions_write_the_western_alphabet_of_Windows()
    {
        var text = Encoding.Latin1.GetBytes((Weekend + Drivers(" - CarIdx: 1", "   UserName: J#rg $uri% M&ller", "   TeamName: ")).Replace("UTF8", "ISO_8859_1", StringComparison.Ordinal));
        for (var i = 0; i < text.Length; i++) text[i] = text[i] switch { (byte)'#' => 0xF6, (byte)'$' => 0x8E, (byte)'%' => 0x9A, (byte)'&' => 0xFC, var other => other };
        var driver = new SessionText(NoCars.Instance).Read(text, 0).Info.Driver(1)!;
        Assert.Equal(("Jörg Žuriš Müller", ""), (driver.Name, driver.TeamName));
    }

    [Fact]
    public void A_text_that_was_cut_off_loses_only_what_is_not_complete()
    {
        var (simulator, frame) = (new RaceSimulator(DemoScript.Dry), new Frame());
        simulator.RunUntil(200, 0.25, frame, _ => { });
        var text = FakeIRacing.Describe(simulator.Info, frame, frame.PlayerIndex);
        for (var length = 0; length < text.Length; length += 1997)
        {
            var info = Read(text[..length]).Info;
            // Whoever is in the list is there completely: never a name without its car, or half a number.
            foreach (var driver in info.Drivers)
                if (driver is not null) Assert.Equal(simulator.Info.Driver(driver.CarIndex)!.CarPath + simulator.Info.Driver(driver.CarIndex)!.DriverId, driver.CarPath + driver.DriverId);
            if (info.Setup is { } setup) Assert.Equal(3, setup.Values.Count);
            Assert.True(info.Track.SectorStarts.Count is 0 or 3);
            // After a whole text one that was cut off takes nothing away.
            var parser = new SessionText(NoCars.Instance);
            var whole = parser.Read(Encoding.UTF8.GetBytes(text), 0);
            var cut = parser.Read(Encoding.UTF8.GetBytes(text[..length]), 0);
            Assert.Same(whole.Info, cut.Info);
            Assert.Equal((whole.Event, whole.Player), (cut.Event, cut.Player));
        }
    }

    [Fact]
    public void What_is_missing_in_a_later_text_stays_known_until_the_event_changes()
    {
        var (simulator, frame) = (new RaceSimulator(DemoScript.Busy), new Frame());
        simulator.Step(1, frame);
        var text = FakeIRacing.Describe(simulator.Info, frame, frame.PlayerIndex);
        var parser = new SessionText(NoCars.Instance);
        var before = parser.Read(Encoding.UTF8.GetBytes(text), 0).Info;
        var cut = text[..text.IndexOf("CarSetup:", StringComparison.Ordinal)];
        Assert.Same(before, parser.Read(Encoding.UTF8.GetBytes(cut), 0).Info);
        var other = parser.Read(Encoding.UTF8.GetBytes(cut.Replace("SubSessionID: 71234567", "SubSessionID: 5", StringComparison.Ordinal)), 0).Info;
        Assert.Null(other.Setup);
        Assert.Equal(before.Drivers.Count, other.Drivers.Count);
    }

    [Fact]
    public void Drivers_of_a_team_are_one_entry_and_somebody_else_in_the_same_place_is_another()
    {
        var team = One("   UserName: Ann", "   UserID: 11", "   TeamID: 900", "   CarID: 128");
        Assert.Equal(team, One("   UserName: Bob", "   UserID: 12", "   TeamID: 900", "   CarID: 128"));
        Assert.NotEqual(team, One("   UserName: Bob", "   UserID: 12", "   TeamID: 901", "   CarID: 128"));
        Assert.NotEqual(One("   UserName: Ann", "   UserID: 11", "   TeamID: 0", "   CarID: 128"), One("   UserName: Ann", "   UserID: 11", "   TeamID: 0", "   CarID: 159"));
        // Invented drivers have no number.
        Assert.NotEqual(One("   UserName: Computer One", "   UserID: -1", "   CarID: 128"), One("   UserName: Computer Two", "   UserID: -1", "   CarID: 128"));

        static long One(params string[] lines) => Read(Weekend + Drivers([" - CarIdx: 1", .. lines])).Info.Driver(1)!.EntryId;
    }

    [Fact]
    public void Nonsense_in_numbers_and_colours_is_unknown()
    {
        var info = Read(Weekend.Replace("TrackID: 145", "TrackID: 145\n TrackLength: \n TrackPitSpeedLimit: unlimited\n WeekendOptions:\n  IncidentLimit: unlimited\n  FastRepairsLimit: unlimited", StringComparison.Ordinal)
            + Drivers(" - CarIdx: 1", "   IRating: 0", "   LicColor: 0xundefined", "   CarClassColor: 0xffda59", "   CarClassEstLapTime: ", "   FlairID: 2147483647", " - CarIdx: 200", "   UserName: \"Nobody\"", " - UserName: \"Lost\"")).Info;
        Assert.True(float.IsNaN(info.Track.LengthMetres) && float.IsNaN(info.Track.PitSpeedLimit) && float.IsNaN(info.Driver(1)!.ReferenceLap));
        Assert.Equal((-1, -1, -1, 0xffda59, -1), (info.Rules.IncidentDisqualifyAt, info.Rules.FastRepairs, info.Driver(1)!.LicenceColor, info.Driver(1)!.ClassColor, info.Driver(1)!.Rating));
        Assert.Equal((2, ""), (info.Drivers.Count, info.Driver(1)!.Country));
    }

    [Fact]
    public void Numbers_of_qualifying_count_from_zero_and_ours_from_one()
    {
        var info = Read(Weekend + "QualifyResultsInfo:\n Results:\n - Position: 0\n   ClassPosition: 0\n   CarIdx: 12\n - Position: 1\n   ClassPosition: 1\n   CarIdx: 3\n\nSplitTimeInfo:\n Sectors:\n").Info;
        Assert.Equal((2, 1, 2), (info.QualifyingClassPosition.Count, info.QualifyingClassPosition[12], info.QualifyingClassPosition[3]));
    }

    [Theory]
    [InlineData("Running", CarOutcome.Running)]
    [InlineData("DQ", CarOutcome.Disqualified)]
    [InlineData("Disco", CarOutcome.Retired)]
    [InlineData("DNS", CarOutcome.Retired)]
    [InlineData("", CarOutcome.Unknown)]
    public void Who_is_out_for_another_reason_is_not_disqualified(string reason, CarOutcome outcome)
    {
        var facts = Read($"{Weekend}SessionInfo:\n CurrentSessionNum: 0\n Sessions:\n - SessionNum: 0\n   SessionType: Race\n   ResultsPositions:\n   - Position: 1\n     CarIdx: 4\n     ReasonOutStr: {reason}\n   ResultsFastestLap:\n\n...\n");
        Assert.Equal((1, outcome), (facts.Results[4].Place, facts.Results[4].Outcome));
    }

    [Fact]
    public void A_setup_shown_before_the_car_stands_on_its_wheels_is_ignored()
    {
        const string setup = "CarSetup:\n UpdateCount: {0}\n TiresAero:\n  LeftFront:\n   StartingPressure: 152 kPa\n   LastTempsOMI: 70C, 77C, 79C\n Chassis:\n  LeftFront:\n   CornerWeight: {1} N\n   ToeIn: -0.5 mm\n\n...\n";
        Assert.Null(Read(Weekend + string.Format(null, setup, 1, 0)).Info.Setup);
        var sheet = Read(Weekend + string.Format(null, setup, 2, 2822)).Info.Setup!;
        Assert.Equal((2, 4), (sheet.UpdateCount, sheet.Values.Count));
        Assert.Equal(("152 kPa", "70C, 77C, 79C", "-0.5 mm"), (sheet.Values["TiresAero/LeftFront/StartingPressure"], sheet.Values["TiresAero/LeftFront/LastTempsOMI"], sheet.Values["Chassis/LeftFront/ToeIn"]));
    }

    [Theory]
    [InlineData("Hard", "Wet", "DW")]
    [InlineData("Soft", "Hard", "SH")]
    [InlineData("Medium", "", "D")]
    [InlineData("Qualifying", "Medium", "SM")]
    public void A_single_dry_tyre_has_no_hardness(string first, string second, string marks)
    {
        var tires = $" - TireIndex: 0\n   TireCompoundType: \"{first}\"\n" + (second.Length > 0 ? $" - TireIndex: 1\n   TireCompoundType: \"{second}\"\n" : "");
        var info = Read($"{Weekend}DriverInfo:\n DriverCarIdx: 0\n DriverTires:\n{tires} Drivers:\n - CarIdx: 0\n   CarPath: \"x\"\n\nSplitTimeInfo:\n").Info;
        Assert.Equal(marks, string.Concat(info.PlayerCar.TyreMarks));
    }

    [Fact]
    public void The_class_name_comes_from_the_library_when_the_game_leaves_it_empty()
    {
        var parser = new SessionText(new StageCars(new CarFacts { Paths = ["ferrari296gt3"], Class = "GT3" }));
        var info = parser.Read(Encoding.UTF8.GetBytes(Weekend + Drivers(" - CarIdx: 1", "   CarPath: \"ferrari296gt3\"", "   CarClassShortName: ")), 0).Info;
        Assert.Equal("GT3", info.Driver(1)!.ClassName);
    }

    /// <summary>
    /// His race against AI: the game names no class there. The Porsche in front gave its name to all of them, "PORS", his Corvette was as grey as the BMWs of the
    /// class below, and the field had a strength of "0.0k" because he alone has a rating, and that is 1.
    /// </summary>
    [Fact]
    public void In_a_race_against_AI_a_class_is_called_what_most_of_its_models_are()
    {
        var parser = new SessionText(new StageCars(new CarFacts { Paths = ["bmwm2csr"], Class = "M2" }));
        var info = parser.Read(Encoding.UTF8.GetBytes(Weekend + Drivers([.. Car(0, "porsche991rsr", "Porsche 911 RSR", 100, "0x33ceff"), .. Car(1, "c8rvettegte", "Corvette C8.R", 100, "0x33ceff", isAi: false),
            .. Car(2, "ferrari488gte", "Ferrari 488 GTE", 100, "0x33ceff"), .. Car(3, "bmwm2csr", "BMW M2 CS", 4073, "0xff5888"), .. Car(4, "somecar", "Some Car", 7, "0x53ff77")])), 0).Info;
        ClassPlate Plate(int car) => ClassPlates.For(info.Driver(car)!, PlateStyle.RealPlates, 1);
        Assert.Equal(["GTE", "GTE", "GTE", "M2", "Some Car"], info.Drivers.Select(driver => driver!.ClassName));
        Assert.All([0, 1, 2], car => Assert.Equal(("GTE", Rgba.Rgb(0xF7E733)), (Plate(car).Code, Plate(car).Plate)));
        // A class that we do not know has the colour of the game: two grey ones would look like one.
        Assert.Equal(("M2", Rgba.Rgb(0xFF5888)), (Plate(3).Code, Plate(3).Plate));
        Assert.Equal(("SOME", Rgba.Rgb(0x53FF77)), (Plate(4).Code, Plate(4).Plate));
        Assert.Equal(-1, info.Driver(1)!.Rating);

        static string[] Car(int index, string path, string name, int type, string color, bool isAi = true) =>
        [
            $" - CarIdx: {index}", $"   CarPath: \"{path}\"", $"   CarScreenNameShort: {name}", $"   CarClassID: {type}", "   CarClassShortName: ", $"   CarClassColor: {color}", $"   IRating: {(isAi ? 0 : 1)}", $"   CarIsAI: {(isAi ? 1 : 0)}",
        ];
    }
}
