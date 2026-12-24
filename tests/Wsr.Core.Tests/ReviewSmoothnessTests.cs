using Wsr.Core.Model;
using Wsr.Core.Review;

namespace Wsr.Core.Tests;

/// <summary>Moments in which the game did not run smoothly: planted ones are found, on the right lap and with the right words, also when we were the cause.</summary>
public sealed class ReviewSmoothnessTests
{
    [Fact]
    public void Planted_drops_give_the_right_laps_and_the_right_words()
    {
        var game = new Game();
        game.Drive(1200, second => game.Rate = second is 700 or 1100 ? 84 : 120, second => game.Memory = 94);
        Assert.Equal([(8, 84f, 120f), (12, 84f, 120f)], game.Report.Hitches.Select(hitch => (hitch.Lap, hitch.Rate, hitch.Usual)));
        Assert.Equal("Two hitches, on laps 8 and 12. Memory was 94 % full both times. This app was asleep.", game.Report.Line);
        Assert.Equal(20, game.Report.Minutes, 0.1f);
    }

    [Fact]
    public void A_smooth_race_is_told_as_one()
    {
        var game = new Game();
        game.Drive(600);
        Assert.Equal("No hitches seen.", game.Report.Line);
    }

    [Fact]
    public void Nothing_is_said_about_a_session_of_a_few_seconds()
    {
        var game = new Game();
        game.Drive(40);
        Assert.Null(game.Watch.Report);
    }

    /// <summary>What takes long is told as ours only when we have really worked that long.</summary>
    [Theory]
    [InlineData(45f, 40f, 0f, 0f, 47f, "One hitch, on lap 4, while this app was drawing.")]
    [InlineData(45f, 3f, 0f, 0f, 47f, "One hitch, on lap 4, while this app was reading the game.")]
    [InlineData(1f, 1f, 160f, 0f, 156f, "One hitch, on lap 4, while this app was working in the background.")]
    [InlineData(1f, 1f, 0f, 0f, 350f, "One hitch, on lap 4, while this app was working in the background.")]
    [InlineData(1f, 1f, 0f, 12f, 16f, "One hitch, on lap 4, while this app was tidying up its memory.")]
    [InlineData(2f, 2f, 5f, 0f, 16f, "One hitch, on lap 4. This app did no more than usual.")]
    [InlineData(0.1f, 0f, 0f, 0f, 0f, "One hitch, on lap 4. This app was asleep.")]
    [InlineData(0.4f, 9f, 0f, 0f, 0f, "One hitch, on lap 4. This app did no more than usual.")]
    [InlineData(180f, 178f, 0f, 0f, 16f, "One hitch, on lap 4. This app was held up too.")]
    public void It_says_so_when_we_were_busy_ourselves(float step, float painting, float files, float cleanUp, float processor, string line)
    {
        var game = new Game();
        game.Drive(400, second =>
        {
            game.Rate = second == 350 ? 70 : 120;
            game.Own = second == 350 ? new OwnSecond(0, step, painting, files, cleanUp, processor) : new OwnSecond(0, 0.1f, 0, 0, 0, 0);
        });
        Assert.Equal(line, game.Report.Line);
    }

    /// <summary>On a slow PC, or with a voice that is worked out here.</summary>
    [Fact]
    public void An_app_that_always_needs_that_much_did_no_more_than_usual()
    {
        var game = new Game { Own = new OwnSecond(0, 2, 1, 5, 0, 140) };
        game.Drive(400, second => game.Rate = second == 350 ? 70 : 120);
        Assert.Equal("One hitch, on lap 4. This app did no more than usual.", game.Report.Line);
    }

    [Fact]
    public void One_hitch_is_told_in_a_line_that_reads_well()
    {
        var hitch = new Hitch(14, 84, 120, float.NaN, OwnWork.AsAlways, 0.9f, 94, "The search of Windows");
        Assert.Equal("84 fps instead of 120, memory 94 % full, the search of Windows busy", hitch.Detail);
        Assert.Equal("the game stood for 0.25 s, this app drawing for 41 ms", new Hitch(3, float.NaN, float.NaN, 0.25f, OwnWork.Drawing, 41).Detail);
        Assert.Equal("the game waited for memory from the disk, memory 96 % full", new Hitch(3, float.NaN, 120, float.NaN, OwnWork.Asleep, 0, 96, Paging: true).Detail);
    }

    [Fact]
    public void The_busiest_other_program_is_told_in_words_a_driver_knows()
    {
        Dictionary<string, TimeSpan> before = new() { ["MsMpEng"] = Seconds(500), ["iRacingSim64DX11"] = Seconds(900), ["obs64"] = Seconds(300), ["Discord"] = Seconds(20), ["TiWorker"] = Seconds(1) };
        Dictionary<string, TimeSpan> after = new() { ["MsMpEng"] = Seconds(500.9), ["iRacingSim64DX11"] = Seconds(904), ["obs64"] = Seconds(300.7), ["Discord"] = Seconds(20), ["TiWorker"] = Seconds(1.1), ["TrustedInstaller"] = Seconds(1.2) };
        // Both programs of Windows Update together are more than the virus scanner; the game is no answer.
        Assert.Equal("Windows Update", BusyProgram.Between(before, after, Seconds(1), ["iRacingSim64DX11"]));
        after.Remove("TrustedInstaller");
        Assert.Equal("Windows' virus scanner", BusyProgram.Between(before, after, Seconds(1), ["iracingsim64dx11"]));
        Assert.Equal("", BusyProgram.Between(before, after, Seconds(3), ["iRacingSim64DX11"]));     // less than half a core
        Assert.Equal("Something", BusyProgram.Between(before, new Dictionary<string, TimeSpan> { ["Something"] = Seconds(2) }, Seconds(1), []));
        Assert.Equal("", BusyProgram.Between(new Dictionary<string, TimeSpan>(), after, Seconds(1), []));       // Windows gave no answer

        static TimeSpan Seconds(double count) => TimeSpan.FromSeconds(count);
    }

    [Fact]
    public void Of_several_hitches_it_says_how_often_it_was_us()
    {
        var game = new Game();
        game.Drive(1000, second =>
        {
            game.Rate = second is 200 or 400 or 600 ? 80 : 144;
            game.Own = new OwnSecond(0, second == 400 ? 30 : 1, second == 400 ? 28 : 1, 0, 0, second == 400 ? 31 : 2);
            game.Program = second > 300 ? "OBS" : "";
        });
        Assert.Equal("Three hitches, on laps 3, 5 and 7. OBS was busy at the same time twice. This app was drawing at the same time once, otherwise it did no more than usual.", game.Report.Line);
    }

    [Fact]
    public void A_dip_of_some_seconds_is_one_hitch_and_a_new_level_is_none()
    {
        var game = new Game();
        game.Drive(600, second => game.Rate = second is >= 200 and < 204 ? 85 : second >= 400 ? 90 : 120);
        Assert.Equal([3, 5], game.Report.Hitches.Select(hitch => hitch.Lap));
    }

    /// <summary>Without a limit the rate follows the scenery: past the grandstands it is lower on every lap, and it never stands still.</summary>
    [Fact]
    public void A_rate_that_follows_the_scenery_is_no_hitch_on_every_lap()
    {
        var game = new Game();
        game.Drive(1800, second => game.Rate = Scenery(second));
        Assert.Empty(game.Report.Hitches);
        game.Drive(100, second => game.Rate = second == 1850 ? 60 : Scenery(second));
        Assert.Equal(19, Assert.Single(game.Report.Hitches).Lap);

        static float Scenery(int second) => (second % 100) switch { < 8 => 98, < 50 => 131, _ => 118 } + (second * 7 % 11);
    }

    [Fact]
    public void Page_faults_and_a_clock_out_of_step_count_too()
    {
        var game = new Game();
        game.Drive(900, second => (game.Faults, game.Skew) = (second == 300 ? 900 : second % 5, second < 600 ? 0.004f : 0.31f));
        Assert.Equal([(4, "the game waited for memory from the disk"), (7, "the clock of the game jumped")], game.Report.Hitches.Select(hitch => (hitch.Lap, hitch.Detail)));
    }

    /// <summary>First the memory, then the pictures: it is the same trouble.</summary>
    [Fact]
    public void Trouble_of_some_seconds_is_one_hitch_however_it_shows()
    {
        var game = new Game();
        game.Drive(900, second => (game.Faults, game.Rate) = (second is >= 300 and < 306 or >= 700 and < 740 ? 900 : second % 5, second is >= 303 and < 309 ? 60 : 120));
        Assert.Equal([4, 8], game.Report.Hitches.Select(hitch => hitch.Lap));
    }

    [Fact]
    public void Where_the_game_tells_no_rate_its_clock_that_stands_still_shows_it()
    {
        var game = new Game { Sim = Sim.LeMansUltimate, Rate = float.NaN, Faults = float.NaN, Skew = float.NaN };
        game.Drive(300);
        game.Stand(0.15);
        game.Drive(300);
        game.Stand(0.05);
        game.Drive(100);
        var hitch = Assert.Single(game.Report.Hitches);
        Assert.Equal((4, 0.15f), (hitch.Lap, MathF.Round(hitch.Stood, 2)));
    }

    [Fact]
    public void A_pause_and_a_late_look_of_our_own_are_no_hitches()
    {
        var game = new Game { Sim = Sim.LeMansUltimate, Rate = float.NaN };
        game.Drive(300);
        game.Stand(40);
        game.Drive(100);
        game.Miss(0.5);                         // the game went on, only we were late
        game.Drive(100);
        Assert.Empty(game.Report.Hitches);
    }

    [Fact]
    public void In_the_garage_in_a_replay_in_the_pit_lane_and_at_a_standstill_nobody_looks()
    {
        var game = new Game();
        game.Drive(200);
        game.Driving = false;
        game.Drive(100, second => game.Rate = second % 3 == 0 ? 20 : 120);
        (game.Driving, game.Speed) = (true, 0);
        game.Drive(60, second => game.Rate = 40);
        game.Speed = 60;
        game.Drive(200, second => game.Rate = 120);
        (game.InReplay, game.Rate) = (true, 30);
        game.Drive(50);
        (game.InReplay, game.Rate, game.InLane) = (false, 90, true);
        game.Drive(50);
        Assert.Empty(game.Report.Hitches);
        Assert.Equal(400 / 60f, game.Report.Minutes, 0.1f);
    }

    [Fact]
    public void Two_hitches_within_a_second_are_both_judged()
    {
        var game = new Game { Sim = Sim.LeMansUltimate, Rate = float.NaN, Own = new OwnSecond(0, 60, 60, 0, 0, 62) };
        game.Drive(200);
        game.Stand(0.2);
        game.Drive(0.2);
        game.Stand(0.2);
        game.Drive(20);
        Assert.Equal([OwnWork.Drawing, OwnWork.Drawing], game.Report.Hitches.Select(hitch => hitch.Own));
    }

    [Fact]
    public void A_game_that_stutters_all_the_time_does_not_fill_the_memory()
    {
        var game = new Game();
        game.Drive(3000, second => game.Rate = second % 20 == 19 ? 40 : 120);
        Assert.Equal(100, game.Report.Hitches.Count);
        Assert.StartsWith("150 hitches, on at least 20 laps.", game.Report.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_session_begins_with_a_clean_sheet()
    {
        var game = new Game();
        game.Drive(300, second => game.Rate = second == 200 ? 40 : 120);
        game.Watch.Begin();
        Assert.Null(game.Watch.Report);
        game.Drive(300, second => game.Rate = 120);
        Assert.Empty(game.Report.Hitches);
    }

    [Fact]
    public void The_line_about_his_calls_adds_up()
    {
        Assert.Equal("", CallNote.Sum([]));
        List<CallNote> calls =
        [
            new(3, "Three GTPs, nine seconds.", "", true), new(9, "Hold.", "", null), new(41, "Fuel for twelve laps.", "", false, "1.2 laps off", 1.2f), new(50, "P four stops soon.", "", false, "4 laps off", 1.1f), new(51, "Slippery.", "something newer took its place", null),
        ];
        Assert.Equal("4 calls. 3 could be checked, 1 was right. The worst was on lap 41: \"Fuel for twelve laps.\" It was 1.2 laps off. 1 was held back.", CallNote.Sum(calls));
        Assert.Equal("He said nothing on his own. 1 was held back.", CallNote.Sum(calls[4..]));
        Assert.Equal("One call. It was right.", CallNote.Sum(calls[..1]));
        Assert.Equal("One call.", CallNote.Sum(calls[1..2]));
    }

    /// <summary>A game whose clock, picture rate and trouble a test sets by the second.</summary>
    private sealed class Game
    {
        private const double Step = 0.05, Lap = 100;
        private readonly Frame _frame = new();
        private double _clock = 5000, _time = 100, _nextSecond = 5001;
        private bool _found;

        public HitchWatch Watch { get; } = new();
        public SmoothnessReport Report => Watch.Report!;
        public Sim Sim { get; init; } = Sim.IRacing;
        public float Rate { get; set; } = 120;
        public float Faults { get; set; } = 2;
        public float Skew { get; set; } = 0.004f;
        public float Speed { get; set; } = 60;
        public bool Driving { get; set; } = true;
        public bool InReplay { get; set; }
        public bool InLane { get; set; }
        public OwnSecond Own { get; set; }
        public int Memory { get; set; }
        public string Program { get; set; } = "";

        /// <param name="each">With the number of the running second, counted from the start of the game.</param>
        public void Drive(double seconds, params Action<int>[] each)
        {
            for (var steps = (int)Math.Round(seconds / Step); steps > 0; steps--)
            {
                (_clock, _time) = (_clock + Step, _time + Step);
                foreach (var change in each) change((int)(_time - 100));
                Show();
            }
        }

        /// <summary>The game stands still.</summary>
        public void Stand(double seconds) => _clock += seconds;

        /// <summary>We do not look for a while.</summary>
        public void Miss(double seconds) => (_clock, _time) = (_clock + seconds, _time + seconds);

        private void Show()
        {
            _frame.Clear();
            (_frame.Sim, _frame.Clock, _frame.SessionTime, _frame.PlayerIndex, _frame.CarCount) = (Sim, _clock, _time, 0, 1);
            (_frame.Cars[0].Lap, _frame.Cars[0].LapFraction) = ((int)((_time - 100) / Lap) + 1, (float)((_time - 100) % Lap / Lap));
            (_frame.Player.Driving, _frame.Player.InReplay, _frame.Player.Speed, _frame.Cars[0].OnPitRoad) = (Driving, InReplay, Speed, InLane);
            _frame.Machine = MachineSample.Unknown with { FrameRate = Rate, PageFaults = Faults, ClockSkew = Skew };
            _found |= Watch.Look(_frame);
            if (_clock < _nextSecond) return;
            _nextSecond = _clock + 1;
            Watch.Note(Own with { Until = _clock });
            if (_found) Watch.Note(Memory, Program);
            _found = false;
        }
    }
}
