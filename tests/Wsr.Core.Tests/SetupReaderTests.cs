using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Tests;

public sealed class SetupReaderTests
{
    [Theory]
    [InlineData("-21.5 mm", -21.5f, "mm", 1)]
    [InlineData("120 N/mm", 120f, "N/mm", 0)]
    [InlineData("+0.1 mm", 0.1f, "mm", 1)]
    [InlineData("51.00%", 51f, "%", 2)]
    [InlineData("0.088 Turns", 0.088f, "Turns", 3)]
    [InlineData("4 (TC B)", 4f, "", 0)]
    [InlineData("8 (EPAS)", 8f, "", 0)]
    [InlineData("13.2 mm 82.5 mm", 13.2f, "mm", 1)]
    [InlineData("76C, 83C, 85C", 76f, "C", 0)]
    [InlineData("-4.0 deg", -4f, "deg", 1)]
    [InlineData("9 degrees", 9f, "deg", 0)]
    [InlineData("-4.0°", -4f, "deg", 1)]
    [InlineData("9.5°", 9.5f, "deg", 1)]
    [InlineData("\u22122.9 deg", -2.9f, "deg", 1)]
    [InlineData("D3", 3f, "", 0)]
    [InlineData("P1 (morbida)", 1f, "", 0)]
    [InlineData("Position 5", 5f, "", 0)]
    [InlineData("516° (19.7°)", 516f, "deg", 0)]
    [InlineData("1050 lbf/in", 1050f, "lbf/in", 0)]
    [InlineData("54.0L", 54f, "L", 1)]
    [InlineData("5", 5f, "", 0)]
    public void Every_way_the_games_write_a_number_is_understood(string text, float number, string unit, int decimals) => Assert.Equal((number, unit, decimals), SetupReader.Number(text));

    [Theory]
    [InlineData("Medium")]
    [InlineData("40/65")]
    [InlineData("1-2")]
    [InlineData("Too Low")]
    [InlineData("N/V")]
    [InlineData("")]
    [InlineData("-")]
    public void What_is_no_number_is_no_number(string text) => Assert.True(float.IsNaN(SetupReader.Number(text).Number));

    [Fact]
    public void The_ride_height_is_a_setting_on_a_gt3_and_a_reading_on_a_prototype()
    {
        Assert.All(HeightsOf(SetupStage.Gt3()), line => Assert.Equal(LineKind.Setting, line.Meaning.Kind));
        Assert.All(HeightsOf(SetupStage.Prototype()), line => Assert.Equal(LineKind.Reading, line.Meaning.Kind));
        Assert.All(HeightsOf(SetupStage.Lmu()), line => Assert.Equal(LineKind.Setting, line.Meaning.Kind));

        static IEnumerable<SetupLine> HeightsOf(SetupSheet sheet) => SetupReader.Read(sheet).All.Where(line => line.Meaning.Id.EndsWith("ride-height", StringComparison.Ordinal));
    }

    /// <summary>Sections and last words of the newest garage of 24 iRacing cars and of LMU's setup files. ~ = the game works it out.</summary>
    [Fact]
    public void Every_line_of_every_car_class_has_a_meaning()
    {
        const string garage = """
            TiresAero/AeroSettings: RearWingAngle DownforceTrim! OfDivePlanes WingGurneySetting DeckGurneySetting FrontDivePlanes RearWingFlapAngle
            TiresAero/AeroCalculator: ~FrontRhAtSpeed ~RearRhAtSpeed ~DownforceBalance ~LD ~DragTrim ~Efficiency ~DownforceTrim
            TiresAero/AeroBalanceCalc: ~FrontRhAtSpeed WingSetting ~FrontDownforce
            TiresAero/LeftFrontTire: StartingPressure ~LastHotPressure ~LastTempsOMI ~TreadRemaining
            Chassis/Front: HeaveSpring HeavePerchOffset ~HeaveSpringDefl ~HeaveSliderDefl ArbSize ArbBlades ToeIn PushrodLengthOffset PushrodLengthDelta PushrodLengthAdj PowerSteeringAssist RollSpring RollPerchOffset ~RollDamperDefl ThirdSpring ThirdPerchOffset ThirdPinLength FrontPushrodLength SteeringRatio FarbConnection FarbRate FarbSetting ~CrossWeight ~NoseWeight
            Chassis/FrontBrakesLights: ArbOptions TotalToeIn FrontMasterCyl RearMasterCyl BrakePads BrakePedalRatio FarbBlades ~CenterFrontSplitterHeight ~FrontSplitterHeight ~FWtdist
            Chassis/LeftFront: ~CornerWeight ~RideHeight ~ShockDefl ~TorsionBarDefl TorsionBarTurns TorsionBarOD LsCompDamping HsCompDamping HsCompDampSlope LsRbdDamping HsRbdDamping Camber Caster SpringRate SpringPerchOffset BumpStiffness ReboundStiffness
            Chassis/Rear: ThirdSpring ArbAdj ArbSetting RarbBlades RarbRate RearPushrodLength WingAngle WingSetting DiffClutchPlates DiffPreload DiffClutches
            Chassis/InCarDials: BrakePressureBias AbsSetting TcSetting TractionControlSetting ThrottleShapeSetting ThrottleShape ThrottleSetting EngineMapSetting DscSetting FdsSetting AbsTcEscSetting Tc1_Long Tc2_Lat ~CrossWeight
            BrakesDriveUnit/BrakeSpec: PadCompound BrakeBiasTarget BrakeBiasMigration BiasMigration BiasMigrationGain
            BrakesDriveUnit/TractionControl: TractionControlGain TractionControlSlip
            BrakesDriveUnit/GearRatios: GearStack ~SpeedInFirst ~SpeedInForth ~SpeedInSeventh
            BrakesDriveUnit/RearDiffSpec: CoastDriveRampAngles DriveCoastRampAngles DiffRampAngles CoastDriveRampOptions DiffCoastRampAngle DiffDriveRampAngle ClutchFrictionPlates ClutchFrictionFaces FrictionFaces Preload
            Systems/FrontDiffSpec: Preload
            Systems/HybridConfig: HybridRearDriveEnabled HybridRearDriveCornerPct MguKDeployMode
            Dampers/FrontHeave: LsCompDamping HsRbdDamping
            Dampers/FrontRoll: LsDamping HsDamping HsDampSlope
            Dampers/Rear3Rd: HsCompDamping
            Dampers/RearDampers: LowSpeedCompressionDamping HighSpeedCompressionDamping LowSpeedReboundDamping HighSpeedReboundDamping
            REARWING: RW
            FRONTWING: FW
            LEFTFENDER: FenderFlare
            BODYAERO: WaterRadiator OilRadiator BrakeDuct BrakeDuctRear
            SUSPENSION: FrontAntiSway RearAntiSway FrontToeIn RearToeIn LeftCaster Front3rdPacker Front3rdSpring Rear3rdSlowBump Rear3rdFastRebound Front3rdTenderSpring
            CONTROLS: SteerLock RearBrake BrakeMigration BrakePressure TractionControlMap TCPowerCutMap TCSlipAngleMap AntilockBrakeSystemMap
            ENGINE: RevLimit RegenerationMap ElectricMotorMap EngineMixture EngineBrakingMap
            DRIVELINE: FinalDrive Gear1 Gear7 RatioSet DiffPower DiffCoast DiffPreload FrontDiffPower FrontDiffCoast FrontDiffPreload
            REARLEFT: Camber Pressure Packer Spring TenderSpring TenderTravel RideHeight SlowBump FastBump SlowRebound FastRebound BrakePad
            """;
        foreach (var row in garage.Split('\n'))
        {
            var (section, leaves) = (row[..row.IndexOf(':', StringComparison.Ordinal)], row[(row.IndexOf(':', StringComparison.Ordinal) + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries));
            foreach (var leaf in leaves)
            {
                var meaning = SettingNames.Of($"{section}/{leaf.Trim('~', '!')}", _ => false);
                Assert.True(meaning.Kind == (leaf[0] == '~' ? LineKind.Reading : LineKind.Setting), $"{section}/{leaf} is {meaning.Kind}");
                Assert.True(leaf[0] == '~' || (meaning.Id.Length > 0 && !meaning.Id.Contains('{') && SettingNames.NameOf(meaning.Id) != meaning.Id), $"{section}/{leaf} is called {meaning.Id}");
            }
        }
    }

    [Theory]
    [InlineData("Chassis/LeftFront/SpringRate", "front-spring", "Left front spring")]
    [InlineData("Chassis/Rear/ThirdSpring", "rear-heave-spring", "Rear third spring")]
    [InlineData("Chassis/Front/FarbRate", "front-bar", "Front anti-roll bar")]
    [InlineData("Dampers/Rear3Rd/HsCompDamping", "rear-heave-fast-bump", "Rear heave fast bump")]
    [InlineData("Dampers/FrontRoll/LsDamping", "front-roll-slow-damping", "Front roll slow damping")]
    [InlineData("Systems/FrontDiffSpec/Preload", "front-diff-preload", "Front differential preload")]
    [InlineData("SUSPENSION/Rear3rdSlowBump", "rear-heave-slow-bump", "Rear third slow bump")]
    [InlineData("REARRIGHT/Camber", "rear-camber", "Right rear camber")]
    [InlineData("CONTROLS/RearBrake", "brake-bias", "Brake bias")]
    public void Front_rear_left_and_right_come_from_the_path(string path, string id, string name)
    {
        var meaning = SettingNames.Of(path, _ => false);
        Assert.Equal((id, name), (meaning.Id, meaning.Name));
    }

    [Fact]
    public void A_line_nobody_knows_is_shown_with_its_own_words()
    {
        var meaning = SettingNames.Of("Chassis/Rear/TruckArmMount", _ => false);
        Assert.Equal((LineKind.Unknown, "", "Truck arm mount"), (meaning.Kind, meaning.Id, meaning.Name));
    }

    [Fact]
    public void The_same_setup_has_the_same_print_whatever_it_is_called_and_whatever_moves_by_itself()
    {
        var print = SetupReader.PrintOf(SetupStage.Gt3());
        Assert.Equal(print, SetupReader.PrintOf(SetupStage.Gt3("copy of a copy", 9, ("Chassis/Rear/FuelLevel", "20.0 L"), ("TiresAero/LeftFront/LastHotPressure", "171 kPa"), ("Chassis/LeftFront/CornerWeight", "3380 N"),
            ("Chassis/InCarAdjustments/DashDisplayPage", "Qualify"), ("TiresAero/AeroBalanceCalc/FrontRhAtSpeed", "30.0 mm"), ("TiresAero/TireType/TireType", "Wet"))));
        Assert.NotEqual(print, SetupReader.PrintOf(SetupStage.Gt3(changes: ("Chassis/Rear/ArbBlades", "4"))));
    }

    [Fact]
    public void In_lmu_the_position_counts_and_not_the_language()
    {
        var english = SetupStage.Lmu();
        var italian = SetupStage.Lmu(changes: [("SUSPENSION/RearAntiSway", "P1 (morbida)", 1), ("GENERAL/CGHeight", "N/D", 0)]);
        Assert.Equal(SetupReader.PrintOf(english), SetupReader.PrintOf(italian));
        Assert.Empty(SetupDifference.Between(english, italian, null));
        Assert.Equal(2, Assert.Single(SetupDifference.Between(english, SetupStage.Lmu(changes: ("SUSPENSION/FrontAntiSway", "P5", 5)), null)).Steps);
    }

    [Fact]
    public void In_lmu_tyres_are_a_choice_for_the_race_and_no_two_settings_are_taken_for_one()
    {
        var dry = SetupStage.Lmu(changes: [("GENERAL/FrontTireCompound", "Medium", 1), ("FRONTLEFT/Compound", "Medium", 1), ("ENGINE/EngineMixture", "1", 1), ("ENGINE/EngineBoost", "1", 1), ("SUSPENSION/FrontWheelTrack", "1 cm", 2)]);
        var wet = SetupStage.Lmu(changes: [("GENERAL/FrontTireCompound", "Wet", 3), ("FRONTLEFT/Compound", "Wet", 3), ("ENGINE/EngineMixture", "2", 2), ("ENGINE/EngineBoost", "3", 3), ("SUSPENSION/FrontWheelTrack", "2 cm", 3)]);
        Assert.Equal(["Engine map", "Engine boost", "Front wheel track", "Front tyres", "Left front tyres"], SetupDifference.Between(dry, wet, null).Select(change => change.Name));
        Assert.Equal(SetupReader.PrintOf(dry), SetupReader.PrintOf(SetupStage.Lmu(changes: [("GENERAL/FrontTireCompound", "Wet", 3), ("FRONTLEFT/Compound", "Wet", 3), ("ENGINE/EngineMixture", "1", 1), ("ENGINE/EngineBoost", "1", 1), ("SUSPENSION/FrontWheelTrack", "1 cm", 2)])));
    }

    [Theory]
    [InlineData("Chassis/Rear/TrackThing", "Track thing")]
    [InlineData("GENERAL/CGHeight", "CG height")]
    [InlineData("CONTROLS/ABS", "ABS")]
    [InlineData("REARLEFT/BrakeDisc", "Left rear brake disc")]
    public void Lines_that_nobody_knows_still_get_a_readable_name(string path, string name) => Assert.Equal((LineKind.Unknown, name), SettingNames.Of(path, _ => false) is var meaning ? (meaning.Kind, meaning.Name) : default);

    [Fact]
    public void Both_sides_of_an_axle_are_one_change_and_a_single_side_is_named()
    {
        var both = SetupDifference.Between(SetupStage.Gt3(), SetupStage.Gt3(changes: [("Chassis/LeftFront/SpringRate", "250 N/mm"), ("Chassis/RightFront/SpringRate", "250 N/mm")]), null);
        Assert.Equal(("Front spring", "230 N/mm", "250 N/mm", "stiffer"), (both[0].Name, both[0].From, both[0].To, both[0].Words));
        Assert.Single(both);
        Assert.Equal("Right front spring", Assert.Single(SetupDifference.Between(SetupStage.Gt3(), SetupStage.Gt3(changes: ("Chassis/RightFront/SpringRate", "250 N/mm")), null)).Name);
    }

    [Fact]
    public void The_same_number_means_the_opposite_on_another_car_so_words_come_from_its_facts()
    {
        var change = ("Chassis/FrontBrakes/ArbBlades", "2");
        Assert.Equal("2 steps stiffer", SetupDifference.Between(SetupStage.Gt3(), SetupStage.Gt3(changes: change), SetupStage.Facts)[0].Words);
        // Without facts nobody knows, and only the number is told.
        Assert.Equal("2 steps down", SetupDifference.Between(SetupStage.Gt3(), SetupStage.Gt3(changes: change), null)[0].Words);
    }

    [Fact]
    public void Differences_come_in_the_order_of_the_car_and_what_nobody_can_set_comes_last()
    {
        var other = SetupStage.Gt3(changes: [("Chassis/LeftFront/Camber", "-3.0 deg"), ("Chassis/RightFront/Camber", "-3.0 deg"), ("Chassis/InCarAdjustments/CrossWeight", "50.3%"), ("Chassis/Rear/ArbBlades", "4"), ("Chassis/FrontBrakes/ArbBlades", "5"),
            ("Chassis/Rear/RearWingAngle", "8 degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", "8 degrees"), ("Chassis/Rear/FuelLevel", "20.0 L"), ("TiresAero/LeftFront/LastHotPressure", "171 kPa")]);
        var changes = SetupDifference.Between(SetupStage.Gt3(), other, SetupStage.Facts);
        Assert.Equal(["rear-wing", "front-bar", "rear-bar", "front-camber", "fuel", ""], changes.Select(change => change.SettingId));
        Assert.Equal([false, false, false, false, false, true], changes.Select(change => change.IsReading));
        Assert.Equal("less camber", changes[3].Words);
    }

    [Fact]
    public void Less_fuel_lifts_the_car_and_that_is_no_other_setup()
    {
        var (full, light) = (SetupStage.Prototype(), SetupStage.Prototype(changes: [("BrakesDriveUnit/Fuel/FuelLevel", "20.0 L"), ("Chassis/LeftFront/Camber", "-2.8 deg"), ("Chassis/LeftFront/RideHeight", "31.0 mm"), ("Chassis/LeftFront/TorsionBarTurns", "0.092 Turns")]));
        Assert.DoesNotContain(SetupDifference.Between(full, light, null), change => !change.IsReading && change.SettingId != "fuel");
        // With the same fuel a tenth of a degree was somebody's hand.
        Assert.Contains(SetupDifference.Between(full, SetupStage.Prototype(changes: ("Chassis/LeftFront/Camber", "-2.8 deg")), null), change => change.SettingId == "front-camber");
    }

    [Fact]
    public void A_step_is_learned_from_four_different_values_and_never_from_three()
    {
        Assert.Equal(0.5f, SetupDifference.StepOf(Heights("50.0 mm", "51.5 mm", "53.0 mm", "50.5 mm")));
        Assert.Equal(5f, SetupDifference.StepOf(Heights("100 Nm", "75 Nm", "80 Nm", "150 Nm")));
        Assert.True(float.IsNaN(SetupDifference.StepOf(Heights("50.0 mm", "51.5 mm", "53.0 mm", "50.0 mm"))));

        static IEnumerable<SetupLine> Heights(params string[] texts) => texts.SelectMany(text => SetupReader.Read(SetupStage.Gt3(changes: ("Chassis/LeftFront/RideHeight", text))).All.Where(line => line.Path == "Chassis/LeftFront/RideHeight"));
    }

    [Fact]
    public void A_car_that_hangs_in_the_air_is_not_read()
    {
        Assert.False(SetupReader.StandsOnItsWheels(SetupStage.Gt3(changes: ("Chassis/LeftRear/CornerWeight", "0 N"))));
        Assert.True(SetupReader.StandsOnItsWheels(SetupStage.Gt3()));
        Assert.True(SetupReader.StandsOnItsWheels(SetupStage.Lmu()));
    }
}
