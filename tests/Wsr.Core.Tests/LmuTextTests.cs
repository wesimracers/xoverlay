using System.Text;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

/// <summary>What LMU tells in words: its event text and its setup files.</summary>
public sealed class LmuTextTests
{
    private static FakeGame Game()
    {
        var game = new FakeGame(Sim.LeMansUltimate);
        game.Cars.Add(new FakeCar { Slot = 4, Driver = "Me (the second)", Vehicle = "Mine #1:LM", IsPlayer = true, Control = 0 });
        game.Cars.Add(new FakeCar { Slot = 17, Driver = "Seán O'Neil", Vehicle = "His #2:LM" });
        game.Cars.Add(new FakeCar { Slot = 23, Driver = "Twin", Vehicle = "One #3:LM" });
        game.Cars.Add(new FakeCar { Slot = 24, Driver = "Twin", Vehicle = "Other #4:LM" });
        game.Step();
        return game;
    }

    private static GameReport[] Say(FakeGame game, string text)
    {
        game.Text = text;
        game.Step();
        return game.Frame.Reports[..game.Frame.ReportCount];
    }

    [Theory]
    [InlineData("<Incident et=\"158.4\">Me (the second)(4) reported contact (1250.40) with another vehicle Seán O'Neil(17)</Incident>", GameReportKind.Contact, 0, 1, 1250.4f, PenaltyKind.Unknown, PenaltyReason.Unknown)]
    [InlineData("<Incident et=\"340.2\">Seán O'Neil(17) reported contact (4820.10) with Immovable</Incident>", GameReportKind.Contact, 1, -1, 4820.1f, PenaltyKind.Unknown, PenaltyReason.Unknown)]
    [InlineData("<TrackLimits Driver=\"Twin\" ID=\"24\" Lap=\"1\" WarningPoints=\"0.25\" CurrentPoints=\"0.50\" Resolution=\"1\" et=\"92.4\">Warning</TrackLimits>", GameReportKind.TrackLimits, 3, -1, 0.25f, PenaltyKind.Unknown, PenaltyReason.Unknown)]
    [InlineData("<Penalty Driver=\"X\" ID=\"4\" Penalty=\"Stop/Go\" Time=\"10\" Laps=\"0\" Reason=\"Speeding In Pitlane\" et=\"37.9\">X received Stop/Go penalty, 10s, 0laps for Speeding In Pitlane. Result: penalties=1, 1st=Stop/Go,10s</Penalty>", GameReportKind.PenaltyGiven, 0, -1, 10f, PenaltyKind.StopAndGo, PenaltyReason.PitSpeeding)]
    [InlineData("<Penalty et=\"37.9\">Seán O&apos;Neil received Drive Thru penalty, 0s, 0laps for &quot;Track Limits&quot;. Result: penalties=1, 1st=Drive Thru,0s</Penalty>", GameReportKind.PenaltyGiven, 1, -1, 0f, PenaltyKind.DriveThrough, PenaltyReason.TrackLimits)]
    [InlineData("<Penalty et=\"210.0\">Seán O'Neil served 1st Stop/Go penalty, result: penalties=0, 1st=Stop/Go,10s</Penalty>", GameReportKind.PenaltyServed, 1, -1, float.NaN, PenaltyKind.StopAndGo, PenaltyReason.Unknown)]
    [InlineData("<Penalty et=\"900.0\">Seán O'Neil finished before serving penalty, added 30.0 seconds</Penalty>", GameReportKind.PenaltyGiven, 1, -1, 30f, PenaltyKind.TimeAdded, PenaltyReason.Unknown)]
    [InlineData("<Penalty ID=\"17\" Penalty=\"Stop/Go\" Time=\"100\" Reason=\"Virtual Energy\" et=\"1\">x</Penalty>", GameReportKind.PenaltyGiven, 1, -1, 100f, PenaltyKind.StopAndGo, PenaltyReason.Energy)]
    [InlineData("<Penalty ID=\"17\" Penalty=\"Stop/Go\" Time=\"10\" Reason=\"Drive Thru not served in time\" et=\"1\">Seán O'Neil received Stop/Go penalty, 10s, 0laps for Drive Thru not served in time</Penalty>", GameReportKind.PenaltyGiven, 1, -1, 10f, PenaltyKind.StopAndGo, PenaltyReason.Other)]
    [InlineData("<Penalty ID=\"17\" Penalty=\"Drive Thru\" Time=\"0\" Reason=\"Geschwindigkeit\" et=\"1\">x</Penalty>", GameReportKind.PenaltyGiven, 1, -1, 0f, PenaltyKind.DriveThrough, PenaltyReason.Other)]
    [InlineData("<Sector et=\"210.6\">Seán O'Neil(17) reports new front wing damage</Sector>", GameReportKind.Damage, 1, -1, float.NaN, PenaltyKind.Unknown, PenaltyReason.Unknown)]
    public void Every_kind_of_line_becomes_one_report(string line, GameReportKind kind, int car, int other, float value, PenaltyKind penalty, PenaltyReason reason)
    {
        var report = Assert.Single(Say(Game(), line + "\n"));
        Assert.Equal((kind, car, other, value, penalty, reason), (report.Kind, report.Car, report.Other, report.Value, report.Penalty, report.Reason));
    }

    [Theory]
    [InlineData("<ChatMessage et=\"376.8\">Me (the second): (17) reported contact (99) with Immovable</ChatMessage>")]
    [InlineData("<Score et=\"72.1\">Twin(23) lap=0 point=1 t=-1.000 et=72.060</Score>")]
    [InlineData("<Sector Driver=\"Twin\" ID=\"23\" Sector=\"1\" Class=\"Hyper\" et=\"105.6\">Twin(23) set new best for sector 1</Sector>")]
    [InlineData("<TrackLimits Driver=\"Twin\" ID=\"23\" Lap=\"1\" WarningPoints=\"0\" CurrentPoints=\"0\" Resolution=\"0\" et=\"92.4\">No Further Action</TrackLimits>")]
    [InlineData("<Penalty et=\"210.0\">Twin served 1st Stop/Go penalty, result: penalties=0</Penalty>")]
    [InlineData("<Incident et=\"1\">Gone(99) reported contact (5) with Immovable</Incident>")]
    [InlineData("<Incident et=\"1\">Twin(23) reported contact (5) with another vehicle Gone(99)</Incident>")]
    [InlineData("<Incident et=\"1\">Twin(23) reported contact (")]
    [InlineData("<Penalty")]
    [InlineData("<Penalty et=\"1\">Twin received penalty, 10s</Penalty>")]
    [InlineData("<>")]
    [InlineData("((((((((()))))) \0\0\0 <<<>>> \"\"\"")]
    public void Everything_else_is_left_alone(string line) => Assert.Empty(Say(Game(), line));

    [Fact]
    public void What_was_said_once_is_not_said_again()
    {
        var game = Game();
        const string contact = "<Incident et=\"74.4\">Me (the second)(4) reported contact (115.48) with another vehicle Seán O'Neil(17)</Incident>\n";
        const string mirrored = "<Incident et=\"74.4\">Seán O'Neil(17) reported contact (115.48) with another vehicle Me (the second)(4)</Incident>\n";
        const string limits = "<TrackLimits ID=\"17\" WarningPoints=\"1\" et=\"75.0\">Warning</TrackLimits>\n";
        // Both cars tell the contact, and every line about track limits comes twice.
        Assert.Equal([GameReportKind.Contact, GameReportKind.TrackLimits], Say(game, contact + mirrored + limits + limits).Select(report => report.Kind));
        // The game has not cleared its text, then adds a line, of which first only half is there.
        Assert.Empty(Say(game, contact + mirrored + limits + limits));
        Assert.Empty(Say(game, contact + mirrored + limits + limits + "<TrackLimits ID=\"4\" WarningPoi"));
        Assert.Equal(0.5f, Assert.Single(Say(game, contact + mirrored + limits + limits + "<TrackLimits ID=\"4\" WarningPoints=\"0.5\" et=\"75.2\">Warning</TrackLimits>\n")).Value);
        // Scraping along each other is one contact, two seconds later it is another one.
        Assert.Empty(Say(game, contact.Replace("74.4", "75.1")));
        Assert.Single(Say(game, contact.Replace("74.4", "78.0")));
    }

    [Fact]
    public void A_flood_of_lines_does_no_harm()
    {
        var game = Game();
        var text = string.Concat(Enumerable.Range(0, 1000).Select(i => $"<TrackLimits ID=\"17\" WarningPoints=\"1\" et=\"{i}.0\">Warning</TrackLimits>\n"))[..65_536];
        Assert.Equal(Frame.MaxReports, Say(game, text).Length);
        Assert.Empty(Say(game, ""));
    }

    // ---- setups ----

    private const string File = """
        VehicleClassSetting="GT3 McLaren_720S_LMGT3_Evo WEC2025"
        UpgradeSetting=(21442,0,0,0)
        //VEH=C:\Users\Somebody\Le Mans Ultimate\Vehicles\x.VEH

        [GENERAL]
        Notes=""
        Symmetric=1
        FuelSetting=95//84.0L (29.6 Runden)

        [SUSPENSION]
        FrontAntiSwaySetting=3//P3
        //RearAntiSwaySetting=1//P1 (weich)

        [CONTROLS]
        SteerLockSetting=6//516° (19.7°)
        BrakeMigrationSetting=0// 0.0

        [FRONTLEFT]
        CamberSetting=26//-2.0 deg

        [BASIC]
        DownforceSetting=0.5
        """;

    [Fact]
    public void A_setup_file_becomes_a_sheet_without_private_folders()
    {
        foreach (var bytes in (byte[][])[Encoding.UTF8.GetBytes(File), Encoding.Latin1.GetBytes(File.Replace("\n", "\r\n"))])
        {
            var sheet = SvmFile.Read(bytes, "race.svm")!;
            Assert.Equal(("McLaren_720S_LMGT3_Evo", "race.svm", 5), (sheet.CarPath, sheet.Name, sheet.Values.Count));
            Assert.Equal(("516° (19.7°)", "P3", "0.0", "-2.0 deg"), (sheet.Values["CONTROLS/SteerLock"], sheet.Values["SUSPENSION/FrontAntiSway"], sheet.Values["CONTROLS/BrakeMigration"], sheet.Values["FRONTLEFT/Camber"]));
            Assert.Equal(new SettingPosition(26), sheet.Positions["FRONTLEFT/Camber"]);
            Assert.DoesNotContain(sheet.Values.Values, value => value.Contains("Somebody"));
        }
        Assert.Null(SvmFile.Read("not a setup"u8, "x"));
    }

    [Fact]
    public void A_recorded_setup_has_the_same_names_and_the_limits()
    {
        const string json = """
            {"VM_FRONT_ANTISWAY":{"key":"VM_FRONT_ANTISWAY","value":3,"minValue":0,"maxValue":8,"stringValue":"P3","available":true,"isFreeSetting":true},
             "WM_CAMBER-W_FL":{"value":26,"minValue":0,"maxValue":27,"stringValue":"-2.0 deg","available":true,"isFreeSetting":false},
             "VM_FRONT_3RD_TENDERSPRINGTRAVEL":{"value":0,"minValue":0,"maxValue":1,"stringValue":"N/A","available":false},
             "VM_SOMETHING_NEW":{"value":2,"stringValue":"2"}, "VM_ODD":{"value":"3","stringValue":7,"minValue":null}, "gearGraph":{"unit":"kph"}, "symmetric":true}
            """;
        var sheet = SvmFile.ReadRecorded(json, "McLaren 720S LMGT3 Evo", "")!;
        Assert.Equal(("P3", "-2.0 deg", "2", 3), (sheet.Values["SUSPENSION/FrontAntiSway"], sheet.Values["FRONTLEFT/Camber"], sheet.Values["OTHER/VM_SOMETHING_NEW"], sheet.Values.Count));
        // The game counts the positions: the highest one is one less than it says.
        Assert.Equal((new SettingPosition(3, 0, 7), new SettingPosition(26, 0, 26, Locked: true)), (sheet.Positions["SUSPENSION/FrontAntiSway"], sheet.Positions["FRONTLEFT/Camber"]));
        Assert.Null(SvmFile.ReadRecorded("{}", "", ""));
    }

    [Theory]
    [InlineData("Ferrari_296_LMGT3", "Ferrari 296 LMGT3 Evo", true)]
    [InlineData("Corvette_Z06_LMGT3R", "Chevrolet Corvette Z06 LMGT3.", true)]
    [InlineData("Lamborghini_Huracan_GT3_Evo2", "Lamborghini Huracan LMGT3 Evo", true)]
    [InlineData("AMR_LMGT3", "Aston Martin Vantage AMR LMGT3", true)]
    [InlineData("AstonMartin_Valkyrie", "Aston Martin Valkyrie", true)]
    [InlineData("Isotta_TIPO6", "Isotta Fraschini Tipo 6", true)]
    [InlineData("Cadillac_V_lmdh", "Cadillac V-Series.R", true)]
    [InlineData("Ginetta_G61LTP3_Evo", "Ginetta G61-LT-P3", true)]
    [InlineData("McLaren_720S_LMGT3_Evo", "Ferrari 296 LMGT3 Evo", false)]
    [InlineData("AMR_LMGT3", "Ferrari 296 LMGT3 Evo", false)]
    [InlineData("Ferrari_499P", "Ferrari 296 LMGT3 Evo", false)]
    [InlineData("BMW_M_Hybrid", "BMW M4 LMGT3 Evo", false)]
    [InlineData("Porsche_911_GT3_R_LMGT3", "Porsche 963", false)]
    public void A_setup_file_is_only_taken_for_its_own_car(string inFile, string car, bool fits) => Assert.Equal(fits, SetupOnCar.Fits(inFile, car));

    [Fact]
    public void The_setup_of_the_car_before_does_not_come_late_for_the_new_one()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-lmu");
        try
        {
            System.IO.File.WriteAllText(Path.Combine(folder.CreateSubdirectory("player").FullName, "TempModFile.svm"), File);
            var (later, now, path) = (new Later(), 10.0, Encoding.UTF8.GetBytes(folder.FullName));
            var setup = new SetupOnCar(later, () => now);
            Assert.False(setup.Look(false, false, path, "McLaren 720S LMGT3 Evo"));
            setup.Forget();
            later.Job!();
            Assert.False(setup.Look(false, false, path, "Ferrari 296 LMGT3 Evo"));
            Assert.Null(setup.Sheet);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class Later : Wsr.Core.Util.IWorker
    {
        public Action? Job;

        public void Run(Action job) => Job = job;
    }

    [Fact]
    public void The_setup_on_the_car_is_read_when_it_leaves_the_garage()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-lmu");
        try
        {
            var game = Game();
            (game.UserData, game.Driving) = (folder.FullName, false);
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder.FullName, "player")).FullName, "TempModFile.svm");
            System.IO.File.WriteAllText(path, File);
            Drive(false, 10);
            Assert.Null(game.Reader.Info.Setup);            // of a McLaren, left over from another evening: we sit in a Ferrari
            System.IO.File.WriteAllText(path, File.Replace("McLaren_720S_LMGT3_Evo", "Ferrari_296_LMGT3"));
            Drive(true, 10);
            Assert.Equal(("Ferrari 296 LMGT3 Evo", 1, "P3"), (game.Reader.Info.Setup!.CarPath, game.Reader.Info.Setup.UpdateCount, game.Reader.Info.Setup.Values["SUSPENSION/FrontAntiSway"]));
            // More fuel is no other setup, another bar is.
            System.IO.File.WriteAllText(path, File.Replace("McLaren_720S_LMGT3_Evo", "Ferrari_296_LMGT3").Replace("95//84", "100//88"));
            Drive(false, 10);
            Assert.Equal(1, game.Reader.Info.Setup!.UpdateCount);
            System.IO.File.WriteAllText(path, File.Replace("McLaren_720S_LMGT3_Evo", "Ferrari_296_LMGT3").Replace("3//P3", "4//P4"));
            Drive(true, 10);
            Assert.Equal((2, "P4"), (game.Reader.Info.Setup!.UpdateCount, game.Reader.Info.Setup.Values["SUSPENSION/FrontAntiSway"]));
            // The app starts while the driver sits in the garage: it is known at once.
            game = new FakeGame(Sim.LeMansUltimate) { UserData = folder.FullName, Driving = false };
            game.Cars.Add(new FakeCar { Slot = 4, Driver = "Me", Vehicle = "Mine #1:LM", IsPlayer = true, Control = 1 });
            game.Step();
            game.Step();
            Assert.Equal("P4", game.Reader.Info.Setup!.Values["SUSPENSION/FrontAntiSway"]);

            void Drive(bool driving, int seconds)
            {
                game.Driving = driving;
                for (var i = 0; i < seconds * 5; i++) game.Step();
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
