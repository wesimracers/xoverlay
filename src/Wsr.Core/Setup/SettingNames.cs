namespace Wsr.Core.Setup;

/// <summary>What kind of thing a line of the garage is.</summary>
internal enum LineKind : byte
{
    /// <summary>We do not know this line: it is shown, but nobody gives advice on it.</summary>
    Unknown,
    /// <summary>The driver sets it.</summary>
    Setting,
    /// <summary>The game works it out from the settings: it changes by itself and nobody can set it.</summary>
    Reading,
    /// <summary>Belongs to the drive and not to the setup: fuel, tyre compound, stops.</summary>
    Drive,
    /// <summary>Lights, colours, dash pages.</summary>
    Looks,
}

/// <summary>Groups in the order in which they are worth testing when nothing is known about the car.</summary>
internal enum Area : byte { Wing, RideHeight, Bars, Differential, Springs, Dampers, Alignment, Brakes, Cockpit, Other, Pressure }

/// <summary>Where on the car. The order of the wheels is that of <see cref="Model.Wheel"/>.</summary>
internal enum Corner4 : byte { LeftFront, RightFront, LeftRear, RightRear, Whole }

/// <param name="Id">The stable name of <see cref="SettingFacts.Id"/>, without the side: both front springs are "front-spring". Empty when unknown.</param>
/// <param name="Name">"Front spring".</param>
/// <param name="Up">What a higher number means where its unit is a real one, for example "stiffer" for N/mm.</param>
internal readonly record struct LineMeaning(LineKind Kind, string Id, string Name, Area Area, Corner4 Place, string Up = "", string Down = "")
{
    public static readonly LineMeaning Nothing = new(LineKind.Looks, "", "", Area.Other, Corner4.Whole);
}

/// <summary>
/// The games call the same thing by many names, and iRacing renames them from season to season. So a line is recognised by
/// the last word of its path; front, rear, left and right come from the word itself or from its section.
/// </summary>
internal static class SettingNames
{
    /// <summary>The names on the right are the last words of the paths, iRacing's first, then LMU's. {} in an id or name = front or rear.</summary>
    private static readonly (string Id, string Name, Area Area, string Up, string Down, string Leaves)[] Settings =
    [
        ("rear-wing", "Rear wing", Area.Wing, "more wing", "less wing", "RearWingAngle WingAngle WingSetting RearWingSetting RW"),
        ("front-wing", "Front wing", Area.Wing, "more wing", "less wing", "FrontWingAngle FrontFlapAngle FrontFlapOffset FW"),
        ("rear-flap", "Rear wing flap", Area.Wing, "more wing", "less wing", "RearWingFlapAngle"),
        ("dive-planes", "Front dive planes", Area.Wing, "", "", "FrontDivePlanes OfDivePlanes FenderFlare"),
        ("wing-gurney", "Wing gurney", Area.Wing, "", "", "WingGurneySetting WingGurney"),
        ("deck-gurney", "Deck gurney", Area.Wing, "", "", "DeckGurneySetting DeckGurney"),
        ("downforce-trim", "Downforce trim", Area.Wing, "", "", "DownforceTrim AeroPackage"),
        ("{}-ride-height", "{} ride height", Area.RideHeight, "higher", "lower", "RideHeight"),
        ("{}-pushrod", "{} pushrod", Area.RideHeight, "", "", "PushrodLengthOffset PushrodLengthDelta PushrodLengthAdj FrontPushrodLength RearPushrodLength"),
        ("{}-heave-spring", "{} heave spring", Area.RideHeight, "stiffer", "softer", "HeaveSpring HeaveSpringRate"),
        ("{}-heave-spring", "{} third spring", Area.RideHeight, "stiffer", "softer", "ThirdSpring ThirdSpringRate Front3rdSpring Rear3rdSpring"),
        ("{}-heave-perch", "{} heave perch", Area.RideHeight, "", "", "HeavePerchOffset HeaveSpringGap"),
        ("{}-heave-perch", "{} third perch", Area.RideHeight, "", "", "ThirdPerchOffset ThirdSpringGap"),
        ("{}-third-pin", "{} third pin", Area.RideHeight, "", "", "ThirdPinLength"),
        ("{}-heave-packer", "{} third packer", Area.RideHeight, "more", "less", "Front3rdPacker Rear3rdPacker"),
        ("{}-roll-spring", "{} roll spring", Area.Bars, "stiffer", "softer", "RollSpring"),
        ("{}-roll-perch", "{} roll perch", Area.Bars, "", "", "RollPerchOffset"),
        ("{}-bar", "{} anti-roll bar", Area.Bars, "", "", "ArbBlades ArbAdj ArbSetting FarbBlades RarbBlades FarbSetting RarbSetting FarbRate RarbRate ArbBladePosition FrontAntiSway RearAntiSway"),
        ("{}-bar-size", "{} anti-roll bar size", Area.Bars, "stiffer", "softer", "ArbSize ArbOptions ArbStiffness FarbConnection RarbConnection"),
        ("diff-preload", "Differential preload", Area.Differential, "more", "less", "Preload DiffPreload"),
        ("front-diff-preload", "Front differential preload", Area.Differential, "more", "less", "FrontDiffPreload"),
        ("diff-ramps", "Differential ramps", Area.Differential, "", "", "CoastDriveRampAngles DiffRampAngles DriveCoastRampAngles CoastDriveRampOptions"),
        ("diff-coast", "Differential coast side", Area.Differential, "", "", "DiffCoastRampAngle DiffCoast"),
        ("diff-drive", "Differential power side", Area.Differential, "", "", "DiffDriveRampAngle DiffPower"),
        ("front-diff-coast", "Front differential coast side", Area.Differential, "", "", "FrontDiffCoast"),
        ("front-diff-drive", "Front differential power side", Area.Differential, "", "", "FrontDiffPower"),
        ("diff-plates", "Differential friction plates", Area.Differential, "more", "fewer", "ClutchFrictionPlates ClutchFrictionFaces FrictionFaces DiffFrictionFaces DiffClutchPlates DiffClutches"),
        ("{}-spring", "{} spring", Area.Springs, "stiffer", "softer", "SpringRate Spring"),
        ("{}-perch", "{} spring perch", Area.Springs, "", "", "SpringPerchOffset"),
        ("{}-torsion-bar", "{} torsion bar", Area.Springs, "stiffer", "softer", "TorsionBarOD TorsionBarSize"),
        ("{}-torsion-turns", "{} torsion bar turns", Area.Springs, "", "", "TorsionBarTurns"),
        ("{}-bump-gap", "{} bump rubber gap", Area.Springs, "larger", "smaller", "BumpRubberGap"),
        ("{}-packer", "{} packer", Area.Springs, "more", "less", "Packer"),
        ("{}-tender-spring", "{} tender spring", Area.Springs, "stiffer", "softer", "TenderSpring"),
        ("{}-tender-travel", "{} tender travel", Area.Springs, "more", "less", "TenderTravel"),
        ("{}-heave-tender-spring", "{} third tender spring", Area.Springs, "stiffer", "softer", "Front3rdTenderSpring Rear3rdTenderSpring"),
        ("{}-heave-tender-travel", "{} third tender travel", Area.Springs, "more", "less", "Front3rdTenderTravel Rear3rdTenderTravel"),
        ("{}-slow-bump", "{} slow bump", Area.Dampers, "", "", "LsCompDamping LowSpeedCompressionDamping BumpStiffness SlowBump"),
        ("{}-fast-bump", "{} fast bump", Area.Dampers, "", "", "HsCompDamping HighSpeedCompressionDamping FastBump"),
        ("{}-bump-slope", "{} fast bump slope", Area.Dampers, "", "", "HsCompDampSlope HsDampSlope"),
        ("{}-slow-rebound", "{} slow rebound", Area.Dampers, "", "", "LsRbdDamping LowSpeedReboundDamping ReboundStiffness SlowRebound"),
        ("{}-fast-rebound", "{} fast rebound", Area.Dampers, "", "", "HsRbdDamping HighSpeedReboundDamping FastRebound"),
        ("{}-slow-damping", "{} slow damping", Area.Dampers, "", "", "LsDamping"),
        ("{}-fast-damping", "{} fast damping", Area.Dampers, "", "", "HsDamping"),
        ("{}-heave-slow-bump", "{} third slow bump", Area.Dampers, "", "", "Front3rdSlowBump Rear3rdSlowBump"),
        ("{}-heave-fast-bump", "{} third fast bump", Area.Dampers, "", "", "Front3rdFastBump Rear3rdFastBump"),
        ("{}-heave-slow-rebound", "{} third slow rebound", Area.Dampers, "", "", "Front3rdSlowRebound Rear3rdSlowRebound"),
        ("{}-heave-fast-rebound", "{} third fast rebound", Area.Dampers, "", "", "Front3rdFastRebound Rear3rdFastRebound"),
        ("{}-camber", "{} camber", Area.Alignment, "less camber", "more camber", "Camber"),
        ("{}-toe", "{} toe", Area.Alignment, "more toe-in", "more toe-out", "ToeIn TotalToeIn FrontToeIn RearToeIn"),
        ("caster", "Caster", Area.Alignment, "more", "less", "Caster LeftCaster RightCaster"),
        ("brake-bias", "Brake bias", Area.Brakes, "more to the front", "more to the rear", "BrakePressureBias RearBrake"),
        ("brake-bias-target", "Brake bias target", Area.Brakes, "more to the front", "more to the rear", "BrakeBiasTarget"),
        ("brake-bias-migration", "Brake bias migration", Area.Brakes, "", "", "BrakeBiasMigration BiasMigration BrakeMigration"),
        ("brake-migration-gain", "Brake migration gain", Area.Brakes, "", "", "BiasMigrationGain"),
        ("brake-pressure", "Brake pressure", Area.Brakes, "more", "less", "BrakePressure"),
        ("brake-pads", "Brake pads", Area.Brakes, "", "", "PadCompound BrakePads BrakePad"),
        ("front-master-cylinder", "Front master cylinder", Area.Brakes, "larger", "smaller", "FrontMasterCyl"),
        ("rear-master-cylinder", "Rear master cylinder", Area.Brakes, "larger", "smaller", "RearMasterCyl"),
        ("brake-pedal-ratio", "Brake pedal ratio", Area.Brakes, "", "", "BrakePedalRatio"),
        ("front-brake-duct", "Front brake duct", Area.Brakes, "", "", "BrakeDuct"),
        ("rear-brake-duct", "Rear brake duct", Area.Brakes, "", "", "BrakeDuctRear"),
        ("traction-control", "Traction control", Area.Cockpit, "", "", "TcSetting TractionControlSetting TractionControl Tc1_Long TractionControlMap"),
        ("traction-control-gain", "Traction control gain", Area.Cockpit, "", "", "TractionControlGain Tc2_Lat TCPowerCutMap"),
        ("traction-control-slip", "Traction control slip", Area.Cockpit, "", "", "TractionControlSlip TCSlipAngleMap"),
        ("abs", "ABS", Area.Cockpit, "", "", "AbsSetting AntiLockBrakeSetting AntilockBrakeSystemMap"),
        ("stability-control", "Stability control", Area.Cockpit, "", "", "DscSetting AbsTcEscSetting"),
        ("throttle-shape", "Throttle shape", Area.Cockpit, "", "", "ThrottleShape ThrottleShapeSetting ThrottleResponse ThrottleSetting"),
        ("engine-map", "Engine map", Area.Cockpit, "", "", "EngineMapSetting FdsSetting EngineMixture"),
        ("engine-boost", "Engine boost", Area.Cockpit, "", "", "EngineBoost"),
        ("engine-braking", "Engine braking", Area.Cockpit, "", "", "EngineBrakingMap"),
        ("power-steering", "Power steering", Area.Cockpit, "", "", "PowerSteeringAssist EpasSetting"),
        ("hybrid", "Hybrid mode", Area.Cockpit, "", "", "MguKDeployMode HybridRearDriveEnabled"),
        ("hybrid-corner-share", "Hybrid drive in corners", Area.Cockpit, "more", "less", "HybridRearDriveCornerPct"),
        ("regeneration", "Energy recovery", Area.Cockpit, "more", "less", "RegenerationMap"),
        ("electric-motor", "Electric motor", Area.Cockpit, "more", "less", "ElectricMotorMap"),
        ("steering-lock", "Steering lock", Area.Other, "", "", "SteerLock SteeringRatio SteeringPinion"),
        ("gears", "Gears", Area.Other, "", "", "GearStack RatioSet FinalDrive SixthGear Gear1 Gear2 Gear3 Gear4 Gear5 Gear6 Gear7 Gear8 Gear9"),
        ("rev-limit", "Rev limit", Area.Other, "higher", "lower", "RevLimit"),
        ("water-radiator", "Water radiator", Area.Other, "", "", "WaterRadiator"),
        ("oil-radiator", "Oil radiator", Area.Other, "", "", "OilRadiator"),
        ("track-bar", "Track bar", Area.Other, "higher", "lower", "TrackBarHeight LeftTrackBar RightTrackBar"),
        ("{}-tyre-pressure", "{} tyre pressure", Area.Pressure, "higher", "lower", "StartingPressure Pressure"),
    ];

    private const string
        Readings = "CornerWeight CrossWeight NoseWeight FWtdist XWt LastHotPressure LastTemps LastTempsOMI LastTempsIMO TreadRemaining DownforceBalance FrontDownforce LD FrontRhAtSpeed RearRhAtSpeed DragTrim BalanceTrim Efficiency "
            + "CenterFrontSplitterHeight FrontSplitterHeight",
        Drives = "FuelTarget FuelLowWarning FuelCapacity VirtualEnergy NumPitstops Pitstop1 Pitstop2 Pitstop3",
        Pictures = "DashDisplayPage DisplayPage RoofIdLightColor HeadlightColorId HeadlightLedColor NightLedStrips NightLedStripColor EnduranceLights LeftSideLedStrips RightSideLedStrips GearAutoUpShift GearAutoDownShift Notes Symmetric";

    private static readonly Dictionary<string, int> Known = Settings.SelectMany((entry, i) => entry.Leaves.Split(' ').Select(leaf => (leaf, i))).ToDictionary(pair => pair.leaf, pair => pair.i);
    private static readonly Dictionary<string, LineKind> Others = new (LineKind Kind, string Leaves)[] { (LineKind.Reading, Readings), (LineKind.Drive, Drives), (LineKind.Looks, Pictures) }
        .SelectMany(group => group.Leaves.Split(' ').Select(leaf => (leaf, group.Kind))).ToDictionary(pair => pair.leaf, pair => pair.Kind);

    /// <summary>The name of a setting for people, for example of what the car library recommends to test. The id itself when unknown.</summary>
    public static string NameOf(string id)
    {
        var (front, rear) = (id.StartsWith("front-", StringComparison.Ordinal), id.StartsWith("rear-", StringComparison.Ordinal));
        var common = front ? "{}" + id[5..] : rear ? "{}" + id[4..] : id;
        foreach (var entry in Settings)
            if (entry.Id == id || entry.Id == common) return entry.Name.Replace("{}", front ? "Front" : "Rear", StringComparison.Ordinal);
        // Heave and roll dampers have the names of the ordinary ones, with a word in between.
        foreach (var kind in (string[])["heave", "roll"])
            if (id.Contains($"-{kind}-", StringComparison.Ordinal) && id.Replace($"-{kind}-", "-", StringComparison.Ordinal) is var plain && NameOf(plain) is var name && name != plain) return name.Insert(name.IndexOf(' ', StringComparison.Ordinal), " " + kind);
        return id;
    }

    /// <summary>The name in the middle of a sentence: "rear wing", but "ABS".</summary>
    public static string InSentence(string name) => name.Length > 1 && char.IsUpper(name[1]) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <param name="isThere">Whether the setup has this path too. GT3 cars show a bump rubber gap where the ride height can be set, all others only show the height.</param>
    public static LineMeaning Of(string path, Func<string, bool> isThere)
    {
        var split = path.LastIndexOf('/');
        var (section, leaf) = (split < 0 ? "" : path[..split], path[(split + 1)..]);
        var place = PlaceOf(section, leaf);
        var front = IsFront(section, leaf, place);
        if (leaf is "FuelLevel" or "Fuel") return new LineMeaning(LineKind.Drive, SetupDifference.Fuel, "Fuel", Area.Other, Corner4.Whole);
        if (leaf is "TireType") return new LineMeaning(LineKind.Drive, SetupDifference.Tyres, "Tyres", Area.Other, place);
        if (leaf is "Compound" or "FrontTireCompound" or "RearTireCompound") return new LineMeaning(LineKind.Drive, SetupDifference.Tyres, $"{End()} tyres", Area.Other, place);
        if (Others.TryGetValue(leaf, out var kind)) return Plain(kind);
        if (leaf.EndsWith("Defl", StringComparison.Ordinal) || leaf.StartsWith("SpeedIn", StringComparison.Ordinal)) return Plain(LineKind.Reading);
        // The calculator page repeats the wing; its heights are only questions to the calculator.
        if (section.Contains("Calc", StringComparison.Ordinal) && !leaf.Contains("Wing", StringComparison.Ordinal)) return Plain(LineKind.Reading);
        if (!Known.TryGetValue(leaf, out var at)) return Plain(LineKind.Unknown);
        var (id, name, area, up, down, _) = Settings[at];
        if (leaf == "Preload" && section.EndsWith("FrontDiffSpec", StringComparison.Ordinal)) (id, name) = ("front-diff-preload", "Front differential preload");
        // The Porsche 963 has both: the setting is the size, the other one the fine adjustment.
        if (leaf == "ArbSetting" && isThere($"{section}/ArbAdj")) (id, name) = ("{}-bar-size", "{} anti-roll bar size");
        var third = section.EndsWith("Heave", StringComparison.Ordinal) || section.EndsWith("3Rd", StringComparison.Ordinal);
        if (area == Area.Dampers && (third || section.EndsWith("Roll", StringComparison.Ordinal)))
            (id, name) = third ? (id.Replace("{}", "{}-heave", StringComparison.Ordinal), name.Replace("{}", "{} heave", StringComparison.Ordinal)) : (id.Replace("{}", "{}-roll", StringComparison.Ordinal), name.Replace("{}", "{} roll", StringComparison.Ordinal));
        if (id == "gears") name = Words(leaf);
        (id, name) = (id.Replace("{}", front ? "front" : "rear", StringComparison.Ordinal), name.Replace("{}", End(), StringComparison.Ordinal));
        var isReading = leaf == "RideHeight" && char.IsAsciiLetterLower(section[^1]) && !isThere($"{section}/BumpRubberGap");
        return new LineMeaning(isReading ? LineKind.Reading : LineKind.Setting, id, name, area, place, up, down);

        LineMeaning Plain(LineKind of) => new(of, "", place == Corner4.Whole ? Words(leaf) : $"{End()} {Words(leaf, begins: false)}", Area.Other, place);

        string End() => place switch { Corner4.LeftFront => "Left front", Corner4.RightFront => "Right front", Corner4.LeftRear => "Left rear", Corner4.RightRear => "Right rear", _ => front ? "Front" : "Rear" };
    }

    /// <summary>LMU writes its sections in capitals, iRacing "LeftFrontTire" or "RightRearDamper".</summary>
    private static Corner4 PlaceOf(string section, string leaf)
    {
        var last = section[(section.LastIndexOf('/') + 1)..];
        if (last is "FRONTLEFT" || last.StartsWith("LeftFront", StringComparison.Ordinal) || last is "LEFTFENDER" || leaf is "LeftCaster") return Corner4.LeftFront;
        if (last is "FRONTRIGHT" || last.StartsWith("RightFront", StringComparison.Ordinal) || last is "RIGHTFENDER" || leaf is "RightCaster") return Corner4.RightFront;
        if (last is "REARLEFT" || last.StartsWith("LeftRear", StringComparison.Ordinal) || leaf is "LeftTrackBar") return Corner4.LeftRear;
        return last is "REARRIGHT" || last.StartsWith("RightRear", StringComparison.Ordinal) || leaf is "RightTrackBar" ? Corner4.RightRear : Corner4.Whole;
    }

    private static bool IsFront(string section, string leaf, Corner4 place)
    {
        if (place != Corner4.Whole) return place is Corner4.LeftFront or Corner4.RightFront;
        if (leaf.StartsWith("Front", StringComparison.Ordinal) || leaf.StartsWith("Farb", StringComparison.Ordinal)) return true;
        if (leaf.StartsWith("Rear", StringComparison.Ordinal) || leaf.StartsWith("Rarb", StringComparison.Ordinal)) return false;
        return section[(section.LastIndexOf('/') + 1)..].StartsWith("Front", StringComparison.Ordinal);
    }

    /// <summary>"TrackBarHeight" becomes "Track bar height", "CGHeight" becomes "CG height".</summary>
    private static string Words(string leaf, bool begins = true)
    {
        var words = new System.Text.StringBuilder();
        for (var i = 0; i < leaf.Length; i++)
        {
            var (afterCapital, beforeSmall) = (i > 0 && char.IsUpper(leaf[i - 1]), i + 1 < leaf.Length && char.IsLower(leaf[i + 1]));
            if (i > 0 && char.IsUpper(leaf[i]) && (!afterCapital || beforeSmall)) words.Append(' ');
            var staysLarge = (i == 0 && begins) || (i + 1 < leaf.Length ? !beforeSmall : afterCapital);
            words.Append(staysLarge ? leaf[i] : char.ToLowerInvariant(leaf[i]));
        }
        return words.ToString();
    }
}
