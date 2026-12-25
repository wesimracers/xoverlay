using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>A small race in which the app ends and is started again, on the same folder.</summary>
public abstract class ComesBack : WithFolder
{
    private protected static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.3f };

    private protected static RunningGame Game(Sim sim = Sim.IRacing, DemoScript? script = null) => new((script ?? Small) with { Sim = sim }, sim == Sim.IRacing ? "iracing-71-0" : "");

    private protected AppRun Start(RunningGame game, IWorker? worker = null) => new(_folder, game, worker, new WallClock(game));

    private protected FileInfo[] Recordings => [.. RecordingFolder.All(Path.Combine(_folder, "recordings"))];
}

/// <summary>A game that runs on while the app is started, falls over and is started again.</summary>
internal sealed class RunningGame
{
    private readonly FrameBlock _picture = new();
    private RaceInfo _facts;

    /// <param name="key">The game's name for the session, empty for the games that have none.</param>
    public RunningGame(DemoScript script, string key = "iracing-71-2")
    {
        Race = new RaceSimulator(script);
        (_facts, Key) = (Race.Info, key);
    }

    public RaceSimulator Race { get; }
    public Frame Truth { get; } = new();
    public string Key { get; set; }
    /// <summary>The steady clock of the PC, and what the clock on the wall is ahead of it.</summary>
    public double Clock { get; set; } = 5000;
    public double Wall { get; private set; }
    /// <summary>Changes a picture before anybody sees it.</summary>
    public Action<Frame>? Twist { get; set; }
    /// <summary>What the game says beside the numbers.</summary>
    public RaceInfo Facts { get => _facts with { EventKey = Key }; set => _facts = value; }

    public void Step(double seconds)
    {
        Race.Step(seconds, Truth);
        Clock += seconds;
        Twist?.Invoke(Truth);
    }

    /// <summary>The PC starts again: its steady clock begins at zero.</summary>
    public void Reboot() => (Wall, Clock) = (Wall + Clock, 0);

    /// <summary>The game stands still, the clock on the wall does not.</summary>
    public void Pause(double seconds) => Clock += seconds;

    /// <summary>Until this moment of the session.</summary>
    public void Run(double until, double step, params AppRun[] apps)
    {
        while (Race.Time < until)
        {
            Step(step);
            foreach (var app in apps) app.Step();
        }
    }

    public void CopyTo(Frame frame, long session)
    {
        _picture.Clear();
        _picture.Write(Truth);
        _picture.Read(frame);
        frame.SessionId = session;
    }
}

/// <summary>Sees the game as the readers do. Like those of LMU and rFactor 2 it numbers the sessions itself, so after a restart the same one has another number.</summary>
internal sealed class GameWindow(RunningGame game, long session) : IGameReader
{
    private RaceInfo _shown = RaceInfo.Empty;

    public Sim Sim => game.Truth.Sim;
    public IReadOnlyList<string> ProcessNames => [];
    public nint NewsEvent => 0;
    public string? Problem => null;

    public RaceInfo Info
    {
        get
        {
            var facts = game.Facts with { SessionId = session };
            return _shown == facts ? _shown : _shown = facts;
        }
    }

    public ReadResult Read(Frame frame)
    {
        game.CopyTo(frame, session);
        return ReadResult.Fresh;
    }

    public void Close()
    {
    }

    public void Dispose()
    {
    }
}

/// <summary>What the reader of iRacing says while a replay file is open: a picture without anybody and without facts.</summary>
internal sealed class ReplayWindow : IGameReader
{
    public Sim Sim => Sim.IRacing;
    public IReadOnlyList<string> ProcessNames => [];
    public nint NewsEvent => 0;
    public string? Problem => null;
    public RaceInfo Info => RaceInfo.Empty;

    public ReadResult Read(Frame frame)
    {
        frame.Clear();
        (frame.Sim, frame.SessionId, frame.Player.InReplay) = (Sim.IRacing, 1, true);
        return ReadResult.Fresh;
    }

    public void Close()
    {
    }

    public void Dispose()
    {
    }
}

/// <summary>One run of the app: what the race loop does with every frame, without Windows.</summary>
internal sealed class AppRun : IDisposable
{
    private static long _sessions = 100;
    private readonly Frame _frame = new();
    private readonly Func<double> _clock;
    private IGameReader _looksAt;

    /// <param name="thinker">Works out what the race state wants to know, null = at once.</param>
    public AppRun(string folder, RunningGame game, IWorker? worker = null, TimeProvider? time = null, bool comesBack = true, IWorker? thinker = null) : this(folder, new GameWindow(game, ++_sessions), () => game.Clock, worker, time, comesBack, thinker)
    {
    }

    public AppRun(string folder, IGameReader reader, Func<double> clock, IWorker? worker = null, TimeProvider? time = null, bool comesBack = true, IWorker? thinker = null)
    {
        (Reader, _looksAt, _clock) = (reader, reader, clock);
        Memory = new RaceMemory(folder, worker ?? RunAtOnce.Instance, time);
        Memory.Apply(new AppSettings());
        Race = new RaceState(Memory.Recorder.Listen(Memory.Knowledge), thinker);
        Comeback = comesBack ? Memory.Comeback : null;
    }

    public IGameReader Reader { get; }
    public RaceMemory Memory { get; }
    public RaceState Race { get; }
    public Comeback? Comeback { get; }
    /// <summary>Slices the past was played in.</summary>
    public int Slices { get; private set; }
    /// <summary>Frames that came through.</summary>
    public int Frames { get; private set; }
    /// <summary>Other parts of the app that follow the race.</summary>
    public Action<RaceState>? Watcher { get; set; }

    private double Clock => _clock() + (Comeback?.Ahead ?? 0);

    /// <summary>The driver starts another game, or goes to another session.</summary>
    public void Look(IGameReader reader) => _looksAt = reader;

    public void Step()
    {
        if (_looksAt.Read(_frame) == ReadResult.Fresh)
        {
            _frame.Clock = Clock;
            if (Comeback?.Holds(Race, _looksAt, _frame) != true) Show();
        }
        while (Comeback is { IsFeeding: true })
        {
            Comeback.Go(Race);
            Slices++;
            Assert.False(Race.Live);
        }
    }

    private void Show()
    {
        _frame.Clock = Clock;
        Assert.True(_frame.Clock >= Race.Now || Race.Epoch == 0, "The clock went back.");
        Memory.Before(Race, _frame, _looksAt.Info);
        Race.Update(_frame, _looksAt.Info);
        Memory.After(Race);
        Watcher?.Invoke(Race);
        Frames++;
    }

    /// <summary>Nothing is finished: what the worker has not written yet is lost.</summary>
    public void Crash() => Memory.Dispose();

    /// <summary>The driver quits, or Windows shuts down.</summary>
    public void Dispose()
    {
        Comeback?.End(Race);
        Race.End();
        Memory.Dispose();
    }
}

/// <summary>The clock on the wall goes with the simulated game and not with the test.</summary>
internal sealed class WallClock(Func<double> steady, Func<double>? wall = null) : TimeProvider
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 19, 0, 0, TimeSpan.Zero);

    public WallClock(RunningGame game) : this(() => game.Clock, () => game.Wall)
    {
    }

    /// <summary>Seconds that every look at the clock takes.</summary>
    public double Slow { get; set; }
    public double Extra { get; set; }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => 1_000_000;

    public override DateTimeOffset GetUtcNow() => Start.AddSeconds(steady() + (wall?.Invoke() ?? 0) + Extra);

    public override long GetTimestamp() => (long)((steady() + (Extra += Slow)) * 1e6);
}

/// <summary>What a race state has to tell at this moment, as text: enough numbers to notice the smallest difference.</summary>
internal static class Told
{
    public static string By(RaceState race)
    {
        var text = new StringBuilder($"{race.Frame.SessionTime:R} {race.Now:R} live {race.Live} me {race.Me} {race.Session.Name} {race.Session.Phase} {race.Session.TimeLeft:R} {race.Session.TimeGone:R} {race.Session.SawStart} {race.Session.WonAt:R}\n");
        foreach (var row in race.Relative.Ahead) text.Append($"ahead {row.Car} {row.Interval:R} {row.LapsApart}\n");
        foreach (var row in race.Relative.Behind) text.Append($"behind {row.Car} {row.Interval:R} {row.LapsApart}\n");
        foreach (var table in race.Standings.Classes)
            foreach (var row in table.Rows) text.Append($"{table.Name} {row.ClassPosition} {row.Car} {row.GapToLeader:R} {row.Interval:R} {row.LapsDown} {row.PlacesGained}\n");
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            var (laps, pits) = (race.Laps[car], race.Pits[car]);
            text.Append($"car {car} {laps.All.Length} {laps.Last:R} {laps.Best:R} {laps.Finished} {pits.Count} {pits.StintLaps} {pits.InLane} {pits.Unsure} {race.Status[car]} {race.Pace[car].Now:R} {race.Tyres.Mark(car)} {race.Tyres.LapsOf(car)}\n");
        }
        foreach (var plan in (ReadOnlySpan<ResourcePlan>)[race.Fuel, race.Energy])
            text.Append($"{plan.Kind} {plan.Level:R} {plan.PerLap:R} {plan.LastLap:R} {plan.LapsLeft:R} {plan.Margin:R} {plan.ToAdd:R} {plan.SaveTarget:R} {plan.LapsKnown} {plan.Used:R}\n");
        var (finish, traffic, driving, player) = (race.Finish, race.Traffic, race.Driving, race.Frame.Player);
        text.Append($"finish {finish.LapsTotal} {finish.LapsToGo:R} {finish.SecondsToGo:R} {finish.Certainty:R} {finish.LastLap}\n");
        text.Append($"traffic {traffic.ClosingFast} {traffic.ClosingGap:R} {traffic.TimeLost:R}\n");
        text.Append($"delta {race.Delta.Against(DeltaAgainst.SessionBest):R} {race.Delta.Against(DeltaAgainst.LastLap):R} {race.Delta.Against(DeltaAgainst.ClassBest):R}\n");
        text.Append($"driving {driving.LastLap?.Time:R} {driving.LastLap?.FullThrottle:R} {driving.Slides.Count} {driving.Health.SinceLap} {driving.RearSlip:R}\n");
        text.Append($"player {player.Throttle:R} {player.Brake:R} {player.Steering:R} {player.Gear} {player.FuelLitres:R} {player.Speed:R}\n");
        text.Append($"points {race.Incidents.Points} {race.Incidents.Session.Count} {race.Incidents.PenaltyChance:R}\n");
        text.Append($"weather {race.Weather.Track} {race.Frame.Weather.TrackTemp:R} {race.Weather.Forecast.Count} orders {race.Orders.Open.Count}\n");
        text.Append($"track {race.Track.Ready} {race.Track.Zone} {race.Track.Corners.Count} {race.Track.SecondsToBraking:R}\n");
        var number = 0L;
        while (race.Events.TryNext(ref number, out var happened))
            if (happened.Clock > race.Now - 60) text.Append($"event {happened.Kind} {happened.Car} {happened.Clock:R} {happened.Value:R}\n");
        return text.ToString();
    }

    /// <summary>The first lines that differ, or nothing.</summary>
    public static string Difference(string one, string other) =>
        string.Join('\n', one.Split('\n').Zip(other.Split('\n')).Where(pair => pair.First != pair.Second).Take(6).Select(pair => $"  was {pair.First}\n  is  {pair.Second}"));
}
