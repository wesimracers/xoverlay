using System.Text;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Games.Lmu;

/// <summary>A lap of a drive. The first begins in the garage and the last ends there, so those two are not whole.</summary>
/// <param name="First">Its first tick.</param>
/// <param name="End">The tick after its last one.</param>
/// <param name="Time">The game's own time. NaN when it gave none: the lap was not whole or does not count.</param>
internal sealed record DriveLap(int Number, long First, long End, double From, double To, bool IsWhole, float Time)
{
    /// <summary>The car left the pit lane during this lap, or began it there; it drove into the pit lane.</summary>
    public bool Out { get; set; }
    public bool In { get; set; }
    /// <summary>From 1. A stop begins a new one.</summary>
    public int Stint { get; set; } = 1;
    public int StintLap { get; set; } = 1;
}

/// <summary>Cuts a recording into laps as the game counted them, and measures each.</summary>
internal sealed class DriveLaps
{
    private const double Standing = 0.5, Driving = 10, ShortestLap = 10;
    /// <summary>Driving on the grass for this long is no kerb any more.</summary>
    private const double OffTrackSeconds = 1.5;
    /// <summary>One wheel shows 0.9 m now and then: no car stands that high.</summary>
    private const double HighestRide = 0.5;
    private readonly DriveFile _drive;
    private readonly CancellationToken _stop;
    private readonly Signal? _distance, _pits, _speed;
    private readonly double _toSpeed;
    /// <summary>A tenth of a second in ticks: often enough for everything but heights.</summary>
    private readonly long _tenth;

    public DriveLaps(DriveFile drive, CancellationToken stop)
    {
        (_drive, _stop) = (drive, stop);
        (_distance, _pits, _speed) = (drive.Find("Lap Dist"), drive.Find("In Pits"), drive.Find("Ground Speed"));
        _toSpeed = drive.UnitOf("Ground Speed") == "m/s" ? 1 : 1 / 3.6;
        _tenth = Math.Max(1, (long)(drive.TicksPerSecond / 10));
        All = Cut();
        Length = LengthOfLap();
        MarkPits();
    }

    public List<DriveLap> All { get; }

    /// <summary>Metres, NaN when the line was never crossed.</summary>
    public double Length { get; }

    /// <summary>The fastest clean lap on a dry road with everything the file has of it. Null until <see cref="Driven"/>, and when there is none.</summary>
    public TargetLap? Best { get; private set; }

    private double SpeedAt(long tick) => _speed is null ? double.NaN : _speed[tick] * _toSpeed;

    private List<DriveLap> Cut()
    {
        var counts = _drive.Changes("Lap");
        var times = _drive.Changes("Lap Time");
        var laps = new List<DriveLap>(counts.Count);
        for (var i = 0; i < counts.Count; i++)
        {
            var (from, count) = counts[i];
            var isLast = i + 1 == counts.Count;
            var to = isLast ? _drive.Time(_drive.Ticks - 1) : counts[i + 1].At;
            if (to - from < ShortestLap) continue;
            // The number stands for the laps done. It goes back when somebody begins the session anew.
            var isWhole = i > 0 && !isLast && counts[i - 1].Value == count - 1 && counts[i + 1].Value == count + 1;
            // A lap that does not count has the time 0. When the one before had 0 too, there is no entry, because nothing changed.
            var time = times.FirstOrDefault(time => Math.Abs(time.At - to) < 0.5).Value;
            laps.Add(new DriveLap((int)count + 1, _drive.TickAt(from), isLast ? _drive.Ticks : _drive.TickAt(to), from, to, isWhole, isWhole && time > 0 ? (float)time : float.NaN));
        }
        return laps;
    }

    /// <summary>The distance starts again at the line. What is missing there between two values was driven at the speed of that moment.</summary>
    private double LengthOfLap()
    {
        if (_distance is null || _speed is null) return double.NaN;
        var lengths = new List<double>();
        foreach (var lap in All)
            if (Restart(lap.End) is >= 0 and var tick) lengths.Add(_distance[tick] + (SpeedAt(tick) * (_drive.Time(tick + _tenth) - _drive.Time(tick))) - _distance[tick + _tenth]);
        lengths.Sort();
        return lengths.Count > 0 ? lengths[lengths.Count / 2] : double.NaN;
    }

    /// <summary>The last tick before the distance starts again near this one, -1 when it does not. The counter goes up a little earlier or later.</summary>
    private long Restart(long near)
    {
        for (var tick = Math.Max(0, (near / _tenth * _tenth) - (5 * _tenth)); tick <= near + (5 * _tenth) && tick + _tenth < _drive.Ticks; tick += _tenth)
            if (_distance![tick] - _distance[tick + _tenth] > 500) return tick;
        return -1;
    }

    private bool InPits(long tick) => _pits is not null && _pits[tick] > 0;

    private void MarkPits()
    {
        var doors = _drive.Changes("In Pits");
        // A drive begins in the garage: standing there is no stop.
        var (stands, stint, stintLap) = (true, 1, 0);
        foreach (var lap in All)
        {
            var passed = doors.Where(door => door.At > lap.From && door.At <= lap.To).ToArray();
            lap.In = Array.Exists(passed, door => door.Value > 0);
            lap.Out = Array.Exists(passed, door => door.Value == 0) || (!lap.In && InPits(lap.First));
            var nextIsNew = false;
            for (var tick = lap.First; tick < lap.End; tick += _tenth)
            {
                if (!InPits(tick)) stands = false;
                else if (!stands && SpeedAt(tick) < Standing)
                {
                    stands = true;
                    // The crew works for the lap that has just begun, or for the next one.
                    if (_distance?[tick] < Length / 2) (stint, stintLap) = (stint + 1, 0);
                    else nextIsNew = true;
                }
            }
            (lap.Stint, lap.StintLap) = (stint, ++stintLap);
            if (nextIsNew) (stint, stintLap) = (stint + 1, 0);
        }
    }

    /// <summary>What the setup engineer asks for.</summary>
    /// <param name="stints">Stints of the files before this one.</param>
    public IEnumerable<RecordedLap> Recorded(int stints)
    {
        var (heights, discs) = (_drive.FindWheels("RideHeights"), _drive.FindWheels("Brake Thickness"));
        foreach (var lap in All)
        {
            // Centimetres, although the file says percent.
            var thickness = Array.ConvertAll(discs, disc => disc[lap.End - 1] is > 0.5 and < 10 and var centimetres ? (float)(centimetres / 100) : float.NaN);
            yield return new RecordedLap(stints + lap.Stint, lap.Number, lap.Time, lap.Out, lap.In, lap.IsWhole, HeightsOf(lap, heights), -1) { BrakeDiscs = thickness };
        }
    }

    /// <summary>On the track and at speed. A height counts when two values in a row reach it: single spikes on kerbs say nothing about the car.</summary>
    private HeightRange[] HeightsOf(DriveLap lap, Signal[] wheels)
    {
        var ranges = new HeightRange[PlayerSample.Wheels + 1];
        Array.Fill(ranges, new HeightRange(float.NaN, float.NaN, float.NaN));
        for (var i = 0; i < wheels.Length; i++)
        {
            var (low, high, sum, count, before) = (double.MaxValue, double.MinValue, 0.0, 0, double.NaN);
            for (var from = lap.First; from < lap.End; from += _tenth)
            {
                _stop.ThrowIfCancellationRequested();
                if (InPits(from) || !(SpeedAt(from) > Driving))
                {
                    before = double.NaN;
                    continue;
                }
                for (var tick = from; tick < Math.Min(from + _tenth, lap.End); tick++)
                {
                    var height = wheels[i][tick];
                    if (!(height < HighestRide)) continue;
                    if (!double.IsNaN(before)) (low, high) = (Math.Min(low, Math.Max(before, height)), Math.Max(high, Math.Min(before, height)));
                    (sum, count, before) = (sum + height, count + 1, height);
                }
            }
            if (low <= high) ranges[i] = new HeightRange((float)low, (float)high, (float)(sum / count));
        }
        return ranges;
    }

    /// <summary>What there is to learn: every lap as if it had been watched live, whole ones with the car every ten metres.</summary>
    /// <param name="wheelRange">Of the steering wheel, in radians from end to end.</param>
    /// <param name="setup">Names the tyres the drive began on.</param>
    public List<RunLap> Driven(double wheelRange, SetupSheet? setup)
    {
        var laps = new List<RunLap>(All.Count);
        var (compounds, tread, ground) = (_drive.FindWheels("TyresCompound"), _drive.FindWheels("Tyres Wear"), _drive.FindWheels("SurfaceTypes"));
        var (fuel, energy, wet, temperature) = (_drive.Find("Fuel Level"), _drive.Find("Virtual Energy"), _drive.Find("Minimum Path Wetness"), _drive.Find("Track Temperature"));
        var trace = new DriveTrace(_drive, _distance, _speed, _toSpeed, Length, wheelRange, _tenth);
        const double almostNew = 99.5;
        var before = TreadAt(tread, All.Count > 0 ? All[0].First : 0);
        var tyreLaps = before >= almostNew ? 0 : -1;
        foreach (var lap in All)
        {
            _stop.ThrowIfCancellationRequested();
            var last = lap.End - 1;
            var after = TreadAt(tread, last);
            var isChanged = after > before + 0.2;
            before = after;
            // Tyres that were fitted at the end of a lap are new for the next one.
            var thisLap = isChanged && lap.StintLap == 1 ? 1 : tyreLaps < 0 ? -1 : tyreLaps + 1;
            tyreLaps = isChanged && lap.StintLap > 1 ? 0 : thisLap;
            var (used, left, filled) = Use(fuel, lap, 200);
            var (energyUsed, _, energyFilled) = Use(energy, lap, 100);
            var (wetness, wetnessBefore) = (Wetness(wet, last), Wetness(wet, lap.First));
            var marks = (lap.In ? LapMarks.In : 0) | (lap.Out ? LapMarks.Out : 0) | (_drive.Kind == SessionKind.Race && lap.Number == 1 ? LapMarks.First : 0)
                | (!lap.IsWhole ? LapMarks.Incomplete : float.IsNaN(lap.Time) ? LapMarks.Invalid : 0) | (filled || energyFilled ? LapMarks.Refuelled : 0)
                | (wetness != wetnessBefore ? LapMarks.TrackChanged : 0) | (lap.StintLap == 2 && thisLap == 2 ? LapMarks.FreshTyres : 0) | (WasOffTrack(ground, lap) ? LapMarks.OffTrack : 0);
            var time = !lap.IsWhole || lap.Time > 0 ? lap.Time : (float)(lap.To - lap.From);
            var mark = compounds.Length == 0 ? TyreMark.Unknown : EngineReader.MostOf([.. compounds.Select((wheel, i) => MarkOf(wheel, i, last, setup))]);
            var road = temperature is null ? float.NaN : (float)temperature[last];
            var record = new LapRecord(lap.Number, time, marks, lap.To, mark, wetness, (short)lap.StintLap, (short)thisLap, used, left, energyUsed, road, TrafficCost: 0);
            laps.Add(new RunLap(record, lap.IsWhole ? trace.Of(lap) : []));
        }
        laps = MarkSlow(laps);
        var quickest = laps.Zip(All).Where(pair => pair.First.Lap is { IsClean: true, Time: > 0 } lap && !TrackModel.Wet(lap.Wetness, lap.Tyre)).OrderBy(pair => pair.First.Lap.Time);
        Best = quickest.Select(pair => trace.Whole(pair.Second)).FirstOrDefault(whole => whole is not null);
        return laps;
    }

    /// <summary>
    /// The file only says the place of a tyre in the list of this car on this track: 0 is medium here and soft there. The setup
    /// names the one the drive began on; what is fitted later stays unknown.
    /// </summary>
    private static char MarkOf(Signal tyre, int wheel, long tick, SetupSheet? setup) =>
        tyre[tick] == tyre[0] && setup?.Values.GetValueOrDefault($"{SvmFile.Wheels[wheel]}/Compound") is { } name ? EngineReader.MarkOf(Encoding.UTF8.GetBytes(name)) : TyreMark.Unknown;

    /// <summary>The same measure as for laps watched live.</summary>
    private static List<RunLap> MarkSlow(List<RunLap> laps)
    {
        var times = laps.Where(lap => lap.Lap.IsClean).Select(lap => lap.Lap.Time).Order().ToArray();
        var limit = times.Length == 0 ? float.NaN : times.Length < 3 ? times[0] * 1.25f : times[times.Length / 2] * 1.07f;
        return laps.ConvertAll(lap => lap.Lap.Time > limit ? lap with { Lap = lap.Lap with { Marks = lap.Lap.Marks | LapMarks.Slow } } : lap);
    }

    /// <summary>Tread left on the most worn tyre in percent, NaN when unknown.</summary>
    private static double TreadAt(Signal[] tread, long tick) => tread.Length == 0 ? double.NaN : tread.Min(wheel => wheel[tick]);

    /// <summary>Steps of 0, 5, 12.5, 40, 60 and 100 percent, written as percent or as a share.</summary>
    private static byte Wetness(Signal? wet, long tick) => wet is null ? (byte)0 : EngineReader.WetnessOf((float)(wet[tick] > 1 ? wet[tick] / 100 : wet[tick]));

    /// <summary>What a lap used of the fuel or the virtual energy. In a car without energy the file holds nonsense.</summary>
    private (float Used, float Left, bool Filled) Use(Signal? level, DriveLap lap, double most)
    {
        if (level is null || level[lap.First] is not (> 0 and var start) || start > most) return (float.NaN, float.NaN, false);
        var (now, added, second) = (start, 0.0, _tenth * 10);
        for (var tick = lap.First + second; tick < lap.End + second; tick += second)
        {
            var next = level[Math.Min(tick, lap.End - 1)];
            // It drops to 0 for a moment now and then.
            if (next is not > 0 || next > most) continue;
            if (next > now + 0.05) added += next - now;
            now = next;
        }
        return ((float)(start + added - now), (float)now, added > 0.5);
    }

    private bool WasOffTrack(Signal[] ground, DriveLap lap)
    {
        var since = double.NaN;
        for (var tick = lap.First; ground.Length > 0 && tick < lap.End; tick += _tenth)
        {
            if (ground.Count(wheel => wheel[tick] is >= 2 and <= 4) < 3) since = double.NaN;
            else if (double.IsNaN(since)) since = _drive.Time(tick);
            else if (_drive.Time(tick) - since >= OffTrackSeconds) return true;
        }
        return false;
    }
}
