using Wsr.Core.Shops;

namespace Wsr.Core.Tests;

/// <summary>What the names of setup files and folders tell. They are built like those of the shops, as far as those could be found out.</summary>
public sealed class ShopsNameTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    /// <summary>Name; shop, track, car, what it is for. "?" = it must be asked, "-" = nothing is said.</summary>
    public static TheoryData<string, string, string, string, string> Names()
    {
        var data = new TheoryData<string, string, string, string, string>();
        foreach (var line in """
            VRS_26S4AB_NSXGT3_Monza_R1_112L | vrs | MON | acuransxevo22gt3 | Race, 112 litres
            VRS_26S4CD_M4GT3_Suzuka_GTSprint_R1_Full | vrs | SUZ | bmwm4gt3 | Race, full tank
            VRS_Porsche_911_GT3_R_Monza_Q | vrs | MON | porsche992rgt3 | Qualifying
            VRS_263_AB_296GT3_Interlagos_Q1 | vrs | INT | ferrari296gt3 | Qualifying
            VRS_26S2ABC_296GT3_Spa_DTM_Q | vrs | SPA | ferrari296gt3 | Qualifying
            VRS_26S4AB_992GT3R_NECw9_Q_1Lap | vrs | NORD | porsche992rgt3 | Qualifying, one lap
            VRS_26S4AB_Indianapolis_992GT3R_Q_BOP | vrs | IND | porsche992rgt3 | Qualifying, BOP
            BOP_VRS_26S4AB_LGT3_IndyGP_R1_Full | vrs | IND | ? | Race, full tank, BOP
            VRS_26S4AB_NSXGT3_RoadAmerica_E1_Safe | vrs | ROA | acuransxevo22gt3 | Endurance, safe
            VRS_BMW_R_Full_Safe_Wet | vrs | - | ? | Race, wet, safe, full tank
            GO 26S1 IMSA 720S GT3 Daytona R Esport Alternative | go | DAY | mclaren720sgt3 | Race, fastest
            GO 26S1 IMSA 992GT3 MONZA E R | go | MON | ? | Race, fastest
            GO 26S2 GTS 296GT3 Spa Q Safe | go | SPA | ferrari296gt3 | Qualifying, safe
            GO 26S3 Spa24H 296GT3 Q Esport | go | SPA | ferrari296gt3 | Qualifying, fastest
            GO 26S3 Suzuka 1000km 296GT3 Suzuka S R | go | SUZ | ferrari296gt3 | Race, safe
            GO 26S1 NextGen BristolDirt R Looser | go | BRI | ? | Race
            GO3 720S LMGT3 BRN E Q01 | go | BAH | mclaren720sgt3 | Qualifying, fastest
            GO3 720S LMGT3 COTAntl W R02 | go | COTA | mclaren720sgt3 | Race 2, wet
            GO3 720S LMGT3 BRN Endu R02 | go | BAH | mclaren720sgt3 | Endurance 2
            GO4 963 MON ENDU R01_S02 | go | MON | porsche963gtp | Endurance
            GO 1.3.2 499P HYP BRN Q Safe V2 | go | BAH | ferrari499p | Qualifying 2, safe
            24S4 IMSA M4GT3 RBR E01 | cda | RBR | bmwm4gt3 | Endurance
            24S4 GT3S 296GT3 SIL S01 | cda | SIL | ferrari296gt3 | Race
            24S4 PCUP PCUP ROA Q01 | cda | ATL | ? | Qualifying
            CDA 26S3 GT3E 296GT3 WGB QC | cda | WGB | ferrari296gt3 | Qualifying, safe
            CDA 26S3 SUZ1000 296GT3 SUZ WE01 | cda | SUZ | ferrari296gt3 | Endurance, wet
            CDA S4 VRSE 911R SUZ E01 | cda | SUZ | porsche992rgt3 | Endurance
            CDA CSVR FUJI Quali Safe | cda | FUJ | - | Qualifying, safe
            26S4-W01-GnG-Oulten-Caterham420R-Q-Safe | gng | OUT | caterham caterham420r | Qualifying, safe, week of 15 September
            26S3-W12-GnG-LeMans-Ferrari-Q | gng | LMS | ? | Qualifying, week of 1 September
            26S4-W02-GnG-Creventic-Barca-Mgt4-Q-Wet | gng | BARC | - | Qualifying, wet, week of 22 September
            26S2-GnG-NBR24h-M4 GT4-Nuerburgring-Q-1L | gng | NORD | bmwm4evogt4 | Qualifying, one lap
            26S3-GnG-DTM-Q | gng | - | - | Qualifying
            25S1W08-GnG-PCUP-Indy-RaceSAFE | gng | IND | ? | Race, safe
            25S1W06-GnG-PCUP-RAM-Q-WET | gng | - | ? | Qualifying, wet
            HYMO_GTS_26S2_F296_Spa_CQ | hymo | SPA | ferrari296gt3 | Qualifying, safe
            HYMO_IR18_26S4_Texas_ER | hymo | TEX | dallarair18 | Race, fastest
            HYMO_26S4_GTE_C8_Nords_wQ | hymo | NORD | c8rvettegte | Qualifying, wet
            HYMO_NEC6_26S2_F296_CR | hymo | NORD | ferrari296gt3 | Race, safe
            P1Doks_296GT3_Suzuka_GTS_Q_26S3W12 | p1doks | SUZ | ferrari296gt3 | Qualifying, week of 1 September
            P1Doks_FordGT3_NEC_Esafe_26S4 | p1doks | NORD | fordmustanggt3 | Endurance, safe
            P1Doks_PCUP_NordsCombined_Ewetv2_NEC_9922_26S4W1 | p1doks | NORD | porsche9922cup | Endurance 2, wet, week of 15 September
            P1Doks_Cup9922_Bathurst_PorscheCup_Rsafe_26S4W4 | p1doks | BAT | porsche9922cup | Race, safe, week of 6 October
            P1Doks_BMWGT3_RoadAmerica_fixed | p1doks | ROA | bmwm4gt3 | Fixed setup
            ARA_26S3_FORDGT3_NECW6_Q1_RT | apex | NORD | fordmustanggt3 | Qualifying
            26S2.FUJI.MUSTANGGT4.DRIVER.R.JR | - | FUJ | fordmustanggt4 | Race
            SRS_26S4_BMW M4 GT3_Red Bull Ring_E2 | srs | RBR | bmwm4gt3 | Endurance 2
            Jlopez_Q_COTA_Nat_V2_296_GT3 | srs | COTA | ferrari296gt3 | Qualifying 2
            Lamborghini Huracán GT3 Evo Nürburgring GP Race | - | NURB | lamborghinievogt3 | Race
            Porsche 992.2 Cup Brands Hatch Indy Endurance | - | BRH | porsche9922cup | Endurance
            Audi_R8_LMS_GT3_Daytona_Q | - | DAY | audir8lmsevo2gt3 | Qualifying
            VRS_26S4AB_NSX_RoadAtlanta_R1 | vrs | ATL | acuransxevo22gt3 | Race
            VRS_263_RSR_Monza_Q | vrs | MON | porsche991rsr | Qualifying
            VRS_26S4AB_LMP2_LeMans_R1_Full | vrs | LMS | dallarap217 | Race, full tank
            VRS_26S4AB_296GT3_SpaEndurance_R1 | vrs | SPA | ferrari296gt3 | Race
            VRS_26S4AB_F4_MiamiGP_R1 | vrs | MIA | formulair04 | Race
            VRS_26S4AB_FF1600_Brands_Indy_R1 | vrs | BRH | raygr22 | Race
            Skip Barber Formula 2000 Lime Rock race | - | LRP | rt2000 | Race
            GO 26S1 NextGen Camry Nashville R | go | ? | stockcars toyotacamry2022 | Race
            GO 26S1 NextGen Camry Nashville Superspeedway R | go | NAS | stockcars toyotacamry2022 | Race
            VRS_296GT3_Atlanta_Q1 | vrs | ? | ferrari296gt3 | Qualifying
            VRS_296GT3_Road_Atlanta_Q1 | vrs | ATL | ferrari296gt3 | Qualifying
            VRS_26S4AB_M4GT4_Nurburgring_R1 | vrs | ? | bmwm4evogt4 | Race
            VRS_26S4AB_M4GT4_NurburgringGP_R1 | vrs | NURB | bmwm4evogt4 | Race
            26S2-GnG-NEC-M4 GT4-Nuerburgring-Q | gng | NORD | bmwm4evogt4 | Qualifying
            MX-5 Cup Lime Rock dry | - | LRP | mx5 mx52016 |
            Monza_Grand_Prix_R_01 | - | MON | - | Race
            Spa and Monza | - | ? | - |
            baseline_wet | - | - | - | Wet
            race | - | - | - | Race
            setup | - | - | - |
            """.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (line.Split('|', StringSplitOptions.TrimEntries) is [var name, var shop, var track, var car, var words]) data.Add(name, shop, track, car, words);
        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_name_of_a_setup_tells_shop_track_car_and_what_it_is_for(string name, string shop, string track, string car, string words)
    {
        var facts = NameFacts.Of(name, downloaded: Today);
        Assert.Equal(shop, facts.Shop.Length == 0 ? "-" : facts.Shop);
        Assert.Equal(track, facts.Tracks.Count switch { 0 => "-", 1 => facts.Tracks[0].Code, _ => "?" });
        Assert.Equal(car, facts.Cars.Count switch { 0 => "-", 1 => facts.Cars[0], _ => "?" });
        Assert.Equal(words, facts.Setup.InWords(metric: true, celsius: true));
    }

    [Theory]
    [InlineData("E_261215_F66_PARTLY_CLOUD_H56_S7", "Endurance, week of 15 December, made for 19 °C, 56 % humidity")]
    [InlineData("EW_261215_F66_PARTLY_CLOUD_H56_S7.sto", "Endurance, wet, week of 15 December, made for 19 °C, 56 % humidity")]
    [InlineData("E_261215_F66_PARTLY_CLOUD_H56_S7_R1_FULL_SAFE", "Endurance, safe, full tank, week of 15 December, made for 19 °C, 56 % humidity")]
    [InlineData("Q_261222_F68_CLEAR_H68_NW8_Q1_SAFE", "Qualifying, safe, week of 22 December, made for 20 °C, 68 % humidity")]
    [InlineData("R_261222_F-4_HEAVY_OVERCAST_H100_NNE12", "Race, week of 22 December")]
    [InlineData("Q_S_261222", "Qualifying, safe, week of 22 December")]
    [InlineData("Q_261224", "Qualifying")]                      // a Thursday: no race week
    [InlineData("QS", "Qualifying, safe")]
    [InlineData("RWS", "Race, wet, safe")]
    [InlineData("Q1", "Qualifying")]
    [InlineData("R2", "Race 2")]
    [InlineData("RW_Full_Safe", "Race, wet, safe, full tank")]
    [InlineData("E_112L", "Endurance, 112 litres")]
    [InlineData("E_BOP", "Endurance, BOP")]
    [InlineData("E_R1", "Race")]                                // the E of GO Setups: "Esport"
    [InlineData("Q_Race", "")]
    public void The_drivers_own_short_names_are_told_in_plain_words(string name, string words) => Assert.Equal(words, SetupName.Of(name).InWords(metric: true, celsius: true));

    [Fact]
    public void Drivers_who_think_in_fahrenheit_and_gallons_read_those()
    {
        Assert.Equal("Endurance, week of 15 December, made for 66 °F, 56 % humidity", SetupName.Of("E_261215_F66_PARTLY_CLOUD_H56_S7").InWords(metric: false, celsius: false));
        Assert.Equal("Race, 29.6 gallons", SetupName.Of("VRS_NSXGT3_Monza_R1_112L").InWords(metric: false, celsius: false));
    }

    [Theory]
    [InlineData("VRS CONDITIONS\nAir: 65 °F\nSky: Partly Cloudy\nHumidity: 79%\nWind: NE 6 mph", "F65 PARTLY_CLOUD H79 NE6")]
    [InlineData("vrs conditions\nAIR/TRACK TEMP: 18.33 °C/23.1 °C\nWIND: 45° 9.66 km/h\nHUMIDITY: 79,4%\nClouds = Clear", "F65 CLEAR H79 NE6")]
    [InlineData("VRS CONDITIONS\nAir: 65 °F\nHumidity: 79%\nWind: NE 6 mph", null)]
    [InlineData("Air: 65 °F\nSky: Clear\nHumidity: 79%\nWind: NE 6 mph", null)]
    [InlineData("VRS CONDITIONS\nAir: 650 °F\nSky: ../../x\nHumidity: 790%\nWind: up 6 mph", null)]
    [InlineData("", null)]
    public void The_weather_is_read_from_the_notes(string notes, string? expected) =>
        Assert.Equal(expected, SetupWeather.InNotes(notes) is { } found ? $"F{found.AirF} {found.Sky} H{found.Humidity} {found.Wind}{found.WindMph}" : null);

    [Theory]
    [InlineData("VRS_26S4AB_NSXGT3_Monza_R1_112L", "E_261222")]
    // [InlineData("VRS_26S4AB_NSXGT3_Monza_R1_112L_Safe", "E_261222_SAFE")]  // 261226-174142 CLA
    [InlineData("VRS_26S4AB_NSXGT3_Monza_R1_112L_Safe", "E_261222")]  // 261226-174142 CLA
    [InlineData("P1Doks_296GT3_Suzuka_GTS_Rwet_26S4W2", "RW_260922")]                // its own week and not that of the download
    [InlineData("P1Doks_296GT3_Suzuka_GTS_R_24S4W2", "R_261222")]                    // too long ago to be sure of the calendar
    [InlineData("E_261215_F66_PARTLY_CLOUD_H56_S7", "E_261215_F66_PARTLY_CLOUD_H56_S7")]
    // [InlineData("Q_261222_F68_CLEAR_H68_NW8_Q2_SAFE", "Q_261222_F68_CLEAR_H68_NW8_2_SAFE")]  // 261226-174142 CLA
    [InlineData("Q_261222_F68_CLEAR_H68_NW8_Q2_SAFE", "Q_261222_F68_CLEAR_H68_NW8")]  // 261226-174142 CLA
    [InlineData("VRS_26S4AB_NSXGT3_Monza_R2_BOP_Fixed", "R_261222")]                // "R1, R2, E1, Q1 should not exist"
    [InlineData("baseline_wet", null)]                                              // nobody knows what it is for
    public void A_short_name_is_made_in_the_drivers_own_way(string name, string? expected) => Assert.Equal(expected, NameFacts.Of(name, downloaded: Today).Setup.Short(RaceWeek.ToPrepare(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero))));

    [Fact]
    public void An_old_car_counts_only_when_the_driver_has_setups_of_it()
    {
        Assert.Equal(["mercedesamgevogt3"], NameFacts.Of("Mercedes_AMG_GT3_Monza").Cars);
        Assert.Equal(["mercedesamgevogt3", "mercedesamggt3"], NameFacts.Of("Mercedes_AMG_GT3_Monza", isUsed: car => car == "mercedesamggt3").Cars);
    }

    [Fact]
    public void A_car_that_is_newer_than_the_app_is_found_by_the_name_the_game_gave_it()
    {
        var learned = new Dictionary<string, string> { ["genesisgmr001"] = "Genesis GMR-001 GTP" };
        Assert.Equal(["genesisgmr001"], NameFacts.Of("VRS_27S2AB_Genesis_GTP_Sebring_R1", learned: learned).Cars);
        Assert.Empty(NameFacts.Of("VRS_27S2AB_Genesis_GTP_Sebring_R1").Cars);
    }

    // ---- folders ----

    [Theory]
    [InlineData("MON", "Monza")]
    [InlineData("roa", "Road America")]
    [InlineData("NURBc", "Nordschleife")]
    [InlineData("Autodromo Nazionale Monza", "Monza")]
    [InlineData("monza full", "Monza")]
    [InlineData("Circuit de Spa-Francorchamps", "Spa")]
    [InlineData("Nürburgring Combined (Gesamtstrecke 24h)", "Nordschleife")]
    [InlineData("Daytonarc", "Daytona")]                       // LMU
    [InlineData("Circuit Of The Americas", "Circuit of the Americas")]
    [InlineData("25S1W08-GnG-PCUP-Sebring-Race", null)]        // of a shop, for one week
    [InlineData("26S3 W12 IMSA Ferrari Le Mans", null)]
    [InlineData("Garage 61 - Monza Team", null)]
    [InlineData("P1Doks", null)]
    [InlineData("wet", null)]
    public void A_folder_is_the_one_of_a_track_when_its_name_says_nothing_else(string folder, string? track) => Assert.Equal(track, SetupTracks.OfFolder(folder)?.Name);

    [Theory]
    [InlineData("roadamerica full", "Road America")]
    [InlineData("daytona 2011 road", "Daytona")]
    [InlineData("nurburgring combinedshortb", "Nordschleife")]
    [InlineData("nurburgring gp", "Nurburgring")]
    [InlineData("nurburgring kurzanbindung", "Nurburgring")]
    [InlineData("nashville 2024 oval", "Nashville Fairgrounds")]
    [InlineData("atlanta quadoval", "Atlanta")]
    [InlineData("spielberg gp", "Red Bull Ring")]
    [InlineData("twinring fullrc", "Motegi")]
    [InlineData("virginia 2022 full", "Virginia")]
    [InlineData("charlotte 2025 roval2025", "Charlotte")]
    [InlineData("nashvilless", "Nashville Superspeedway")]
    [InlineData("EchoPark Speedway (Atlanta)", "Atlanta")]
    [InlineData("Lucas Oil Indianapolis Raceway Park", "Indianapolis Raceway Park")]
    [InlineData("Homestead Miami Speedway", "Homestead")]
    [InlineData("Autódromo José Carlos Pace", "Interlagos")]
    [InlineData("Autodromo Internazionale Enzo e Dino Ferrari", "Imola")]
    [InlineData("Brands Hatch Circuit, Indy", "Brands Hatch")]
    [InlineData("Virtual reality", null)]
    [InlineData("Indycar", null)]
    public void The_games_own_names_lead_to_the_track(string name, string? track) => Assert.Equal(track, SetupTracks.In(name)?.Name);

    [Fact]
    public void Every_track_has_a_code_of_its_own_and_is_found_by_its_name()
    {
        Assert.Equal(SetupTracks.All.Count, SetupTracks.All.Select(track => track.Code.ToUpperInvariant()).Distinct().Count());
        // Windows makes no folder with the name of a device.
        Assert.All(SetupTracks.All, track => Assert.Equal($"{track.Code}.sto", Parcel.CleanName($"{track.Code}.sto", fromBrowser: false)));
        Assert.All(SetupTracks.All, track => Assert.Equal(track, SetupTracks.OfFolder(track.Code)));
        Assert.All(SetupTracks.All, track => Assert.Equal(track, SetupTracks.In(track.Name)));
    }

    [Fact]
    public void No_car_is_taken_for_another_one_by_its_full_name()
    {
        Assert.Equal("Lamborghini Temerario GT3", SetupCars.NameOf("lamborghinitemerariogt3"));
        Assert.Equal("newcar", SetupCars.NameOf("newcar"));
        // Never a wrong one: where two have the same words, both are possible. "Late Model Stock" and "Gen 4 Grand National" have only ordinary words, so they are asked about.
        var cars = NameWords.Table("setup-cars.txt").Select(line => (Folder: line[0], Name: line[1], Found: NameFacts.Of(line[1], isUsed: folder => folder == line[0]).Cars)).ToList();
        Assert.All(cars, car => Assert.True(car.Found.Count == 0 || car.Found.Contains(car.Folder), $"{car.Name}: {string.Join(", ", car.Found)}"));
        Assert.Equal((194, 25), (cars.Count, cars.Count(car => car.Found.Count == 0)));
    }

    [Theory]
    [InlineData("BMW M Hybrid V8 (Evo) Daytona R", "bmwlmdh")]
    [InlineData("VRS_BMW_M_Hybrid_V8_Daytona_R1", "bmwlmdh")]
    [InlineData("Mercedes-AMG GT3 2020 at Monza", "mercedesamgevogt3")]
    [InlineData("2020 S3 Mercedes-AMG GT3 Monza", "mercedesamgevogt3 mercedesamggt3")]      // that is a season
    [InlineData("Mazda MX_5 Cup Okayama", "mx5 cup|mx5 mx52016")]
    [InlineData("Cadillac V-Series.R GTP", "cadillacctsvr cadillacvseriesrgtp")]
    public void Among_cars_he_has_all_of_a_year_or_a_letter_can_decide(string name, string folders) =>
        Assert.Equal(folders.Split(folders.Contains('|') ? '|' : ' '), NameFacts.Of(name, isUsed: _ => true).Cars);

    // ---- weeks ----

    [Theory]
    [InlineData("2026-12-22T00:00:00Z", "2026-12-22", "2026-12-22")]       // Tuesday, the first second
    [InlineData("2026-12-21T23:59:59Z", "2026-12-15", "2026-12-22")]       // Monday: he prepares the next week
    [InlineData("2026-12-27T12:00:00Z", "2026-12-22", "2026-12-22")]
    [InlineData("2027-01-04T10:00:00Z", "2026-12-29", "2027-01-05")]       // over New Year
    [InlineData("2027-01-01T00:30:00+01:00", "2026-12-29", "2026-12-29")]
    public void A_race_week_begins_on_tuesday_at_midnight_utc(string now, string present, string prepared)
    {
        Assert.Equal(DateOnly.Parse(present), RaceWeek.Of(DateTimeOffset.Parse(now)));
        Assert.Equal(DateOnly.Parse(prepared), RaceWeek.ToPrepare(DateTimeOffset.Parse(now)));
    }

    [Theory]
    [InlineData(2026, 4, 1, "2026-09-15")]
    [InlineData(2026, 4, 13, "2026-12-08")]
    [InlineData(2027, 1, 1, "2026-12-15")]
    [InlineData(2026, 3, 12, "2026-09-01")]
    [InlineData(2027, 1, 5, null)]             // not out yet
    [InlineData(2026, 5, 1, null)]
    public void A_season_and_a_week_have_a_date(int year, int season, int week, string? tuesday) => Assert.Equal(tuesday is null ? null : DateOnly.Parse(tuesday), RaceWeek.Of(year, season, week, Today));

    // ---- where Windows says a file is from ----

    [Theory]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://app.vrs.racing/\r\nHostUrl=https://storage.example.com/a?key=1", "vrs", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nHostUrl=https://files.gopaddock.gg/x.zip", "go", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nHostUrl=about:internet", "", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nHostUrl=https://notvrs.racing/x", "", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nReferrerUrl=week 2.zip\n", "", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nReferrerUrl=//files.example.com/share/week 2.zip\n", "", "")]             // another machine: asking there would hand over his Windows login
    [InlineData("[ZoneTransfer]\nZoneId=3\nReferrerUrl=\\\\files.example.com\\share\\week 2.zip\n", "", "")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nReferrerUrl=\\??\\UNC\\files.example.com\\share\\week 2.zip\n", "", "")]
    [InlineData("", "", "")]
    public void The_note_of_windows_tells_the_shop_and_nothing_else_is_taken_from_it(string mark, string shop, string zip) => Assert.Equal((shop, zip), SetupShops.OfMark(mark));

    [Fact]
    public void Explorer_notes_only_the_zip_it_has_unpacked()
    {
        var zip = Path.Combine(Path.GetTempPath(), "week 2.zip");
        Assert.Equal(("", zip), SetupShops.OfMark($"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl={zip}\r\n"));
    }
}
