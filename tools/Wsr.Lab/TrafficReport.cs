using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race with many of its cars as the driver, one after the other, and compares every meeting and every
/// warning he would have got with what happened afterwards. Prints no names.
/// </summary>
internal sealed class TrafficReport
{
    /// <summary>A meeting is checked when it is eight seconds away, and given up twelve seconds after its time.</summary>
    private const double CheckedAt = 8, Patience = 12;

    private readonly Way[] _ways = [.. Enumerable.Range(0, Frame.MaxCars).Select(_ => new Way())];
    private readonly Dictionary<int, RaceState> _races = [];
    private readonly Dictionary<int, long> _heard = [];
    private readonly Dictionary<(int Driver, int Car, bool Trouble), (double At, float In)> _told = [];
    private readonly List<Claim> _meetings = [], _hazards = [], _closing = [], _rejoins = [];
    private readonly HashSet<int> _slow = [];
    private RaceInfo _info = RaceInfo.Empty;
    private double _begins = double.NaN, _hours;

    /// <summary>What a driver was told, and when.</summary>
    /// <param name="Fast">The faster car of a meeting, else the driver.</param>
    /// <param name="Slow">The slower one, else the car in trouble.</param>
    private readonly record struct Claim(double At, int Driver, int Fast, int Slow, float In, float Place, bool Named, int Group, HazardKind Hazard);

    /// <param name="every">3 = every third car is the driver once.</param>
    public static int Run(string[] paths, int every)
    {
        var report = new TrafficReport();
        report.Play(paths, every);
        report.Print();
        return 0;
    }

    private void Play(string[] paths, int every)
    {
        foreach (var path in paths)
        {
            foreach (var (frame, info) in new OldRecording(path).Read())
            {
                // The last block of a recording can already name the next event.
                if (_info.Track.Key.Length > 0 && info.Track.Key != _info.Track.Key) break;
                _info = info;
                if (_races.Count == 0)
                    for (var car = 0; car < frame.CarCount; car++)
                        if (car == frame.PlayerIndex || (car % every == 0 && info.Driver(car) is { IsPaceCar: false })) _races[car] = new RaceState(NoKnowledge.Instance);
                var racing = frame.Phase == SessionPhase.Racing && info.Session(frame.SessionIndex)?.Kind == SessionKind.Race;
                if (racing && double.IsNaN(_begins)) _begins = frame.SessionTime;
                if (racing)
                    for (var car = 0; car < frame.CarCount; car++) _ways[car].Note(frame.SessionTime, frame.Cars[car]);
                foreach (var (driver, race) in _races)
                {
                    (frame.PlayerIndex, frame.Player.Driving, frame.Player.Speed) = (driver, frame.Cars[driver].InWorld, 60);
                    race.Update(frame, info);
                    if (racing) Listen(race, driver, frame.SessionTime);
                }
            }
        }
    }

    private void Listen(RaceState race, int driver, double now)
    {
        foreach (var item in race.Traffic.FasterBehind) Meet(item, item.Car, driver);
        foreach (var item in race.Traffic.SlowerAhead) Meet(item, driver, item.Car);
        foreach (var item in race.Traffic.Hazards)
        {
            if (!_told.TryGetValue((driver, item.Car, true), out var before) || now - before.At > 20) _hazards.Add(new Claim(now, driver, driver, item.Car, item.Seconds, item.MeetsAt, false, item.GroupSize, item.Hazard));
            _told[(driver, item.Car, true)] = (now, item.Seconds);
        }
        var heard = _heard.GetValueOrDefault(driver);
        while (race.Events.TryNext(ref heard, out var next))
            if (next.Kind == RaceEventKind.ClosingFast) _closing.Add(new Claim(now, driver, driver, next.Other, next.Value, float.NaN, false, 1, HazardKind.None));
        _heard[driver] = heard;
        if (float.IsNaN(race.Traffic.RejoinGap)) _slow.Remove(driver);
        else if (_slow.Add(driver)) _rejoins.Add(new Claim(now, driver, driver, driver, race.Traffic.RejoinGap, float.NaN, false, 1, HazardKind.None));

        void Meet(in TrafficItem item, int fast, int slow)
        {
            var before = _told.TryGetValue((driver, item.Car, false), out var last) && now - last.At < 3 ? last.In : float.NaN;
            if (item.MeetsIn <= CheckedAt && item.MeetsIn > CheckedAt - 2 && !(before <= CheckedAt)) _meetings.Add(new Claim(now, driver, fast, slow, item.MeetsIn, item.MeetsAt, item.PlaceSure, item.GroupSize, HazardKind.None));
            _told[(driver, item.Car, false)] = (now, item.MeetsIn);
        }
    }

    // ---- what became of it ----

    private void Print()
    {
        _hours = _races.Keys.Sum(driver => _ways[driver].Seconds) / 3600;
        Console.WriteLine($"seen by {_races.Count} cars, {_hours:F1} hours of racing together; meetings checked {CheckedAt:F0} s before");
        foreach (var pair in _meetings.GroupBy(claim => $"{Name(claim.Fast),-5} meets {Name(claim.Slow)}").OrderBy(pair => pair.Key)) PrintMeetings(pair.Key, [.. pair]);
        PrintMeetings("all", _meetings);
        foreach (var pair in _meetings.Where(claim => claim.Named).GroupBy(claim => $"named: {Name(claim.Fast)} meets {Name(claim.Slow)}").OrderBy(pair => pair.Key)) PrintMeetings(pair.Key, [.. pair]);
        Console.WriteLine($"groups of three or more: {_meetings.Count(claim => claim.Group >= 3) / _hours:F1} an hour for each car");
        foreach (var kind in _hazards.GroupBy(claim => claim.Hazard).OrderBy(kind => kind.Key)) PrintTrouble(kind.Key.ToString(), [.. kind]);
        PrintTrouble("closing fast", _closing);
        PrintMissed();
        PrintRejoins();
    }

    private string Name(int car) => _info.Driver(car)?.ClassName ?? "?";

    private void PrintMeetings(string name, List<Claim> claims)
    {
        var (time, place, never, pits, late) = (0, 0, 0, 0, new List<double>());
        foreach (var claim in claims)
        {
            var (at, where, stopped) = Passed(_ways[claim.Fast], _ways[claim.Slow], claim.At, claim.At + claim.In + Patience);
            if (stopped) pits++;
            else if (double.IsNaN(at)) never++;
            else
            {
                late.Add(at - claim.At - claim.In);
                if (Math.Abs(late[^1]) <= 4) time++;
                if (Apart(where, claim.Place) <= 0.03) place++;
            }
        }
        var valid = Math.Max(1, claims.Count - pits) / 100.0;
        Console.WriteLine($"{name,-32} {claims.Count / _hours,5:F1} an hour, {claims.Count,5}: right within 4 s {time / valid:F0}%, place within 3% of the lap {place / valid:F0}%, never came {never / valid:F0}%, "
            + $"late by {At(late, 0.5):F1} s ({At(late, 0.1):F1} to {At(late, 0.9):F1})");
    }

    /// <summary>Right = the car really lost a second or more around that time. Too late = less than two seconds away, although it had been slow for a while.</summary>
    private void PrintTrouble(string name, List<Claim> claims)
    {
        var (right, late, lost, met, there) = (0, 0, new List<double>(), 0, 0);
        foreach (var claim in claims)
        {
            var (at, where, _) = Passed(_ways[claim.Driver], _ways[claim.Slow], claim.At, claim.At + claim.In + Patience);
            if (!double.IsNaN(at) && !float.IsNaN(claim.Place)) met++;
            if (!double.IsNaN(at) && Apart(where, claim.Place) <= 0.03) there++;
            // Towed to the pits afterwards: then the seconds before have to do.
            var loss = _ways[claim.Slow].Lost(claim.At - 4, claim.At + 6) is >= 0 and var all ? all : _ways[claim.Slow].Lost(claim.At - 5, claim.At);
            if (!double.IsNaN(loss)) lost.Add(loss);
            if (!(loss >= 1)) continue;
            right++;
            if (claim.In < 2 && _ways[claim.Slow].Lost(claim.At - 6, claim.At - 2) >= 1 && !WasTold(claim, claim.At - 0.1)) late++;
        }
        var all100 = Math.Max(1, claims.Count) / 100.0;
        Console.WriteLine($"{name,-14} {claims.Count / _hours,5:F1} an hour, {claims.Count,4}: right {right / all100:F0}%, too late {late / all100:F0}%; the car lost {At(lost, 0.5):F1} s, warned {At([.. claims.Select(claim => (double)claim.In)], 0.5):F1} s before"
            + (met == 0 ? "" : $"; {met} went by, {there * 100.0 / met:F0}% where it was said"));
    }

    /// <summary>Somebody was already told of trouble at this place: often several cars are in the same one.</summary>
    private bool WasTold(in Claim claim, double until)
    {
        var (driver, car, at) = (claim.Driver, claim.Slow, claim.At);
        return _hazards.Any(other => other.Driver == driver && other.At < until && other.At > at - 25 && Apart(_ways[other.Slow].DistanceAt(at), _ways[car].DistanceAt(at)) < 0.03);
    }

    /// <summary>The driver goes by a car that has just lost three seconds, and nobody told him.</summary>
    private void PrintMissed()
    {
        var (met, missed) = (0, 0);
        foreach (var driver in _races.Keys)
            for (var car = 0; car < _ways.Length; car++)
            {
                if (car == driver) continue;
                foreach (var at in _ways[driver].Overtakes(_ways[car]))
                {
                    if (at < _begins + 60 || !(_ways[car].Lost(at - 5, at + 1) >= 3)) continue;
                    met++;
                    if (!WasTold(new Claim(at, driver, driver, car, 0, 0, false, 1, HazardKind.None), at - 1)) missed++;
                }
            }
        Console.WriteLine($"went by a car that had just lost three seconds or more {met / _hours:F1} times an hour, without a warning before {missed * 100.0 / Math.Max(1, met):F0}%");
    }

    /// <summary>After a spin: when did the next car really come past?</summary>
    private void PrintRejoins()
    {
        var off = new List<double>();
        foreach (var claim in _rejoins)
        {
            var place = _ways[claim.Driver].DistanceAt(claim.At);
            var next = _ways.Where((_, car) => car != claim.Driver).Select(way => way.NextAt(place, claim.At)).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Min();
            if (double.IsFinite(next)) off.Add(Math.Abs(next - claim.At - claim.In));
        }
        Console.WriteLine($"slow or standing {_rejoins.Count / _hours:F1} times an hour: the next car came within a second of the time given in {off.Count(value => value <= 1) * 100.0 / Math.Max(1, off.Count):F0}%, typically {At(off, 0.5):F1} s off");
    }

    /// <summary>When and where the faster car went by; or one of them went to the pits before.</summary>
    private static (double At, double Place, bool Stopped) Passed(Way fast, Way slow, double from, double until)
    {
        var before = double.NaN;
        for (var time = from; time <= until; time += 0.25)
        {
            var (mine, his) = (fast.DistanceAt(time), slow.DistanceAt(time));
            if (double.IsNaN(mine) || double.IsNaN(his) || fast.InPits(time) || slow.InPits(time)) return (double.NaN, double.NaN, true);
            var road = his - mine - Math.Round(his - mine);
            if (road <= 0) return (time - (before > 0 ? 0.25 * -road / (before - road) : 0), his, false);
            before = road;
        }
        return (double.NaN, double.NaN, false);
    }

    private static double Apart(double one, double other) => Math.Abs(one - other - Math.Round(one - other));

    private static double At(List<double> values, double share)
    {
        values.Sort();
        return values.Count == 0 ? double.NaN : values[(int)((values.Count - 1) * share)];
    }

    /// <summary>Where one car was during the race.</summary>
    private sealed class Way
    {
        private readonly List<(double Time, double Distance, bool Pits)> _notes = [];

        public double Seconds => _notes.Count == 0 ? 0 : _notes[^1].Time - _notes[0].Time;

        public void Note(double time, in CarSample sample)
        {
            if (!sample.InWorld || sample.LapsCompleted < 0) return;
            var distance = sample.RaceDistance;
            // The lap counter comes a moment after the line.
            if (_notes.Count > 0 && distance < _notes[^1].Distance - 0.5) distance++;
            _notes.Add((time, distance, sample.OnPitRoad || sample.Spot is TrackSpot.PitLane or TrackSpot.PitStall));
        }

        public bool InPits(double time) => IndexAt(time) is var i && i < _notes.Count && _notes[i].Pits;

        public double DistanceAt(double time)
        {
            var i = IndexAt(time);
            if (i == 0 || i >= _notes.Count || _notes[i].Time - _notes[i - 1].Time > 2) return double.NaN;
            var (before, after) = (_notes[i - 1], _notes[i]);
            return before.Distance + ((after.Distance - before.Distance) * (time - before.Time) / (after.Time - before.Time));
        }

        /// <summary>Seconds lost in this time against the car's own usual time for the same piece of road in the laps around.</summary>
        public double Lost(double from, double until)
        {
            var (a, b) = (DistanceAt(from), DistanceAt(until));
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            // Standing still covers no road: all of the time is lost.
            if (b - a < 0.0004) return until - from;
            var others = new List<double>();
            for (var lap = -6; lap <= 6; lap++)
                if (lap != 0 && TimeAt(b + lap) - TimeAt(a + lap) is > 0 and var seconds) others.Add(seconds);
            return others.Count < 3 ? double.NaN : until - from - At(others, 0.5);
        }

        /// <summary>When the car next came to this place of the lap.</summary>
        public double NextAt(double place, double time) => DistanceAt(time) is var here && double.IsNaN(here) || InPits(time) ? double.NaN : TimeAt(here + (((place - here) % 1) + 1) % 1);

        /// <summary>The times at which this car went by the other one on the road.</summary>
        public IEnumerable<double> Overtakes(Way other)
        {
            var k = 0;
            for (var i = 1; i < _notes.Count; i++)
            {
                while (k + 1 < other._notes.Count && other._notes[k + 1].Time <= _notes[i].Time) k++;
                if (k == 0 || Math.Abs(other._notes[k].Time - _notes[i].Time) > 0.6 || Math.Abs(other._notes[k - 1].Time - _notes[i - 1].Time) > 0.6 || other._notes[k].Pits || _notes[i].Pits) continue;
                if (Math.Floor(other._notes[k - 1].Distance - _notes[i - 1].Distance) > Math.Floor(other._notes[k].Distance - _notes[i].Distance)) yield return _notes[i].Time;
            }
        }

        private double TimeAt(double distance)
        {
            var (low, high) = (0, _notes.Count - 1);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_notes[middle].Distance < distance) low = middle + 1;
                else high = middle;
            }
            if (low == 0 || _notes[low].Distance < distance || _notes[low].Time - _notes[low - 1].Time > 2 || _notes[low].Pits) return double.NaN;
            var (before, after) = (_notes[low - 1], _notes[low]);
            return before.Time + ((after.Time - before.Time) * (distance - before.Distance) / Math.Max(1e-9, after.Distance - before.Distance));
        }

        private int IndexAt(double time)
        {
            var (low, high) = (0, _notes.Count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_notes[middle].Time < time) low = middle + 1;
                else high = middle;
            }
            return low;
        }
    }
}
