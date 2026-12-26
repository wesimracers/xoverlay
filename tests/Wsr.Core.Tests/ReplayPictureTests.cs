using Wsr.Core.Demo;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>
/// A replay from a file that nobody has recorded with this app: the overlays live from the cars that the game itself hands out. The pretend one
/// behaves as open projects have measured it in 2026: see docs/DECISIONS.md.
/// </summary>
public sealed class ReplayPictureTests : WithFolder
{
    private const int Me = 9;
    private const double Rate = 1 / 60.0, End = 780;
    private static readonly DemoScript Script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 5), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 6)], Player = Me, Formation = 20 };
    /// <summary>A standing start: nobody has crossed the line when the flag falls.</summary>
    private static readonly DemoScript Standing = Script with { Formation = 2, FuelSpread = 0 };

    /// <summary>iRacing plays a file: any moment of the evening, at any speed.</summary>
    private sealed class Film
    {
        private double _clock = 10;

        public Film(string folder, FakeIRacingReplay file)
        {
            Replay = new ReplayRace(new Recorder(folder, RunAtOnce.Instance), RunAtOnce.Instance, new WallClock(() => _clock), Kept);
            // The text of a file has no names for the classes: they come from what we know about the cars.
            var cars = new StageCars([.. Script.Field.Select(part => new CarFacts { Name = part.Class.CarName, Paths = [part.Class.CarPath], Class = part.Class.Name })]);
            Reader = new IRacingReader(Game, cars, RunAtOnce.Instance);
            File = file;
            Open(file);
        }

        /// <summary>One race and nothing else.</summary>
        public Film(string folder, DemoScript? script = null, int saver = Me, double end = End) : this(folder, new FakeIRacingReplay(saver, 71234567, (SessionKind.Race, script ?? Script, end)))
        {
        }

        public FakeIRacing Game { get; } = new();
        private IRacingReader Reader { get; }
        public FakeIRacingReplay File { get; private set; }
        public KeptKnowledge Kept { get; } = new();
        public ReplayRace Replay { get; }
        public RaceState Race => Replay.Race ?? throw new InvalidOperationException("nothing is shown");
        public string? Problem => Reader.Problem;
        /// <summary>What everybody else gets to see of the replay.</summary>
        public Frame Session { get; } = new();

        public void Open(FakeIRacingReplay file)
        {
            (File, Game.LapMetres) = (file, file.LapMetres);
            file.WriteText(Game);
        }

        /// <summary>The picture goes on from this moment, forwards or backwards.</summary>
        public Film JumpTo(double time, int session = 0)
        {
            File.JumpTo(session, time);
            return this;
        }

        /// <param name="seconds">By the clock of the PC.</param>
        /// <param name="speed">0 = the picture stands still, below 0 = backwards.</param>
        public Film Play(double seconds, double speed = 1, Action? each = null)
        {
            File.Speed = speed;
            for (var until = _clock + seconds; _clock < until - (Rate / 2);)
            {
                File.Show(Game);
                Game.Publish();
                Look();
                each?.Invoke();
            }
            return this;
        }

        /// <summary>One look at the game, whatever it does.</summary>
        public void Look()
        {
            _clock += Rate;
            Reader.Read(Session);
            Replay.Follow(Reader.Replay, Reader.Picture);
        }
    }

    /// <summary>The same race as somebody sees it who is there and drives, up to this moment.</summary>
    private static RaceState Live(double time)
    {
        var evening = new IRacingEvening(Script);
        // For the laps long ago half-second steps are enough.
        evening.Until(time - 150, 0.5);
        evening.Until(time, 0.05);
        return evening.Race;
    }

    private static string Near(RaceState race) =>
        string.Join(" ", race.Relative.Ahead.ToArray().Select(row => row.Car).Append(-1).Concat(race.Relative.Behind.ToArray().Select(row => row.Car)));

    private static string Order(RaceState race) => string.Join(" | ", race.Standings.Classes.ToArray().Select(table => $"{table.Name} {string.Join(" ", table.Rows.ToArray().Select(row => row.Car))}"));

    /// <summary>Everybody is as far as he really was.</summary>
    private static void AssertTrue(Film film)
    {
        for (var car = 0; car < film.Race.Frame.CarCount; car++)
            if (film.Race.Frame.Cars[car].InWorld) Assert.InRange(film.Race.Frame.Cars[car].RaceDistance - film.File.WayOf(car), -0.001, 0.001);
    }

    [Fact]
    public void Everybody_is_where_he_was_and_the_gaps_are_right()
    {
        var (film, live) = (new Film(_folder).JumpTo(500).Play(240), Live(740));
        Assert.Null(film.Problem);
        Assert.True(film.Replay is { IsPictured: true, IsBehind: false } && film.Race is { IsPast: true, Live: true, Me: Me });
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
        foreach (var (then, now) in live.Relative.Ahead.ToArray().Concat(live.Relative.Behind.ToArray()).Zip(film.Race.Relative.Ahead.ToArray().Concat(film.Race.Relative.Behind.ToArray())))
            Assert.Equal(then.Interval, now.Interval, Math.Max(0.15, Math.Abs(then.Interval) * 0.03));
        // The text knows the end of the race already. Nobody has finished, and no best lap is told before it was driven.
        Assert.False(film.Race.Laps[Me].Finished);
        Assert.Equal(live.Laps[Me].Best, film.Race.Laps[Me].Best, 0.02);
        // The pedals of the driver who saved the file go with the picture.
        Assert.Equal(live.Frame.Player.Throttle, film.Race.Frame.Player.Throttle, 0.2);
        // Nobody takes it for a running session, and nothing of it is learned.
        Assert.Equal((0, -1), (film.Session.CarCount, film.Session.PlayerIndex));
        Assert.Empty(film.Kept.Texts);
    }

    /// <summary>A file holds no tank and no tyres. Dashes, and a plan that "needs a few clean laps", would promise what never comes.</summary>
    [Fact]
    public void What_lives_from_tank_and_tyres_stays_away()
    {
        var (film, live) = (new OverlayContext(new Film(_folder).JumpTo(500).Play(2).Race), new OverlayContext(Live(60)));
        Assert.All<Overlay>([new FuelOverlay(), new TyresOverlay(), new StrategyOverlay()], overlay => Assert.Equal((false, true), (overlay.HasData(film), overlay.HasData(live))));
        Assert.All<Overlay>([new RelativeOverlay(), new StandingsOverlay(), new InputsOverlay(), new RpmOverlay()], overlay => Assert.True(overlay.HasData(film)));
    }

    /// <summary>The cars of a film glide over the map as in a race, also when it plays faster. When it stands still they do too, and after a jump they are there at once.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void On_the_map_the_cars_go_with_the_film(int speed)
    {
        var (film, glide, before, pictures) = (new Film(_folder).JumpTo(500).Play(3), new CarGlide(), new float[Frame.MaxCars], 0);
        Look();
        film.Play(24.0 / speed, speed, () =>
        {
            // Every second picture of the game.
            if (++pictures % 2 != 0) return;
            var last = before.ToArray();
            Look();
            for (var car = 0; car < film.Race.Frame.CarCount; car++)
                if (film.Race.Frame.Cars[car].InWorld) Assert.InRange(LapPlace.Way(last[car], before[car]) * film.Race.Track.Length, 0, (130 * speed / 30f) + 0.1f);
        });
        AssertThere(8 * speed);
        film.Play(0.5, 0, Look);
        var still = before.ToArray();
        film.Play(1, 0, () =>
        {
            Look();
            Assert.Equal(still, before);
        });
        AssertThere(1);
        film.JumpTo(700).Play(0.3, 0, Look);
        AssertThere(1);
        // Wound back: nobody drives over the map to where he was then, and from the first picture on they go with the film. For a third of a second all of them stood, and then hopped after it.
        film.JumpTo(520).Play(1, speed, LookThere);
        film.Play(2, -4 * speed, LookThere);
        film.Play(1, speed, LookThere);
        film.JumpTo(505).Play(0.6, 0, Look);
        AssertThere(1);

        void Look()
        {
            glide.Follow(film.Race, film.Race.Now);
            for (var car = 0; car < before.Length; car++) before[car] = glide[car];
        }

        void LookThere()
        {
            Look();
            AssertThere(8 * speed);
        }

        void AssertThere(float metres)
        {
            for (var car = 0; car < film.Race.Frame.CarCount; car++)
                if (film.Race.Frame.Cars[car].InWorld) Assert.InRange(LapPlace.Way(before[car], film.Race.Frame.Cars[car].LapFraction) * film.Race.Track.Length, -0.1f, metres);
        }
    }

    /// <summary>For one picture the game counts a lap too many for whoever comes to the line.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public void At_the_line_nobody_is_a_lap_ahead(int speed)
    {
        var (film, seen) = (new Film(_folder).JumpTo(500).Play(2), 0);
        film.Play(100.0 / speed, speed, () =>
        {
            AssertTrue(film);
            for (var car = 0; car < film.Race.Frame.CarCount; car++) if (film.Race.Frame.Cars[car].LapFraction < 0.001) seen++;
        });
        Assert.True(seen > 10 / speed, "nobody came to the line");
    }

    /// <summary>From a moment before the green flag on everybody is in his first lap for the game, also who still stands behind the line: he would be a lap ahead of those who have crossed it.</summary>
    [Fact]
    public void At_a_standing_start_nobody_behind_the_line_leads_the_race()
    {
        var film = new Film(_folder, Standing, end: 120);
        void Check()
        {
            if (film.Replay is { Race: null } or { IsBehind: true } || film.Race.Frame.Phase < SessionPhase.Racing) return;
            AssertTrue(film);
            foreach (var table in film.Race.Standings.Classes)
                foreach (var row in table.Rows) Assert.InRange(film.File.WayOf(row.Car), -1, film.File.WayOf(table.Rows[0].Car) + 0.005);
        }

        film.Play(30, each: Check);
        // Back to the start once more, and right into the first seconds.
        film.JumpTo(0).Play(30, each: Check);
        film.JumpTo(4).Play(30, each: Check);
        film.JumpTo(0).Play(4, speed: 16, Check);
        // At the end of the first lap everybody is in it.
        film.Play(3, each: Check);
    }

    [Fact]
    public void After_a_jump_back_it_begins_anew_and_nobody_sees_wrong_numbers_meanwhile()
    {
        var film = new Film(_folder).JumpTo(700).Play(20);
        var laps = film.Race.Frame.Cars[Me].LapsCompleted;
        film.JumpTo(300).Play(0.4);
        Assert.True(film.Replay.IsBehind);
        film.Play(2);
        Assert.False(film.Replay.IsBehind);
        Assert.True(film.Race.Frame.Cars[Me].LapsCompleted < laps);
        var live = Live(film.File.Time);
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
    }

    /// <summary>While it runs backwards nobody can follow it. As soon as it goes on everything is right again.</summary>
    [Fact]
    public void Backwards_the_numbers_are_dimmed_and_afterwards_they_are_right()
    {
        var film = new Film(_folder).JumpTo(600).Play(20);
        film.Play(1, speed: -4);
        film.Play(9, speed: -4, () => Assert.True(film.Replay.IsBehind));
        Assert.Equal(580, film.File.Time, 0.5);
        film.Play(1.2);
        Assert.False(film.Replay.IsBehind);
        AssertTrue(film);
        var live = Live(581.2);
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
        Assert.Equal(live.Laps[Me].Best, film.Race.Laps[Me].Best, 0.02);
    }

    [Fact]
    public void A_picture_that_stands_still_is_shown_too_also_right_after_a_jump()
    {
        var film = new Film(_folder).JumpTo(300).Play(5).JumpTo(600).Play(2, speed: 0);
        Assert.False(film.Replay.IsBehind);
        Assert.Equal(600, film.Race.Frame.SessionTime, 0.5);
        film.JumpTo(200).Play(2, speed: 0);
        Assert.False(film.Replay.IsBehind);
        Assert.Equal(200, film.Race.Frame.SessionTime, 0.5);
        Assert.Equal(Near(Live(200)), Near(film.Race));
    }

    [Fact]
    public void Sixteen_times_as_fast_the_numbers_are_the_same()
    {
        var film = new Film(_folder).JumpTo(300).Play(25, speed: 16);
        var live = Live(film.File.Time);
        Assert.Equal(film.File.Time, film.Race.Frame.SessionTime, 0.01);
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
    }

    /// <summary>The game's own clock is off by all the time before the green flag. Whoever has not seen the flag cannot know that.</summary>
    [Fact]
    public void How_long_the_race_still_lasts_is_told_only_by_whoever_has_seen_the_green_flag()
    {
        var film = new Film(_folder).JumpTo(400).Play(3);
        Assert.True(double.IsNaN(film.Race.Session.TimeLeft));
        film.JumpTo(0).Play(25);
        Assert.Equal(Live(25).Session.TimeLeft, film.Race.Session.TimeLeft, 0.5);
        // And from then on also after a jump.
        film.JumpTo(400).Play(3);
        Assert.Equal(Live(403).Session.TimeLeft, film.Race.Session.TimeLeft, 0.5);
    }

    /// <summary>He stood on P2, and NET said P1: worked out from tanks that nobody knows. In the race itself it was P6.</summary>
    [Fact]
    public void Nobody_counts_the_stops_of_tanks_that_nobody_knows()
    {
        var race = new Film(_folder).JumpTo(1500).Play(30).Race;
        Assert.Equal((0, Trust.Unknown), (race.Strategy.NetPosition, race.Strategy.PlanOf(Me).Trust));
    }

    [Fact]
    public void Who_only_watched_when_he_saved_it_sees_the_race_of_the_car_in_the_picture()
    {
        var film = new Film(_folder, saver: 63);
        film.File.Watched = 6;
        film.JumpTo(500).Play(3);
        Assert.Equal(6, film.Race.Me);
        film.File.Watched = 2;
        film.Play(1);
        Assert.Equal(2, film.Race.Me);
        Assert.True(float.IsNaN(film.Race.Frame.Player.Throttle));
    }

    /// <summary>A file holds the whole evening. Its first picture of a session has the clock of the one before and shows nobody.</summary>
    [Fact]
    public void The_next_session_of_the_file_begins_with_nothing_of_the_one_before()
    {
        var film = new Film(_folder, new FakeIRacingReplay(Me, 71234567, (SessionKind.Practice, Script with { Formation = 0, RaceSeconds = 180, Seed = 5 }, 180), (SessionKind.Qualifying, Script with { Formation = 0, RaceSeconds = 240, Seed = 6 }, 240), (SessionKind.Race, Script, 300)));
        film.JumpTo(100).Play(5);
        Assert.Equal(SessionKind.Practice, film.Race.Session.Kind);
        // It plays over the end.
        film.JumpTo(175).Play(8);
        Assert.Equal((SessionKind.Qualifying, false), (film.Race.Session.Kind, film.Replay.IsBehind));
        AssertTrue(film);
        Assert.True(float.IsNaN(film.Race.Laps[Me].Best), "a best lap of the practice");
        // By the button, while the picture stands still.
        film.Play(1, speed: 0);
        film.File.NextSession();
        film.Play(3, speed: 0);
        film.Play(2);
        Assert.Equal((SessionKind.Race, false), (film.Race.Session.Kind, film.Replay.IsBehind));
        film.Play(40);
        AssertTrue(film);
        var live = Live(film.File.Time);
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
        Assert.Equal(live.Session.TimeLeft, film.Race.Session.TimeLeft, 0.5);
        // And back to the practice.
        film.JumpTo(120).Play(2);
        Assert.Equal((SessionKind.Practice, false), (film.Race.Session.Kind, film.Replay.IsBehind));
        AssertTrue(film);
    }

    /// <summary>He closes the file and opens another one: other people on another evening.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Another_file_shows_nothing_of_the_one_before(bool isGoneBetween)
    {
        var film = new Film(_folder).JumpTo(600).Play(10);
        var before = film.Race.Info;
        if (isGoneBetween)
        {
            film.Game.Connected = false;
            film.Look();
            Assert.Null(film.Replay.Race);
            film.Game.Connected = true;
        }
        film.Open(new FakeIRacingReplay(3, 71234999, (SessionKind.Race, Script with { Player = 3, Seed = 77 }, 300)));
        film.JumpTo(200).Play(2);
        Assert.NotEqual(before.SessionId, film.Race.Info.SessionId);
        Assert.Equal((3, false), (film.Race.Me, film.Replay.IsBehind));
        AssertTrue(film);
        Assert.False(film.Race.Laps[Me].Best < 1, "a best lap of the race before");
    }
}
