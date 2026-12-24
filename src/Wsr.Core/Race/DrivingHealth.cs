using System.Runtime.InteropServices;

namespace Wsr.Core.Race;

/// <summary>
/// Is the car hurt? No game tells how much a contact costs, but the stopwatch does: at the end of long straights a sound car
/// always reaches nearly the same speed and runs straight with the same steering. Only runs with a free road count, and
/// each is held against sound ones in the same conditions.
/// </summary>
internal sealed class DrivingHealth
{
    public const int Places = 3;
    /// <summary>Runs that are looked at on both sides of the contact, the nearest to it: over hours the weather changes more than a dent does. And how many sound ones are kept.</summary>
    private const int Most = 8, Fewest = 3, Kept = 60;
    /// <summary>m/s of wind along the car that still compare; and what counts as nothing: m/s, and degrees of the steering wheel.</summary>
    private const float SameWind = 1, NoLoss = 0.56f, NoPull = 1;
    /// <summary>Laps on which the speed at the end of a straight tells about more than the car.</summary>
    private const LapMarks Disturbed = LapMarks.First | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incident | LapMarks.OffTrack;
    private readonly List<Run>[] _sound = [[], [], []], _since = [[], [], []];
    private int _contact;
    private int? _power;

    private readonly record struct Run(float Speed, float Steering, float HeadWind, int Power, DrivingConditions On)
    {
        public bool IsLike(in Run other) => Power == other.Power && On.AreLike(other.On) && !(MathF.Abs(HeadWind - other.HeadWind) > SameWind);
    }

    public CarCheck Check { get; private set; } = CarCheck.Unknown;

    private bool IsSound => Check is { Trust: Trust.Measured, TopSpeedLoss: < NoLoss } && !(MathF.Abs(Check.Pull) >= NoPull);

    public void Reset()
    {
        (_contact, _power) = (-1, null);
        Move();
    }

    /// <summary>Other straights are watched from now on: nothing measured on the old ones compares with them.</summary>
    public void Move()
    {
        foreach (var place in _sound) place.Clear();
        Begin(_contact);
    }

    private void Begin(int contact)
    {
        _contact = contact;
        foreach (var place in _since) place.Clear();
        Check = CarCheck.Unknown with { SinceLap = contact };
    }

    /// <summary>The car has touched something.</summary>
    public void Contact(int lap)
    {
        // Whoever was sound until now is the new measure. Else the one before still counts, or the first damage would be forgotten.
        if (IsSound)
            for (var place = 0; place < Places; place++) _sound[place] = [.. _sound[place].Concat(_since[place]).TakeLast(Kept)];
        Begin(lap);
    }

    /// <summary>The crew may have repaired it: what was measured since the contact no longer holds.</summary>
    public void Stopped()
    {
        if (_contact >= 0 && !IsSound) Begin(_contact);
    }

    /// <param name="headWind">For every place the wind against the car in m/s, NaN when unknown.</param>
    /// <param name="power">Any number for the settings of engine and hybrid: with others the top speed is another one.</param>
    /// <param name="costs">For every place the seconds per lap that one m/s costs which is missing there.</param>
    public void Take(in LapRecord lap, StraightRun[] runs, float[] headWind, int power, float[] costs)
    {
        // The lap in which they were changed belongs to neither.
        var isMixed = _power is { } before && before != power;
        _power = power;
        if (isMixed || lap.Number == _contact || (lap.Marks & Disturbed) != 0) return;
        // The lap before the contact is sometimes looked at only after it.
        var side = _contact < 0 || lap.Number < _contact ? _sound : _since;
        for (var place = 0; place < runs.Length; place++)
        {
            if (!runs[place].IsFree) continue;
            if (_contact < 0 && side[place].Count == Kept) side[place].RemoveAt(0);
            side[place].Add(new Run(runs[place].Speed, runs[place].Steering, headWind[place], power, DrivingConditions.Of(lap)));
        }
        if (_contact >= 0) Compare(costs);
    }

    private void Compare(float[] costs)
    {
        // The longest straight comes first and tells most: on a shorter one the way out of the last corner still counts, and the driver with it.
        var (laps, lost, pull, cost) = (0, float.NaN, float.NaN, float.NaN);
        for (var place = 0; place < Places; place++)
        {
            var (slower, turned) = (new List<float>(), new List<float>());
            foreach (var run in _since[place])
            {
                if (slower.Count == Most) break;
                Run[] like = [.. _sound[place].Where(sound => sound.IsLike(run)).TakeLast(Most)];
                if (like.Length < Fewest) continue;
                slower.Add(TrackLap.MiddleOf([.. like.Select(sound => sound.Speed)]) - run.Speed);
                turned.Add(run.Steering - TrackLap.MiddleOf([.. like.Select(sound => sound.Steering)]));
            }
            laps = Math.Max(laps, slower.Count);
            if (slower.Count < Fewest) continue;
            if (float.IsNaN(lost)) (lost, cost) = (TrackLap.MiddleOf(CollectionsMarshal.AsSpan(slower)), costs[place]);
            if (float.IsNaN(pull) && !turned.Exists(float.IsNaN)) pull = TrackLap.MiddleOf(CollectionsMarshal.AsSpan(turned));
        }
        Check = new CarCheck(_contact, laps, lost, pull, lost < NoLoss ? 0 : lost * cost, float.IsNaN(lost) ? Trust.Unknown : Trust.Measured);
    }
}
