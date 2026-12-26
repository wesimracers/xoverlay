using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// Cuts the rows of a file into laps. What it notes about a lap follows the rules of <see cref="LapBook"/>, so that old laps and
/// laps driven live can be compared. Time comes from the number of the row: the clock in the file can stand still or jump.
/// </summary>
internal sealed class LapCutter(IbtFile file, int stint)
{
    public static readonly string[] Channels =
    [
        "LapDistPct", "Lap", "LapLastLapTime", "LapBestLapTime", "SessionTime", "OnPitRoad", "PlayerCarInPitStall", "PlayerTrackSurface", "SessionFlags", "PlayerCarMyIncidentCount", "FuelLevel", "PlayerTireCompound", "LFodometer",
        "TrackWetness", "TrackTempCrew", "Speed", "Throttle", "Brake", "SteeringWheelAngle", "LatAccel", "Gear", "Lon", "Lat", "YawRate", "LFrideHeight", "RFrideHeight", "LRrideHeight", "RRrideHeight", "CFSRrideHeight",
    ];

    private const int Place = 0, LapNumber = 1, LastTime = 2, BestTime = 3, Clock = 4, PitRoad = 5, Stall = 6, Surface = 7, Flags = 8, Points = 9, Fuel = 10, Tyre = 11, Odometer = 12, Wetness = 13, TrackTemp = 14,
        Speed = 15, Throttle = 16, Brake = 17, Steering = 18, LatAccel = 19, Gear = 20, East = 21, North = 22, YawRate = 23, FirstHeight = 24;

    /// <summary>In laps. A car that moves further from one row to the next was towed or reset; a piece shorter than the other is not worth a line.</summary>
    private const double LongestStep = 0.02, ShortestPiece = 0.1;
    /// <summary>In seconds.</summary>
    private const double ShortestLap = 10, WaitForTime = 5, OffTrack = 1.5;
    private const double Driving = 10, Refill = 0.2;
    /// <summary>The earth of GPS, which is that of iRacing too: radius at the equator in metres, and how much it is flattened. As a ball it would make a track up to 0.5% too long.</summary>
    private const double Equator = 6_378_137, Flattened = 0.00669438;
    /// <summary>Yellow for the whole track, or red.</summary>
    private const uint Neutralised = 0xC010;

    private readonly double _length = file.Info.Track.LengthMetres;
    private readonly bool _isRace = file.Info.Session(file.Session)?.Kind == SessionKind.Race, _hasSplitter = file.Has("CFSRrideHeight");
    private readonly IReadOnlyList<char> _marks = file.Info.PlayerCar.TyreMarks is { Count: > 0 } marks ? marks : RowReader.UsualTyres;
    private readonly double[] _before = NoValues(), _between = NoValues();
    /// <summary>Every row of the running lap, from the last one before the line. Of the finished laps the quickest are kept until it is known whether they count.</summary>
    private readonly List<TraceSample> _rows = [];
    private readonly List<(int Number, TraceSample[] Rows)> _quickest = [];
    private Lap? _lap;
    private long _row;
    private double _shownTime, _lineAt = double.NegativeInfinity;
    /// <summary>Where the map begins, in degrees, and how many metres one degree is there.</summary>
    private (double East, double North, double MetresEast, double MetresNorth) _origin = (double.NaN, double.NaN, 0, 0);
    private int _number, _stint = stint, _stintLap, _tyreLaps;
    private bool _stopped, _nextIsNew, _fromPits;

    public List<RecordedLap> Laps { get; } = [];
    public List<RunLap> RunLaps { get; } = [];
    /// <summary>The fastest clean lap on a dry road with everything the file has of it. Null until <see cref="Finish"/>, and when there is none.</summary>
    public TargetLap? Best { get; private set; }

    private static double[] NoValues()
    {
        var values = new double[Channels.Length];
        Array.Fill(values, double.NaN);
        return values;
    }

    /// <summary>What is collected while a lap is driven.</summary>
    private sealed class Lap(double begin, bool fromLine, double fuel, double wetness)
    {
        public readonly double Begin = begin, Fuel = fuel, Wetness = wetness;
        public readonly bool FromLine = fromLine;
        public readonly HeightMeter Heights = new();
        public readonly List<TracePoint> Trace = [];
        public double Way, FuelAdded;
        public int OffRows;
        public LapMarks Marks;
    }

    public void Take(long row, ReadOnlySpan<double> now)
    {
        // A hair before the line it can say less than 0; -1 means that the car is not there.
        if (!(now[Place] is > -0.5 and <= 1)) return;
        var way = now[Place] - _before[Place];
        var crossed = way < -0.5;
        if (crossed) way++;
        else if (way > 0.5) way--;
        if (_lap is null || !(Math.Abs(way) <= LongestStep))
        {
            Close(_row, atLine: false);
            (_lap, way) = (new Lap(row, fromLine: false, now[Fuel], now[Wetness]), 0);
        }
        else if (crossed)
        {
            var line = row - (now[Place] / way);
            var count = Laps.Count;
            _rows.Add(SampleOf(row, now));
            Close(line, atLine: true);
            if (Laps.Count > count && Laps[^1].Complete) KeepQuickest();
            _rows.Clear();
            _rows.Add(SampleOf(_row, _before));
            if (_nextIsNew) BeginStint();
            (_stopped, _nextIsNew, _lineAt, _shownTime) = (false, false, row, now[LastTime]);
            // The first lap after a neutralisation begins behind the safety car.
            var isRestart = (_lap.Marks & LapMarks.Neutralised) != 0 && ((uint)now[Flags] & Neutralised) == 0;
            _lap = new Lap(line, fromLine: true, now[Fuel], now[Wetness]) { Marks = isRestart ? LapMarks.First : LapMarks.None };
        }
        if (now[LapNumber] > 0) _number = (int)now[LapNumber];
        TakeOfficialTime(row, now[LastTime], now[BestTime]);
        Note(_lap, now, way);
        if (_lap.FromLine && way > 0) Trace(_lap, row, now, way);
        // A quarter of an hour: whoever takes longer stands somewhere, and that is no lap to drive against.
        const int longest = 60_000;
        if (_lap.FromLine && _rows.Count < longest) _rows.Add(SampleOf(row, now));
        now.CopyTo(_before);
        _row = row;
    }

    public void Finish()
    {
        Close(_row, atLine: false);
        var (driven, best) = (new CarLaps(), float.NaN);
        for (var i = 0; i < RunLaps.Count; i++)
        {
            var lap = RunLaps[i].Lap;
            if (driven.IsSlow(lap, best)) RunLaps[i] = RunLaps[i] with { Lap = lap with { Marks = lap.Marks | LapMarks.Slow } };
            driven.Add(lap);
            if ((lap.Marks & LapMarks.Invalid) == 0) best = float.MinNumber(best, lap.Time);
        }
        foreach (var (number, rows) in _quickest.OrderBy(quick => RunLaps[quick.Number].Lap.Time))
            if (RunLaps[number].Lap is { IsClean: true } lap && !TrackModel.Wet(lap.Wetness, lap.Tyre)) Best ??= TargetLap.From(rows, (float)_length, lap.Time, GameUpdate.DayOf(file.Info.GameBuild), out _);
    }

    private TraceSample SampleOf(long row, ReadOnlySpan<double> values) => new()
    {
        Time = row / (double)file.RowsPerSecond, Place = Math.Clamp((float)values[Place], 0, 0.9999999f), Speed = (float)values[Speed], Throttle = (float)values[Throttle], Brake = (float)values[Brake], Gear = (sbyte)Math.Round(values[Gear]),
        Yaw = (float)values[YawRate], Steering = (float)values[Steering],
    };

    private void KeepQuickest()
    {
        const int many = 3;
        _quickest.Add((RunLaps.Count - 1, [.. _rows]));
        if (_quickest.Count > many) _quickest.Remove(_quickest.MaxBy(quick => RunLaps[quick.Number].Lap is { IsClean: true } lap ? lap.Time : float.MaxValue));
    }

    private void BeginStint() => (_stint, _stintLap) = (_stint + 1, 0);

    private void Note(Lap lap, ReadOnlySpan<double> now, double way)
    {
        lap.Way += way;
        if (now[Fuel] > _before[Fuel]) lap.FuelAdded += now[Fuel] - _before[Fuel];
        if (now[Points] > _before[Points]) lap.Marks |= LapMarks.Incident;
        if (((uint)now[Flags] & Neutralised) != 0) lap.Marks |= LapMarks.Neutralised;
        lap.OffRows = now[Surface] == (int)TrackSpot.OffTrack ? lap.OffRows + 1 : 0;
        if (lap.OffRows > OffTrack * file.RowsPerSecond) lap.Marks |= LapMarks.OffTrack;
        var (inPits, secondHalf) = (now[PitRoad] > 0, now[Place] >= 0.5);
        if (inPits) lap.Marks |= secondHalf ? LapMarks.In : LapMarks.Out;
        // Where the drive begins the car stands in its box too: that is no stop.
        if (!_stopped && now[Stall] > 0 && now[Speed] < 1 && (Laps.Count > 0 || lap.Way >= ShortestPiece))
        {
            // Behind the line the crew works for the lap that has just begun, before it for the next one.
            _stopped = true;
            if (secondHalf) _nextIsNew = true;
            else BeginStint();
        }
        if (!inPits && now[Speed] > Driving && !(now[Surface] < (int)TrackSpot.OnTrack)) lap.Heights.Take(now.Slice(FirstHeight, HeightMeter.Sensors));
    }

    /// <summary>One point every ten metres, worked out between the two rows around it.</summary>
    private void Trace(Lap lap, long row, ReadOnlySpan<double> now, double way)
    {
        for (double place; (place = lap.Trace.Count * RunLap.Step / _length) <= now[Place];)
        {
            var share = 1 - ((now[Place] - place) / way);
            for (var i = 0; i < _between.Length; i++) _between[i] = _before[i] + (share * (now[i] - _before[i]));
            if (double.IsNaN(_origin.East)) _origin = OriginAt(_between[East], _between[North]);
            lap.Trace.Add(new TracePoint((float)((row - 1 + share - lap.Begin) / file.RowsPerSecond), (float)_between[Speed], (float)_between[Throttle], (float)_between[Brake], (float)_between[Steering],
                (float)_between[LatAccel], (sbyte)Math.Round(_between[Gear]), (float)((_between[East] - _origin.East) * _origin.MetresEast), (float)((_between[North] - _origin.North) * _origin.MetresNorth), (float)_between[YawRate]));
        }
    }

    private static (double, double, double, double) OriginAt(double east, double north)
    {
        var (sine, cosine) = Math.SinCos(double.DegreesToRadians(north));
        var bend = 1 - (Flattened * sine * sine);
        return (east, north, double.DegreesToRadians(Equator / Math.Sqrt(bend) * cosine), double.DegreesToRadians(Equator * (1 - Flattened) / Math.Pow(bend, 1.5)));
    }

    private void Close(double at, bool atLine)
    {
        if (_lap is not { } lap || lap.Way < ShortestPiece) return;
        var seconds = (at - lap.Begin) / file.RowsPerSecond;
        var complete = lap.FromLine && atLine && seconds > ShortestLap;
        var time = complete ? (float)seconds : float.NaN;
        // The first lap tells whether the tyres are new or how far they have gone already. From there on laps are counted.
        if (++_stintLap > 1) _tyreLaps += _tyreLaps > 0 ? 1 : 0;
        else (_tyreLaps, _fromPits) = (_before[Odometer] >= 0 && _length > 0 ? Math.Max(1, (int)Math.Round(_before[Odometer] / _length)) : -1, (lap.Marks & LapMarks.Out) != 0);
        Laps.Add(new RecordedLap(_stint, _number, time, (lap.Marks & LapMarks.Out) != 0, (lap.Marks & LapMarks.In) != 0, complete, lap.Heights.Ranges(), _hasSplitter ? lap.Heights.SplitterDips : -1));
        var marks = lap.Marks;
        if (!complete) marks |= LapMarks.Incomplete;
        if (_isRace && _number <= 1) marks |= LapMarks.First;
        if (lap.FuelAdded > Refill) marks |= LapMarks.Refuelled;
        if (lap.Wetness > 0 && _before[Wetness] > 0 && lap.Wetness != _before[Wetness]) marks |= LapMarks.TrackChanged;
        if (_stintLap == 2 && _tyreLaps == 2 && _fromPits) marks |= LapMarks.FreshTyres;
        var tyre = _before[Tyre] >= 0 && _before[Tyre] < _marks.Count ? _marks[(int)_before[Tyre]] : TyreMark.Unknown;
        var record = new LapRecord(_number, time, marks, _before[Clock] + ((at - _row) / file.RowsPerSecond), tyre, _before[Wetness] > 0 ? (byte)_before[Wetness] : (byte)0, (short)_stintLap, (short)_tyreLaps,
            (float)(lap.Fuel - _before[Fuel] + lap.FuelAdded), (float)_before[Fuel], float.NaN, (float)_before[TrackTemp], 0);
        RunLaps.Add(new RunLap(record, complete ? lap.Trace : []));
    }

    /// <summary>
    /// The game publishes the time of a lap one or two seconds after the line. Ours is right to a thousandth, its own is the one
    /// everybody knows. For a lap that does not count it shows no time, or one that it does not take for the best.
    /// </summary>
    private void TakeOfficialTime(long row, double shown, double best)
    {
        var late = row - _lineAt - (WaitForTime * file.RowsPerSecond);
        if (late > 0 || (late < 0 && shown == _shownTime) || Laps is not [.., { Complete: true } lap]) return;
        var record = RunLaps[^1].Lap;
        if (shown != _shownTime && Math.Abs(shown - lap.Time) < 0.5) record = record with { Time = (float)shown };
        if (late == 0 && (shown <= 0 || shown < best - 0.001)) record = record with { Marks = record.Marks | LapMarks.Invalid };
        _shownTime = shown;
        Laps[^1] = lap with { Time = record.Time };
        RunLaps[^1] = RunLaps[^1] with { Lap = record };
    }
}

/// <summary>Ride heights of one lap. A height counts when two rows in a row reach it: a single spike on a kerb says nothing about the car.</summary>
internal sealed class HeightMeter
{
    public const int Sensors = 5;
    private const int Splitter = Sensors - 1;
    /// <summary>Metres the splitter must rise before the next touch counts as another one.</summary>
    private const double OffTheGround = 0.001;
    private readonly (double Low, double High, double Sum, double Before)[] _sensors = new (double, double, double, double)[Sensors];
    private int _rows;
    private bool _isDown;

    public HeightMeter() => Array.Fill(_sensors, (double.PositiveInfinity, double.NegativeInfinity, 0, double.NaN));

    public int SplitterDips { get; private set; }

    public void Take(ReadOnlySpan<double> heights)
    {
        _rows++;
        for (var i = 0; i < Sensors; i++)
        {
            ref var sensor = ref _sensors[i];
            if (!double.IsNaN(sensor.Before))
            {
                sensor.Low = Math.Min(sensor.Low, Math.Max(sensor.Before, heights[i]));
                sensor.High = Math.Max(sensor.High, Math.Min(sensor.Before, heights[i]));
            }
            sensor.Sum += heights[i];
            sensor.Before = heights[i];
        }
        if (heights[Splitter] < 0 && !_isDown) (_isDown, SplitterDips) = (true, SplitterDips + 1);
        else if (heights[Splitter] > OffTheGround) _isDown = false;
    }

    public HeightRange[] Ranges() =>
        [.. _sensors.Select(sensor => sensor.Low <= sensor.High ? new HeightRange((float)sensor.Low, (float)sensor.High, (float)(sensor.Sum / _rows)) : new HeightRange(float.NaN, float.NaN, float.NaN))];
}
