using System.Text;
using Wsr.Core.Shops;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Downloads find their folder, or they are asked about: never a guess, and nothing of the driver's is ever lost.</summary>
public sealed class ShopsSorterTests : IDisposable
{
    private readonly ShopStage _stage = new();

    public void Dispose() => _stage.Dispose();

    // ---- the right place ----

    public static TheoryData<string, string> Clear()
    {
        var data = new TheoryData<string, string>();
        foreach (var line in """
            VRS_26S4AB_NSXGT3_Monza_R1_112L.sto > acuransxevo22gt3/MON
            VRS_26S4CD_M4GT3_Suzuka_GTSprint_R1_Full.sto > bmwm4gt3/SUZ
            VRS_Porsche_911_GT3_R_Monza_Q.sto > porsche992rgt3/MON
            VRS_26S4AB_992GT3R_NECw9_Q_1Lap.sto > porsche992rgt3/NORD
            GO 26S1 IMSA 720S GT3 Daytona R Esport Alternative.sto > mclaren720sgt3/DAY
            GO 26S2 GTS 296GT3 Spa Q Safe.sto > ferrari296gt3/SPA
            24S4 IMSA M4GT3 RBR E01.sto > bmwm4gt3/RBR
            CDA 26S3 GT3E 296GT3 ROA E01.sto > ferrari296gt3/ATL
            26S4-W01-GnG-Oulten-Caterham420R-Q-Safe.sto > caterham caterham420r/OUT
            HYMO_26S4_GTE_C8_Nords_cQ.sto > c8rvettegte/NORD
            P1Doks_Cup9922_Bathurst_PorscheCup_Esafe_26S3W4.sto > porsche9922cup/BAT
            ARA_26S3_FORDGT3_NECW6_Q1_RT.sto > fordmustanggt3/NORD
            SRS_26S4_BMW M4 GT3_Red Bull Ring_E2.sto > bmwm4gt3/RBR
            BMW M4 GT3 EVO - Nürburgring GP (wet).sto > bmwm4gt3/NURB
            MERCEDES-AMG GT3 at Circuit de Spa-Francorchamps.STO > mercedesamgevogt3/SPA
            """.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (line.Split(" > ") is [var name, var folder]) data.Add(name, folder);
        return data;
    }

    [Theory]
    [MemberData(nameof(Clear))]
    public void A_name_that_tells_car_and_track_leads_to_the_folder(string name, string folder)
    {
        _stage.Download(name, ShopStage.Sto(1), ShopStage.Unknown).Pass();
        Assert.Equal([$"{folder}/{Path.ChangeExtension(name, name[^4..].ToLowerInvariant())}"], _stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
        Assert.True(File.Exists(Path.Combine(_stage.Downloads, name)), "The download stays where it is.");
        Assert.Equal(ShopStage.Sto(1), File.ReadAllBytes(Path.Combine(_stage.Setups, _stage.InPlace[0])));
    }

    /// <summary>Everything at once, as after an evening in which the app was closed.</summary>
    [Fact]
    public void Sixty_downloads_of_one_evening_are_where_they_belong_and_none_was_guessed()
    {
        Assert.Equal(60, ShopEvening.Items.Count);
        foreach (var item in ShopEvening.Items) _stage.Download(item.Name, item.Content, item.Page);
        _stage.Pass();
        Assert.Equal(ShopEvening.Items.SelectMany(item => item.Places).Order(StringComparer.Ordinal), _stage.InPlace);
        Assert.Equal(16, _stage.View.Waiting.Sum(question => question.Files.Count));
        Assert.Equal("3 downloads are damaged or no setup at all. Download them again.", _stage.View.Problem);
        // One file after the other gives the same.
        while (_stage.View.Placed.Count > 0) _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        while (_stage.View.Waiting.Count > 0) _stage.Desk.Leave(_stage.View.Waiting[0].Id);
        Assert.Empty(_stage.InPlace);
        foreach (var item in ShopEvening.Items)
        {
            File.Delete(Path.Combine(_stage.Downloads, item.Name));
            _stage.Pass().Download(item.Name, item.Content, item.Page).Pass(200);
        }
        Assert.Equal(ShopEvening.Items.SelectMany(item => item.Places).Order(StringComparer.Ordinal), _stage.InPlace);
    }

    [Theory]
    [InlineData("Q.sto")]
    [InlineData("VRS_26S4AB_LGT3_Monza_R1_Full.sto")]                      // two Lamborghinis have this short name
    [InlineData("GO 26S1 IMSA 992GT3 MONZA E R.sto")]                      // GT3 R or GT3 Cup
    [InlineData("25S1W08-GnG-PCUP-Sebring-RaceSAFE.sto")]                  // the old or the new Cup
    [InlineData("26S3-W12-GnG-LeMans-Ferrari-Q.sto")]
    [InlineData("26S3-GnG-DTM-Q.sto")]
    [InlineData("HYMO_GTS_26S2_F296_CQ.sto")]                              // no track
    [InlineData("296GT3 ROA E01.sto")]                                     // Road America or Road Atlanta, nobody says whose name it is
    [InlineData("VRS_296GT3_Spa_or_Monza_R.sto")]
    [InlineData("VRS_296GT3_Quali_Lonng_Beech.sto")]
    [InlineData("GO 26S1 NextGen Camry Nashville R.sto")]                  // there are two in Nashville
    [InlineData("VRS_296GT3_Atlanta_R1.sto")]                              // the oval or Road Atlanta
    [InlineData("VRS_26S4AB_M4GT4_Nurburgring_R1.sto")]                    // the Grand Prix track or the Nordschleife
    public void What_is_not_certain_is_asked_and_never_guessed(string name)
    {
        _stage.Download(name, ShopStage.Sto(1)).Pass(30);
        Assert.Empty(_stage.InPlace);
        Assert.Equal([name], Assert.Single(_stage.View.Waiting).Files);
        Assert.Contains("1 new file does not say where it belongs", Assert.Single(_stage.Told));
    }

    /// <summary>The driver has a lap of Road America in his folder MON: the file is right, the name of the folder is not.</summary>
    [Fact]
    public void A_lap_file_knows_itself_where_it_belongs()
    {
        _stage.Download("100001_lamborghinitemerariogt3.blap", ShopStage.Lap("lamborghinitemerariogt3", @"roadamerica\full")).Pass();
        _stage.Download("Monza.olap", ShopStage.Lap(@"stockcars\toyotacamry2022", @"daytona\2011\road", isOptimal: true)).Pass();
        Assert.Equal(["lamborghinitemerariogt3/ROA/100001_lamborghinitemerariogt3.blap", "stockcars toyotacamry2022/DAY/Monza.olap"], _stage.InPlace);
        Assert.Equal("A lap file for the Lamborghini Temerario GT3 at Road America", _stage.View.Placed[1].Text);
    }

    [Theory]
    [InlineData(@"kyalami\gp", "KYA")]
    [InlineData(@"monttremblant\full", "MONT")]         // MON is Monza
    [InlineData(@"connecticut\road", "CONN")]           // CON is a word that Windows keeps for itself
    public void A_lap_on_a_track_that_is_newer_than_the_app_gets_a_code_of_its_own(string track, string code)
    {
        _stage.Download("x.blap", ShopStage.Lap("bmwm4gt3", track)).Pass();
        Assert.Equal([$"bmwm4gt3/{code}/x.blap"], _stage.InPlace);
    }

    /// <summary>What he does: nine setups and a lap of VRS for his Lamborghini, the zip of another shop, and all of it once more a week later, when the next track is there too.</summary>
    [Fact]
    public void An_evening_with_two_shops_and_the_same_again_a_week_later()
    {
        const string temerario = "lamborghinitemerariogt3", lap = "100001_lamborghinitemerariogt3.blap";
        // His folder of Monza, where he once put a lap of Road America by mistake.
        var mon = Path.Combine(_stage.Setups, temerario, "MON");
        File.WriteAllBytes(Path.Combine(mon, lap), ShopStage.Lap(temerario, @"roadamerica\full"));
        File.WriteAllBytes(Path.Combine(mon, "E_261215_F66_PARTLY_CLOUD_H56_S7.sto"), ShopStage.Sto(900));
        string[] kinds = ["Q1", "Q1_Wet", "Q1_Safe", "R1", "R1_Wet", "R1_Safe", "R1_Full", "R1_Full_Wet", "R1_Full_Safe"];
        List<string> expected = [$"{temerario}/MON/{lap}", $"{temerario}/MON/E_261215_F66_PARTLY_CLOUD_H56_S7.sto"];

        Evening("RoadAmerica", @"roadamerica\full", "ROA", 100, "");
        _stage.Now = _stage.Now.AddDays(7);
        Evening("RoadAmerica", @"roadamerica\full", "ROA", 100, " (1)");
        Evening("Monza", @"monza\full", "MON", 200, "", "_261231");

        Assert.Empty(_stage.View.Waiting);
        // One message for each visit, and no question.
        Assert.Equal(["In place", "In place", "There already", "There already", "In place", "In place"], _stage.Told.Select(told => told[..told.IndexOf(':')]));
        Assert.Equal(ShopStage.Lap(temerario, @"roadamerica\full"), File.ReadAllBytes(Path.Combine(mon, lap)));
        Assert.Equal(ShopStage.Sto(900), File.ReadAllBytes(Path.Combine(mon, "E_261215_F66_PARTLY_CLOUD_H56_S7.sto")));

        // Two cars of Lamborghini are called LGT3 at VRS. The lap that comes last says which one he has clicked.
        void Evening(string track, string path, string code, int seed, string again, string beside = "")
        {
            for (var i = 0; i < kinds.Length; i++) _stage.Download($"VRS_27S1AB_LGT3_{track}_{kinds[i]}{again}.sto", ShopStage.Sto(seed + i, mark: _stage.Now.Day)).Pass(6);
            _stage.Download($"100001_lamborghinitemerariogt3{again}.blap", ShopStage.Lap(temerario, path)).Pass(300);
            _stage.Download($"GO 27S1 GT3{again}.zip", ShopStage.Zip(($"GO 27S1 GTS 296GT3 {track} R Safe.sto", ShopStage.Sto(seed + 50)), ($"GO 27S1 GTS 296GT3 {track} Q Esport.sto", ShopStage.Sto(seed + 51))), ShopStage.Go).Pass(300);
            if (again.Length == 0) expected.AddRange([.. kinds.Select(kind => $"{temerario}/{code}/VRS_27S1AB_LGT3_{track}_{kind}.sto"), $"{temerario}/{code}/100001_lamborghinitemerariogt3{beside}.blap", $"ferrari296gt3/{code}/GO 27S1 GTS 296GT3 {track} R Safe.sto", $"ferrari296gt3/{code}/GO 27S1 GTS 296GT3 {track} Q Esport.sto"]);
            Assert.Equal(expected.Order(StringComparer.Ordinal), _stage.InPlace);
        }
    }

    [Fact]
    public void A_zip_tells_by_its_folders_its_name_and_what_else_is_in_it()
    {
        _stage.Download("weekly pack.zip", ShopStage.Zip(("setups/bmwm4gt3/Spa/Race/R1.sto", ShopStage.Sto(1)), ("setups/bmwm4gt3/Spa/Quali/Q1.sto", ShopStage.Sto(2)), ("readme.txt", [65]), ("__MACOSX/setups/bmwm4gt3/Spa/._R1.sto", [1]))).Pass(200);
        _stage.Download("25S1W08-GnG-296GT3-Hungaroring.zip", ShopStage.Zip(("Q.sto", ShopStage.Sto(3)), ("wet/Q WET.sto", ShopStage.Sto(4))), ShopStage.Unknown).Pass(200);
        _stage.Download("data pack.zip", ShopStage.Zip(("R1.sto", ShopStage.Sto(5)), ("ghost/123_porsche992rgt3.blap", ShopStage.Lap("porsche992rgt3", @"suzuka\grandprix")))).Pass();
        Assert.Equal(["bmwm4gt3/SPA/Q1.sto", "bmwm4gt3/SPA/R1.sto", "ferrari296gt3/HUN/Q WET.sto", "ferrari296gt3/HUN/Q.sto", "porsche992rgt3/SUZ/123_porsche992rgt3.blap", "porsche992rgt3/SUZ/R1.sto"], _stage.InPlace);
        Assert.Equal("A setup and a lap file for the Porsche 911 GT3 R (992) at Suzuka", _stage.View.Placed[0].Text);
        Assert.Equal(["VRS", "Grid-and-Go", "VRS"], _stage.View.Placed.Select(placed => placed.From));
    }

    [Fact]
    public void A_setup_of_lmu_goes_into_the_folder_that_the_game_has_made_for_the_track()
    {
        _stage.Download("GO4 720S LMGT3 MON ENDU R01.svm", ShopStage.Svm("McLaren_720S_LMGT3_Evo"), ShopStage.Go).Pass(200);
        _stage.Download("Jlopez_Q_COTA_Nat_V2_296_GT3.svm", ShopStage.Svm("Ferrari_296_LMGT3"), ShopStage.Unknown).Pass(200);
        _stage.Download("Silverstone race.svm", ShopStage.Svm("Ferrari_296_LMGT3"), ShopStage.Unknown).Pass(200);
        _stage.Download("Silverstone International race.svm", ShopStage.Svm("Ferrari_296_LMGT3"), ShopStage.Unknown).Pass(200);
        Assert.Equal(["LMU/Circuit Of The Americas/Jlopez_Q_COTA_Nat_V2_296_GT3.svm", "LMU/Monza/GO4 720S LMGT3 MON ENDU R01.svm", "LMU/Silverstone/Silverstone race.svm", "LMU/Silverstone_International/Silverstone International race.svm"], _stage.InPlace);
        Assert.Equal("A setup for the McLaren 720S LMGT3 Evo at Monza", _stage.View.Placed[^1].Text);
    }

    [Fact]
    public void A_folder_that_only_the_game_makes_is_waited_for()
    {
        _stage.Download("GO3 963 LMDh SPA Q01.svm", ShopStage.Svm("Porsche_963"), ShopStage.Go).Pass();
        _stage.Download("VRS_570S_GT4_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.Equal(["iRacing has no folder for the McLaren 570S GT4 yet. It makes one when you start it.", "Le Mans Ultimate has no folder for Spa yet. It makes one when you have been there."], _stage.View.Waiting.Select(waiting => waiting.Missing));
        Directory.CreateDirectory(Path.Combine(_stage.Lmu, "Spa"));
        Directory.CreateDirectory(Path.Combine(_stage.Setups, "mclaren570sgt4"));
        _stage.Download("notes.zip", ShopStage.Zip(("a.txt", [65]))).Pass();
        Assert.Equal(["LMU/Spa/GO3 963 LMDh SPA Q01.svm", "mclaren570sgt4/MON/VRS_570S_GT4_Monza_R1.sto"], _stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
    }

    // ---- his folders ----

    [Theory]
    [InlineData("MON", "MON")]
    [InlineData("mon", "mon")]
    [InlineData("Autodromo Nazionale Monza", "Autodromo Nazionale Monza")]
    [InlineData("monza full", "monza full")]
    [InlineData("26S4 Monza", "MON")]                 // of a shop, for one season
    [InlineData("Garage 61 - Monza Team", "MON")]     // everything in there is sent to his team
    [InlineData("P1Doks", "MON")]
    [InlineData("SPA", "MON")]
    public void A_folder_that_he_has_for_the_track_is_used_and_those_of_other_programs_are_left_alone(string there, string expected)
    {
        Directory.CreateDirectory(Path.Combine(_stage.Setups, "fordmustanggt3", there));
        _stage.Download("VRS_FordGT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.Equal([$"fordmustanggt3/{expected}/VRS_FordGT3_Monza_R1.sto"], _stage.InPlace);
    }

    [Fact]
    public void A_code_of_his_own_is_known_by_the_laps_that_lie_there()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_stage.Setups, "fordmustanggt3", "MZA")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "lap.blap"), ShopStage.Lap("fordmustanggt3", @"monza\full"));
        _stage.Download("VRS_FordGT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.Contains("fordmustanggt3/MZA/VRS_FordGT3_Monza_R1.sto", _stage.InPlace);
    }

    [Fact]
    public void Nothing_is_put_behind_a_link_that_leads_out_of_the_setups()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_stage.Root, "elsewhere")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(_stage.Setups, "fordmustanggt3", "MON"), elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(_stage.Setups, "mclaren570sgt4"), elsewhere);
        _stage.Download("VRS_570S_GT4_Monza_R1.sto", ShopStage.Sto(2)).Pass(200);
        Assert.Equal("The folder of the McLaren 570S GT4 is a link to another place, so nothing is put there.", Assert.Single(_stage.View.Waiting).Missing);
        _stage.Download("VRS_FordGT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.Equal("The folder MON of the Ford Mustang GT3 is a link to another place, so nothing is put there.", _stage.View.Waiting[0].Missing);
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    /// <summary>Anybody can write "//his-server/x" into a lap file as its car. Windows would greet that server with the driver's name and sign-in.</summary>
    [Fact]
    public void A_car_that_is_the_way_to_another_place_is_not_even_looked_at()
    {
        var elsewhere = Directory.CreateTempSubdirectory("w").FullName;
        try
        {
            var link = Path.Combine(elsewhere, "l");
            Directory.CreateSymbolicLink(link, _stage.Root);
            _stage.Download("x.blap", ShopStage.Lap(link.Replace('\\', '/'), @"monza\full")).Pass();
            Assert.Empty(_stage.InPlace);
            Assert.StartsWith("iRacing has no folder for the ", Assert.Single(_stage.View.Waiting).Missing, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    // ---- nothing is lost ----

    [Fact]
    public void The_same_setup_again_is_not_put_there_twice_whatever_mark_the_shop_has_put_behind_it()
    {
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1, mark: 1)).Pass(200);
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(1, mark: 2, notes: "other notes")).Pass(200);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.Single(_stage.View.Placed);
    }

    /// <summary>Setups are only ever added: he may have the old one on the car, or in a note.</summary>
    [Fact]
    public void A_newer_version_is_put_beside_the_old_one_and_undo_takes_away_only_what_it_says()
    {
        const string place = "ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto", newer = "ferrari296gt3/MON/VRS_296GT3_Monza_R1_261227.sto";
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        _stage.Now = _stage.Now.AddDays(3);
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(2)).Pass();
        Assert.Equal([place, newer], _stage.InPlace);
        Assert.Equal(ShopStage.Sto(1), File.ReadAllBytes(Path.Combine(_stage.Setups, place)));
        Assert.Equal(ShopStage.Sto(2), File.ReadAllBytes(Path.Combine(_stage.Setups, newer)));
        // A week later he clicks the newer one once more: it is there already, under the name with the date.
        _stage.Now = _stage.Now.AddDays(7);
        _stage.Download("VRS_296GT3_Monza_R1 (2).sto", ShopStage.Sto(2, mark: 9)).Pass();
        Assert.Equal([place, newer], _stage.InPlace);
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Assert.Equal([place], _stage.InPlace);
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Assert.Empty(_stage.InPlace);
        Assert.True(Directory.Exists(Path.Combine(_stage.Setups, "ferrari296gt3", "MON")), "The folder was his.");
    }

    [Fact]
    public void The_older_version_can_be_taken_back_first()
    {
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        _stage.Now = _stage.Now.AddDays(3);
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(2)).Pass();
        _stage.Desk.TakeBack(_stage.View.Placed[^1].Id);
        Assert.Equal("", _stage.View.Problem);
        Assert.Single(_stage.InPlace);
        _stage.Desk.TakeBack(Assert.Single(_stage.View.Placed).Id);
        Assert.Empty(_stage.InPlace);
    }

    [Fact]
    public void Two_setups_of_one_name_on_one_evening_are_for_two_series_and_both_stay()
    {
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass(300);
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(2)).Pass();
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto", "ferrari296gt3/MON/VRS_296GT3_Monza_R1_261224.sto"], _stage.InPlace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_his_is_never_touched(bool wasOurs)
    {
        const string name = "VRS_296GT3_Monza_R1.sto";
        var path = Path.Combine(_stage.Setups, "ferrari296gt3", "MON", name);
        if (wasOurs) _stage.Download(name, ShopStage.Sto(1)).Pass();
        // He has made it himself, or has changed ours in the garage.
        File.WriteAllBytes(path, ShopStage.Sto(99));
        _stage.Now = _stage.Now.AddDays(3);
        _stage.Download("VRS_296GT3_Monza_R1 (2).sto", ShopStage.Sto(2)).Pass();
        Assert.Equal(ShopStage.Sto(99), File.ReadAllBytes(path));
        Assert.Contains("ferrari296gt3/MON/VRS_296GT3_Monza_R1_261227.sto", _stage.InPlace);
        while (_stage.View.Placed.Count > 0) _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Assert.Equal([$"ferrari296gt3/MON/{name}"], _stage.InPlace);
        Assert.Equal(ShopStage.Sto(99), File.ReadAllBytes(path));
    }

    /// <summary>For the car it is still the same setup, but what he has written into it is his.</summary>
    [Fact]
    public void A_setup_with_notes_of_his_own_stays_when_the_rest_is_taken_back()
    {
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass(6);
        _stage.Download("VRS_296GT3_Monza_Q1.sto", ShopStage.Sto(2)).Pass();
        File.WriteAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1, notes: "TC 4 on old tyres"));
        _stage.Desk.TakeBack(Assert.Single(_stage.View.Placed).Id);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.StartsWith("1 file stayed", _stage.View.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_takes_the_new_folder_away_again()
    {
        _stage.Download("VRS_296GT3_Suzuka_R1.sto", ShopStage.Sto(1)).Pass();
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Assert.False(Directory.Exists(Path.Combine(_stage.Setups, "ferrari296gt3", "SUZ")));
        // And it does not come back by itself.
        _stage.Start();
        _stage.Pass(20);
        Assert.Empty(_stage.InPlace);
    }

    // ---- several at once ----

    [Fact]
    public void Files_that_are_clicked_one_after_another_are_one_line()
    {
        foreach (var kind in (string[])["Q1", "R1", "R1_Full"]) _stage.Download($"VRS_26S4AB_296GT3_RoadAmerica_{kind}.sto", ShopStage.Sto(kind.Length)).Pass(12);
        Assert.Equal("3 setups for the Ferrari 296 GT3 at Road America are in place (ROA).", Assert.Single(_stage.View.Placed).Sentence);
        Assert.Empty(_stage.Told);
        _stage.Pass(20);
        Assert.Equal(["In place: 3 setups for the Ferrari 296 GT3 at Road America are in place (ROA)."], _stage.Told);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_lap_file_from_the_same_visit_tells_where_the_nameless_ones_belong(bool lapFirst)
    {
        if (lapFirst) _stage.Download("1_ferrari296gt3.blap", ShopStage.Lap("ferrari296gt3", @"suzuka\grandprix")).Pass(10);
        _stage.Download("Q.sto", ShopStage.Sto(1)).Pass(10).Download("R.sto", ShopStage.Sto(2)).Pass(10);
        if (!lapFirst) _stage.Download("1_ferrari296gt3.blap", ShopStage.Lap("ferrari296gt3", @"suzuka\grandprix")).Pass(10);
        Assert.Equal(["ferrari296gt3/SUZ/1_ferrari296gt3.blap", "ferrari296gt3/SUZ/Q.sto", "ferrari296gt3/SUZ/R.sto"], _stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
    }

    [Fact]
    public void A_second_visit_to_the_shop_is_not_mixed_up_with_the_first()
    {
        _stage.Download("1_ferrari296gt3.blap", ShopStage.Lap("ferrari296gt3", @"suzuka\grandprix")).Download("Q.sto", ShopStage.Sto(1)).Pass(10);
        // The next car: the browser numbers the name, and nothing says where it belongs.
        _stage.Download("Q (1).sto", ShopStage.Sto(2)).Pass(10);
        Assert.Equal(["ferrari296gt3/SUZ/1_ferrari296gt3.blap", "ferrari296gt3/SUZ/Q.sto"], _stage.InPlace);
        Assert.Single(_stage.View.Waiting);
        // Two laps for two tracks: which one the others belong to, nobody knows.
        _stage.Pass(300).Download("1_bmwm4gt3.blap", ShopStage.Lap("bmwm4gt3", @"spa\2024\up")).Download("2_bmwm4gt3.blap", ShopStage.Lap("bmwm4gt3", @"imola\gp")).Download("R.sto", ShopStage.Sto(3)).Pass(10);
        Assert.Equal(2, _stage.View.Waiting.Count);
    }

    [Fact]
    public void A_name_that_speaks_of_another_series_does_not_follow_its_neighbours()
    {
        const string gng = "https://app.grid-and-go.com/x";
        _stage.Download("26S3-W12-GnG-LeMans-Ferrari296GT3-Q.sto", ShopStage.Sto(1), gng).Pass(10).Download("26S3-GnG-DTM-Q.sto", ShopStage.Sto(2), gng).Pass(10);
        Assert.Equal(["ferrari296gt3/LMS/26S3-W12-GnG-LeMans-Ferrari296GT3-Q.sto"], _stage.InPlace);
        Assert.Equal(["26S3-GnG-DTM-Q.sto"], Assert.Single(_stage.View.Waiting).Files);
        // The same event and nothing else that is not known: that is one pack.
        _stage.Pass(300).Download("HYMO_GTS_26S2_F296_Spa_CR.sto", ShopStage.Sto(3), ShopStage.Unknown).Download("HYMO_GTS_26S2_F296_CQ.sto", ShopStage.Sto(4), ShopStage.Unknown).Pass(10);
        Assert.Equal(2, _stage.View.Waiting.Count);         // without a page nobody knows that they came together
        _stage.Pass(300).Download("HYMO_GTS_26S2_F296_Fuji_CR.sto", ShopStage.Sto(5), "https://www.hymosetups.com/x").Download("HYMO_GTS_26S2_F296_WQ.sto", ShopStage.Sto(6), "https://www.hymosetups.com/x").Pass(10);
        Assert.Contains("ferrari296gt3/FUJ/HYMO_GTS_26S2_F296_WQ.sto", _stage.InPlace);
    }

    // ---- answers ----

    [Fact]
    public void Nobody_is_asked_twice_about_the_same_file()
    {
        _stage.Download("Q.sto", ShopStage.Sto(1)).Pass(300).Download("Q (1).sto", ShopStage.Sto(1, mark: 2)).Pass(300);
        _stage.Desk.Answer(Assert.Single(_stage.View.Waiting).Id, "bmwm4gt3", "SPA");
        // A week later he downloads it once more, and he has said then where it belongs.
        _stage.Now = _stage.Now.AddDays(7);
        _stage.Download("Q (2).sto", ShopStage.Sto(1, mark: 3)).Pass(300);
        Assert.Empty(_stage.View.Waiting);
        Assert.Equal(["bmwm4gt3/SPA/Q.sto"], _stage.InPlace);
        // Another setup with this name is another question.
        _stage.Download("Q (3).sto", ShopStage.Sto(2)).Pass(300);
        Assert.Single(_stage.View.Waiting);
    }

    [Theory]
    [InlineData("VRS_26S4AB_NSXGT3_Atlanta", "ATL", "ATL ATS")]
    [InlineData("VRS_26S4AB_NSX_Nurburgring", "NORD", "NORD NURB")]
    public void What_a_shop_means_by_a_word_for_two_tracks_is_asked_once(string start, string code, string likely)
    {
        _stage.Download($"{start}_R1.sto", ShopStage.Sto(1)).Pass(300);
        var question = Assert.Single(_stage.View.Waiting);
        Assert.Equal(("Acura NSX GT3 EVO 22", likely), (question.Car, string.Join(' ', question.Tracks.Where(track => track.IsLikely).Select(track => track.Id).Order())));
        _stage.Desk.Answer(question.Id, "", code);
        _stage.Download($"{start}_Q1.sto", ShopStage.Sto(2)).Pass(300);
        Assert.Equal([$"acuransxevo22gt3/{code}/{start}_Q1.sto", $"acuransxevo22gt3/{code}/{start}_R1.sto"], _stage.InPlace);
    }

    [Fact]
    public void One_answer_is_for_all_files_that_came_together_and_its_word_is_remembered_for_this_shop()
    {
        _stage.Download("25S1W10-GnG-PCUP-Hung-Race.sto", ShopStage.Sto(1), "https://app.grid-and-go.com/x").Download("25S1W10-GnG-PCUP-Hung-Q-Safe.sto", ShopStage.Sto(2), "https://app.grid-and-go.com/x").Pass();
        var question = Assert.Single(_stage.View.Waiting);
        Assert.Equal(["porsche9922cup", "porsche992cup"], question.Cars.Where(car => car.IsLikely).Select(car => car.Id).Order());
        Assert.Equal(("Monza", "Road America"), (question.Tracks[1].Name, question.Tracks[0].Name));       // where he drives comes first
        _stage.Desk.Answer(question.Id, "porsche9922cup", "HUN");
        Assert.Equal(["porsche9922cup/HUN/25S1W10-GnG-PCUP-Hung-Q-Safe.sto", "porsche9922cup/HUN/25S1W10-GnG-PCUP-Hung-Race.sto"], _stage.InPlace);
        Assert.Empty(_stage.View.Waiting);

        _stage.Pass(300).Download("25S1W11-GnG-PCUP-Hung-R.sto", ShopStage.Sto(3), ShopStage.Unknown).Pass(300);
        Assert.Contains("porsche9922cup/HUN/25S1W11-GnG-PCUP-Hung-R.sto", _stage.InPlace);
        // Another shop may mean something else by the same word.
        _stage.Download("P1Doks_PCUP_Hung_R.sto", ShopStage.Sto(4), ShopStage.Unknown).Pass();
        Assert.Single(_stage.View.Waiting);
    }

    [Fact]
    public void A_car_that_has_only_ordinary_words_in_its_name_is_asked_about_once()
    {
        foreach (var car in new[] { "latemodel2023", "superlatemodel" }) Directory.CreateDirectory(Path.Combine(_stage.Setups, car));
        _stage.Download("GO 26S1 Late Model Stock SouthBoston R.sto", ShopStage.Sto(1), ShopStage.Go).Pass(300);
        _stage.Desk.Answer(Assert.Single(_stage.View.Waiting).Id, "latemodel2023", "");
        _stage.Download("GO 26S2 Late Model Stock Martinsville Q.sto", ShopStage.Sto(2), ShopStage.Go).Pass(300);
        Assert.Equal(["latemodel2023/MRV/GO 26S2 Late Model Stock Martinsville Q.sto", "latemodel2023/SBO/GO 26S1 Late Model Stock SouthBoston R.sto"], _stage.InPlace);
        _stage.Download("GO 26S2 Super Late Model Martinsville Q.sto", ShopStage.Sto(3), ShopStage.Go).Pass(300);
        Assert.Single(_stage.View.Waiting);
    }

    /// <summary>The name of a race is on another track every week, and for another car.</summary>
    [Fact]
    public void A_word_that_cannot_stand_for_the_answer_is_not_learned()
    {
        const string gng = "https://app.grid-and-go.com/x";
        _stage.Download("26S4-W05-GnG-Thrustmaster-Ferrari296GT3-Q.sto", ShopStage.Sto(1), gng).Pass(300);
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "", "MON");
        _stage.Pass(300).Download("26S4-W05-GnG-Monza-Thrustmaster-R.sto", ShopStage.Sto(2), gng).Pass(300);
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "ferrari296gt3", "");
        Assert.Equal(2, _stage.InPlace.Count);
        _stage.Pass(300).Download("26S4-W06-GnG-Thrustmaster-Ferrari296GT3-Q.sto", ShopStage.Sto(3), gng).Pass(300).Download("26S4-W06-GnG-Spa-Thrustmaster-R.sto", ShopStage.Sto(4), gng).Pass(300);
        Assert.Equal((2, 2), (_stage.InPlace.Count, _stage.View.Waiting.Count));
    }

    /// <summary>A shop calls one car "992GT3" all year. "Ferrari" is the GT3 in this race and the GTE in the next, and "GTP" is a class.</summary>
    [Theory]
    [InlineData("26S4-W05-GnG-{0}-Ferrari-Q.sto", "ferrari296gt3", false)]
    [InlineData("26S4-W05-GnG-{0}-GTP-Q.sto", "ferrari296gt3", false)]
    [InlineData("26S4-W05-GnG-{0}-M4-Q.sto", "bmwm4gt3", false)]
    [InlineData("26S4-W05-GnG-{0}-992GT3-Q.sto", "porsche992rgt3", true)]
    [InlineData("26S4-W05-GnG-{0}-LGT3-Q.sto", "lamborghinitemerariogt3", true)]
    [InlineData("26S4-W05-GnG-{0}-AMVGT3-Q.sto", "amvantageevogt3", true)]
    public void A_make_alone_is_asked_about_every_time_and_the_own_word_of_a_shop_once(string name, string car, bool isLearned)
    {
        const string gng = "https://app.grid-and-go.com/x";
        foreach (var more in new[] { "amvantageevogt3", "ferrari488gte", "porsche963gtp" }) Directory.CreateDirectory(Path.Combine(_stage.Setups, more));
        _stage.Download(string.Format(name, "Monza"), ShopStage.Sto(1), gng).Pass(300);
        _stage.Desk.Answer(Assert.Single(_stage.View.Waiting).Id, car, "");
        _stage.Pass(300).Download(string.Format(name, "Spa"), ShopStage.Sto(2), gng).Pass(300);
        Assert.Equal(isLearned ? 2 : 1, _stage.InPlace.Count);
        Assert.Equal(isLearned ? 0 : 1, _stage.View.Waiting.Count);
    }

    [Fact]
    public void An_answer_that_is_taken_back_is_forgotten()
    {
        _stage.Download("GO 26S4 GTS 992GT3 Suzuka R.sto", ShopStage.Sto(1), ShopStage.Go).Pass(300);
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "porsche9922cup", "SUZ");
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        _stage.Download("GO 26S4 GTS 992GT3 Spa R.sto", ShopStage.Sto(2), ShopStage.Go).Pass();
        Assert.Empty(_stage.InPlace);
        Assert.Single(_stage.View.Waiting);
    }

    [Fact]
    public void A_word_that_has_meant_two_cars_is_asked_about_every_time()
    {
        Next("Suzuka");
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "porsche992rgt3", "SUZ");
        Next("Spa");
        Assert.Contains("porsche992rgt3/SPA/GO 26S4 GTS 992GT3 Spa R.sto", _stage.InPlace);
        // He takes that back: it was for the Cup.
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Next("Imola");
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        _stage.Desk.TakeBack(_stage.View.Placed[0].Id);
        Next("Fuji");
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "porsche9922cup", "FUJ");
        Next("Sebring");
        Assert.Contains("porsche9922cup/SEB/GO 26S4 GTS 992GT3 Sebring R.sto", _stage.InPlace);

        void Next(string track) => _stage.Download($"GO 26S4 GTS 992GT3 {track} R.sto", ShopStage.Sto(track.Length * 7), ShopStage.Go).Pass(300);
    }

    [Fact]
    public void Files_can_be_left_where_they_are_and_questions_survive_a_restart()
    {
        _stage.Download("Q.sto", ShopStage.Sto(1)).Pass(300).Download("R.sto", ShopStage.Sto(2)).Pass();
        _stage.Start();
        Assert.Equal(["R.sto", "Q.sto"], _stage.View.Waiting.Select(waiting => waiting.Files[0]));
        // The download itself may be gone by now.
        File.Delete(Path.Combine(_stage.Downloads, "R.sto"));
        _stage.Desk.Answer(_stage.View.Waiting[0].Id, "bmwm4gt3", "MON");
        _stage.Desk.Leave(_stage.View.Waiting[0].Id);
        Assert.Equal(["bmwm4gt3/MON/R.sto"], _stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_stage.Own, "shops-files", "waiting")));
    }

    // ---- hostile and broken files ----

    [Fact]
    public void Nothing_leaves_the_setup_folder_whatever_a_zip_says()
    {
        _stage.Download("BMW M4 GT3 Monza.zip", ShopStage.Zip(("../../../../evil.sto", ShopStage.Sto(1)), (@"..\..\C:\Windows\con.sto", ShopStage.Sto(2)), ("/etc/cron.sto", ShopStage.Sto(3)), ("a/ .sto", ShopStage.Sto(4)), ($"{new string('x', 300)}.sto", ShopStage.Sto(5)), ("run.exe", [77, 90]), ("b.sto.exe", [77, 90]), ("../own/shops/evil/shop.json", [123, 125]), ("../own/shops/evil/fetch.ps1", [65]))).Pass();
        _stage.Desk.Look();
        Assert.Empty(_stage.View.AddOns);            // a download never becomes an add-on
        Assert.Equal(["bmwm4gt3/MON/_con.sto", "bmwm4gt3/MON/cron.sto", "bmwm4gt3/MON/evil.sto", $"bmwm4gt3/MON/{new string('x', 100)}.sto"], _stage.InPlace);
        Assert.Empty(Directory.GetFiles(_stage.Root, "*", SearchOption.TopDirectoryOnly));
    }

    [Theory]
    [InlineData("name (1).sto", "name.sto")]
    [InlineData("name(12).sto", "name.sto")]
    [InlineData("name (wet).sto", "name (wet).sto")]
    [InlineData("(1).sto", "(1).sto")]
    [InlineData("COM1.sto", "_COM1.sto")]
    [InlineData("nul.x.sto", "_nul.x.sto")]
    [InlineData("a:b|c?.STO", "abc.sto")]
    [InlineData("dots...sto", "dots.sto")]
    [InlineData("  .sto", "")]
    [InlineData("C:evil.sto", "Cevil.sto")]
    [InlineData("no ending", "")]
    public void Names_are_made_safe(string raw, string clean) => Assert.Equal(clean, Parcel.CleanName(raw, fromBrowser: true));

    [Fact]
    public void Damaged_files_are_told_and_not_put_anywhere()
    {
        _stage.Download("VRS_296GT3_Monza_R1.sto", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Please sign in to download this setup. It is only for subscribers.</body></html>"));
        _stage.Download("VRS_296GT3_Monza_Q1.sto", ShopStage.Sto(1)[..1200]);
        _stage.Download("1_ferrari296gt3.blap", ShopStage.Lap("ferrari296gt3", @"monza\full")[..40_000]);
        _stage.Download("broken.zip", [80, 75, 3, 4, 1, 2, 3]).Pass();
        Assert.Empty(_stage.InPlace);
        Assert.Empty(_stage.View.Waiting);
        Assert.Equal("3 downloads are damaged or no setup at all. Download them again. A zip is damaged, locked with a password or too large, so not all of its setups are in place.", _stage.View.Problem);
        // A good one makes it well again.
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(1)).Pass();
        Assert.Equal("", _stage.View.Problem);
    }

    [Fact]
    public void A_zip_that_grows_without_end_is_left()
    {
        var room = new byte[40 << 20];
        _stage.Download("BMW M4 GT3 Monza.zip", ShopStage.Zip(("bomb.sto", room), ("R.sto", ShopStage.Sto(1)))).Pass();
        Assert.Equal(["bmwm4gt3/MON/R.sto"], _stage.InPlace);
    }

    [Fact]
    public void Endless_names_in_a_zip_cost_no_time()
    {
        var folder = string.Concat(Enumerable.Repeat("bmw m4 gt3 r evo ", 200));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _stage.Download("BMW M4 GT3 Monza.zip", ShopStage.Zip([.. Enumerable.Range(0, 20).Select(i => ($"{folder}/{i}.sto", ShopStage.Sto(i)))])).Pass();
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:F0} seconds");
    }

    [Fact]
    public void A_zip_that_cannot_be_read_to_its_end_is_told()
    {
        var pack = ShopStage.Zip(("Q.sto", ShopStage.Sto(1)), ("R.sto", ShopStage.Sto(2)));
        // Locked with a password: every file has a mark for that, beside it and in the list at the end.
        foreach (var head in (byte[][])[[80, 75, 3, 4], [80, 75, 1, 2]])
            for (var at = pack.AsSpan().IndexOf(head); at >= 0; at = pack.AsSpan(at + 4).IndexOf(head) is >= 0 and var next ? at + 4 + next : -1) pack[at + (head[2] == 3 ? 6 : 8)] |= 1;
        _stage.Download("GO 26S4 296GT3 Monza.zip", pack, ShopStage.Go).Pass();
        Assert.Empty(_stage.InPlace);
        Assert.Equal("A zip is damaged, locked with a password or too large, so not all of its setups are in place.", _stage.View.Problem);
        // One that holds nothing for us is nobody's business.
        _stage.Download("holiday.zip", [80, 75, 3, 4, 1, 2, 3], ShopStage.Unknown).Pass();
        Assert.Equal("", _stage.View.Problem);
    }

    /// <summary>A lap whose sector ends behind the moon: whoever makes room for it has no memory left.</summary>
    [Fact]
    public void One_bad_file_does_not_hold_up_the_others()
    {
        var lap = ShopStage.Lap("ferrari296gt3", @"monza\full");
        const int sectors = 1468, first = 1472, bytes = 32;
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(lap.AsSpan(first + ((lap[sectors] - 1) * bytes) + 4), 3e12f);
        _stage.Download("1_ferrari296gt3.blap", lap).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.Equal("1 download is damaged or no setup at all. Download it again.", _stage.View.Problem);
    }

    // ---- a disk that refuses ----

    [Fact]
    public void What_could_not_be_written_leaves_nothing_behind_and_is_tried_again()
    {
        const string name = "VRS_296GT3_Suzuka_R1.sto";
        // Something else has the name: Windows refuses at the last step, as it does on a full disk.
        var folder = Path.Combine(_stage.Setups, "ferrari296gt3", "SUZ");
        Directory.CreateDirectory(Path.Combine(folder, name));
        _stage.Download(name, ShopStage.Sto(1)).Download("Q.sto", ShopStage.Sto(2), ShopStage.Unknown).Pass(300);
        Assert.Empty(_stage.InPlace);
        Assert.Equal("Windows did not allow a setup to be put in place. It is tried again with the next download.", _stage.View.Problem);
        Directory.Delete(Path.Combine(folder, name));
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(3)).Pass(300);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto", $"ferrari296gt3/SUZ/{name}"], _stage.InPlace);
        Assert.Equal(["Q.sto"], Assert.Single(_stage.View.Waiting).Files);
    }

    [Fact]
    public void A_question_that_cannot_be_kept_is_told_and_comes_later()
    {
        // Where our own files should lie is something else.
        var store = Path.Combine(_stage.Own, "shops-files");
        File.WriteAllText(store, "");
        _stage.Download("Q.sto", ShopStage.Sto(1), ShopStage.Unknown).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(2)).Pass(300);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.StartsWith("Windows did not allow", _stage.View.Problem);
        Assert.Empty(_stage.View.Waiting);
        File.Delete(store);
        _stage.Desk.DownloadsChanged();
        _stage.Pass(300);
        Assert.Equal(["Q.sto"], Assert.Single(_stage.View.Waiting).Files);
        Assert.Equal(("", 1), (_stage.View.Problem, _stage.View.Placed.Count));
    }
}
