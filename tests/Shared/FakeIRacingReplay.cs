using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Tests;

/// <summary>
/// iRacing plays a replay that somebody has saved: all sessions of an evening on one running count of pictures, at any speed and also backwards. What goes
/// with the picture, what is dead and what the text says is as open projects have measured it in real files in 2026, see docs/DECISIONS.md.
/// </summary>
internal sealed class FakeIRacingReplay
{
    public const int PicturesPerSecond = 60;
    /// <summary>Seconds between two moments that are remembered. / So long before the green flag the game puts everybody into his first lap, also those behind the line.</summary>
    private const double Every = 0.2, CountsBefore = 0.8;
    private readonly List<Session> _sessions = [];
    private readonly Frame _frame = new();
    private readonly string _text;
    private double _picture;
    private int _jumping, _gone;

    /// <param name="saver">Car index of the driver who has saved the file. Somebody who only watched has a number without a car.</param>
    /// <param name="number">The race as iRacing counts them.</param>
    public FakeIRacingReplay(int saver, int number, params ReadOnlySpan<(SessionKind Kind, DemoScript Script, double Seconds)> sessions)
    {
        (Saver, Watched) = (saver, saver);
        var info = RaceInfo.Empty;
        foreach (var (kind, script, seconds) in sessions)
        {
            var race = new RaceSimulator(script);
            var moments = new List<Moment>();
            race.RunUntil(seconds, Every, _frame, frame =>
            {
                if (kind != SessionKind.Race) PlaceByBestLap(frame, race.Info);
                moments.Add(Moment.Of(frame));
            });
            _sessions.Add(new Session(Pictures, kind == SessionKind.Race ? script.Formation : double.PositiveInfinity, script.RaceSeconds > 0 ? script.RaceSeconds : 604_800, [.. moments]));
            Pictures += (int)(seconds * PicturesPerSecond);
            info = race.Info with { Sessions = [.. info.Sessions, race.Info.Sessions[0] with { Index = info.Sessions.Count, Kind = kind, Name = kind.ToString().ToUpperInvariant() }] };
        }
        LapMetres = info.Track.LengthMetres;
        // It knows the end from the first second on, and names the last session as the one that is running.
        _text = FakeIRacing.Describe(info, _frame, saver, number, info.Sessions.Count - 1, isFile: true);
    }

    /// <summary>How long the file is.</summary>
    public int Pictures { get; }
    public float LapMetres { get; }
    public int Saver { get; }
    /// <summary>The car that the camera follows.</summary>
    public int Watched { get; set; }
    /// <summary>0 = the picture stands still, below 0 = backwards.</summary>
    public double Speed { get; set; } = 1;
    public int SessionNow => _sessions.FindLastIndex(session => session.First <= _picture);
    public double Time => ((int)_picture - _sessions[SessionNow].First) / (double)PicturesPerSecond;

    /// <summary>How far a car really is in the picture that was shown last, in laps from the line on.</summary>
    public double WayOf(int car) => _frame.Cars[car].LapsCompleted + (double)_frame.Cars[car].LapFraction;

    public void WriteText(FakeIRacing game) => game.WriteText(_text);

    /// <summary>Straight to another moment. Meanwhile the game says that no replay runs, the longer the farther it is.</summary>
    public void JumpTo(int session, double time)
    {
        var target = Math.Clamp(_sessions[session].First + (time * PicturesPerSecond), 0, Pictures - 1);
        _jumping = 1 + (int)(Math.Abs(target - _picture) / 2048);
        _picture = target;
    }

    /// <summary>The button for the next session: the picture leaps, and nothing tells it before.</summary>
    public void NextSession() => _picture = _sessions[Math.Min(SessionNow + 1, _sessions.Count - 1)].First;

    /// <summary>All other cars are gone for a moment, as twice in the twelve minutes of a real file.</summary>
    public void Blink(double seconds) => _gone = (int)(seconds * PicturesPerSecond);

    /// <summary>The next row of the game, sixty times per second.</summary>
    public void Show(FakeIRacing game)
    {
        if (_jumping > 0)
        {
            _jumping--;
            game.Take(_frame, static game => Set(game, ("IsReplayPlaying", 0), ("ReplayFrameNum", 0), ("ReplaySessionNum", -1), ("SessionNum", -1), ("ReplaySessionTime", 0), ("SessionTime", 0), ("SessionState", 0), ("IsOnTrack", 0)));
            return;
        }
        _picture = Math.Clamp(_picture + Speed, 0, Pictures - 1);
        var (number, picture) = (SessionNow, (int)_picture);
        var session = _sessions[number];
        session.At(Time, _frame);
        // The first picture of a session has the clock of the one before, and nobody is there yet.
        var isFirst = number > 0 && picture == session.First;
        var clock = isFirst ? (session.First - _sessions[number - 1].First) / (double)PicturesPerSecond : Time;
        for (var car = 0; car < _frame.CarCount; car++)
            if (isFirst || (_gone > 0 && car != Saver)) _frame.Cars[car] = CarSample.Unknown with { Position = _frame.Cars[car].Position, ClassPosition = _frame.Cars[car].ClassPosition, TimeBehindLeader = _frame.Cars[car].TimeBehindLeader };
        _gone = Math.Max(0, _gone - 1);
        game.Take(_frame, game =>
        {
            Set(game, ("SessionTime", clock), ("ReplaySessionTime", clock), ("SessionNum", number), ("ReplaySessionNum", number), ("SessionUniqueID", number + 1), ("ReplayFrameNum", picture), ("ReplayFrameNumEnd", Pictures - picture), ("IsReplayPlaying", 1),
                ("CamCarIdx", Watched), ("PlayerCarIdx", Saver), ("IsOnTrack", 0), ("SessionFlags", 0), ("FuelLevel", 0), ("FuelLevelPct", 0), ("LapCurrentLapTime", 0), ("LapLastLapTime", 0), ("LapBestLapTime", 0),
                // The time before the green flag is missing in it.
                ("SessionTimeRemain", Math.Max(0, session.Limit - clock)));
            for (var car = 0; car < _frame.CarCount; car++)
            {
                game.Set("CarIdxEstTime", 0, car);
                game.Set("CarIdxSessionFlags", 0, car);
                ref readonly var there = ref _frame.Cars[car];
                if (!there.InWorld) continue;
                // A lap counts one picture before the car is over the line.
                var laps = there.LapsCompleted < 0 ? Time > session.Green - CountsBefore ? 0 : -1 : there.LapFraction > 1 - (there.Speed / PicturesPerSecond / LapMetres) ? there.LapsCompleted + 1 : there.LapsCompleted;
                game.Set("CarIdxLapCompleted", laps, car);
                game.Set("CarIdxLap", laps + 1, car);
            }
        });
    }

    /// <summary>The simulated cars always race. In practice and qualifying the best lap says who is where, and whoever has none has no place.</summary>
    private static void PlaceByBestLap(Frame frame, RaceInfo info)
    {
        var (all, places) = (0, new Dictionary<int, int>());
        foreach (var car in Enumerable.Range(0, frame.CarCount).OrderBy(car => float.IsNaN(frame.Cars[car].BestLap) ? float.PositiveInfinity : frame.Cars[car].BestLap))
        {
            var (type, isPlaced) = (info.Driver(car)!.ClassId, !float.IsNaN(frame.Cars[car].BestLap));
            (frame.Cars[car].Position, frame.Cars[car].ClassPosition) = isPlaced ? (++all, places[type] = places.GetValueOrDefault(type) + 1) : (0, 0);
        }
    }

    private static void Set(FakeIRacing game, params ReadOnlySpan<(string Name, double Value)> values)
    {
        foreach (var (name, value) in values) game.Set(name, value);
    }

    /// <param name="First">Its first picture.</param>
    /// <param name="Green">Second of the green flag, in a race.</param>
    /// <param name="Limit">Seconds that it lasts.</param>
    private sealed record Session(int First, double Green, double Limit, Moment[] Moments)
    {
        public void At(double time, Frame frame)
        {
            var place = Math.Clamp((time / Every) - 1, 0, Moments.Length - 1.001);
            Moment.Between(Moments[(int)place], Moments[(int)place + 1], (float)(place - (int)place), frame);
        }
    }

    /// <summary>What a file holds of one moment.</summary>
    private sealed record Moment(double Time, SessionPhase Phase, float TimeOfDay, int LapLimit, int Me, int Points, WeatherSample Weather, CarSample[] Cars, (float Throttle, float Brake, float Steering, float Lock, float Rpm, float Speed, float Heading, sbyte Gear) Car)
    {
        public static Moment Of(Frame frame) => new(frame.SessionTime, frame.Phase, frame.TimeOfDay, frame.LapLimit, frame.PlayerIndex, frame.Player.Incidents, frame.Weather, frame.Cars.AsSpan(0, frame.CarCount).ToArray(),
            (frame.Player.Throttle, frame.Player.Brake, frame.Player.Steering, frame.Player.SteeringLock, frame.Player.Rpm, frame.Player.Speed, frame.Player.Heading, frame.Player.Gear));

        public static void Between(Moment before, Moment after, float share, Frame frame)
        {
            frame.Clear();
            (frame.Sim, frame.SessionTime, frame.TimeOfDay, frame.Weather) = (Sim.IRacing, before.Time + (share * (after.Time - before.Time)), before.TimeOfDay + (share * (after.TimeOfDay - before.TimeOfDay)), before.Weather);
            (frame.Phase, frame.LapLimit, frame.PlayerIndex, frame.CarCount) = (before.Phase, before.LapLimit, before.Me, before.Cars.Length);
            for (var i = 0; i < before.Cars.Length; i++)
            {
                ref var car = ref frame.Cars[i];
                car = before.Cars[i];
                var way = car.LapsCompleted + (double)car.LapFraction;
                way += share * (after.Cars[i].LapsCompleted + after.Cars[i].LapFraction - way);
                (car.LapsCompleted, car.Lap, car.LapFraction) = ((int)Math.Floor(way), (int)Math.Floor(way) + 1, (float)(way - Math.Floor(way)));
            }
            var player = frame.Player;
            (player.Driving, player.Incidents, player.TeamIncidents) = (true, before.Points, before.Points);
            (player.Throttle, player.Brake, player.Steering, player.SteeringLock, player.Rpm, player.Speed, player.Heading, player.Gear) = before.Car;
            player.ForwardSpeed = player.Speed;
        }
    }
}
