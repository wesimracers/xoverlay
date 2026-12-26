using System.Globalization;
using System.Text;
using Wsr.Core.Model;

namespace Wsr.Tests;

internal sealed partial class FakeIRacing
{
    /// <summary>Event, sessions, results, drivers, sectors and setup in iRacing's own layout.</summary>
    /// <param name="utf8">True as since December 2026: names in quotes. False: bare names, whatever stands in them.</param>
    /// <param name="isFile">It plays a replay that somebody has saved: names, speeds and usual laps of the classes, the setup and the version are missing then.</param>
    public static string Describe(RaceInfo info, Frame frame, int player, int eventNumber = 71234567, int session = 0, bool utf8 = true, bool results = true, bool isFile = false)
    {
        var text = new StringBuilder();
        void Line(int depth, string key, object? value = null) => text.Append(' ', depth).Append(key).Append(value is null ? ":" : ": ").Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n');
        string Quote(string value) => utf8 ? $"\"{value}\"" : value;
        text.Append("---\n");
        Line(0, "WeekendInfo");
        Line(1, "Encoding", utf8 ? "UTF8" : "ISO_8859_1");
        Line(1, "TrackName", info.Track.Path);
        Line(1, "TrackID", 900);
        Line(1, "TrackLength", $"{info.Track.LengthMetres / 1000:F4} km");
        Line(1, "TrackDisplayName", Quote(info.Track.Name));
        Line(1, "TrackConfigName", Quote(info.Track.Layout));
        Line(1, "TrackNumTurns", info.Track.TurnCount);
        Line(1, "TrackPitSpeedLimit", $"{info.Track.PitSpeedLimit * 3.6f:F2} kph");
        Line(1, "TrackType", "road course");
        Line(1, "TrackDirection", "neutral");
        Line(1, "SubSessionID", eventNumber);
        Line(1, "Official", info.Rules.Official ? 1 : 0);
        Line(1, "SimMode", isFile ? "replay" : "full");
        Line(1, "TeamRacing", info.Rules.TeamRacing ? 1 : 0);
        Line(1, "BuildVersion", isFile ? "" : "2026.12.16.02");
        Line(1, "WeekendOptions");
        Line(2, "CourseCautions", "local");
        Line(2, "IsFixedSetup", 0);
        Line(2, "IncidentLimit", Limit(info.Rules.IncidentDisqualifyAt));
        Line(2, "IncidentWarningInitialLimit", Limit(info.Rules.IncidentPenaltyAt));
        Line(2, "IncidentWarningSubsequentLimit", Limit(info.Rules.IncidentPenaltyEvery));
        Line(2, "FastRepairsLimit", Limit(info.Rules.FastRepairs));
        Line(1, "AltAssetTag", info.Rules.SeriesTag);
        text.Append('\n');
        Line(0, "SessionInfo");
        Line(1, "CurrentSessionNum", session);
        Line(1, "Sessions");
        foreach (var item in info.Sessions)
        {
            Line(1, "- SessionNum", item.Index);
            Line(3, "SessionLaps", Limit(item.LapLimit));
            Line(3, "SessionTime", double.IsNaN(item.TimeLimit) ? "unlimited" : $"{item.TimeLimit:F4} sec");
            // Line(3, "SessionType", item.Kind switch { SessionKind.Race => "Race", SessionKind.Qualifying => "Lone Qualify", SessionKind.Testing => "Offline Testing", _ => "Practice" });  // 261226-111726 CLA
            Line(3, "SessionType", item.Kind switch { SessionKind.Race => "Race", SessionKind.Qualifying => item.Alone ? "Lone Qualify" : "Open Qualify", SessionKind.Testing => "Offline Testing", _ => "Practice" });  // 261226-111726 CLA
            Line(3, "SessionTrackRubberState", "moderate usage");
            Line(3, "SessionName", Quote(item.Name));
            Line(3, "ResultsPositions");
            for (var i = 0; results && item.Index == session && i < frame.CarCount; i++)
            {
                ref readonly var car = ref frame.Cars[i];
                if (car.Position <= 0) continue;
                Line(3, "- Position", car.Position);
                Line(5, "ClassPosition", car.ClassPosition - 1);
                Line(5, "CarIdx", i);
                Line(5, "FastestTime", Time(car.BestLap));
                Line(5, "LastTime", Time(car.LastLap));
                Line(5, "LapsComplete", Math.Max(0, car.LapsCompleted));
                Line(5, "ReasonOutStr", "Running");
            }
            Line(3, "ResultsFastestLap");
            Line(3, "- CarIdx", 255);
            Line(5, "FastestTime", -1);
        }
        text.Append('\n');
        Line(0, "CameraInfo");
        Line(1, "Groups");
        Line(1, "- GroupNum", 1);
        Line(3, "GroupName", Quote("Nose"));
        text.Append('\n');
        Line(0, "DriverInfo");
        Line(1, "DriverCarIdx", player);
        Line(1, "DriverCarRedLine", info.PlayerCar.RedlineRpm);
        Line(1, "DriverCarSLShiftRPM", info.PlayerCar.ShiftRpm);
        Line(1, "DriverCarFuelKgPerLtr", info.PlayerCar.FuelKgPerLitre);
        Line(1, "DriverCarFuelMaxLtr", info.PlayerCar.TankLitres);
        Line(1, "DriverCarMaxFuelPct", "1.000");
        Line(1, "DriverCarGearNumForward", info.PlayerCar.ForwardGears);
        Line(1, "DriverPitTrkPct", info.Track.PitStallFraction);
        Line(1, "DriverSetupName", isFile ? "INVALID_LOADTYPE" : info.PlayerCar.SetupName);
        Line(1, "DriverSetupIsModified", info.PlayerCar.SetupModified ? 1 : 0);
        Line(1, "DriverSetupPassedTech", 1);
        Line(1, "DriverTires");
        for (var i = 0; i < info.PlayerCar.TyreMarks.Count; i++)
        {
            Line(1, "- TireIndex", i);
            Line(3, "TireCompoundType", Quote(info.PlayerCar.TyreMarks[i] switch { 'W' => "Wet", 'S' => "Soft", 'M' => "Medium", _ => "Hard" }));
        }
        Line(1, "Drivers");
        foreach (var driver in info.Drivers)
        {
            if (driver is null) continue;
            Line(1, "- CarIdx", driver.CarIndex);
            Line(3, "UserName", Quote(driver.Name));
            Line(3, "UserID", driver.DriverId > 0 ? driver.DriverId : -1);
            Line(3, "TeamID", info.Rules.TeamRacing ? 5000 + driver.CarIndex : 0);
            Line(3, "TeamName", Quote(driver.TeamName));
            Line(3, "CarNumber", $"\"{driver.CarNumber}\"");
            Line(3, "CarPath", Quote(driver.CarPath));
            Line(3, "CarClassID", driver.ClassId);
            Line(3, "CarID", 100 + driver.ClassId);
            Line(3, "CarIsPaceCar", driver.IsPaceCar ? 1 : 0);
            Line(3, "CarIsAI", driver.IsAi ? 1 : 0);
            Line(3, "CarScreenName", Quote(driver.CarName + " long"));
            Line(3, "CarScreenNameShort", Quote(driver.CarName));
            Line(3, "CarClassShortName", isFile ? "" : Quote(driver.ClassName));
            Line(3, "CarClassRelSpeed", isFile ? 0 : driver.ClassSpeed);
            Line(3, "CarClassColor", $"0x{driver.ClassColor:x6}");
            Line(3, "CarClassEstLapTime", isFile ? "1.0000" : $"{driver.ReferenceLap:F4}");
            Line(3, "IRating", Math.Max(0, driver.Rating));
            Line(3, "LicString", driver.Licence);
            Line(3, "LicColor", $"0x{driver.LicenceColor:x6}");
            Line(3, "IsSpectator", driver.IsSpectator ? 1 : 0);
            Line(3, "FlairID", 168);
            Line(3, "TeamIncidentCount", -1);
        }
        text.Append('\n');
        Line(0, "SplitTimeInfo");
        Line(1, "Sectors");
        for (var i = 0; i < info.Track.SectorStarts.Count; i++)
        {
            Line(1, "- SectorNum", i);
            Line(3, "SectorStartPct", $"{info.Track.SectorStarts[i]:F6}");
        }
        if (isFile) return text.Append("\n...\n").ToString();
        text.Append('\n');
        Line(0, "CarSetup");
        Line(1, "UpdateCount", 3);
        Line(1, "Chassis");
        Line(2, "LeftFront");
        Line(3, "CornerWeight", "2822 N");
        Line(3, "Camber", "-2.9 deg");
        Line(2, "Rear");
        Line(3, "WingAngle", "10 deg");
        return text.Append("\n...\n").ToString();

        static string Limit(int value) => value > 0 ? value.ToString(CultureInfo.InvariantCulture) : "unlimited";
        static string Time(float value) => float.IsNaN(value) ? "-1.0000" : value.ToString("F4", CultureInfo.InvariantCulture);
    }
}
