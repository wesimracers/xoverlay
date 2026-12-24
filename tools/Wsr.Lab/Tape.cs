using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>From <paramref name="At"/> on every car needs longer through a stretch: 0.1 = 10%.</summary>
internal readonly record struct SlowPatch(double At, float From, float Length, float Longer);

/// <summary>
/// The cars of a recorded race in little memory, to be played again and again. A slow patch can be laid on the track: every
/// car that drives through it then really arrives later, everywhere, for the rest of the race.
/// </summary>
internal sealed class Tape
{
    private readonly List<Dot[]> _cars = [];
    private readonly List<(byte Wetness, TrackFlags Flags, SessionPhase Phase, int Session)> _facts = [];
    private RaceInfo _info = RaceInfo.Empty;
    private int _player;

    private readonly record struct Dot(float Place, int Laps, TrackSpot Spot, bool Pits, char Tyre);

    public List<double> Times { get; } = [];
    public RaceInfo Info => _info;
    public int OnTrack { get; private set; }

    /// <summary>A recorded race, from one or more files in a row.</summary>
    public static Tape Read(string[] files)
    {
        var tape = new Tape();
        foreach (var file in files)
            foreach (var (frame, info) in new OldRecording(file).Read()) tape.Take(frame, info);
        return tape.Closed();
    }

    /// <summary>A simulated race with as many readings as the old recordings have: two per second.</summary>
    public static Tape Of(DemoScript script)
    {
        var (tape, race) = (new Tape(), new RaceSimulator(script));
        race.RunUntil(script.Formation + script.RaceSeconds, 0.5, new Frame(), frame => tape.Take(frame, race.Info));
        return tape.Closed();
    }

    /// <summary>Only the race itself, from the green flag to the chequered flag.</summary>
    private void Take(Frame frame, RaceInfo info)
    {
        if (frame.Phase != SessionPhase.Racing || info.Session(frame.SessionIndex)?.Kind != SessionKind.Race || (Times.Count > 0 && frame.SessionTime <= Times[^1])) return;
        Times.Add(frame.SessionTime);
        _facts.Add((frame.Weather.Wetness, frame.Flags, frame.Phase, frame.SessionIndex));
        _cars.Add([.. frame.Cars.Take(frame.CarCount).Select(car => new Dot(car.InWorld ? car.LapFraction : float.NaN, car.LapsCompleted, car.Spot, car.OnPitRoad, car.Tyre))]);
        (_info, _player) = (info, frame.PlayerIndex);
    }

    private Tape Closed()
    {
        if (Times.Count == 0) throw new ArgumentException("There is no race in this recording.");
        _info = _info with { SessionId = 1, GameBuild = "2026.12.16.02" };
        var counts = _cars.Select(cars => cars.Count(car => !float.IsNaN(car.Place) && !car.Pits)).Order().ToList();
        OnTrack = counts[counts.Count / 2];
        return this;
    }

    /// <summary>Cars on the track at a moment.</summary>
    public int CountAt(double time) => _cars[Math.Clamp(Times.BinarySearch(time) is var at && at < 0 ? ~at : at, 0, _cars.Count - 1)].Count(car => !float.IsNaN(car.Place) && !car.Pits);

    /// <param name="player">The car the race state works for, -1 = as recorded.</param>
    public void Play(RaceState race, double from, double until, Action<Frame> each, SlowPatch? patch = null, int player = -1)
    {
        var frame = new Frame();
        var late = new double[Frame.MaxCars];
        var at = new int[Frame.MaxCars];
        for (var i = 0; i < Times.Count && Times[i] <= until; i++)
        {
            if (Times[i] < from) continue;
            var now = Times[i];
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.Tick, frame.SessionTime, frame.Clock, frame.CarCount) = (Sim.IRacing, 1, i, now, now, _cars[i].Length);
            (frame.PlayerIndex, frame.Flags, frame.Phase, frame.SessionIndex) = (player < 0 ? _player : player, _facts[i].Flags, _facts[i].Phase, _facts[i].Session);
            frame.Weather.Wetness = _facts[i].Wetness;
            for (var car = 0; car < frame.CarCount; car++)
            {
                var dot = Where(car, now - late[car], ref at[car]);
                if (float.IsNaN(dot.Place)) continue;
                if (patch is { } slow && now > slow.At && i > 0 && !dot.Pits && (dot.Place - slow.From + 1) % 1 < slow.Length)
                    late[car] += (now - Times[i - 1]) * slow.Longer / (1 + slow.Longer);
                frame.Cars[car] = CarSample.Unknown with
                {
                    SeenAt = now, LapFraction = dot.Place, LapsCompleted = dot.Laps, Lap = dot.Laps + 1, Spot = dot.Spot, OnPitRoad = dot.Pits, Tyre = dot.Tyre,
                };
            }
            race.Update(frame, _info);
            each(frame);
        }
    }

    /// <summary>Where a car was at any moment, between two readings on the way from one to the other.</summary>
    private Dot Where(int car, double time, ref int at)
    {
        while (at + 1 < Times.Count && Times[at + 1] <= time) at++;
        if (car >= _cars[at].Length) return new Dot(float.NaN, -1, TrackSpot.NotInWorld, false, TyreMark.Unknown);
        var before = _cars[at][car];
        if (at + 1 == Times.Count || time - Times[at] < 1e-6 || car >= _cars[at + 1].Length || float.IsNaN(before.Place) || float.IsNaN(_cars[at + 1][car].Place)) return before;
        var way = _cars[at + 1][car].Place - before.Place;
        way -= MathF.Round(way);
        var place = before.Place + (way * (float)((time - Times[at]) / (Times[at + 1] - Times[at])));
        return before with { Place = Math.Clamp(place - MathF.Floor(place), 0, 0.9999999f), Laps = place >= 1 ? before.Laps + 1 : before.Laps };
    }
}
