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
/// behaves as five open projects have measured it in 2026: see docs/DECISIONS.md.
/// </summary>
public sealed class ReplayPictureTests : WithFolder
{
    private const int Me = 9;
    private const double Rate = 1 / 60.0;
    private static readonly DemoScript Script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 5), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 6)], Player = Me, Formation = 20 };

    /// <summary>iRacing plays a file: any moment of the race, at any speed.</summary>
    private sealed class Film
    {
        private readonly Frame _truth = new();
        private readonly int[] _laps = new int[Frame.MaxCars];
        private RaceSimulator _race = new(Script);
        private double _clock = 10;

        /// <param name="saver">Who has saved the file. Somebody who only watched has a number without a car.</param>
        public Film(string folder, int saver = Me, int watched = Me)
        {
            (Saver, Watched) = (saver, watched);
            Replay = new ReplayRace(new Recorder(folder, RunAtOnce.Instance), RunAtOnce.Instance, new WallClock(() => _clock), Kept);
            Reader = new IRacingReader(Game, NoCars.Instance, RunAtOnce.Instance);
            Game.LapMetres = _race.Info.Track.LengthMetres;
            var end = new Frame();
            new RaceSimulator(Script).RunUntil(2000, 0.25, end, _ => { });
            Game.WriteText(FakeIRacing.Describe(_race.Info, end, saver, session: 0).Replace("SimMode: full", "SimMode: replay", StringComparison.Ordinal));
        }

        private FakeIRacing Game { get; } = new();
        private IRacingReader Reader { get; }
        public int Saver { get; }
        public int Watched { get; set; }
        public KeptKnowledge Kept { get; } = new();
        public ReplayRace Replay { get; }
        public RaceState Race => Replay.Race ?? throw new InvalidOperationException("nothing is shown");
        public string? Problem => Reader.Problem;
        /// <summary>What everybody else gets to see of the replay.</summary>
        public Frame Session { get; } = new();

        /// <summary>The picture goes on from this moment of the race, forwards or backwards. Meanwhile the game says that no replay runs.</summary>
        public Film JumpTo(double time)
        {
            for (var row = 0; row < 12; row++) Show(game => Set(game, ("IsReplayPlaying", 0), ("ReplayFrameNum", 0), ("ReplaySessionNum", -1), ("SessionNum", -1), ("ReplaySessionTime", 0), ("SessionTime", 0), ("SessionState", 0)));
            if (time < _race.Time) _race = new RaceSimulator(Script);
            _race.RunUntil(time, 0.25, _truth, _ => { });
            Array.Fill(_laps, -9);
            return this;
        }

        /// <param name="seconds">By the clock of the PC.</param>
        /// <param name="speed">0 = the picture stands still.</param>
        public Film Play(double seconds, double speed = 1)
        {
            for (var until = _clock + seconds; _clock < until;)
            {
                if (speed > 0) _race.Step(speed * Rate, _truth);
                var time = _race.Time;
                Show(game =>
                {
                    Set(game, ("SessionTime", time), ("ReplaySessionTime", time), ("ReplaySessionNum", _truth.SessionIndex), ("ReplayFrameNum", (int)(time * 60)), ("ReplayFrameNumEnd", 200_000), ("IsReplayPlaying", 1), ("CamCarIdx", Watched),
                        ("SessionTimeRemain", Script.RaceSeconds - time), ("SessionFlags", 0), ("IsOnTrack", 0), ("PlayerCarIdx", Saver), ("Throttle", _truth.Player.Throttle), ("Brake", _truth.Player.Brake), ("RPM", _truth.Player.Rpm));
                    for (var car = 0; car < _truth.CarCount; car++)
                    {
                        Set(game, car, ("CarIdxEstTime", 0), ("CarIdxSessionFlags", 0));
                        // The lap counts one picture before the car is over the line.
                        ref readonly var there = ref _truth.Cars[car];
                        if (there.InWorld && there.LapFraction > 1 - (there.Speed * Math.Max(speed, 1) * Rate / game.LapMetres)) Set(game, car, ("CarIdxLapCompleted", there.LapsCompleted + 1), ("CarIdxLap", there.Lap + 1));
                    }
                });
            }
            return this;
        }

        private void Show(Action<FakeIRacing> picture)
        {
            _clock += Rate;
            Game.Take(_truth, picture);
            Game.Publish();
            Reader.Read(Session);
            Replay.Follow(Reader.Replay, Reader.Picture);
        }

        private static void Set(FakeIRacing game, params ReadOnlySpan<(string Name, double Value)> values)
        {
            foreach (var (name, value) in values) game.Set(name, double.IsNaN(value) ? 0 : value);
        }

        private static void Set(FakeIRacing game, int car, params ReadOnlySpan<(string Name, double Value)> values)
        {
            foreach (var (name, value) in values) game.Set(name, value, car);
        }
    }

    /// <summary>The same race as somebody sees it who is there and drives, up to this moment.</summary>
    private static RaceState Live(double time)
    {
        var evening = new IRacingEvening(Script);
        evening.Until(time, 0.05);
        return evening.Race;
    }

    private static string Near(RaceState race) =>
        string.Join(" ", race.Relative.Ahead.ToArray().Select(row => row.Car).Append(-1).Concat(race.Relative.Behind.ToArray().Select(row => row.Car)));

    private static string Order(RaceState race) => string.Join(" | ", race.Standings.Classes.ToArray().Select(table => $"{table.Name} {string.Join(" ", table.Rows.ToArray().Select(row => row.Car))}"));

    [Fact]
    public void Everybody_is_where_he_was_and_the_gaps_are_right()
    {
        var (film, live) = (new Film(_folder).JumpTo(500).Play(240), Live(740));
        Assert.Null(film.Problem);
        Assert.True(film.Replay is { IsPictured: true, IsBehind: false } && film.Race is { IsPast: true, Live: true, Me: Me });
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
        foreach (var (then, now) in live.Relative.Ahead.ToArray().Concat(live.Relative.Behind.ToArray()).Zip(film.Race.Relative.Ahead.ToArray().Concat(film.Race.Relative.Behind.ToArray())))
            Assert.Equal(then.Interval, now.Interval, Math.Max(0.15, Math.Abs(then.Interval) * 0.02));
        // The text knows the end of the race already. Nobody has finished, and no best lap is told before it was driven.
        Assert.False(film.Race.Laps[Me].Finished);
        Assert.Equal(live.Laps[Me].Best, film.Race.Laps[Me].Best, 0.01);
        // The pedals of the driver who saved the file go with the picture.
        Assert.Equal(live.Frame.Player.Throttle, film.Race.Frame.Player.Throttle, 0.2);
        // Nobody takes it for a running session, and nothing of it is learned.
        Assert.Equal((0, -1), (film.Session.CarCount, film.Session.PlayerIndex));
        Assert.Empty(film.Kept.Texts);
    }

    /// <summary>For one picture the game counts a lap too many for whoever comes to the line.</summary>
    [Fact]
    public void At_the_line_nobody_is_a_lap_ahead()
    {
        var film = new Film(_folder).JumpTo(500).Play(2);
        var (seen, before) = (0, new double[Frame.MaxCars]);
        for (var i = 0; i < 60 * 100; i++)
        {
            film.Play(Rate / 2);
            for (var car = 0; car < film.Race.Frame.CarCount; car++)
            {
                var way = film.Race.Frame.Cars[car].RaceDistance;
                if (i > 0) Assert.InRange(way - before[car], -0.001, 0.01);
                if (film.Race.Frame.Cars[car].LapFraction < 0.001) seen++;
                before[car] = way;
            }
        }
        Assert.True(seen > 10, "nobody came to the line");
    }

    [Fact]
    public void After_a_jump_back_it_begins_anew_and_nobody_sees_wrong_numbers_meanwhile()
    {
        var film = new Film(_folder).JumpTo(700).Play(20);
        var laps = film.Race.Frame.Cars[Me].LapsCompleted;
        film.JumpTo(300).Play(0.2);
        Assert.True(film.Replay.IsBehind);
        film.Play(2);
        Assert.False(film.Replay.IsBehind);
        Assert.True(film.Race.Frame.Cars[Me].LapsCompleted < laps);
        var live = Live(302);
        Assert.Equal((Near(live), Order(live)), (Near(film.Race), Order(film.Race)));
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
        var live = Live(700);
        Assert.Equal(700, film.Race.Frame.SessionTime, 0.5);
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

    /// <summary>No file holds the tank and the tyres. The strategy said "It needs a few clean laps" up to the flag, fuel and tyres had nothing but dashes.</summary>
    [Fact]
    public void What_lives_from_the_tank_stays_away_and_the_rest_is_there()
    {
        var context = new OverlayContext(new Film(_folder).JumpTo(500).Play(240).Race);
        var there = AllOverlays.Create().Where(overlay => overlay.HasData(context)).Select(overlay => overlay.Spec.Id).ToHashSet();
        Assert.Empty(there.Intersect(["fuel", "strategy", "tyres"]));
        Assert.Superset(new HashSet<string> { "standings", "relative", "map", "info", "sectors", "delta", "weather", "inputs", "rpm" }, there);
        var live = new OverlayContext(Live(100));
        Assert.All(AllOverlays.Create().Where(overlay => overlay.Spec.Id is "fuel" or "strategy" or "tyres"), overlay => Assert.True(overlay.HasData(live)));
    }

    [Fact]
    public void Who_only_watched_when_he_saved_it_sees_the_race_of_the_car_in_the_picture()
    {
        var film = new Film(_folder, saver: 63, watched: 6).JumpTo(500).Play(3);
        Assert.Equal(6, film.Race.Me);
        film.Watched = 2;
        film.Play(1);
        Assert.Equal(2, film.Race.Me);
        Assert.True(float.IsNaN(film.Race.Frame.Player.Throttle));
    }
}
