using System.Text;
using System.Text.Json;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// LMU's garage setups: the text files with the ending ".svm", and the same setup as LMU's recordings keep it. Both become
/// one sheet with the same names, "SUSPENSION/FrontAntiSway", so that they can be compared.
/// </summary>
public static class SvmFile
{
    private const string Ending = "Setting";
    /// <summary>The sections of the wheels, in our order.</summary>
    internal static readonly string[] Wheels = ["FRONTLEFT", "FRONTRIGHT", "REARLEFT", "REARRIGHT"];

    /// <summary>What belongs to the race and not to the setup: a change here is no change of the setup.</summary>
    public static bool IsRaceChoice(string key) => key is "GENERAL/Fuel" or "GENERAL/FuelCapacity" or "GENERAL/VirtualEnergy" || key.StartsWith("GENERAL/NumPitstops", StringComparison.Ordinal)
        || key.StartsWith("GENERAL/Pitstop", StringComparison.Ordinal) || key.EndsWith("Compound", StringComparison.Ordinal);

    /// <summary>Null when it is no setup file.</summary>
    /// <param name="name">What to call it, usually the file name.</param>
    public static SetupSheet? Read(ReadOnlySpan<byte> file, string name)
    {
        var values = new Dictionary<string, string>();
        var positions = new Dictionary<string, SettingPosition>();
        var (car, section) = ("", "");
        foreach (var range in file.Split((byte)'\n'))
        {
            // A line that begins with // is a remark, or a setting left at its start value. One remark holds the user's folders.
            var line = file[range].Trim("\r \t"u8);
            if (line.IsEmpty || line.StartsWith("//"u8)) continue;
            if (line[0] == '[' && line[^1] == ']') section = Encoding.ASCII.GetString(line[1..^1]);
            else if (line.IndexOf((byte)'=') is > 0 and var sign) ReadLine(Raw.Decode(line[..sign]), Raw.Decode(line[(sign + 1)..]));
        }
        return values.Count > 0 ? new SetupSheet(car, name, 0, values) { Positions = positions } : null;

        void ReadLine(string item, string value)
        {
            if (item == "VehicleClassSetting") car = CarIn(value.Trim('"'));
            // The section BASIC repeats some settings as numbers without a meaning.
            if (section is "" or "BASIC" || !item.EndsWith(Ending, StringComparison.Ordinal)) return;
            var key = $"{section}/{item[..^Ending.Length]}";
            var split = value.IndexOf("//", StringComparison.Ordinal);
            values[key] = split < 0 ? value : value[(split + 2)..].Trim();
            if (int.TryParse(split < 0 ? value : value[..split], out var position)) positions[key] = new SettingPosition(position);
        }
    }

    /// <summary>"GT3 McLaren_720S_LMGT3_Evo WEC2025": the words come in any order, only the car's name has an underscore.</summary>
    private static string CarIn(string text) => Array.Find(text.Split(' '), word => word.Contains('_') && !word.StartsWith("LMP2_", StringComparison.Ordinal)) ?? text;

    /// <summary>The setup out of a recording, with the limits of every setting. Null when LMU has not written it.</summary>
    public static SetupSheet? ReadRecorded(string json, string car, string name)
    {
        using var setup = JsonDocument.Parse(json);
        if (setup.RootElement.ValueKind != JsonValueKind.Object) return null;
        var values = new Dictionary<string, string>();
        var positions = new Dictionary<string, SettingPosition>();
        foreach (var entry in setup.RootElement.EnumerateObject())
        {
            var item = entry.Value;
            if (item.ValueKind != JsonValueKind.Object || Whole(item, "value") is not { } position || !item.TryGetProperty("stringValue", out var text) || text.ValueKind != JsonValueKind.String) continue;
            // What a car does not have is listed all the same.
            if (IsFalse(item, "available")) continue;
            var key = KeyOf(entry.Name);
            values[key] = text.GetString()!;
            // The highest number is one too high in the file: it counts the positions.
            positions[key] = new SettingPosition(position, Whole(item, "minValue") ?? -1, Whole(item, "maxValue") is { } count ? Math.Max(count - 1, position) : -1, Locked: IsFalse(item, "isFreeSetting"));
        }
        return values.Count > 0 ? new SetupSheet(car, name, 0, values) { Positions = positions } : null;

        static int? Whole(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var whole) ? whole : null;

        static bool IsFalse(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.False;
    }

    /// <summary>The recording has names of its own: "WM_CAMBER-W_FL" is the line "Camber" in the section "FRONTLEFT".</summary>
    private static string KeyOf(string name)
    {
        if (name.StartsWith("WM_", StringComparison.Ordinal) && name.LastIndexOf("-W_", StringComparison.Ordinal) is > 0 and var wheel)
        {
            var section = name[(wheel + 3)..] switch { "FL" => Wheels[0], "FR" => Wheels[1], "RL" => Wheels[2], "RR" => Wheels[3], var other => other };
            return $"{section}/{WheelNames.GetValueOrDefault(name[3..wheel], name[3..wheel])}";
        }
        return Names.TryGetValue(name.StartsWith("VM_", StringComparison.Ordinal) ? name[3..] : name, out var key) ? key : $"OTHER/{name}";
    }

    private static readonly Dictionary<string, string> WheelNames = new()
    {
        ["CAMBER"] = "Camber", ["PRESSURE"] = "Pressure", ["PACKERS"] = "Packer", ["SPRING"] = "Spring", ["TENDERSPRING"] = "TenderSpring", ["TENDERSPRINGTRAVEL"] = "TenderTravel",
        ["SRUBBER"] = "SpringRubber", ["RIDEHEIGHT"] = "RideHeight", ["SLOWBUMP"] = "SlowBump", ["FASTBUMP"] = "FastBump", ["SLOWREBOUND"] = "SlowRebound", ["FASTREBOUND"] = "FastRebound",
        ["BRAKEDISC"] = "BrakeDisc", ["BRAKEPAD"] = "BrakePad", ["COMPOUND"] = "Compound",
    };

    private static readonly Dictionary<string, string> Names = BuildNames();

    private static Dictionary<string, string> BuildNames()
    {
        var names = new Dictionary<string, string>
        {
            ["WEIGHT_VERTICAL"] = "GENERAL/CGHeight", ["WEIGHT_LATERAL"] = "GENERAL/CGRight", ["WEIGHT_DISTRIB"] = "GENERAL/CGRear", ["WEIGHT_WEDGE"] = "GENERAL/Wedge",
            ["FUEL_LEVEL"] = "GENERAL/Fuel", ["FUEL_CAPACITY"] = "GENERAL/FuelCapacity", ["VIRTUAL_ENERGY"] = "GENERAL/VirtualEnergy", ["NUM_PITSTOPS"] = "GENERAL/NumPitstops",
            ["PITSTOP_1"] = "GENERAL/Pitstop1", ["PITSTOP_2"] = "GENERAL/Pitstop2", ["PITSTOP_3"] = "GENERAL/Pitstop3",
            ["LEFT_FENDER_FLARE"] = "LEFTFENDER/FenderFlare", ["RIGHT_FENDER_FLARE"] = "RIGHTFENDER/FenderFlare", ["FRONT_WING"] = "FRONTWING/FW", ["REAR_WING"] = "REARWING/RW",
            ["WATER_RADIATOR"] = "BODYAERO/WaterRadiator", ["OIL_RADIATOR"] = "BODYAERO/OilRadiator", ["BRAKE_DUCTS"] = "BODYAERO/BrakeDuct", ["BRAKE_DUCTS_REAR"] = "BODYAERO/BrakeDuctRear",
            ["LEFT_CASTER"] = "SUSPENSION/LeftCaster", ["RIGHT_CASTER"] = "SUSPENSION/RightCaster", ["LEFT_TRACK_BAR"] = "SUSPENSION/LeftTrackBar", ["RIGHT_TRACK_BAR"] = "SUSPENSION/RightTrackBar",
            ["STEER_LOCK"] = "CONTROLS/SteerLock", ["BRAKE_BALANCE"] = "CONTROLS/RearBrake", ["BRAKE_MIGRATION"] = "CONTROLS/BrakeMigration", ["BRAKE_PRESSURE"] = "CONTROLS/BrakePressure",
            ["HANDFRONTBRAKE_PRESSURE"] = "CONTROLS/HandfrontbrakePress", ["HANDBRAKE_PRESSURE"] = "CONTROLS/HandbrakePress", ["TRACTION_CONTROL"] = "CONTROLS/TC", ["ANTILOCK_BRAKES"] = "CONTROLS/ABS",
            ["TRACTIONCONTROLMAP"] = "CONTROLS/TractionControlMap", ["TRACTIONCONTROLPOWERCUTMAP"] = "CONTROLS/TCPowerCutMap", ["TRACTIONCONTROLSLIPANGLEMAP"] = "CONTROLS/TCSlipAngleMap",
            ["ANTILOCKBRAKESYSTEMMAP"] = "CONTROLS/AntilockBrakeSystemMap", ["REV_LIMITER"] = "ENGINE/RevLimit", ["ENGINE_BOOST"] = "ENGINE/EngineBoost", ["REGEN_LEVEL"] = "ENGINE/RegenerationMap",
            ["ELECTRIC_MOTOR_MAP"] = "ENGINE/ElectricMotorMap", ["ENGINE_MIXTURE"] = "ENGINE/EngineMixture", ["ENGINE_BRAKEMAP"] = "ENGINE/EngineBrakingMap",
            ["GEAR_FINAL"] = "DRIVELINE/FinalDrive", ["GEAR_REVERSE"] = "DRIVELINE/Reverse", ["RATIO_SET"] = "DRIVELINE/RatioSet", ["TORQUE_SPLIT"] = "DRIVELINE/RearSplit",
            ["GEAR_AUTOUPSHIFT"] = "DRIVELINE/GearAutoUpShift", ["GEAR_AUTODOWNSHIFT"] = "DRIVELINE/GearAutoDownShift",
        };
        for (var gear = 1; gear <= 9; gear++) names[$"GEAR_{gear}"] = $"DRIVELINE/Gear{gear}";
        for (var i = 0; i < 12; i++) names[$"CHASSIS_ADJ_{i:00}"] = $"SUSPENSION/ChassisAdj{i:00}";
        foreach (var (theirs, ours) in ((string, string)[])[("PUMP", "Pump"), ("POWER", "Power"), ("COAST", "Coast"), ("PRELOAD", "Preload")])
            (names[$"DIFF_{theirs}"], names[$"FRONT_DIFF_{theirs}"]) = ($"DRIVELINE/Diff{ours}", $"DRIVELINE/FrontDiff{ours}");
        foreach (var (theirs, ours) in ((string, string)[])[("FRONT", "Front"), ("REAR", "Rear")])
        {
            names[$"{theirs}_TIRE_COMPOUND"] = $"GENERAL/{ours}TireCompound";
            foreach (var (theirItem, item) in ((string, string)[])[("WHEEL_TRACK", "WheelTrack"), ("ANTISWAY", "AntiSway"), ("TOEIN", "ToeIn"), ("TOEOFFSET", "ToeOffset")])
                names[$"{theirs}_{theirItem}"] = $"SUSPENSION/{ours}{item}";
            foreach (var theirItem in (string[])["PACKERS", "SPRING", "TENDERSPRING", "TENDERSPRINGTRAVEL", "SLOWBUMP", "FASTBUMP", "SLOWREBOUND", "FASTREBOUND"])
                names[$"{theirs}_3RD_{theirItem}"] = $"SUSPENSION/{ours}3rd{WheelNames[theirItem]}";
        }
        return names;
    }
}
