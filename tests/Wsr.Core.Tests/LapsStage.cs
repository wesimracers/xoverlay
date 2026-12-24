using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>A session played by hand: every car goes round at its own steady pace, and a test changes one thing at a time.</summary>
internal sealed class LapsStage
{
    public const float Length = 4000;
    public readonly RaceState Race;
    public readonly Frame Frame = new();
    public readonly List<RaceEvent> Events = [];
    public readonly StageCar[] Cars;
    public RaceInfo Info;
    public SessionPhase Phase;
    public TrackFlags Flags;
    public WeatherSample Weather = WeatherSample.Unknown with { Wetness = 1, Rain = 0, TrackTemp = 30 };
    public KnownFacts Known;
    public Action<PlayerSample>? Cockpit;
    public double Time = 100, Clock = 5000, Step = 0.1, PublishAfter = 1.6, Left = double.NaN;
    public int LapLimit = -1;
    private long _seen;

    /// <param name="at">Laps car 0 has done when we come; every further car is a hundredth of a lap behind the one before.</param>
    public LapsStage(int cars, SessionKind kind = SessionKind.Race, Sim sim = Sim.IRacing, double at = -0.1, SessionPhase phase = SessionPhase.Formation, double limit = 3600, IKnowledge? knowledge = null)
    {
        Race = new RaceState(knowledge ?? NoKnowledge.Instance);
        Cars = [.. Enumerable.Range(0, cars).Select(i => new StageCar { Distance = at - (i * 0.01) })];
        Phase = phase;
        Frame.Sim = sim;
        Info = new RaceInfo
        {
            Sim = sim, SessionId = 1, Version = 1, Track = new TrackInfo { Key = "stage", LengthMetres = Length }, Sessions = [new SessionItem(0, kind, kind.ToString(), limit, -1)],
            Drivers = [.. Enumerable.Range(0, cars).Select(i => new DriverEntry { CarIndex = i, EntryId = i + 1, Name = $"Driver {i}", ClassId = 1 })],
        };
    }

    /// <summary>A race that has just been started: the cars reach the line six seconds after the green flag.</summary>
    public static LapsStage Started(int cars, Sim sim = Sim.IRacing, IKnowledge? knowledge = null, SessionKind kind = SessionKind.Race)
    {
        var stage = new LapsStage(cars, kind, sim, at: -0.3, knowledge: knowledge);
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        return stage;
    }

    /// <summary>The game goes on to another part of the event.</summary>
    public void NextSession(SessionKind kind, SessionPhase phase)
    {
        Phase = phase;
        Info = Info with { SessionId = Info.SessionId + 1, Version = Info.Version + 1, Sessions = [new SessionItem(0, kind, kind.ToString(), 3600, -1)] };
    }

    public CarLaps Laps(int car) => Race.Laps[car];
    public CarPits Pits(int car) => Race.Pits[car];
    public int Count(RaceEventKind kind, int car = -1) => Events.Count(happened => happened.Kind == kind && (car < 0 || happened.Car == car));

    public void Run(double seconds, Action? each = null)
    {
        for (var steps = (int)Math.Round(seconds / Step); steps > 0; steps--)
        {
            Time += Step;
            Clock += Step;
            foreach (var car in Cars) car.Move(Time, Step, PublishAfter);
            each?.Invoke();
            Show();
        }
    }

    /// <summary>Runs until a car has done so many laps.</summary>
    public void RunTo(double distance, int car = 0)
    {
        while (Cars[car].Distance < distance) Run(Step);
    }

    /// <summary>Drives a car through the pit lane: in at 0.95, box at 1.02, out at 1.05 of the lap. Standing 0 = without a stop.</summary>
    public void Stop(int car, double standing, Action? inTheBox = null)
    {
        var lap = Math.Floor(Cars[car].Distance);
        RunTo(lap + 0.95, car);
        (Cars[car].Spot, Cars[car].OnPitRoad, Cars[car].Slower) = (TrackSpot.PitLane, true, 2);
        RunTo(lap + 1.02, car);
        if (standing > 0)
        {
            (Cars[car].Stands, Cars[car].Spot) = (true, TrackSpot.PitStall);
            Run(standing / 2);
            inTheBox?.Invoke();
            Run(standing / 2);
            (Cars[car].Stands, Cars[car].Spot) = (false, TrackSpot.PitLane);
        }
        RunTo(lap + 1.05, car);
        (Cars[car].Spot, Cars[car].OnPitRoad, Cars[car].Slower) = (TrackSpot.OnTrack, false, 1);
    }

    public void Show()
    {
        var sim = Frame.Sim;
        Frame.Clear();
        (Frame.Sim, Frame.SessionId, Frame.SessionIndex, Frame.SessionTime, Frame.Clock, Frame.LapLimit) = (sim, Info.SessionId, 0, Time, Clock, LapLimit);
        (Frame.Phase, Frame.Flags, Frame.Weather, Frame.TimeRemaining, Frame.Known, Frame.PlayerIndex, Frame.CarCount) = (Phase, Flags, Weather, Left, Known, 0, Cars.Length);
        for (var i = 0; i < Cars.Length; i++)
        {
            var seen = Cars[i].Sample(Time) with { Speed = Cars[i].Stands ? 0 : (float)(Length / Cars[i].LapTime / Cars[i].Slower) };
            Frame.Cars[i] = Cars[i].Twist?.Invoke(seen) ?? seen;
        }
        Frame.Player.Driving = true;
        Cockpit?.Invoke(Frame.Player);
        Race.Update(Frame, Info);
        while (Race.Events.TryNext(ref _seen, out var next)) Events.Add(next);
    }
}

internal sealed class StageCar
{
    private double _line = double.NaN, _showAt = double.NaN;
    private float _next;

    /// <summary>Laps since the start line, negative before it.</summary>
    public double Distance;
    public double LapTime = 60, Slower = 1;
    public bool Stands, Away, OnPitRoad;
    public TrackSpot Spot = TrackSpot.OnTrack;
    public CarFlags Flags;
    public char Tyre = 'D';
    public float LastLap = float.NaN, BestLap = float.NaN, Energy = float.NaN, Behind = float.NaN;
    public int PitStops = -1, Penalties = -1, Place, ClassPlace;
    public CarOutcome Outcome = CarOutcome.Running;
    /// <summary>What the game counts when that is not what the car has driven.</summary>
    public int? Laps;
    /// <summary>The game gives no time for the next lap; it still tells laps and times of a car that is away (iRacing's results text).</summary>
    public bool Silent, Reported;
    /// <summary>The last word on what the game shows of this car.</summary>
    public Func<CarSample, CarSample>? Twist;

    public void Move(double time, double step, double publishAfter)
    {
        if (time >= _showAt) (LastLap, _showAt) = (_next, double.NaN);
        if (Stands || (Away && !Reported)) return;
        var before = Distance;
        Distance += step / LapTime / Slower;
        if (Math.Floor(Distance) <= Math.Floor(before)) return;
        var at = time - ((Distance - Math.Floor(Distance)) * LapTime * Slower);
        if (!double.IsNaN(_line) && !Silent) (_next, _showAt) = ((float)(at - _line), time + publishAfter);
        _line = at;
    }

    public CarSample Sample(double time) => Away ? Reported ? CarSample.Unknown with { LapsCompleted = Laps ?? (int)Math.Floor(Distance), LastLap = LastLap, TimeBehindLeader = Behind, Position = Place, ClassPosition = ClassPlace } : CarSample.Unknown : CarSample.Unknown with
    {
        Spot = Spot, OnPitRoad = OnPitRoad, SeenAt = time, LapFraction = (float)(Distance - Math.Floor(Distance)), LapsCompleted = Laps ?? (int)Math.Floor(Distance), Lap = (Laps ?? (int)Math.Floor(Distance)) + 1,
        LastLap = LastLap, BestLap = BestLap, Flags = Flags, Tyre = Tyre, PitStops = PitStops, PenaltyCount = Penalties, EnergyFraction = Energy, Outcome = Outcome,
        TimeBehindLeader = Behind, Position = Place, ClassPosition = ClassPlace,
    };
}
