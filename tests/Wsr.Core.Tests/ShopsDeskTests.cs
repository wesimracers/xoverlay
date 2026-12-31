using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Shops;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>When something happens: only when he wants it, never while he drives, once a week, and add-ons only when he has allowed exactly these files.</summary>
public sealed class ShopsDeskTests : IDisposable
{
    private readonly ShopStage _stage = new();

    public void Dispose() => _stage.Dispose();

    // ---- downloads ----

    [Fact]
    public void The_first_time_he_is_asked_and_nothing_is_touched_before()
    {
        _stage.Set(sort: null).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Download("holiday.zip", ShopStage.Zip(("beach.jpg", [1]))).Pass(30);
        Assert.Empty(_stage.InPlace);
        Assert.Equal(1, _stage.View.Offered);
        Assert.Equal("New setups: 1 setup in your downloads. Click here if wesimracers shall put it in place.", Assert.Single(_stage.Told));
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.Set(sort: true).Pass().InPlace);
        Assert.Equal(0, _stage.View.Offered);
    }

    [Fact]
    public void One_message_for_one_visit_and_none_a_second_time()
    {
        _stage.Set(sort: null);
        for (var i = 0; i < 4; i++) _stage.Download($"VRS_296GT3_Monza_R{i}.sto", ShopStage.Sto(i)).Pass(8);
        Assert.Empty(_stage.Told);
        _stage.Pass(30);
        Assert.Equal("New setups: 4 setups in your downloads. Click here if wesimracers shall put them in place.", Assert.Single(_stage.Told));
        // The app is started the next day, and he has not answered yet: he has read it.
        _stage.Start();
        _stage.Pass(60);
        Assert.Equal((1, 4), (_stage.Told.Count, _stage.View.Offered));
        _stage.Set(sort: true).Pass(60);
        Assert.Equal("In place: 4 setups for the Ferrari 296 GT3 at Monza are in place (MON).", _stage.Told[^1]);
        // Whoever clicks something that he has already wants to know that it was seen.
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(1)).Pass(60);
        Assert.Equal((3, "There already: 1 file lies in its folder already."), (_stage.Told.Count, _stage.Told[^1]));
    }

    [Fact]
    public void Short_names_do_not_put_the_same_setup_there_once_more_a_week_later()
    {
        _stage.Set(shortNames: true).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass(300);
        _stage.Now = _stage.Now.AddDays(7);
        _stage.Download("VRS_296GT3_Monza_R1 (1).sto", ShopStage.Sto(1, mark: 2)).Pass(300);
        Assert.Equal(["ferrari296gt3/MON/R_261222.sto"], _stage.InPlace);
    }

    /// <summary>His own script for the setups of a shop did that, and nothing else of the file may change: iRacing would not open it.</summary>
    [Theory]
    [InlineData("Soft on the kerbs.\r\nTry one click more wing. \u041f\u0440\u0438\u0432\u0435\u0442 \U0001f3c1")]
    [InlineData("a")]
    [InlineData("")]
    public void Without_notes_only_the_notes_go(string notes)
    {
        var (with, bare) = (ShopStage.Sto(1, notes: notes), ShopStage.Sto(1));
        Assert.Equal(bare, Parcel.WithoutNotes(with));
        _stage.Set(withoutNotes: true).Download("VRS_296GT3_Monza_R1.sto", with).Pass(60);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.Equal(bare, File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "VRS_296GT3_Monza_R1.sto")));
        Assert.Equal(with, File.ReadAllBytes(Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto")));
        // The same one with its notes is no other setup, and ours can be taken back.
        _stage.Set().Download("VRS_296GT3_Monza_R1 (1).sto", with).Pass(60);
        Assert.Single(_stage.InPlace);
        _stage.Desk.TakeBack(Assert.Single(_stage.View.Placed).Id);
        Assert.Empty(_stage.InPlace);
    }

    /// <summary>Another version, a length that does not fit, a file that ends too early: what we do not understand we do not touch.</summary>
    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 9_999_999)]
    [InlineData(8, 0)]
    [InlineData(8, 2241)]
    [InlineData(12, 3)]
    [InlineData(12, 999_999)]
    public void A_setup_whose_head_does_not_fit_keeps_its_notes(int at, int number)
    {
        var odd = ShopStage.Sto(1, notes: "Soft on the kerbs.");
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(odd.AsSpan(at), number);
        Assert.Same(odd, Parcel.WithoutNotes(odd));
    }

    /// <summary>Two Windows users can share their settings. Whose downloads are looked at is still a question for each of them.</summary>
    [Fact]
    public void The_yes_of_one_windows_user_does_not_count_for_the_downloads_of_another()
    {
        var son = Directory.CreateDirectory(Path.Combine(_stage.Root, "son")).FullName;
        var downloads = Directory.CreateDirectory(Path.Combine(son, "Downloads")).FullName;
        using var desk = new ShopDesk(son, _stage.Setups, () => "", downloads, Util.RunAtOnce.Instance, _stage, _stage, _stage);
        desk.Apply(_stage.Settings);
        for (var i = 0; i < 20; i++, _stage.Now = _stage.Now.AddSeconds(1)) desk.Check(false, () => false);
        File.WriteAllBytes(Path.Combine(downloads, "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1));
        desk.DownloadsChanged();
        for (var i = 0; i < 20; i++, _stage.Now = _stage.Now.AddSeconds(1)) desk.Check(false, () => false);
        Assert.Empty(_stage.InPlace);
        Assert.Equal(1, desk.View.Offered);
    }

    [Fact]
    public void Off_means_off()
    {
        Assert.False(_stage.Set(sort: false).Desk.Watches);
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass(30);
        Assert.Empty(_stage.InPlace);
        Assert.Empty(_stage.Told);
        // Switched on again: what has come meanwhile may be the downloads of a year. It is old, until he asks for it.
        Assert.Empty(_stage.Set(sort: true).Pass(30).InPlace);
        Assert.Single(_stage.Download("VRS_296GT3_Spa_R1.sto", ShopStage.Sto(2)).Pass().InPlace);
        _stage.Desk.SortOldOnes();
        Assert.Equal(2, _stage.Pass().InPlace.Count);
    }

    [Fact]
    public void What_lay_there_before_is_left_until_he_asks_for_it()
    {
        File.WriteAllBytes(Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1));
        File.Delete(SorterBook.PathIn(_stage.Own));
        _stage.Start();
        _stage.Pass(20);
        Assert.Empty(_stage.InPlace);
        _stage.Desk.SortOldOnes();
        Assert.Single(_stage.Pass().InPlace);
    }

    /// <summary>Downloads on a drive that is not connected, or that he has moved to another place: old files stay old.</summary>
    [Fact]
    public void Old_files_do_not_become_new_when_their_folder_was_away()
    {
        File.WriteAllBytes(Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1));
        File.Delete(SorterBook.PathIn(_stage.Own));
        for (var times = 0; times < 2; times++)
        {
            Directory.Move(_stage.Downloads, $"{_stage.Downloads} away");
            _stage.Start();
            _stage.Desk.DownloadsChanged();
            _stage.Pass(20);
            Directory.Move($"{_stage.Downloads} away", _stage.Downloads);
            _stage.Desk.DownloadsChanged();
            Assert.Empty(_stage.Pass(20).InPlace);
            Assert.Empty(_stage.View.Waiting);
        }
        Assert.Single(_stage.Download("VRS_296GT3_Spa_R1.sto", ShopStage.Sto(2)).Pass().InPlace);
        // Another folder that is full already.
        var other = Directory.CreateDirectory(Path.Combine(_stage.Root, "other downloads")).FullName;
        File.WriteAllBytes(Path.Combine(other, "VRS_296GT3_Fuji_R1.sto"), ShopStage.Sto(3));
        _stage.Start(other);
        Assert.Single(_stage.Pass(20).InPlace);
    }

    [Fact]
    public void What_has_piled_up_is_sorted_with_the_oldest_first_so_the_newest_has_the_date()
    {
        foreach (var (name, seed, days) in new[] { ("VRS_296GT3_Monza_R1 (1).sto", 2, -3), ("VRS_296GT3_Monza_R1.sto", 1, -80) })
        {
            File.WriteAllBytes(Path.Combine(_stage.Downloads, name), ShopStage.Sto(seed));
            File.SetLastWriteTimeUtc(Path.Combine(_stage.Downloads, name), _stage.Now.UtcDateTime.AddDays(days));
        }
        _stage.Desk.SortOldOnes();
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto", "ferrari296gt3/MON/VRS_296GT3_Monza_R1_261224.sto"], _stage.Pass().InPlace);
        Assert.Equal(ShopStage.Sto(1), File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "VRS_296GT3_Monza_R1.sto")));
    }

    [Fact]
    public void What_has_piled_up_over_the_years_is_sorted_in_portions()
    {
        const int files = 24;
        for (var i = 0; i < files; i++) _stage.Download($"VRS_296GT3_Monza_R1 v{i}.sto", [.. ShopStage.Sto(i), .. new byte[3_900_000]]);
        _stage.Pass(7);
        Assert.InRange(_stage.InPlace.Count, 1, files - 1);
        Assert.Equal(files, _stage.Pass(10).InPlace.Count);
    }

    [Fact]
    public void Nothing_happens_while_he_drives_and_everything_right_after()
    {
        _stage.Drives = _stage.GameRuns = true;
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass(300);
        Assert.Empty(_stage.InPlace);
        // In the garage, the game still runs: he can load it at once.
        _stage.Drives = false;
        Assert.Single(_stage.Pass().InPlace);
    }

    [Fact]
    public void A_download_counts_when_the_browser_has_finished_it()
    {
        // Firefox: an empty file with the final name, and the real one beside it.
        _stage.Download("VRS_296GT3_Monza_R1.sto", []).Download("VRS_296GT3_Monza_R1.sto.part", ShopStage.Sto(1)).Pass(10);
        File.WriteAllBytes(Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1)[..700]);
        _stage.Pass(10);
        Assert.Empty(_stage.InPlace);
        File.Delete(Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto.part"));
        // Edge: another ending until the last byte.
        _stage.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Download("Unconfirmed 1234.crdownload", ShopStage.Sto(2)).Pass(10);
        Assert.Equal(["ferrari296gt3/MON/VRS_296GT3_Monza_R1.sto"], _stage.InPlace);
        Assert.Equal("", _stage.View.Problem);
    }

    [Fact]
    public void A_file_that_another_program_is_writing_is_waited_for()
    {
        var path = Path.Combine(_stage.Downloads, "VRS_296GT3_Monza_R1.sto");
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(ShopStage.Sto(1));
            file.Flush();
            File.SetLastWriteTimeUtc(path, _stage.Now.UtcDateTime);
            _stage.Desk.DownloadsChanged();
            Assert.Empty(_stage.Pass(20).InPlace);
        }
        Assert.Single(_stage.Pass(10).InPlace);
    }

    [Fact]
    // public void Short_names_are_made_in_his_own_way_and_tell_two_of_one_kind_apart()  // 261226-174142 CLA
    public void Short_names_are_made_in_his_own_way_and_there_is_one_of_each_kind()  // 261226-174142 CLA
    {
        _stage.Set(shortNames: true).Download("VRS_26S4AB_296GT3_Monza_R1_112L.sto", ShopStage.Sto(1)).Download("VRS_26S4AB_296GT3_Monza_R1_Full.sto", ShopStage.Sto(2)).Download("VRS_26S4AB_296GT3_Monza_Q1_Wet.sto", ShopStage.Sto(3)).Download("VRS_26S4AB_296GT3_Monza_special.sto", ShopStage.Sto(4)).Pass(300);
        // Assert.Equal(["ferrari296gt3/MON/E_261222.sto", "ferrari296gt3/MON/E_261222_2.sto", "ferrari296gt3/MON/QW_261222.sto", "ferrari296gt3/MON/VRS_26S4AB_296GT3_Monza_special.sto"], _stage.InPlace);  // 261226-174142 CLA
        Assert.Equal(["ferrari296gt3/MON/E_261222.sto", "ferrari296gt3/MON/QW_261222.sto", "ferrari296gt3/MON/VRS_26S4AB_296GT3_Monza_special.sto"], _stage.InPlace);  // 261226-174142 CLA
        Assert.EndsWith("1 setup of a kind that this week has already stays in your downloads.", _stage.Told[^1], StringComparison.Ordinal);
        // Alone it is told too, and what is there stays as it is.
        var first = File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "E_261222.sto"));
        _stage.Download("VRS_26S4AB_296GT3_Monza_E2.sto", ShopStage.Sto(5)).Pass(300);
        Assert.Equal(("One of each kind: 1 setup of a kind that this week has already stays in your downloads.", 3), (_stage.Told[^1], _stage.InPlace.Count));
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "E_261222.sto")));
    }

    /// <summary>"_SAFE can continue. R1, R2, E1, Q1, BOP, FULL and numbers cannot": the usual one and the safe one, each of them once.</summary>
    [Fact]
    public void Of_several_of_one_kind_the_newest_one_gets_the_name_and_the_safe_one_its_own()
    {
        _stage.Set(shortNames: true).Download("VRS_26S4AB_296GT3_Monza.zip", ShopStage.Zip(("VRS_26S4AB_296GT3_Monza_R1_Safe.sto", ShopStage.Sto(1)), ("VRS_26S4AB_296GT3_Monza_R1.sto", ShopStage.Sto(2)), ("VRS_26S4AB_296GT3_Monza_R2.sto", ShopStage.Sto(3)), ("VRS_26S4AB_296GT3_Monza_R2_BOP_Safe.sto", ShopStage.Sto(4)))).Pass(300);
        Assert.Equal(["ferrari296gt3/MON/R_261222.sto", "ferrari296gt3/MON/R_261222_SAFE.sto"], _stage.InPlace);
        Assert.Equal(ShopStage.Sto(3), File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "R_261222.sto")));
        Assert.Equal(ShopStage.Sto(4), File.ReadAllBytes(Path.Combine(_stage.Setups, "ferrari296gt3", "MON", "R_261222_SAFE.sto")));
    }

    /// <summary>"I keep to myself the R RW E EW Q QW, then the system saves on the pattern R_261222_F67_MOSTLY_CLOUDY_H71_W10": the weather stands in the notes of VRS.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void His_plain_names_are_his_and_the_weather_comes_out_of_the_notes(bool shortNames)
    {
        const string notes = "Push from the second lap on.\r\n\r\nVRS\u00ae CONDITIONS\r\nStart date & time: 2027-03-01 9:10 am\r\nAir Temperature: 19.44 °C | 67.00 °F\r\nTrack temperature: 30 °C | 86 °F\r\nHumidity | Clouds: 71 % | MOSTLY_CLOUDY\r\nWind speed: 16.1 km/h | 10.0 mph\r\nWind direction: W\r\n";
        var folder = Path.Combine(_stage.Setups, "ferrari296gt3", "MON");
        // His own one is a copy of the very setup that comes from the shop now, and he has another one in the wet.
        File.WriteAllBytes(Path.Combine(folder, "R.sto"), ShopStage.Sto(1));
        File.WriteAllBytes(Path.Combine(folder, "RW.sto"), ShopStage.Sto(7));
        _stage.Set(shortNames: shortNames, withoutNotes: true).Download("Ferrari 296 GT3 Monza.zip", ShopStage.Zip(("R.sto", ShopStage.Sto(1, notes: notes)), ("RW.sto", ShopStage.Sto(2)))).Pass(300);
        // Without short names the shop's name counts, so what he has already does not come a second time.
        Assert.Equal(shortNames ? ["ferrari296gt3/MON/R.sto", "ferrari296gt3/MON/RW.sto", "ferrari296gt3/MON/RW_261222.sto", "ferrari296gt3/MON/R_261222_F67_MOSTLY_CLOUDY_H71_W10.sto"] : ["ferrari296gt3/MON/R.sto", "ferrari296gt3/MON/RW.sto", "ferrari296gt3/MON/RW_261224.sto"], _stage.InPlace);
        Assert.Equal(ShopStage.Sto(7), File.ReadAllBytes(Path.Combine(folder, "RW.sto")));
        Assert.Equal(ShopStage.Sto(1), File.ReadAllBytes(Path.Combine(folder, shortNames ? "R_261222_F67_MOSTLY_CLOUDY_H71_W10.sto" : "R.sto")));
    }

    // ---- week ----

    [Fact]
    public void A_new_race_week_is_told_once_also_over_new_year_and_after_three_weeks_without_the_pc()
    {
        Assert.True(_stage.Desk.IsNewWeek);
        _stage.Desk.WeekIsDone();
        Assert.False(_stage.Desk.IsNewWeek);
        _stage.Now = new DateTimeOffset(2026, 12, 28, 23, 59, 0, TimeSpan.Zero);
        Assert.False(_stage.Start().IsNewWeek);
        _stage.Now = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);
        Assert.True(_stage.Desk.IsNewWeek);
        _stage.Desk.WeekIsDone();
        _stage.Now = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.Zero);
        Assert.False(_stage.Desk.IsNewWeek);
        _stage.Now = new DateTimeOffset(2027, 1, 23, 9, 0, 0, TimeSpan.Zero);
        Assert.True(_stage.Start().IsNewWeek);
        _stage.Desk.WeekIsDone();
        Assert.False(_stage.Start().IsNewWeek);
    }

    // ---- cars that are newer than the app ----

    [Fact]
    public void A_car_that_no_table_knows_is_learned_from_a_session_in_which_it_drives()
    {
        const string file = "VRS_FutureGT3_Monza_R1.sto";
        Directory.CreateDirectory(Path.Combine(_stage.Setups, "tomorrowgt3evo"));
        _stage.Set(sort: false);
        Meet("tomorrowgt3evo", "Future GT3");
        _stage.Set(sort: true).Pass(5).Download(file, ShopStage.Sto(1)).Pass(300);
        Assert.Empty(_stage.InPlace);                  // while everything was off nobody has looked at the session
        _stage.Desk.Leave(_stage.View.Waiting[0].Id);

        Meet("tomorrowgt3evo", "Future GT3");
        Meet("bmwm4gt3", "BMW M4");                    // the session has a shorter name for this one than we have
        _stage.Start();
        _stage.Download(file.Replace("R1", "R2"), ShopStage.Sto(2)).Pass(300).Download("VRS_BMW_M4_GT3_Spa_R1.sto", ShopStage.Sto(3)).Pass();
        Assert.Equal(["bmwm4gt3/SPA/VRS_BMW_M4_GT3_Spa_R1.sto", "tomorrowgt3evo/MON/VRS_FutureGT3_Monza_R2.sto"], _stage.InPlace);
        Assert.Equal(["A setup for the BMW M4 GT3 EVO at Spa", "A setup for the Future GT3 at Monza"], _stage.View.Placed.Select(placed => placed.Text));

        void Meet(string path, string name)
        {
            var race = new LapsStage(2);
            race.Info = race.Info with { Drivers = [new DriverEntry { CarIndex = 0, IsPaceCar = true, CarPath = "safety pcar", CarName = "Pace car" }, new DriverEntry { CarIndex = 1, CarPath = path, CarName = name }] };
            race.Run(1, () => _stage.Desk.Follow(race.Race));
        }
    }

    // ---- where a setup is from ----

    [Fact]
    public void The_setup_lab_learns_which_setups_are_from_a_shop()
    {
        _stage.Download("Q.sto", ShopStage.Sto(1)).Download("1_bmwm4gt3.blap", ShopStage.Lap("bmwm4gt3", @"monza\full")).Pass();
        _stage.Download("GO3 720S LMGT3 MON E Q01.svm", ShopStage.Svm("McLaren_720S_LMGT3_Evo"), ShopStage.Unknown).Pass(200);
        _stage.Download("BMW M4 GT3 Monza by a friend.sto", ShopStage.Sto(9), "https://chat.example.com/").Pass();
        Assert.Equal("VRS", From(Sim.IRacing, "bmwm4gt3", "Q.sto"));
        Assert.Equal("GO Setups", From(Sim.LeMansUltimate, "McLaren 720S LMGT3 Evo", "GO3 720S LMGT3 MON E Q01"));
        Assert.Equal("a download", From(Sim.IRacing, "bmwm4gt3", "BMW M4 GT3 Monza by a friend.sto"));
        Assert.Equal("", From(Sim.IRacing, "ferrari296gt3", "Q.sto"));
        Assert.Equal("", From(Sim.IRacing, "bmwm4gt3", "my_race_7.sto"));
        // Put there by hand, but the name says it.
        Assert.Equal("P1Doks", From(Sim.IRacing, "bmwm4gt3", "P1Doks_BMWGT3_Spa_R.sto"));
        Assert.Equal("a shop", From(Sim.IRacing, "bmwm4gt3", "E_261215_F66_PARTLY_CLOUD_H56_S7.sto"));

        string From(Sim sim, string car, string setup) => _stage.Desk.ShopOf(sim, car, setup);
    }

    [Fact]
    public void Nothing_that_is_kept_or_told_holds_the_address_of_a_download()
    {
        _stage.Download("Q.sto", ShopStage.Sto(1)).Pass(300).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(2)).Pass();
        Assert.DoesNotContain(Directory.EnumerateFiles(_stage.Own, "*", SearchOption.AllDirectories), file => File.ReadAllText(file) is var text && (text.Contains("token") || text.Contains("example.com") || text.Contains("app.vrs")));
        Assert.Equal((Ui.Health.Waiting, "Say where your new setups belong."), _stage.Desk.State);
    }

    // ---- add-ons ----

    private const string Id = "pit-lane";

    private AddOnView One => Assert.Single(_stage.View.AddOns);

    /// <summary>It is installed and allowed, he has given his login, and no game has run for a while.</summary>
    private ShopStage Ready()
    {
        _stage.Install(Id);
        _stage.Desk.Allow(Id, One.AddOn.Print);
        _stage.Desk.KeepLogin(Id, "driver@example.com", "pässword\"1");
        return _stage;
    }

    [Fact]
    public void An_add_on_runs_once_a_week_and_what_it_brings_is_sorted_like_a_download()
    {
        _stage.Program = (work, input, line, _) =>
        {
            using var json = JsonDocument.Parse(input);
            var root = json.RootElement;
            Assert.Equal((1, "2026-12-22", "2026-12-28", work), (root.GetProperty("interface").GetInt32(), root.GetProperty("week").GetProperty("from").GetString()!, root.GetProperty("week").GetProperty("until").GetString()!, root.GetProperty("folder").GetString()!));
            Assert.Equal(("driver@example.com", "pässword\"1"), (root.GetProperty("login").GetProperty("name").GetString()!, root.GetProperty("login").GetProperty("password").GetString()!));
            Assert.Contains(root.GetProperty("cars").EnumerateArray(), car => car.GetProperty("folder").GetString() == "ferrari296gt3" && car.GetProperty("name").GetString() == "Ferrari 296 GT3");
            Assert.Equal(["ROA", "MON"], root.GetProperty("tracks").EnumerateArray().Select(track => track.GetProperty("code").GetString()!));
            line("2 setups found");
            File.WriteAllBytes(Path.Combine(work, "1.sto"), ShopStage.Sto(1));
            File.WriteAllBytes(Path.Combine(work, "2.sto"), ShopStage.Sto(2));
            File.WriteAllBytes(Path.Combine(work, "3.sto"), ShopStage.Sto(3));
            File.WriteAllText(Path.Combine(work, "virus.exe"), "MZ");
            File.WriteAllText(Path.Combine(work, "files.json"), """
                [ { "file": "1.sto", "car": "ferrari296gt3", "track": "Road America", "kind": "race", "name": "Ferrari race.sto", "weather": { "airF": 66.2, "sky": "Partly Cloudy", "humidity": 56, "wind": "S", "windMph": 6.7 } },
                  { "file": "2.sto", "car": "Ferrari 296 GT3", "track": "roadamerica full", "kind": "qualifying", "wet": true, "name": "../../Ferrari quali.sto", "weather": { "airF": 9999, "sky": "x" } },
                  { "file": "3.sto", "car": 7, "track": "nowhere" }, "nonsense" ]
                """);
            return Task.FromResult(new AddOnEnd(0));
        };
        _stage.Set(shortNames: true);
        Ready().Pass(60);
        Assert.Equal(0, _stage.Starts);     // the app has just started
        _stage.Pass(120);
        Assert.Equal(1, _stage.Starts);
        Assert.Equal(["ferrari296gt3/ROA/QW_261222.sto", "ferrari296gt3/ROA/R_261222_F66_PARTLY_CLOUD_H56_S7.sto"], _stage.InPlace);
        Assert.Equal("2 new in place, 1 wait for your answer.", One.Result);
        Assert.Equal("Pit Lane Setups", _stage.View.Placed[0].From);
        Assert.Equal(["3.sto"], Assert.Single(_stage.View.Waiting).Files);
        Assert.False(Directory.Exists(Path.Combine(_stage.Own, "shops-work")));

        _stage.Pass(3000);
        Assert.Equal(1, _stage.Starts);
        // The PC was off for three weeks: once is enough.
        _stage.Now = new DateTimeOffset(2027, 1, 14, 18, 0, 0, TimeSpan.Zero);
        _stage.Program = (_, _, _, _) => Task.FromResult(new AddOnEnd(0));
        _stage.Start();
        _stage.Pass(3000);
        Assert.Equal(2, _stage.Starts);
        Assert.Equal("It found nothing for this week.", One.Result);
        // Next Tuesday, but not before the hour that is set.
        _stage.Now = new DateTimeOffset(2027, 1, 19, 8, 50, 0, TimeSpan.Zero);
        Assert.Equal(2, _stage.Pass(500).Starts);
        Assert.Equal(3, _stage.Pass(200).Starts);
    }

    [Fact]
    public void What_an_add_on_knows_about_a_zip_or_a_folder_counts_for_everything_in_it()
    {
        _stage.Program = (work, _, _, _) =>
        {
            File.WriteAllBytes(Path.Combine(work, "1.zip"), ShopStage.Zip(("Q.sto", ShopStage.Sto(1)), ("R.sto", ShopStage.Sto(2))));
            File.WriteAllBytes(Path.Combine(work, "2.zip"), ShopStage.Zip(("E.sto", ShopStage.Sto(3))));
            Directory.CreateDirectory(Path.Combine(work, "pack", "ghost"));
            File.WriteAllBytes(Path.Combine(work, "pack", "S.sto"), ShopStage.Sto(4));
            File.WriteAllBytes(Path.Combine(work, "pack", "lap.blap"), ShopStage.Lap("bmwm4gt3", @"suzuka\grandprix"));
            File.WriteAllText(Path.Combine(work, "files.json"), """[ { "file": "1.zip", "car": "ferrari296gt3", "track": "Fuji" }, { "file": "2.zip", "name": "BMW M4 GT3 Spa.zip" } ]""");
            return Task.FromResult(new AddOnEnd(0));
        };
        Ready().Pass(1).Desk.Fetch(Id);
        Assert.Equal(["bmwm4gt3/SPA/E.sto", "bmwm4gt3/SUZ/S.sto", "bmwm4gt3/SUZ/lap.blap", "ferrari296gt3/FUJ/Q.sto", "ferrari296gt3/FUJ/R.sto"], _stage.InPlace);
    }

    [Fact]
    public void Nobody_but_the_driver_can_allow_an_add_on_and_one_changed_byte_takes_it_back()
    {
        _stage.Install(Id);
        _stage.Desk.KeepLogin(Id, "a", "b");
        Assert.Equal(0, _stage.Pass(1000).Starts);
        _stage.Desk.Fetch(Id);
        _stage.Desk.Allow(Id, "0000");
        _stage.Desk.Fetch(Id);
        Assert.Equal((0, false, false), (_stage.Starts, One.IsAllowed, One.WasAllowed));
        _stage.Desk.Allow(Id, One.AddOn.Print);
        _stage.Desk.Fetch(Id);
        Assert.Equal((1, true), (_stage.Starts, One.IsAllowed));

        foreach (var change in (Action<string>[])[folder => File.AppendAllText(Path.Combine(folder, "fetch.ps1"), " "), folder => File.WriteAllText(Path.Combine(folder, "json.py"), ""), folder => File.Move(Path.Combine(folder, "json.py"), Path.Combine(folder, "jsom.py"))])
        {
            // Changed behind the back of the app: it notices before it starts anything.
            change(Path.Combine(_stage.Desk.AddOnFolder, Id));
            _stage.Desk.Fetch(Id);
            Assert.Equal((1, false, true), (_stage.Starts, One.IsAllowed, One.WasAllowed));
            _stage.Desk.Allow(Id, One.AddOn.Print);
        }
        _stage.Desk.Fetch(Id);
        Assert.Equal(2, _stage.Starts);
        _stage.Desk.Forbid(Id);
        _stage.Desk.Fetch(Id);
        Assert.Equal((2, false, false), (_stage.Starts, One.IsAllowed, One.WasAllowed));
    }

    [Fact]
    public void A_game_that_starts_stops_the_add_on_and_it_goes_on_later()
    {
        var isStopped = false;
        _stage.Program = async (_, _, _, stop) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, stop);
            }
            finally
            {
                isStopped = true;
            }
            return new AddOnEnd(0);
        };
        Ready().Pass(130);
        Assert.True(One.IsRunning);
        Assert.Equal((Ui.Health.Good, "Fetching setups."), _stage.Desk.State);
        _stage.GameRuns = true;
        _stage.Pass(1);
        Until(() => !One.IsRunning);
        Assert.True(isStopped);
        Assert.Equal("It was stopped, because a game has started. It goes on later.", One.Result);
        _stage.Desk.Fetch(Id);
        Assert.Equal(1, _stage.Pass(4000).Starts);
        // The race is over. Two minutes later nobody has started another one.
        _stage.GameRuns = false;
        _stage.Program = (_, _, _, _) => Task.FromResult(new AddOnEnd(0));
        Assert.Equal(1, _stage.Pass(100).Starts);
        Assert.Equal(2, _stage.Pass(60).Starts);
    }

    [Fact]
    public void The_login_shows_up_nowhere_whatever_the_add_on_writes()
    {
        _stage.Program = (_, input, line, _) =>
        {
            line("signing in as driver@example.com with pässword\"1");
            line("https://example.com/login?user=driver%40example.com&pw=p%C3%A4ssword%221");
            line(input);
            line("Authorization: Basic " + Convert.ToBase64String("driver@example.com:pässword\"1"u8));
            line("{\"key\": \"pässword\\\"1\"}");
            return Task.FromResult(new AddOnEnd(3));
        };
        var log = new List<string>();
        Action<string> listen = line =>
        {
            lock (log) log.Add(line);
        };
        Util.Log.Written += listen;
        Ready().Desk.Fetch(Id);
        _stage.Pass(1).Desk.Fetch(Id);
        Util.Log.Written -= listen;
        Assert.StartsWith("It did not work: ", One.Result);
        lock (log) Assert.DoesNotContain(log, line => line.Contains("example.com") || line.Contains("ssword"));
        foreach (var text in Directory.EnumerateFiles(_stage.Own, "*", SearchOption.AllDirectories).Select(File.ReadAllText).Append(One.Result).Concat(One.Said)) Assert.DoesNotMatch("driver@|driver%40|driver\\\\u0040|p.{1,8}ssword|ZHJpdmVy", text);
    }

    [Fact]
    public void After_a_failure_it_is_tried_again_for_two_days()
    {
        _stage.Program = (_, _, line, _) =>
        {
            line("No connection to the shop.");
            return Task.FromResult(new AddOnEnd(1));
        };
        _stage.Now = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);
        Ready().Pass(130);
        Assert.Equal((1, "It did not work: No connection to the shop."), (_stage.Starts, One.Result));
        Assert.Equal(1, _stage.Pass(3600).Starts);
        Assert.Equal(2, _stage.Pass(4000).Starts);
        _stage.Now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(2, _stage.Pass(8000).Starts);
    }

    [Fact]
    public void One_that_he_has_stopped_does_not_come_back_by_itself_in_this_week()
    {
        _stage.Program = (_, _, _, stop) => Task.Delay(Timeout.Infinite, stop).ContinueWith<AddOnEnd>(_ => throw new OperationCanceledException(), TaskScheduler.Default);
        _stage.Now = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);
        Ready().Pass(130);
        _stage.Desk.StopFetching();
        Until(() => !One.IsRunning);
        Assert.Equal("You have stopped it.", One.Result);
        Assert.Equal(1, _stage.Pass(9000).Starts);
        _stage.Now = _stage.Now.AddDays(7);
        Assert.Equal(2, _stage.Pass(200).Starts);
        _stage.Desk.StopFetching();
        Until(() => !One.IsRunning);
    }

    [Fact]
    public void One_that_brings_far_too_much_does_not_fill_the_memory()
    {
        _stage.Program = (work, _, _, _) =>
        {
            for (var i = 0; i < 150; i++) File.WriteAllBytes(Path.Combine(work, $"VRS_296GT3_Monza_R{i:000}.sto"), [.. ShopStage.Sto(i), .. new byte[2_000_000]]);
            return Task.FromResult(new AddOnEnd(0));
        };
        Ready().Pass(1).Desk.Fetch(Id);
        Assert.InRange(_stage.InPlace.Count, 50, 149);
        Assert.Contains("too much for one time", One.Result);
    }

    /// <summary>What it leaves can be anything: no folder at all, a page in place of a zip, a zip in a zip.</summary>
    [Fact]
    public void Whatever_it_leaves_the_next_one_can_run()
    {
        foreach (var leave in (Action<string>[])[work => Directory.Delete(work, recursive: true), work => File.WriteAllText(Path.Combine(work, "pack.zip"), "<html>Please sign in</html>"), work => File.WriteAllBytes(Path.Combine(work, "a.zip"), ShopStage.Zip(("b.zip", ShopStage.Zip(("c.sto", ShopStage.Sto(1)))))), work => File.WriteAllText(Path.Combine(work, "files.json"), "{ \"file\": 7, ")])
        {
            _stage.Program = (work, _, _, _) =>
            {
                leave(work);
                return Task.FromResult(new AddOnEnd(0));
            };
            Ready().Pass(1).Desk.Fetch(Id);
            Assert.Equal((false, "It found nothing for this week."), (One.IsRunning, One.Result));
        }
        Assert.Equal(4, _stage.Starts);
    }

    [Fact]
    public async Task A_try_shows_where_files_would_go_and_changes_nothing()
    {
        _stage.Program = (work, input, line, _) =>
        {
            line(input.Contains("\"password\":\"p\\u00E4") ? "I am in with pässword\"1" : "no login");
            File.WriteAllBytes(Path.Combine(work, "VRS_296GT3_Monza_R1.sto"), ShopStage.Sto(1));
            File.WriteAllBytes(Path.Combine(work, "Q.sto"), ShopStage.Sto(2));
            File.WriteAllBytes(Path.Combine(work, "VRS_570S_GT4_Monza_R1.sto"), ShopStage.Sto(3));
            File.WriteAllBytes(Path.Combine(work, "half.sto"), ShopStage.Sto(4)[..1000]);
            File.WriteAllBytes(Path.Combine(work, "a.svm"), ShopStage.Svm("Ferrari_296_LMGT3"));
            File.WriteAllText(Path.Combine(work, "files.json"), """[ { "file": "a.svm", "track": "Spa" } ]""");
            File.WriteAllText(Path.Combine(work, "readme.txt"), "x");
            return Task.FromResult(new AddOnEnd(0));
        };
        Ready();
        var said = new List<string>();
        Assert.True(await _stage.Desk.TryAsync(Path.Combine(_stage.Desk.AddOnFolder, Id) + Path.DirectorySeparatorChar, said.Add, default));
        Assert.Equal(["Pit Lane Setups: starting fetch.ps1 with PowerShell, with your login.", "  I am in with ***"], said[..2]);
        Assert.Equal(["Q.sto: the app would ask for the car and the track.", $"VRS_296GT3_Monza_R1.sto: {Path.Combine("ferrari296gt3", "MON", "VRS_296GT3_Monza_R1.sto")}", "VRS_570S_GT4_Monza_R1.sto: iRacing has no folder for the McLaren 570S GT4 yet. It makes one when you start it.",
            "a.svm: Le Mans Ultimate has no folder for Spa yet. It makes one when you have been there.", "half.sto: damaged, or no setup at all.", "readme.txt: ignored, because it is no setup, no lap file and no zip."], said[2..^1].Order(StringComparer.Ordinal));
        Assert.Equal("5 files. Nothing was put in place, this was only a try.", said[^1]);
        Assert.Empty(_stage.InPlace);
        Assert.Equal((0, 0), (_stage.View.Waiting.Count, _stage.View.Placed.Count));
        Assert.False(Directory.Exists(Path.Combine(_stage.Own, "shops-try")));

        // One changed letter, or another folder: then it gets no login.
        File.AppendAllText(Path.Combine(_stage.Desk.AddOnFolder, Id, "fetch.ps1"), " ");
        said.Clear();
        await _stage.Desk.TryAsync(Path.Combine(_stage.Desk.AddOnFolder, Id), said.Add, default);
        Assert.Equal("  no login", said[1]);
        // And what is wrong with it is said.
        Assert.False(await _stage.Desk.TryAsync(_stage.Root, said.Add, default));
        Assert.Equal("There is no shop.json in this folder.", said[^1]);
        _stage.Program = (_, _, _, _) => Task.FromResult(new AddOnEnd(4));
        Assert.False(await _stage.Desk.TryAsync(Path.Combine(_stage.Desk.AddOnFolder, Id), said.Add, default));
        Assert.Equal("It has ended with code 4, so it did not work.", said[^1]);
    }

    [Fact]
    public void A_login_goes_with_its_add_on()
    {
        Ready();
        Assert.Equal(["shop:pit-lane:name", "shop:pit-lane:password"], _stage.Secrets.Keys.Order());
        Directory.Delete(Path.Combine(_stage.Desk.AddOnFolder, Id), recursive: true);
        _stage.Desk.Look();
        Assert.Empty(_stage.Secrets);
        Assert.Empty(_stage.View.AddOns);
        // The same one again is a stranger again.
        Assert.False(_stage.Install(Id).View.AddOns[0].IsAllowed);
    }

    [Theory]
    [InlineData("{ }", "shop.json needs \"interface\": 1. Another number is for another version of wesimracers.")]
    [InlineData("{ \"interface\": 1, ", "shop.json has a mistake near line 1.")]
    [InlineData("[]", "shop.json must begin with { and end with }.")]
    [InlineData("""{ "interface": 1, "address": "file:///C:/x", "start": "fetch.ps1" }""", "\"address\" must be the web page of the shop, beginning with https://.")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "fetch.bat" }""", "\"start\" must name a file that ends with .ps1, .py, .js, .mjs or .exe.")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "../other/fetch.ps1" }""", "The file named in \"start\" is not in this folder.")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "missing.py" }""", "The file named in \"start\" is not in this folder.")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "shop.json:fetch.ps1" }""", "\"start\" must be a plain file name: letters, digits, spaces and - _ . ( ).")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "fetch\u202E1sp.exe" }""", "\"start\" must be a plain file name: letters, digits, spaces and - _ . ( ).")]
    [InlineData("""{ "interface": 1, "address": "https://vrs.racing@example.com/x", "start": "fetch.ps1" }""", "\"address\" must be the web page of the shop, beginning with https://.")]
    [InlineData("""{ "interface": 1, "address": "https://example.com", "start": "fetch.ps1", "day": "Dienstag" }""", "\"day\" must be a day of the week in English, \"Tuesday\".")]
    public void What_is_wrong_with_an_add_on_is_said_in_one_sentence(string json, string problem)
    {
        _stage.Install(Id, json);
        Assert.Equal(problem, One.AddOn.Problem);
        _stage.Desk.Allow(Id, One.AddOn.Print);
        _stage.Desk.Fetch(Id);
        Assert.Equal((0, false), (_stage.Starts, One.IsAllowed));
    }

    [Theory]
    [InlineData("2026-12-22T09:00:00Z", "2026-12-22T09:00:00Z")]
    [InlineData("2026-12-22T08:59:59Z", "2026-12-15T09:00:00Z")]
    [InlineData("2027-01-04T12:00:00Z", "2026-12-29T09:00:00Z")]
    public void A_weekly_moment_is_the_last_one_that_has_passed(string now, string due) => Assert.Equal(DateTimeOffset.Parse(due), AddOn.LastDue(DayOfWeek.Tuesday, 9, DateTimeOffset.Parse(now)));

    /// <summary>What an add-on does goes on on another thread.</summary>
    private static void Until(Func<bool> isSo)
    {
        for (var tries = 0; tries < 500 && !isSo(); tries++) Thread.Sleep(10);
        Assert.True(isSo());
    }
}
