using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;

namespace Wsr.Core.Knowledge;

/// <summary>
/// What a few old drives of one car on one track teach. The use of fuel comes from the laps as they are. For the track and
/// the normal lap the laps are driven once more for a race state of its own, so that the same code finds the same things as
/// on the track. What is known already, because the driver was there with this app, stays as it is.
/// </summary>
/// <param name="known">Where it goes.</param>
/// <param name="mostFuel">Litres. A lap that has used more is a mistake, see <see cref="Settings.RaceSettings.MostFuelPerLap"/>.</param>
/// <param name="now">The version of the game that runs today, as far as anybody can tell.</param>
internal sealed class LearningDrive(IKnowledge known, ICarLibrary cars, Sim sim, float mostFuel, string now)
{
    private const string Track = "track", BestLap = "best-lap";
    private static readonly string[] OfTheCar = ["lap-dry", "lap-wet", BestLap];
    /// <summary>Of a long race the newest laps say enough.</summary>
    private const int MostLaps = 24, FewestLaps = 2;
    /// <summary>Seconds: between two pictures, before and behind each lap, and out of sight before the first one, until the race state trusts what it sees.</summary>
    private const double Step = 0.08, Before = 4, Behind = 10, Away = 7;
    private readonly Shelf _shelf = new(known);

    /// <summary>There is something to learn from it.</summary>
    public static bool IsWorthIt(RecordedRun run) => run.Laps.Count(lap => lap.Lap.CountsForFuel) > FewestLaps || run.Laps.Count(IsNormal) >= FewestLaps;

    private static bool IsNormal(RunLap lap) => lap.Trace.Count > 0 && lap.Lap.Time > 0 && (lap.Lap.Marks & TrackModel.NotNormal) == 0;

    /// <summary>Since these laps the car has got other tyres or another suspension: they only tell where the track goes.</summary>
    public bool IsOutdated(RecordedRun run) => sim == Sim.IRacing && cars.Find(run.Car.Path)?.RebuiltIn is { Length: > 0 } rebuilt && string.CompareOrdinal(run.GameBuild, rebuilt) < 0;

    /// <param name="runs">Oldest first.</param>
    public void Teach(IReadOnlyList<RecordedRun> runs, CancellationToken stop)
    {
        var good = runs.Where(run => !IsOutdated(run)).ToList();
        foreach (var kind in (ReadOnlySpan<ResourceKind>)[ResourceKind.Fuel, ResourceKind.Energy]) TeachUse(kind, good);
        foreach (var run in runs)
        {
            Drive(run, stop);
            if (IsOutdated(run)) _shelf.Drop(OfTheCar);
            // A best lap of another version of the game is no measure for today.
            else if (run.GameBuild.Length == 0 || GameUpdate.Between(sim, run.GameBuild, now)) _shelf.Drop(BestLap);
        }
        _shelf.Keep();
    }

    /// <summary>Session by session, as <see cref="ResourcePlan"/> does it.</summary>
    private void TeachUse(ResourceKind kind, List<RecordedRun> runs)
    {
        var (note, build) = (new UseNote(), "");
        foreach (var run in runs)
        {
            var before = build.Length > 0 && GameUpdate.Between(sim, build, run.GameBuild) ? note.AsHint() : note;
            var after = before.With([.. run.Laps.Select(lap => lap.Lap)], kind, mostFuel);
            if (!ReferenceEquals(after, before)) (note, build) = (after, run.GameBuild);
        }
        if (float.IsNaN(note.Dry.PerLap) && float.IsNaN(note.Wet.PerLap)) return;
        note = note with { GameBuild = build };
        var key = new KnowledgeKey(kind == ResourceKind.Fuel ? "fuel" : "energy", sim, runs[^1].Track.Key);
        foreach (var name in (ReadOnlySpan<string>)[runs[^1].Car.Path, runs[^1].Class])
            if (name.Length > 0) Shelf.Add(known, key with { Car = name }, note, ResourceJson.Default.UseNote);
    }

    // ---- once more round the track ----

    private void Drive(RecordedRun run, CancellationToken stop)
    {
        var normal = run.Laps.Where(IsNormal).ToList();
        if (normal.Count == 0 || !(run.Track.LengthMetres > 0)) return;
        var best = normal.Where(lap => (lap.Lap.Marks & LapMarks.Invalid) == 0).MinBy(lap => lap.Lap.Time);
        var (race, frame) = (new RaceState(_shelf), new Frame());
        var info = new RaceInfo
        {
            Sim = sim, Version = 1, SessionId = 1, GameBuild = run.GameBuild, Track = run.Track, PlayerCar = run.Car, Sessions = [new SessionItem(0, SessionKind.Practice, "Practice", double.NaN, -1)],
            Drivers = [new DriverEntry { CarIndex = 0, EntryId = 1, ClassId = 1, ClassName = run.Class, CarPath = run.Car.Path, CarName = run.Car.Name }],
        };
        var car = new Car(race, frame, info);
        car.Vanish(Away);
        foreach (var lap in normal.Where((lap, i) => ReferenceEquals(lap, best) || i >= normal.Count - MostLaps))
        {
            stop.ThrowIfCancellationRequested();
            car.Drive(lap);
            // As long as a lap: a shorter one would be the best of all.
            car.Vanish(lap.Lap.Time);
        }
        race.End();
    }

    /// <summary>The only car in an empty session.</summary>
    private sealed class Car(RaceState race, Frame frame, RaceInfo info)
    {
        private double _clock;
        private int _laps = 1;
        private float _last = float.NaN, _best = float.NaN;

        /// <summary>Nobody sees it for a while.</summary>
        public void Vanish(double seconds)
        {
            for (var until = _clock + seconds; _clock < until; _clock += 0.5)
            {
                Begin();
                race.Update(frame, info);
            }
        }

        private void Begin()
        {
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.SessionIndex, frame.Phase, frame.PlayerIndex, frame.CarCount, frame.SessionTime, frame.Clock) = (info.Sim, info.SessionId, 0, SessionPhase.Racing, 0, 1, _clock, _clock);
            frame.Cars[0].LapsCompleted = _laps;
        }

        /// <summary>
        /// The lap from line to line, with some seconds before and behind it: the end of the lap itself, and its beginning.
        /// </summary>
        public void Drive(RunLap lap)
        {
            var trace = new Way(lap, info.Track.LengthMetres);
            var (start, seconds) = (_clock + Before, (double)lap.Lap.Time);
            for (; _clock < start + seconds + Behind; _clock += Step)
            {
                var time = _clock - start;
                var round = time < 0 ? -1 : time < seconds ? 0 : 1;
                Begin();
                if (round == 1) (_last, _best) = (lap.Lap.Time, (lap.Lap.Marks & LapMarks.Invalid) != 0 ? _best : float.MinNumber(_best, lap.Lap.Time));
                trace.Fill(frame, time - (round * seconds), round);
                ref var car = ref frame.Cars[0];
                (car.LapsCompleted, car.Lap, car.LastLap, car.BestLap) = (_laps + round + 1, _laps + round + 2, _last, _best);
                race.Update(frame, info);
            }
            _laps += 2;
        }
    }

    /// <summary>A lap as a line in time: where the car was at any moment and what it did.</summary>
    private sealed class Way
    {
        private readonly RunLap _lap;
        private readonly float _length;
        private readonly double[] _times;
        private readonly float[] _heading, _yaw;
        private int _at;

        public Way(RunLap lap, float length)
        {
            var trace = lap.Trace;
            (_lap, _length) = (lap, length);
            _times = [.. trace.Select(point => (double)point.Time), Math.Max(lap.Lap.Time, trace[^1].Time + 0.001)];
            _heading = [.. trace.Select((_, i) => HeadingAt(trace, i))];
            _yaw = [.. trace.Select((point, i) => !float.IsNaN(point.YawRate) ? point.YawRate : point.Speed > 5 ? point.LatAccel / point.Speed : 0)];
        }

        /// <summary>Radians clockwise from north, from the point before to the point behind. NaN without positions.</summary>
        private static float HeadingAt(IReadOnlyList<TracePoint> trace, int i)
        {
            var (from, to) = (trace[(i + trace.Count - 1) % trace.Count], trace[(i + 1) % trace.Count]);
            return MathF.Atan2(to.X - from.X, to.Y - from.Y);
        }

        /// <param name="time">Seconds since the line.</param>
        /// <param name="round">-1 = on the lap before, which was like this one.</param>
        public void Fill(Frame frame, double time, int round)
        {
            var trace = _lap.Trace;
            if (time < _times[_at]) _at = 0;
            while (_at < trace.Count - 1 && _times[_at + 1] <= time) _at++;
            var (from, to) = (trace[_at], trace[(_at + 1) % trace.Count]);
            var share = (float)Math.Clamp((time - _times[_at]) / (_times[_at + 1] - _times[_at]), 0, 1);
            var (begins, ends) = (_at * RunLap.Step, _at + 1 < trace.Count ? (_at + 1) * RunLap.Step : _length);
            var place = Math.Clamp((begins + ((ends - begins) * share)) / _length, 0, 0.9999999f);

            var (player, record) = (frame.Player, _lap.Lap);
            ref var car = ref frame.Cars[0];
            (car.SeenAt, car.LapFraction, car.Spot, car.Outcome, car.Tyre, car.Position, car.ClassPosition) = (frame.SessionTime, place, TrackSpot.OnTrack, CarOutcome.Running, record.Tyre, 1, 1);
            (car.Speed, car.X, car.Z) = (Mix(from.Speed, to.Speed), Mix(from.X, to.X), Mix(from.Y, to.Y));
            if ((record.Marks & LapMarks.Invalid) != 0 && round == 0) car.Flags |= CarFlags.LapInvalid;
            (player.Driving, player.Speed, player.ForwardSpeed, player.Gear) = (true, car.Speed, car.Speed, share < 0.5f ? from.Gear : to.Gear);
            (player.Throttle, player.Brake, player.Steering, player.LatAccel) = (Mix(from.Throttle, to.Throttle), Mix(from.Brake, to.Brake), Mix(from.Steering, to.Steering), Mix(from.LatAccel, to.LatAccel));
            player.LongAccel = ((to.Speed * to.Speed) - (from.Speed * from.Speed)) / (2 * RunLap.Step);
            player.YawRate = Mix(_yaw[_at], _yaw[(_at + 1) % trace.Count]);
            var turned = (_heading[(_at + 1) % trace.Count] - _heading[_at]) / MathF.Tau;
            player.Heading = _heading[_at] + ((turned - MathF.Round(turned)) * MathF.Tau * share);
            player.FuelLitres = record.FuelLeft + (record.FuelUsed * (round < 0 ? 1 : round > 0 ? 0 : 1 - place));
            frame.Weather = WeatherSample.Unknown with { Wetness = record.Wetness, TrackTemp = record.TrackTemp };

            float Mix(float a, float b) => a + ((b - a) * share);
        }
    }

    // ---- what comes out of it ----

    /// <summary>What was learned so far, on top of what is known. A race state that drives there next finds both.</summary>
    private sealed class Shelf(IKnowledge known) : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, (KnowledgeDocument Document, Action Keep)> _new = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _new.TryGetValue(key, out var found) ? found.Document as T : known.Load(key, type);

        /// <summary>One car alone on the track, seen every ten metres, says nothing about the rest.</summary>
        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
            if (key.Topic == Track || OfTheCar.Contains(key.Topic)) _new[key] = (document, () => Add(known, key, document, type));
        }

        public void Drop(params ReadOnlySpan<string> topics)
        {
            foreach (var key in _new.Keys.ToList())
                if (topics.Contains(key.Topic)) _new.Remove(key);
        }

        public void Keep()
        {
            foreach (var (_, keep) in _new.Values) keep();
        }

        /// <summary>What the driver has done with this app counts more than his old files. Only a track he has hardly seen is known better from them.</summary>
        public static void Add<T>(IKnowledge known, KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
            if (known.Load(key, type) is null or TrackDocument { Laps: < TrackModel.FirstLaps }) known.Save(key, document, type);
        }
    }
}
