namespace Wsr.Core.Race;

/// <summary>
/// How the driver normally gets round here in this car: when he brakes next and where he has time to listen. Made from the
/// middle one of his last clean laps, for a dry and a wet track apart.
/// </summary>
internal sealed class TrackPace
{
    /// <summary>Speech ends so many seconds before the driver has to work again.</summary>
    private const float Guard = 1.5f;
    /// <summary>How strongly the air brakes a racing car: v squared times this, in 1/m. On real laps of three cars it was 4.6 to 6.</summary>
    private const float Drag = 5e-4f;
    private readonly float[] _at, _missing;
    private readonly float _metres, _wholeLoss;
    /// <summary>Seconds from the line, in driving order: braking until the slowest point, and calm stretches. The last of them may end behind the lap.</summary>
    private readonly List<(float From, float Until)> _braking = [], _calm = [];

    /// <param name="corners">As they are taken on this lap.</param>
    public TrackPace(TrackLap normal, IEnumerable<Corner> corners)
    {
        _metres = normal.Metres;
        _at = new float[normal.Steps + 1];
        for (var i = 0; i < normal.Steps; i++) _at[i + 1] = _at[i] + normal.Seconds[i];
        foreach (var corner in corners)
        {
            if (!corner.Slows) continue;
            var from = TimeAt(corner.BrakingStart);
            _braking.Add((from, from + ((TimeAt(corner.Apex) - from + Lap) % Lap)));
        }
        FindCalm(normal.Work);
        (_missing, _wholeLoss) = MoreDrag(normal);
    }

    /// <summary>Seconds.</summary>
    public float Lap => _at[^1];
    public IReadOnlyList<(float From, float Until)> Calm => _calm;
    /// <summary>
    /// Seconds per lap that every m/s costs which a hurt car misses at this place, NaN where the driver lifts. Within a tenth of
    /// a car model fitted to real laps of three cars.
    /// </summary>
    public float CostOfSpeed(float place) => _missing[StepAt(place)] is > 0 and var missing ? _wholeLoss / missing : float.NaN;

    /// <summary>
    /// What a little more drag does to this lap: speed missing at every step, and seconds missing at the end, both in the same
    /// unit of drag. The car leaves every corner as fast as before; along the straight it loses more and more, and as it gets
    /// slower engine and air take less from it.
    /// </summary>
    private static (float[] Missing, float Seconds) MoreDrag(TrackLap normal)
    {
        var (steps, fastest) = (normal.Steps, normal.Metres / normal.Seconds.Min());
        var (missing, energy, lost) = (new float[steps], 0f, 0f);
        // Twice round: the last straight goes on behind the line.
        for (var i = 0; i < 2 * steps; i++)
        {
            var step = i % steps;
            var speed = normal.SpeedAt(step);
            var regain = MathF.Exp(-Drag * normal.Metres * (MathF.Pow(fastest / speed, 3) + 2));
            energy = (normal.Work[step] & TrackLap.Lifting) != 0 ? 0 : (energy + (speed * speed * normal.Metres)) * regain;
            missing[step] = energy / speed;
            if (i >= steps) lost += normal.Seconds[step] * missing[step] / speed;
        }
        return (missing, lost);
    }

    /// <summary>The longest stretches at full throttle, by the place where the driver begins to brake at their end.</summary>
    public IEnumerable<float> LongestStraights(IReadOnlyList<Corner> corners, int count, float leastSeconds) => corners.Where(corner => corner.Slows)
        .Select(corner => (corner.BrakingStart, Seconds: Straight(corners, corner))).Where(straight => straight.Seconds >= leastSeconds)
        .OrderByDescending(straight => straight.Seconds).Take(count).Select(straight => straight.BrakingStart);

    private float Straight(IReadOnlyList<Corner> corners, Corner corner)
    {
        // Flat-out bends do not end a straight.
        var shortest = Lap;
        foreach (var other in corners)
            if (other.Slows && other != corner) shortest = Math.Min(shortest, (TimeAt(corner.BrakingStart) - TimeAt(other.Exit) + (2 * Lap)) % Lap);
        return shortest;
    }

    public float SpeedAt(float place)
    {
        var step = StepAt(place);
        return _metres / (_at[step + 1] - _at[step]);
    }

    /// <summary>Seconds from the line to this place.</summary>
    public float TimeAt(float place)
    {
        var step = StepAt(place);
        return _at[step] + ((_at[step + 1] - _at[step]) * ((place * (_at.Length - 1)) - step));
    }

    private int StepAt(float place) => Math.Clamp((int)(place * (_at.Length - 1)), 0, _at.Length - 2);

    /// <summary>Seconds until the driver brakes, 0 where he should be braking, NaN on a track without corners.</summary>
    public float ToBraking(float place)
    {
        var (now, first) = (TimeAt(place), float.NaN);
        foreach (var (from, until) in _braking)
        {
            if ((now >= from && now < until) || now + Lap < until) return 0;
            var wait = from - now + (from > now ? 0 : Lap);
            if (!(wait >= first)) first = wait;
        }
        return first;
    }

    /// <summary>The next calm stretch of this length.</summary>
    /// <param name="busy">The driver is busy at this moment, whatever he does here on a normal lap: then even a calm stretch begins only when he is done.</param>
    /// <param name="slower">Present pace against the normal one: 1.2 = everything takes a fifth longer.</param>
    /// <param name="earlier">Seconds to end before the usual end.</param>
    public QuietStretch NextCalm(float place, float seconds, bool busy, float slower, float earlier)
    {
        const float done = 0.3f;
        var (now, next) = (TimeAt(place), QuietStretch.Unknown);
        foreach (var (from, until) in _calm)
        {
            // The same stretch also lies one lap back and one lap ahead.
            for (var lap = -1; lap <= 1; lap++)
            {
                var begins = Math.Max(busy ? done : 0, (from + (lap * Lap) - now) * slower);
                var lasts = ((until + (lap * Lap) - now) * slower) - begins - Guard - earlier;
                if (lasts >= seconds && !(begins >= next.StartsIn)) next = new QuietStretch(begins, lasts);
            }
        }
        return next;
    }

    /// <summary>
    /// The last calm stretch before he begins to work for a place, when it is this long: for a word that belongs right before it. A bend that he takes flat out may lie in between,
    /// but no corner that he slows down for: nobody would know which one is meant.
    /// </summary>
    /// <param name="before">Where he begins to work, the end of what he can still listen to.</param>
    public QuietStretch LastCalm(float place, float before, float seconds, bool busy, float slower, float earlier)
    {
        const float done = 0.3f, near = 8, same = 0.5f;
        var (now, last) = (TimeAt(place), QuietStretch.Unknown);
        var end = TimeAt(before) - now;
        if (end < 0) end += Lap;
        foreach (var (from, until) in _calm)
            for (var lap = -1; lap <= 1; lap++)
            {
                var (begins, stops) = (Math.Max(busy ? done : 0, (from + (lap * Lap) - now) * slower), until + (lap * Lap) - now);
                var lasts = (Math.Min(stops, end) * slower) - begins - Guard - earlier;
                if (lasts >= seconds && stops > end - near && !(begins <= last.StartsIn) && !IsAnotherBehind(stops)) last = new QuietStretch(begins, lasts);
            }
        return last;

        bool IsAnotherBehind(float stops)
        {
            foreach (var (from, _) in _braking)
                if ((from - now + Lap) % Lap is var brakes && brakes > stops - same && brakes < end - same) return true;
            return false;
        }
    }

    /// <summary>Stretches where the driver was not busy on most laps.</summary>
    private void FindCalm(byte[] work)
    {
        var steps = work.Length;
        var busy = Array.FindIndex(work, IsBusy);
        for (var i = 1; i < steps && busy >= 0; i++)
        {
            var from = busy + i;
            while (i < steps && !IsBusy(work[(busy + i) % steps])) i++;
            if (busy + i == from) continue;
            var back = from >= steps ? steps : 0;
            _calm.Add((At(from - back), At(busy + i - back)));
        }
        _calm.Sort();

        float At(int step) => _at[step % steps] + (step / steps * Lap);
        static bool IsBusy(byte work) => (work & TrackLap.LoadBits) >= TrackModel.BusyFrom;
    }
}
