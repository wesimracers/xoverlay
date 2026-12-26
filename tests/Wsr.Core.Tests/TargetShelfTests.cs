using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The laps that lie on the PC of a driver, in folders of iRacing with names that do not always tell the truth.</summary>
public sealed class TargetShelfTests : IDisposable
{
    private const string Temerario = "lamborghinitemerariogt3", File1 = "100001_" + Temerario + ".blap", Monza = "monza full", RoadAmerica = "roadamerica full";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wsr-target-" + Guid.NewGuid().ToString("N")), _folder;
    private readonly KeptKnowledge _knowledge = new();
    private readonly List<string> _chosen = [];

    public TargetShelfTests()
    {
        _folder = Path.Combine(_root, "Documents", "iRacing");
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---- the PC ----

    private string Put(byte[] file, params string[] place)
    {
        var path = Path.Combine([_folder, .. place]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, file);
        return path;
    }

    /// <param name="slower">Seconds more than the fastest one.</param>
    private static byte[] Lap(string track, float slower = 0, string car = Temerario, int driver = 100001, string build = "2026.12.08.01")
    {
        var lap = BlapMaker.Lap();
        var share = (lap.Time + slower) / lap.Time;
        return BlapMaker.Write(new TargetLap(lap.Length, [.. lap.Seconds.ToArray().Select(time => time * share)], lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()), car, track.Replace(' ', '\\'), "Coach Example", build, driver);
    }

    private static readonly float Fastest = BlapMaker.Lap().Time;

    // ---- the game ----

    /// <summary>The driver on a track in a car. He sits in it, and time goes by without him moving.</summary>
    private sealed class Evening
    {
        private readonly Frame _frame = new();
        private readonly TargetShelf _shelf;
        private double _clock;

        public Evening(TargetShelf shelf, string track = Monza, string car = Temerario, Sim sim = Sim.IRacing, string setting = "")
        {
            _shelf = shelf;
            Race = new RaceState(new KeptKnowledge()) { Settings = new RaceSettings { Target = new TargetSettings { Lap = setting } } };
            Info = new RaceInfo
            {
                Sim = sim, Version = 1, SessionId = 1, GameBuild = "2026.12.16.02", Sessions = [new SessionItem(0, SessionKind.Practice, "Practice", double.NaN, -1)],
                Track = new TrackInfo { Key = "iracing-" + track.Length, Path = sim == Sim.IRacing ? track : "", Name = track, LengthMetres = 3000 }, PlayerCar = new PlayerCarInfo { Path = car, Name = car },
                Drivers = [new DriverEntry { CarIndex = 0, EntryId = 1, DriverId = 1001, ClassId = 1, CarPath = car }],
            };
            Pass(8, sits: false);
        }

        public RaceState Race { get; }
        public RaceInfo Info { get; }

        public void Pass(double seconds, bool sits = true)
        {
            for (var until = _clock + seconds; _clock < until; _clock += 0.5)
            {
                _frame.Clear();
                (_frame.Sim, _frame.SessionId, _frame.SessionIndex, _frame.Phase, _frame.PlayerIndex, _frame.CarCount, _frame.SessionTime, _frame.Clock) = (Info.Sim, 1, 0, SessionPhase.Racing, 0, 1, _clock, _clock);
                _frame.Player.Driving = sits;
                Race.Update(_frame, Info);
                _shelf.Follow(Race);
            }
        }
    }

    private TargetShelf Shelf(IWorker? worker = null) => new(_knowledge, NoCars.Instance, worker ?? RunAtOnce.Instance, _folder) { Choose = _chosen.Add };

    // ---- two laps by their names ----

    /// <summary>"Best user lap and-or the *.blap in the same car and track": whoever shows them gets both, whatever he drives against. Before somebody asks no file is read for that.</summary>
    [Theory]
    [InlineData("", 0.5f)]
    [InlineData("", -0.5f)]
    [InlineData(TargetSettings.None, 0.5f)]
    public void His_best_lap_and_the_lap_file_are_there_as_soon_as_somebody_shows_them(string setting, float slower)
    {
        Put(Lap(Monza), "setups", Temerario, "MON", File1);
        Put(Lap(Monza, slower, driver: 1001), "lapfiles", Monza, "his.blap");
        var evening = new Evening(Shelf(), Monza, setting: setting);
        var target = evening.Race.Target;
        Assert.Equal((null, null), target.ByName);
        target.Ask();
        evening.Pass(1);
        Assert.Equal((Fastest + slower, Fastest), (target.ByName.Best!.Time, target.ByName.File!.Time), Close);
        Assert.Equal((false, true), (target.ByName.Best.Bought, target.ByName.File.Bought));
        Assert.Equal(setting.Length > 0 ? null : slower < 0 ? target.ByName.Best : target.ByName.File, target.Lap);
        // Another track: there he has neither.
        evening = new Evening(Shelf(), RoadAmerica);
        evening.Race.Target.Ask();
        evening.Pass(1);
        Assert.Equal((null, null), evening.Race.Target.ByName);
    }

    /// <summary>He tries one lap file after the other and comes back to the first: each time it is that one, although not all of them stay in memory.</summary>
    [Fact]
    public void The_lap_file_is_the_one_that_he_has_chosen_and_else_the_fastest()
    {
        for (var i = 0; i < 7; i++) Put(Lap(Monza, i), "setups", Temerario, "MON", $"{i}.blap");
        var shelf = Shelf();
        var evening = new Evening(shelf, Monza);
        evening.Race.Target.Ask();
        evening.Pass(1);
        Assert.Equal((7, Fastest), (shelf.Fitting.Count, evening.Race.Target.ByName.File!.Time));
        foreach (var i in (int[])[3, 1, 5, 6, 2, 4, 3, 0, 5])
        {
            evening.Race.Settings = new RaceSettings { Target = new TargetSettings { Lap = shelf.Fitting[i].Id } };
            evening.Pass(1);
            Assert.Equal((Fastest + i, Fastest + i), (evening.Race.Target.Lap!.Time, evening.Race.Target.ByName.File!.Time), Close);
        }
    }

    private static readonly IEqualityComparer<(float, float)> Close = EqualityComparer<(float, float)>.Create((one, other) => MathF.Abs(one.Item1 - other.Item1) < 0.002f && MathF.Abs(one.Item2 - other.Item2) < 0.002f);

    // ---- found by itself ----

    /// <summary>Exactly what lies on the PC of a driver who buys his setups: nine setups and one lap in every folder, all laps with the same name, and one of them in the wrong place.</summary>
    [Fact]
    public void The_lap_that_fits_is_found_by_what_is_in_it_and_never_by_the_name_of_a_folder()
    {
        string[] setups = ["E_261215_F66_PARTLY_CLOUD_H56_S7", "Q_261215_F66_PARTLY_CLOUD_H56_S7", "R_261215_F66_PARTLY_CLOUD_H56_S7", "EW_261215_F66_H90_S7", "QW_261215_F66_H90_S7", "RW_261215_F66_H90_S7", "E_261215_R1_FULL_SAFE", "Q_261215_R1_FULL_SAFE", "R_261215_R1_FULL_SAFE"];
        foreach (var code in (string[])["MON", "ROA", "SPA"])
            foreach (var name in setups) Put([1, 2, 3], "setups", Temerario, code, name + ".sto");
        Put(Lap(RoadAmerica), "setups", Temerario, "MON", File1);
        Put(Lap("spa 2024 up", 1), "setups", Temerario, "SPA", File1);
        Put(Lap(Monza, car: "porsche9922cup"), "setups", "porsche9922cup", "MON", "100001_porsche9922cup.blap");

        var shelf = Shelf();
        var evening = new Evening(shelf, RoadAmerica);
        var lap = Assert.Single(shelf.Fitting);
        Assert.Equal((TargetSource.LapFile, "Coach Example", File1, true, new DateOnly(2026, 12, 8)), (lap.Source, lap.Driver, lap.Name, lap.Bought, lap.Build));
        Assert.Equal((lap, ""), (shelf.Now, shelf.Problem));
        // Before he has sat down in the car, and without a click.
        Assert.Equal((Fastest, true, TargetSource.LapFile), (evening.Race.Target.Lap!.Time, evening.Race.Target.Lap.Bought, evening.Race.Target.Lap.Source));

        // The same folders, one track further.
        evening = new Evening(shelf, Monza);
        Assert.Empty(shelf.Fitting);
        Assert.Equal((null, null), (shelf.Now, evening.Race.Target.Lap));
        Assert.Equal("Your folder MON (Monza) holds a lap file, but it is from Road America. It belongs in ROA.", shelf.Problem);
    }

    [Theory]
    [InlineData("ROA", RoadAmerica, "1 lap file for this car, but it is from Road America (folder ROA).")]
    [InlineData("Übung", RoadAmerica, "1 lap file for this car, but it is from Road America (folder Übung).")]
    [InlineData("", RoadAmerica, "1 lap file for this car, but it is from Road America.")]
    [InlineData("MON", "monza junior", "There is a lap file for Monza, but for another layout (junior).")]
    [InlineData("XYZ", "somewherenew gp", "1 lap file for this car, but it is from somewherenew gp (folder XYZ).")]
    [InlineData("MON", "somewherenew gp", "Your folder MON (Monza) holds a lap file, but it is from somewherenew gp.")]
    public void When_none_fits_one_sentence_says_what_lies_there(string folder, string track, string words)
    {
        Put(Lap(track), folder.Length == 0 ? ["setups", Temerario, File1] : ["setups", Temerario, folder, File1]);
        var shelf = Shelf();
        _ = new Evening(shelf);
        Assert.Equal(words, shelf.Problem);
    }

    [Fact]
    public void Of_several_that_do_not_fit_only_the_number_is_said_and_without_any_there_is_nothing_to_say()
    {
        var shelf = Shelf();
        _ = new Evening(shelf);
        Assert.Equal("", shelf.Problem);
        Put(Lap(RoadAmerica), "setups", Temerario, "ROA", File1);
        Put(Lap("spa 2024 up"), "setups", Temerario, "SPA", File1);
        shelf.Look();
        Assert.Equal("2 lap files for this car, but none from Monza.", shelf.Problem);
    }

    [Fact]
    public void A_lap_of_another_car_in_the_folder_of_this_one_is_named_too()
    {
        Put(Lap(Monza, car: "porsche9922cup"), "setups", Temerario, "MON", "100001_porsche9922cup.blap");
        var shelf = Shelf();
        _ = new Evening(shelf);
        Assert.Equal("1 lap file in the folder MON was driven with another car, the Porsche 911 Cup (992.2).", shelf.Problem);
        Put(Lap(Monza, car: "porsche9922cup"), "setups", Temerario, "SPA", "100001_porsche9922cup.blap");
        shelf.Look();
        Assert.Equal("2 lap files in the folder of this car were driven with other cars.", shelf.Problem);
    }

    /// <summary>He has switched the target off. Then nobody looks through his folders while he drives, but the page still shows what there is.</summary>
    [Fact]
    public void Without_a_target_nobody_searches_until_he_looks_at_the_page()
    {
        Put(Lap(Monza), "setups", Temerario, "MON", File1);
        var shelf = Shelf();
        var evening = new Evening(shelf, setting: TargetSettings.None);
        evening.Pass(5);
        Assert.Empty(shelf.Fitting);
        shelf.Look();
        evening.Pass(1);
        Assert.Equal((1, null), (shelf.Fitting.Count, shelf.Now));
        // Switched on again it is there at once, also when nobody has looked before.
        var (later, other) = (Shelf(), new Evening(Shelf(), setting: TargetSettings.None));
        evening = new Evening(later, setting: TargetSettings.None);
        evening.Race.Settings = new RaceSettings();
        evening.Pass(1);
        Assert.Equal(Fastest, evening.Race.Target.Lap?.Time);
        Assert.Null(other.Race.Target.Lap);
    }

    [Fact]
    public void Of_two_with_the_same_name_the_faster_one_counts_and_the_other_can_be_chosen()
    {
        Put(Lap(Monza, slower: 0.4f), "setups", Temerario, "MON", File1);
        Put(Lap(Monza), "setups", Temerario, "Übung für später", "alt", File1);
        var shelf = Shelf();
        var evening = new Evening(shelf);
        Assert.Equal([Fastest, Fastest + 0.4f], shelf.Fitting.Select(lap => lap.Time), (one, two) => MathF.Abs(one - two) < 0.001f);
        Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);

        evening.Race.Settings = new RaceSettings { Target = new TargetSettings { Lap = shelf.Fitting[1].Id } };
        evening.Pass(1);
        Assert.Equal((shelf.Fitting[1], Fastest + 0.4f), (shelf.Now, evening.Race.Target.Lap!.Time), (one, two) => one.Item1 == two.Item1 && MathF.Abs(one.Item2 - two.Item2) < 0.001f);
        // It goes into the settings, and those into a report: no folder, no name of anybody.
        Assert.All(shelf.Fitting, lap => Assert.Matches("^file [0-9a-f]+$", lap.Id));
        Assert.NotEqual(shelf.Fitting[0].Id, shelf.Fitting[1].Id);
        // Chosen here it means nothing elsewhere, and "none" is none.
        evening.Race.Settings = new RaceSettings { Target = new TargetSettings { Lap = "file 123" } };
        evening.Pass(1);
        Assert.Same(shelf.Fitting[0], shelf.Now);
        evening.Race.Settings = new RaceSettings { Target = new TargetSettings { Lap = TargetSettings.None } };
        evening.Pass(1);
        Assert.Equal((null, null, 2), (shelf.Now, evening.Race.Target.Lap, shelf.Fitting.Count));
    }

    /// <summary>He has noticed that it lay in the wrong folder, and has copied it into the right one.</summary>
    [Fact]
    public void The_same_lap_in_two_folders_is_one_lap_and_stays_chosen_wherever_it_goes()
    {
        var wrong = Put(Lap(Monza, slower: 0.4f), "setups", Temerario, "SPA", File1);
        Put(Lap(Monza, slower: 0.4f), "setups", Temerario, "MON", File1);
        Put(Lap(Monza), "setups", Temerario, "MON", "100002_" + Temerario + ".blap");
        var shelf = Shelf();
        var evening = new Evening(shelf);
        Assert.Equal(2, shelf.Fitting.Count);
        evening.Race.Settings = new RaceSettings { Target = new TargetSettings { Lap = shelf.Fitting[1].Id } };
        System.IO.File.Delete(wrong);
        System.IO.File.Move(Path.Combine(_folder, "setups", Temerario, "MON", File1), Path.Combine(_folder, "setups", Temerario, "another name.blap"));
        shelf.Look();
        evening.Pass(1);
        Assert.Equal((2, "another name.blap"), (shelf.Fitting.Count, shelf.Now!.Name));
        Assert.Equal(Fastest + 0.4f, evening.Race.Target.Lap!.Time, 0.001f);
    }

    [Fact]
    public void A_lap_that_comes_while_the_game_runs_is_there_when_he_gets_into_the_car_again()
    {
        var shelf = Shelf();
        var evening = new Evening(shelf);
        evening.Pass(5);
        Put(Lap(Monza, 0.3f), "setups", Temerario, "MON", File1);
        evening.Pass(5);
        Assert.Null(evening.Race.Target.Lap);
        evening.Pass(2, sits: false);
        evening.Pass(1);
        Assert.Equal(Fastest + 0.3f, evening.Race.Target.Lap!.Time, 0.001f);
        // A better one takes its place under the same name.
        Put(Lap(Monza), "setups", Temerario, "MON", File1);
        System.IO.File.SetLastWriteTimeUtc(Path.Combine(_folder, "setups", Temerario, "MON", File1), DateTime.UtcNow.AddSeconds(5));
        evening.Pass(2, sits: false);
        evening.Pass(1);
        Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);
        // And once it is taken away there is none any more.
        Directory.Delete(Path.Combine(_folder, "setups"), recursive: true);
        shelf.Look();
        evening.Pass(1);
        Assert.Null(evening.Race.Target.Lap);
    }

    [Fact]
    public void A_file_that_is_just_being_written_is_waited_for()
    {
        var whole = Lap(Monza);
        Put(whole[..(whole.Length / 2)], "setups", Temerario, "MON", File1);
        var shelf = Shelf();
        var evening = new Evening(shelf);
        Assert.Equal(("A lap file is just being written.", 0), (shelf.Problem, shelf.Fitting.Count));
        evening.Pass(3);
        Put(whole, "setups", Temerario, "MON", File1);
        evening.Pass(6);
        Assert.Equal(("", Fastest), (shelf.Problem, evening.Race.Target.Lap!.Time));

        // One that will never be whole. He has long been driving, and the folder is left in peace.
        System.IO.File.SetLastWriteTimeUtc(Put(whole[..^1], "setups", Temerario, "MON", File1), DateTime.UtcNow.AddDays(-1));
        shelf.Look();
        evening.Pass(1);
        Assert.Equal(("1 lap file for this car cannot be read. Perhaps the download broke off.", null), (shelf.Problem, evening.Race.Target.Lap));
    }

    /// <summary>He has been driving for a while, gets out, puts the new file into the folder and gets in again while Windows still copies.</summary>
    [Fact]
    public void Also_later_in_the_evening_a_file_that_is_being_written_is_waited_for()
    {
        var shelf = Shelf();
        var evening = new Evening(shelf);
        evening.Pass(600);
        evening.Pass(5, sits: false);
        var whole = Lap(Monza);
        Put(whole[..(whole.Length / 2)], "setups", Temerario, "MON", File1);
        evening.Pass(2);
        Assert.Equal("A lap file is just being written.", shelf.Problem);
        Put(whole, "setups", Temerario, "MON", File1);
        evening.Pass(8);
        Assert.Equal(("", Fastest), (shelf.Problem, evening.Race.Target.Lap?.Time));
    }

    /// <summary>A program for downloads or a virus scanner holds it for a moment. Services put the number of a person into the name, so nothing of it gets into the log.</summary>
    [Fact]
    public void A_file_that_somebody_else_holds_is_read_the_next_time_and_its_name_stays_out_of_the_log()
    {
        const string number = "100077";
        var (path, log) = (Put(Lap(Monza), "setups", Temerario, "MON", $"{number}_{Temerario}.blap"), new List<string>());
        void Read(string line)
        {
            lock (log) log.Add(line);
        }

        Log.Written += Read;
        try
        {
            var held = Path.Combine(_root, "elsewhere");
            using var hand = OperatingSystem.IsWindows() ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            // Elsewhere a file can only be held by hiding it behind a link that leads nowhere.
            if (hand is null) System.IO.File.Move(path, held);
            if (hand is null) System.IO.File.CreateSymbolicLink(path, held + " for a moment");
            var shelf = Shelf();
            var evening = new Evening(shelf);
            evening.Pass(3);
            Assert.Null(evening.Race.Target.Lap);
            hand?.Dispose();
            if (hand is null) System.IO.File.Move(held, held + " for a moment");
            evening.Pass(1, sits: false);
            evening.Pass(1);
            Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);
        }
        finally
        {
            Log.Written -= Read;
        }
        Assert.Contains(log, line => line.Contains("lap file", StringComparison.Ordinal));
        Assert.DoesNotContain(log, line => line.Contains(number, StringComparison.Ordinal));
    }

    [Fact]
    public void Files_that_look_like_laps_and_are_none_do_no_harm()
    {
        var broken = Lap(Monza);
        // The head is right and so is the length, but the times run wild.
        broken.AsSpan(3000, 400).Fill(0xC5);
        Put(broken, "setups", Temerario, "MON", "a.blap");
        Put(broken, "setups", Temerario, "MON", "b.blap");
        Put(new byte[5000], "setups", Temerario, "MON", "c.blap");
        Put([], "setups", Temerario, "MON", "d.blap");
        Put(Lap(Monza, 0.7f), "setups", Temerario, "MON", "e.blap");
        var shelf = Shelf();
        var evening = new Evening(shelf);
        evening.Pass(2);
        Assert.Equal(("e.blap", Fastest + 0.7f), (Assert.Single(shelf.Fitting).Name, evening.Race.Target.Lap!.Time), (one, two) => one.Item1 == two.Item1 && MathF.Abs(one.Item2 - two.Item2) < 0.001f);
    }

    [Fact]
    public void A_file_that_nobody_may_write_can_be_read_and_one_that_lies_only_in_the_cloud_is_left_there()
    {
        var path = Put(Lap(Monza), "setups", Temerario, "MON", File1);
        System.IO.File.SetAttributes(path, FileAttributes.ReadOnly);
        var shelf = Shelf();
        var evening = new Evening(shelf);
        Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);
        System.IO.File.SetAttributes(path, FileAttributes.Normal);
        // Other systems do not know this mark.
        if (!OperatingSystem.IsWindows()) return;
        System.IO.File.SetAttributes(path, FileAttributes.Offline);
        shelf.Look();
        evening.Pass(1);
        Assert.Equal(("1 lap file lies only in the cloud. Click on the file in Windows and choose \"Always keep on this device\".", 0), (shelf.Problem, shelf.Fitting.Count));
        System.IO.File.SetAttributes(path, FileAttributes.Normal);
    }

    [Fact]
    public void Five_hundred_files_are_looked_at_in_small_portions_and_only_at_their_beginning()
    {
        var (elsewhere, here) = (Lap("spa 2024 up"), Lap(Monza));
        for (var i = 0; i < 500; i++) Put(elsewhere, "setups", Temerario, "SPA", $"week {i}", File1);
        Put(here, "setups", Temerario, "MON", File1);
        var worker = new Portions();
        var shelf = Shelf(worker);
        var evening = new Evening(shelf);
        var most = worker.RunAll(evening);
        Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);
        // Something else gets in between, and nobody waits half a second for it.
        Assert.InRange(worker.Jobs, 25, 80);
        Assert.InRange(most.TotalMilliseconds, 0, 250);
        // The second time nothing is opened: a file that has not changed is known.
        foreach (var file in Directory.EnumerateFiles(_folder, "*.blap", SearchOption.AllDirectories))
        {
            var written = System.IO.File.GetLastWriteTimeUtc(file);
            System.IO.File.WriteAllBytes(file, new byte[new FileInfo(file).Length]);
            System.IO.File.SetLastWriteTimeUtc(file, written);
        }
        shelf.Look();
        worker.RunAll(evening);
        Assert.Single(shelf.Fitting);
    }

    /// <summary>Keeps the jobs until somebody asks for them.</summary>
    private sealed class Portions : IWorker
    {
        private readonly Queue<Action> _jobs = new();
        public int Jobs { get; private set; }
        public void Run(Action job) => _jobs.Enqueue(job);

        public TimeSpan RunAll(Evening evening)
        {
            var most = TimeSpan.Zero;
            for (var quiet = 0; quiet < 2; evening.Pass(0.5))
            {
                quiet = _jobs.Count == 0 ? quiet + 1 : 0;
                while (_jobs.TryDequeue(out var job))
                {
                    var began = System.Diagnostics.Stopwatch.GetTimestamp();
                    job();
                    Jobs++;
                    if (System.Diagnostics.Stopwatch.GetElapsedTime(began) is var took && took > most) most = took;
                }
            }
            return most;
        }
    }

    // ---- his own laps ----

    [Fact]
    public void Of_the_games_own_file_and_the_best_lap_of_today_the_faster_one_is_his_best()
    {
        // iRacing has written it, long before this app was there.
        Put(Lap("invented gp", slower: 60, car: "testcar", driver: 1001), "lapfiles", "invented gp", "1001_testcar.blap");
        var (shelf, stage) = (Shelf(), new TargetStage(perSecond: 20));
        void Drive(TargetLap lap) => stage.Drive(lap, each: _ => shelf.Follow(stage.Race));
        var coach = TargetStage.Lap(TargetStage.AtTheLimit());
        Drive(coach);
        var first = Assert.Single(shelf.Fitting);
        Assert.Equal((TargetSource.OwnBest, false, "1001_testcar.blap"), (first.Source, first.Bought, first.Name));
        Assert.Equal(Fastest + 60, stage.Race.Target.Lap!.Time, 0.001f);
        Drive(coach);
        Drive(coach);
        // The game writes its file only when the session is over: today's lap must win before that.
        var today = Assert.Single(shelf.Fitting);
        Assert.Equal((TargetSource.OwnBest, "", first.Id), (today.Source, today.Name, today.Id));
        Assert.Equal(coach.Time, stage.Race.Target.Lap!.Time, 0.01f);
        Assert.False(stage.Race.Target.Lap.Bought);
    }

    /// <summary>With another season the car is another one. An old lap of his own that nobody can drive any more must not push away the lap of this week.</summary>
    [Fact]
    public void His_own_lap_from_an_earlier_season_counts_only_when_there_is_nothing_else()
    {
        Put(Lap(Monza, driver: 1001, build: "2026.06.10.01"), "lapfiles", Monza, "1001_" + Temerario + ".blap");
        var shelf = Shelf();
        Assert.Equal((Fastest, TargetSource.OwnBest), (new Evening(shelf).Race.Target.Lap!.Time, shelf.Now!.Source));
        // The lap of a coach is slower, and it is the one he has put there for this week.
        Put(Lap(Monza, slower: 0.8f), "setups", Temerario, "MON", File1);
        var evening = new Evening(Shelf());
        Assert.Equal((Fastest + 0.8f, TargetSource.LapFile), (evening.Race.Target.Lap!.Time, evening.Race.Target.Lap.Source), (one, two) => MathF.Abs(one.Item1 - two.Item1) < 0.001f && one.Item2 == two.Item2);
        // One of his own from this season counts as before.
        Put(Lap(Monza, slower: 0.5f, driver: 1001), "lapfiles", Monza, "1001_" + Temerario + ".blap");
        evening = new Evening(Shelf());
        Assert.Equal((Fastest + 0.5f, TargetSource.OwnBest), (evening.Race.Target.Lap!.Time, evening.Race.Target.Lap.Source), (one, two) => MathF.Abs(one.Item1 - two.Item1) < 0.001f && one.Item2 == two.Item2);
    }

    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    [InlineData(Sim.IRacing)]
    public void In_every_game_his_own_best_lap_is_there_without_any_file(Sim sim)
    {
        var (shelf, stage) = (Shelf(), new TargetStage(perSecond: 20, sim: sim));
        var coach = TargetStage.Lap(TargetStage.AtTheLimit());
        for (var lap = 0; lap < 3; lap++) stage.Drive(coach, each: _ => shelf.Follow(stage.Race));
        Assert.Equal((TargetSource.OwnBest, false, "own iracing-900 testcar"), (shelf.Now!.Source, shelf.Now.Bought, shelf.Now.Id));
        Assert.Equal(coach.Time, stage.Race.Target.Lap!.Time, 0.02f);
    }

    // ---- added by hand ----

    [Fact]
    public void A_file_from_anywhere_is_used_at_once_when_it_fits_and_kept_in_mind_when_it_does_not()
    {
        var shelf = Shelf();
        var evening = new Evening(shelf);
        shelf.Add(Put(Lap(Monza), "..", "Downloads", "from a friend.blap"));
        evening.Pass(1);
        Assert.Equal((shelf.Problem, _chosen.Single()), ("", shelf.Fitting.Single().Id));
        Assert.Equal(Fastest, evening.Race.Target.Lap!.Time, 0.001f);

        shelf.Add(Put(Lap(RoadAmerica), "..", "Downloads", "later.blap"));
        Assert.Equal("This lap is from Road America with the Lamborghini Temerario GT3. It is there when you drive that car on that track.", shelf.Problem);
        Assert.Single(_chosen);
        // A new evening, and nothing of it lies in the folders of iRacing.
        var later = Shelf();
        Assert.Equal(Fastest, new Evening(later, RoadAmerica).Race.Target.Lap!.Time, 0.001f);
        Assert.Equal("later.blap", later.Now!.Name);

        // One that lies in the folder of the car already is still one file.
        shelf = Shelf();
        evening = new Evening(shelf, "spa 2024 up");
        shelf.Add(Put(Lap(Monza), "setups", Temerario, "MON", File1));
        Assert.StartsWith("This lap is from Monza", shelf.Problem);
        shelf.Look();
        Assert.Equal("1 lap file for this car, but it is from Monza (folder MON).", shelf.Problem);

        shelf.Add(Put([1, 2, 3], "..", "Downloads", "nonsense.blap"));
        Assert.Equal("This lap file cannot be read. Perhaps the download broke off.", shelf.Problem);
        shelf.Add(Path.Combine(_root, "gone.blap"));
        Assert.Equal("This lap file cannot be read. Perhaps the download broke off.", shelf.Problem);
        shelf.Add(Path.Combine(_root, "setup.sto"));
        Assert.Equal("Only lap files (.blap) and telemetry files of iRacing (.ibt) can be read.", shelf.Problem);
        Assert.Single(_chosen);
    }

    [Fact]
    public void A_telemetry_file_gives_its_fastest_clean_lap_and_is_not_needed_any_more_afterwards()
    {
        var path = Path.Combine(_root, "old drive.ibt");
        var times = new List<float>();
        OldDrive.Write(path, 4, new DateTimeOffset(2026, 12, 20, 20, 0, 0, TimeSpan.Zero), watch: (frame, _) =>
        {
            if (frame.PlayerCar.LastLap > 0 && (times.Count == 0 || times[^1] != frame.PlayerCar.LastLap)) times.Add(frame.PlayerCar.LastLap);
        });
        var shelf = Shelf();
        var evening = new Evening(shelf, "iracing", "demogtp");
        // Another car on another track: it is kept for the day when he drives there.
        shelf.Add(path);
        Assert.StartsWith("This lap is from Little Park with the demogtp.", shelf.Problem);
        System.IO.File.Delete(path);

        var there = OldDrive.Facts(new Wsr.Core.Demo.RaceSimulator(OldDrive.Script(1)));
        var (race, frame, later) = (new RaceState(new KeptKnowledge()), new Frame(), Shelf());
        for (var clock = 0.0; clock < 9; clock += 0.5)
        {
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.SessionIndex, frame.PlayerIndex, frame.CarCount, frame.SessionTime, frame.Clock) = (Sim.IRacing, 1, 0, 0, 1, clock, clock);
            race.Update(frame, there with { SessionId = 1 });
            later.Follow(race);
        }
        Assert.Equal((TargetSource.Telemetry, "old drive.ibt"), (later.Now!.Source, later.Now.Name));
        var lap = race.Target.Lap!;
        // The first lap begins from standing.
        Assert.Equal(times.Skip(1).Min(), lap.Time, 0.002f);
        Assert.Equal(OldDrive.Park.Length, lap.Length, 1f);
        Assert.True(lap.Brake.ToArray().Max() > 150 && lap.Speed.Max() > 50);
        Assert.Empty(evening.Race.Target.Corners);
    }
}
