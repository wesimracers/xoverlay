using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Which lap the player is compared with.</summary>
// public enum DeltaAgainst : byte { SessionBest, AllTimeBest, LastLap, ClassBest, Target }  // 261226-174142 CLA
public enum DeltaAgainst : byte { SessionBest, AllTimeBest, LastLap, ClassBest, Target, Optimum }  // 261226-174142 CLA

/// <summary>The driver's fastest lap here in this car: seconds since the line at equal steps of the lap.</summary>
internal sealed record BestLapDocument(float[] Seconds) : KnowledgeDocument;

/// <summary>One race of the driver, lap by lap: seconds since the green flag, litres left, tyres. Laps nobody saw are NaN and '\0'.</summary>
/// <param name="Length">Minutes, or laps when the race had no clock (negative).</param>
internal sealed record RaceLine(DateTimeOffset At, float Length, float[] Seconds, float[] Fuel, string Tyres);

internal sealed record RaceLineDocument(RaceLine[] Races) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(BestLapDocument))]
[JsonSerializable(typeof(RaceLineDocument))]
internal sealed partial class DeltaJson : JsonSerializerContext;

/// <summary>
/// How the running lap compares with a reference lap at the same place. The reference is a lap of the driver, stored by
/// distance, so it is right in every game. A lap that does not count only helps out in its own session until there is one that
/// does: in iRacing a single point is enough, and in one recorded race every lap had one. Before there is any, the way out of the pits to the line helps out. Only ClassBest is somebody else's: <see cref="PaceCurves.BestLapCells"/>.
/// </summary>
public sealed class DeltaBoard(RaceState race) : RaceModule(race)
{
    /// <summary>Equal pieces of the lap, about 13 metres: in between it is a straight line.</summary>
    private const int Cells = 400;
    private const int KeptRaces = 5;
    /// <summary>No race has so many. A list filled up to a number that makes no sense would take all the memory of the PC.</summary>
    private const int MostLaps = 10_000;
    /// <summary>Length and share of wet laps may differ by this much between two races that are compared.</summary>
    private const float SameKind = 0.1f;

    /// <summary>Points and wide moments spoil a lap for the lists, hardly ever for a comparison.</summary>
    private const LapMarks OnlySpoiled = LapMarks.Incident | LapMarks.OffTrack | LapMarks.Invalid;

    // private readonly Trace _best = new(), _allTime = new(), _last = new(), _spoiled = new();  // 261226-160929 CLA
    private readonly Trace _best = new(), _allTime = new(), _last = new(), _spoiled = new(), _out = new();  // 261226-160929 CLA
    /// <summary>The running lap, and the finished one that waits until the lap book knows whether it counts.</summary>
    private float[] _running = new float[Cells + 1], _done = new float[Cells + 1];
    private int _next;
    /// <summary>The piece with which the running lap began for us: 0 = at the line, otherwise where he came out of the pits. The same of the lap out of the pits that is kept.</summary>
    private int _first, _outFirst;
    /// <summary>He is on the pit road, or has just left it.</summary>
    private bool _leaves;
    private float _place;
    private double _seenAt, _began, _doneAt;
    private bool _newAllTime;

    private readonly List<float> _seconds = new(64), _fuel = new(64);
    private readonly List<char> _tyres = new(64);
    private RaceLine[] _races = [];
    /// <summary>Where everything about this track and car is kept, null until both are known.</summary>
    private KnowledgeKey? _key;
    private DateTimeOffset _startedAt;
    /// <summary>Minutes, or minus the number of laps when there is no clock. NaN outside of races.</summary>
    private float _length;
    private int _lapsSeen;

    /// <summary>It is another lap than he has asked for: none counts yet, or he has driven his best one while we were not there.</summary>
    public bool IsStandIn(DeltaAgainst reference) => reference is DeltaAgainst.SessionBest or DeltaAgainst.LastLap && Chosen(reference) is var (trace, _) && trace != Asked(reference) && !float.IsNaN(trace.LapTime)
    // public bool IsStandIn(DeltaAgainst reference) => IsSpoiled(reference) || (reference == DeltaAgainst.SessionBest && Race.Me >= 0 && Frame.PlayerCar.BestLap < _best.LapTime - 0.05f);  // 261226-160929 CLA
        || (reference == DeltaAgainst.SessionBest && Race.Me >= 0 && Frame.PlayerCar.BestLap < _best.LapTime - 0.05f);  // 261226-160929 CLA

    // private bool IsSpoiled(DeltaAgainst reference) => !float.IsNaN(_spoiled.LapTime) && (reference == DeltaAgainst.SessionBest ? float.IsNaN(_best.LapTime) : reference == DeltaAgainst.LastLap && float.IsNaN(_last.LapTime));  // 261226-160929 CLA
    private Trace Asked(DeltaAgainst reference) => reference switch { DeltaAgainst.SessionBest => _best, DeltaAgainst.AllTimeBest => _allTime, _ => _last };  // 261226-160929 CLA

    /// <summary>
    /// The lap he has asked for. As long as there is none that counts: the fastest one that does not, then the one on which he came out of the pits, from that place on. On the first lap of a race there is not
    /// even that, so his best one of all times has to do for the best of this session.
    /// </summary>
    private (Trace Trace, int First) Chosen(DeltaAgainst reference)
    {
        var asked = Asked(reference);
        if (reference == DeltaAgainst.AllTimeBest || !float.IsNaN(asked.LapTime)) return (asked, 0);
        if (!float.IsNaN(_spoiled.LapTime)) return (_spoiled, 0);
        if (!float.IsNaN(_out.LapTime)) return (_out, _outFirst);
        return (reference == DeltaAgainst.SessionBest ? _allTime : asked, 0);
    }

    /// <summary>Seconds, negative = faster than the reference. NaN until there is one.</summary>
    public float Against(DeltaAgainst reference) => IsRunning ? (float)(_seenAt - _began) - SecondsAt(reference, _place) : float.NaN;

    /// <summary>Seconds ahead (+) of or behind (-) the driver's last race of the same length on this track in this car, at the same lap.</summary>
    public Reading AgainstLastRace { get; private set; } = Reading.Unknown;
    /// <summary>When that race was, null when there is none to compare with.</summary>
    public DateTimeOffset? LastRaceAt { get; private set; }

    /// <summary>Lap time this lap will become if the rest is driven like that one.</summary>
    public float Predicted(DeltaAgainst reference) => SecondsAt(reference, 1) + Against(reference);

    /// <summary>The lap began at the line, nothing of it is missing, it is no lap out of or into the pits, and the race is not over.</summary>
    // private bool IsRunning => _next > 0 && Race.Me >= 0 && !Frame.Cars[Race.Me].OnPitRoad && Race.Laps[Race.Me] is { Finished: false } laps && (laps.RunningMarks & LapMarks.Out) == 0;  // 261226-160929 CLA
    private bool IsRunning => _next > 0 && _first == 0 && Race.Me >= 0 && !Frame.Cars[Race.Me].OnPitRoad && Race.Laps[Race.Me] is { Finished: false } laps && (laps.RunningMarks & LapMarks.Out) == 0;  // 261226-160929 CLA

    public override void Reset()
    {
        // foreach (var trace in (ReadOnlySpan<Trace>)[_best, _allTime, _last, _spoiled]) trace.LapTime = float.NaN;  // 261226-160929 CLA
        foreach (var trace in (ReadOnlySpan<Trace>)[_best, _allTime, _last, _spoiled, _out]) trace.LapTime = float.NaN;  // 261226-160929 CLA
        (_first, _outFirst, _leaves) = (0, 0, false);
        (_next, _place, _seenAt, _began, _doneAt, _newAllTime) = (0, float.NaN, double.NaN, double.NaN, double.NaN, false);
        _seconds.Clear();
        _fuel.Clear();
        _tyres.Clear();
        (_races, _key, _length, _lapsSeen, AgainstLastRace, LastRaceAt) = ([], null, float.NaN, 0, Reading.Unknown, null);
    }

    public override void Begin() => _startedAt = DateTimeOffset.Now;

    /// <summary>LMU knows the car only when the driver sits in it, perhaps after some laps of a teammate, and may have forgotten it when the race is over.</summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        var key = new KnowledgeKey("best-lap", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _key = key;
        if (Race.Knowledge.Load(key, DeltaJson.Default.BestLapDocument) is { Seconds.Length: Cells + 1 } best && !(best.Seconds[Cells] >= _allTime.LapTime))
        {
            _allTime.Take(best.Seconds, best.Seconds[Cells]);
            _newAllTime = false;
        }
        _races = Race.Knowledge.Load(key with { Topic = "race-line" }, DeltaJson.Default.RaceLineDocument)?.Races ?? [];
    }

    public override void Store()
    {
        if (_key is not { } key) return;
        if (_newAllTime) Race.Knowledge.Save(key, new BestLapDocument(Array.ConvertAll(_allTime.Seconds, static time => MathF.Round(time, 3))) { GameBuild = Info.GameBuild }, DeltaJson.Default.BestLapDocument);
        // A race that ended early says nothing about the next one.
        if (_seconds.Count == 0 || !((_length > 0 ? _seconds[^1] / 60 / _length : _seconds.Count / -_length) > 0.5f)) return;
        var races = new List<RaceLine>(_races);
        while (races.Count(IsSameLength) >= KeptRaces) races.RemoveAt(races.FindIndex(IsSameLength));
        races.Add(new RaceLine(_startedAt, _length, [.. _seconds], [.. _fuel], new string([.. _tyres])));
        Race.Knowledge.Save(key with { Topic = "race-line" }, new RaceLineDocument([.. races]) { GameBuild = Info.GameBuild }, DeltaJson.Default.RaceLineDocument);
    }

    public override void Update()
    {
        var me = Race.Me;
        if (me < 0) return;
        if (_key is null) Recall();
        Follow(Frame.Cars[me]);
        if (!double.IsNaN(_doneAt)) Settle(me);
        TakeLaps(me);
    }

    // ---- the running lap ----

    /// <summary>Notes the moment at every border of a piece. Whatever is not one steady way forward by the driver himself ends the lap for us.</summary>
    private void Follow(in CarSample sample)
    {
        // Passed over like RaceState.Passed does it, so that both find the same moment at the line.
        if (sample.InWorld && (sample.SeenAt == _seenAt || sample.HeldAtLine)) return;
        var (from, since) = (_place, _seenAt);
        (_place, _seenAt) = sample.InWorld && Frame.Player.Driving ? (sample.LapFraction, sample.SeenAt) : (float.NaN, double.NaN);
        var (way, elapsed) = (_place - from, _seenAt - since);
        if (way < -0.5f) way += 1;
        if (!(way is >= 0 and < 0.1f && elapsed is > 0 and < 2))
        {
            // Standing, the place can go back by a hair.
            if (!(way is > -0.001f and < 0 && elapsed is > 0 and < 2)) _next = 0;
            return;
        }
        if (sample.OnPitRoad)
        {
            _leaves = true;
            // Out and in again: that says nothing about a lap.
            if (_first > 0) (_first, _next) = (0, 0);
        }
        var start = from * (double)Cells;
        var end = start + (way * (double)Cells);
        for (var border = (int)Math.Floor(start) + 1; border <= end; border++)
        {
            var at = since + (elapsed * (border - start) / (end - start));
            if (_leaves && !sample.OnPitRoad)
            {
                _leaves = false;
                (_first, _next, _began) = (border % Cells, (border % Cells) + 1, at);
                _running[_first] = 0;
            }
            // if (border % Cells == 0) CrossLine(at);  // 261226-160929 CLA
            else if (border % Cells == 0) CrossLine(at);  // 261226-160929 CLA
            else if (_next > 0 && border % Cells == _next) _running[_next++] = (float)(at - _began);
        }
    }

    private void CrossLine(double at)
    {
        if (_next == Cells)
        {
            _running[Cells] = (float)(at - _began);
            if (_first > 0)
            {
                _out.Take(_running, _running[Cells]);
                _outFirst = _first;
            }
            // (_running, _done, _doneAt) = (_done, _running, at);  // 261226-160929 CLA
            else (_running, _done, _doneAt) = (_done, _running, at);  // 261226-160929 CLA
        }
        // (_running[0], _next, _began) = (0, 1, at);  // 261226-160929 CLA
        (_running[0], _first, _next, _began) = (0, 0, 1, at);  // 261226-160929 CLA
    }

    /// <summary>The lap book says some seconds after the line whether the lap counts.</summary>
    private void Settle(int me)
    {
        const double longest = 12;
        if (Race.Laps[me].All is not [.., var lap] || Math.Abs(lap.EndedAt - _doneAt) > 0.5)
        {
            if (Frame.SessionTime - _doneAt > longest) _doneAt = double.NaN;
            return;
        }
        _doneAt = double.NaN;
        if ((lap.Marks & LapRecord.Explained & ~OnlySpoiled) != 0 || !(MathF.Abs(lap.Time - _done[Cells]) < 0.5f)) return;
        if ((lap.Marks & OnlySpoiled) != 0)
        {
            if (!(lap.Time >= _spoiled.LapTime)) _spoiled.Take(_done, lap.Time);
            return;
        }
        _last.Take(_done, lap.Time);
        if (!(lap.Time >= _best.LapTime)) _best.Take(_done, lap.Time);
        if (lap.Time >= _allTime.LapTime) return;
        _allTime.Take(_done, lap.Time);
        _newAllTime = true;
    }

    private float SecondsAt(DeltaAgainst reference, float place)
    {
        if (reference == DeltaAgainst.Target) return Race.Target.Lap?.SecondsAt(place) ?? float.NaN;
        if (reference == DeltaAgainst.Optimum) return Race.Target.Optimum?.SecondsAt(place) ?? float.NaN;
        if (reference == DeltaAgainst.ClassBest)
        {
            var cells = Race.Curves.BestLapCells(Info.Driver(Race.Me)?.ClassId ?? -1);
            if (cells.IsEmpty) return float.NaN;
            var (whole, seconds) = ((int)(place * cells.Length), 0f);
            for (var i = 0; i < whole && i < cells.Length; i++) seconds += cells[i];
            return whole >= cells.Length ? seconds : seconds + (cells[whole] * ((place * cells.Length) - whole));
        }
        // var trace = IsSpoiled(reference) ? _spoiled : reference switch { DeltaAgainst.SessionBest => _best, DeltaAgainst.AllTimeBest => _allTime, _ => _last };  // 261226-160929 CLA
        // removed  261226-160929 CLA
        // if (float.IsNaN(trace.LapTime)) return float.NaN;  // 261226-160929 CLA
        // removed  261226-160929 CLA
        var (trace, first) = Chosen(reference);
        var cell = Math.Min((int)(place * Cells), Cells - 1);
        if (float.IsNaN(trace.LapTime) || cell < first || _next <= first) return float.NaN;
        // One that begins at the end of the pits is counted from the moment at which he has come by there on this lap.
        // return trace.Seconds[cell] + ((trace.Seconds[cell + 1] - trace.Seconds[cell]) * ((place * Cells) - cell));  // 261226-160929 CLA
        return _running[first] + trace.Seconds[cell] + ((trace.Seconds[cell + 1] - trace.Seconds[cell]) * ((place * Cells) - cell));  // 261226-160929 CLA
    }

    private sealed class Trace
    {
        public readonly float[] Seconds = new float[Cells + 1];
        public float LapTime = float.NaN;

        public void Take(float[] seconds, float lapTime)
        {
            seconds.CopyTo(Seconds, 0);
            LapTime = lapTime;
        }
    }

    // ---- the last race ----

    private bool IsSameLength(RaceLine other) => MathF.Abs((other.Length / _length) - 1) <= SameKind;

    private void TakeLaps(int me)
    {
        var laps = Race.Laps[me].All;
        if (laps.Length == _lapsSeen || !Race.Session.IsRace) return;
        _length = Race.Session.TimeLimit > 0 ? (float)(Race.Session.TimeLimit / 60) : Frame.LapLimit > 0 ? -Frame.LapLimit : float.NaN;
        foreach (ref readonly var lap in laps[Math.Min(_lapsSeen, laps.Length)..])
        {
            if (lap.Number is < 1 or > MostLaps) continue;
            while (_seconds.Count < lap.Number - 1) AddLap(float.NaN, float.NaN, '\0');
            if (_seconds.Count == lap.Number - 1) AddLap((float)(lap.EndedAt - Race.Session.GreenAt), lap.FuelLeft, lap.Tyre);
        }
        _lapsSeen = laps.Length;
        Compare();
    }

    private void AddLap(float seconds, float fuel, char tyre)
    {
        _seconds.Add(MathF.Round(seconds, 2));
        _fuel.Add(MathF.Round(fuel, 1));
        _tyres.Add(tyre);
    }

    /// <summary>The newest race of the same length that had about as many laps on wet tyres up to this lap.</summary>
    private void Compare()
    {
        (AgainstLastRace, LastRaceAt) = (Reading.Unknown, null);
        var laps = _seconds.Count;
        for (var i = _races.Length - 1; i >= 0 && laps > 0; i--)
        {
            var other = _races[i];
            if (!IsSameLength(other) || other.Seconds.Length < laps || other.Tyres.Length < laps) continue;
            if (MathF.Abs(WetShare(other.Tyres.AsSpan(0, laps)) - WetShare(CollectionsMarshal.AsSpan(_tyres))) > SameKind) continue;
            (AgainstLastRace, LastRaceAt) = (Reading.Measured(other.Seconds[laps - 1] - _seconds[laps - 1]), other.At);
            return;
        }
    }

    private static float WetShare(ReadOnlySpan<char> tyres) => tyres.Count('W') / (float)tyres.Length;
}
