namespace Wsr.Core.Race;

/// <summary>
/// Is the car hurt? No game tells how much a contact costs, but the stopwatch does: at the end of long straights a sound car
/// always reaches nearly the same speed and runs straight with the same steering. Only runs with a free road count.
/// </summary>
internal sealed class DrivingHealth
{
    public const int Places = 3;
    private const int Before = 8, Fewest = 3;
    /// <summary>m/s of wind along the car and litres of fuel on board that still compare, and the loss in m/s below which nothing is claimed.</summary>
    private const float SameWind = 1, SameFuel = 15, NoLoss = 0.56f;
    private readonly record struct Run(float Speed, float Steering, float HeadWind, float Fuel);
    private readonly List<Run>[] _sound = [[], [], []], _since = [[], [], []];
    private int _contact;
    private readonly HashSet<int> _laps = [];

    public CarCheck Check { get; private set; } = CarCheck.Unknown;

    public void Reset()
    {
        _contact = -1;
        Clear(_sound);
        Clear(_since);
        Check = CarCheck.Unknown;
    }

    private void Clear(List<Run>[] runs)
    {
        foreach (var place in runs) place.Clear();
        _laps.Clear();
    }

    /// <summary>The car has touched something.</summary>
    public void Contact(int lap)
    {
        // Whoever was sound since the last contact is the new measure. Else the one before still counts, or the first damage would be forgotten.
        if (Check is { SinceLap: >= 0, Trust: Trust.Measured, TopSpeedLoss: < NoLoss })
            for (var place = 0; place < Places; place++) _sound[place].AddRange(_since[place]);
        Clear(_since);
        _contact = lap;
        Check = CarCheck.Unknown with { SinceLap = lap };
    }

    /// <summary>The crew may have repaired it: what was measured since the contact no longer holds.</summary>
    public void Stopped()
    {
        if (_contact < 0) return;
        Clear(_since);
        Check = CarCheck.Unknown with { SinceLap = _contact };
    }

    /// <param name="headWind">For every place the wind against the car in m/s, NaN when unknown.</param>
    /// <param name="fuel">Litres on board. A full tank costs more speed than many a contact.</param>
    /// <param name="topSpeedCosts">Seconds per lap for one m/s.</param>
    public void Take(int lap, StraightRun[] runs, float[] headWind, float fuel, float topSpeedCosts)
    {
        for (var place = 0; place < runs.Length; place++)
        {
            if (!runs[place].IsFree || lap == _contact) continue;
            (_contact < 0 ? _sound : _since)[place].Add(new Run(runs[place].Speed, runs[place].Steering, headWind[place], fuel));
            if (_contact >= 0) _laps.Add(lap);
        }
        if (_contact >= 0) Compare(topSpeedCosts);
    }

    private void Compare(float topSpeedCosts)
    {
        var (loss, pull) = (new List<float>(), new List<float>());
        for (var place = 0; place < Places; place++)
        {
            var since = _since[place];
            if (since.Count < Fewest) continue;
            var (wind, fuel) = (Middle(since, run => run.HeadWind), Middle(since, run => run.Fuel));
            var sound = _sound[place].FindAll(run => !(MathF.Abs(run.HeadWind - wind) > SameWind) && !(MathF.Abs(run.Fuel - fuel) > SameFuel));
            if (sound.Count < Fewest) continue;
            sound = sound.GetRange(Math.Max(0, sound.Count - Before), Math.Min(Before, sound.Count));
            loss.Add(Middle(sound, run => run.Speed) - Middle(since, run => run.Speed));
            pull.Add(Middle(since, run => run.Steering) - Middle(sound, run => run.Steering));
        }
        var lost = TrackLap.MiddleOf([.. loss]);
        Check = new CarCheck(_contact, _laps.Count, lost, TrackLap.MiddleOf([.. pull]), lost < NoLoss ? 0 : lost * topSpeedCosts, loss.Count > 0 ? Trust.Measured : Trust.Unknown);
    }

    private static float Middle(List<Run> runs, Func<Run, float> part) => TrackLap.MiddleOf([.. runs.Select(part)]);
}
