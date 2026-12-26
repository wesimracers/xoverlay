namespace Wsr.Core.Race;

/// <summary>A stretch of the lap that turns to one side, in steps of a <see cref="TrackLap"/>. A bend across the line begins below 0 or ends behind the lap.</summary>
internal readonly record struct RoadBend(int Start, int Tightest, int End, float Degrees)
{
    /// <summary>Positive degrees turn to the left.</summary>
    public bool Left => Degrees > 0;
}

/// <summary>Finds corners in the way a car has turned. The recipe was measured on real laps of nine circuits.</summary>
internal static class TrackCorners
{
    /// <summary>
    /// Metres: a wider radius is a straight; the window that smooths the hands of the driver; pieces closer than Together are one
    /// bend; peaks farther apart than Apart can be two.
    /// </summary>
    private const float Widest = 350, Smooth = 24, Together = 30, Shortest = 20, Apart = 50;
    /// <summary>Degrees. A smaller turn is a wiggle; a flat-out bend below NoCorner is a kink in the straight, unless the circuit gives it a number; from RealCorner on hardly anybody goes round flat out.</summary>
    private const float LeastTurn = 8, NoCorner = 15;
    public const float RealCorner = 30;
    /// <summary>Between two corners the road opens to less than this share of the milder one.</summary>
    private const float Valley = 0.6f;

    /// <summary>How the road itself turns, in steps of a <see cref="TrackLap"/> and as <see cref="TrackLap.Curve"/> says it of a car: for a track that the driver has not been round yet.</summary>
    /// <param name="length">Of the lap, in metres.</param>
    public static float[] CurveOf(IReadOnlyList<TrackPoint> shape, float length)
    {
        // The middle over a piece of road: some points lie a little beside the others.
        const float piece = 24;
        var (steps, count) = (TrackLap.StepsFor(length), shape.Count);
        var metres = length / steps;
        var half = Math.Max(1, (int)MathF.Round(piece / 2 / metres));
        // From step to step, and added up: in a hairpin the road has turned by more than half a circle within a piece, and nobody could tell to which side.
        var turned = new float[steps];
        for (var step = 0; step < steps; step++)
        {
            var turn = (Direction(step) - Direction(step - 1)) / MathF.Tau;
            turned[step] = (turn - MathF.Round(turn)) * MathF.Tau;
        }
        var curve = new float[steps];
        for (var step = 0; step < steps; step++)
        {
            for (var k = 1 - half; k <= half; k++) curve[step] += turned[(step + k + steps) % steps];
            curve[step] /= 2 * half * metres;
        }
        return curve;

        float Direction(int step)
        {
            var (from, to) = (At((step + steps) % steps), At((step + 1) % steps));
            return MathF.Atan2(to.Y - from.Y, to.X - from.X);
        }

        (float X, float Y) At(int step)
        {
            var at = step * (float)count / steps;
            var (i, part) = ((int)at, at - MathF.Floor(at));
            var (before, from, to, after) = (shape[(i + count - 1) % count], shape[i], shape[(i + 1) % count], shape[(i + 2) % count]);
            return (TrackOutline.Between(before.X, from.X, to.X, after.X, part), TrackOutline.Between(before.Y, from.Y, to.Y, after.Y, part));
        }
    }

    /// <summary>The corners as the road shows them: nobody knows yet where the driver brakes for them, how fast they are, and where he has his foot down again.</summary>
    public static Corner[] Shown(IReadOnlyList<RoadBend> bends, int steps)
    {
        return [.. bends.Select((bend, i) => new Corner
        {
            Number = i + 1, BrakingStart = Place(bend.Start), Entry = Place(bend.Start), Apex = Place(bend.Tightest), Exit = Place(bend.End),
            Left = bend.Left, Turn = MathF.Abs(bend.Degrees), ApexSpeed = float.NaN, Slows = MathF.Abs(bend.Degrees) >= RealCorner,
        })];

        float Place(int step) => LapPlace.Within(step / (float)steps);
    }

    /// <summary>
    /// Turns that the circuit counts although nobody lifts for them can be too mild for <see cref="Find"/>. Each is where the road turns most to its side between the two bends
    /// that it lies between.
    /// </summary>
    public static List<(RoadBend Bend, KnownTurn Turn)> Kinks(ReadOnlySpan<float> curve, float metres, IReadOnlyList<RoadBend> bends, KnownTurn[] turns)
    {
        const float least = 3, mildest = 1 / 2000f;
        var (kinks, fit, bend) = (new List<(RoadBend, KnownTurn)>(), TrackTurns.Fit(turns, bends, metres), Smoothed(curve, metres));
        for (var i = 0; i < turns.Length && fit.Length > 0; i++)
        {
            var turn = turns[i];
            if (!turn.Easy || turn.Number == 0 || Array.Exists(fit, known => known?.Number == turn.Number)) continue;
            var (before, after) = (Array.FindLastIndex(fit, known => known?.Order < i), Array.FindIndex(fit, known => known?.Order > i));
            var from = Math.Max(before < 0 ? 0 : bends[before].End, kinks.Count > 0 ? kinks[^1].Item1.End : 0);
            var until = Math.Min(after < 0 ? curve.Length : bends[after].Start, curve.Length);
            var most = default(RoadBend);
            for (var start = from; start < until;)
            {
                var (end, tightest, degrees) = (start, start, 0f);
                for (; end < until && (turn.Left ? bend[end] : -bend[end]) > mildest; end++)
                {
                    degrees += float.RadiansToDegrees(bend[end] * metres);
                    if (MathF.Abs(bend[end]) > MathF.Abs(bend[tightest])) tightest = end;
                }
                if (MathF.Abs(degrees) > Math.Max(least, MathF.Abs(most.Degrees))) most = new RoadBend(start, tightest, end, degrees);
                start = end + 1;
            }
            if (most.Degrees != 0) kinks.Add((most, turn));
        }
        return kinks;
    }

    /// <summary>The corners of a road: as the list of the circuit has them, where none fits the turns of an <see cref="Oval"/>, and else what looks like a corner.</summary>
    /// <param name="count">So many turns has the track for the game, 0 when it does not say.</param>
    public static List<RoadBend> Corners(ReadOnlySpan<float> curve, float metres, KnownTurn[] turns, int count, TrackLap? normal)
    {
        var bends = Find(curve, metres);
        var fit = TrackTurns.Fit(turns, bends, metres);
        return fit.Length == 0 && Oval(curve, metres, bends, count) is { } oval ? oval : Choose(bends, fit, normal);
    }

    /// <summary>All bends in driving order from the line, by their tightest place.</summary>
    public static List<RoadBend> Find(ReadOnlySpan<float> curve, float metres)
    {
        var steps = curve.Length;
        var bend = Smoothed(curve, metres);
        var first = Array.FindIndex(bend, value => MathF.Abs(value) <= 1 / Widest);
        var bends = new List<RoadBend>();
        if (first < 0) return bends;
        // Turned so that it begins on a straight: no bend is cut in two.
        float[] road = [.. bend[first..], .. bend[..first]];
        var pieces = new List<(int From, int Until, int Side)>();
        for (var i = 0; i < steps;)
        {
            var (from, side) = (i, SideOf(road[i]));
            while (i < steps && SideOf(road[i]) == side) i++;
            if (side == 0) continue;
            if (pieces.Count > 0 && pieces[^1].Side == side && (from - pieces[^1].Until) * metres < Together) pieces[^1] = pieces[^1] with { Until = i };
            else pieces.Add((from, i, side));
        }
        foreach (var (from, until, _) in pieces)
        {
            if ((until - from) * metres < Shortest) continue;
            var start = from;
            foreach (var cut in (int[])[.. CutsIn(road.AsSpan(from, until - from), metres), until - from])
            {
                var (end, degrees) = (from + cut, 0f);
                var tightest = start;
                for (var i = start; i < end; i++)
                {
                    degrees += float.RadiansToDegrees(road[i] * metres);
                    if (MathF.Abs(road[i]) > MathF.Abs(road[tightest])) tightest = i;
                }
                var shift = tightest + first >= steps ? first - steps : first;
                if (MathF.Abs(degrees) >= LeastTurn) bends.Add(new RoadBend(start + shift, tightest + shift, end + shift, degrees));
                start = end;
            }
        }
        bends.Sort((a, b) => a.Tightest.CompareTo(b.Tightest));
        return bends;

        static int SideOf(float value) => value > 1 / Widest ? 1 : value < -1 / Widest ? -1 : 0;
    }

    /// <summary>
    /// The turns of an oval: a road without a real corner to the other side. Its ends are long and even, so <see cref="Find"/> sees one bend there or ten. Everybody else counts them by where
    /// the road points: from the straight on the far side it is a quarter of the way round to each turn's end, and a kink in the front straight is none. A triangle has three.
    /// </summary>
    /// <param name="bends">All that <see cref="Find"/> has found.</param>
    /// <param name="count">So many turns has the track for the game, 0 when it does not say.</param>
    /// <returns>Null for every other road.</returns>
    public static List<RoadBend>? Oval(ReadOnlySpan<float> curve, float metres, IReadOnlyList<RoadBend> bends, int count)
    {
        // Degrees that are certainly inside of a turn, and shares of the lap between which the far straight lies.
        const float inside = 25, farFrom = 0.3f, farUntil = 0.75f;
        var (steps, bend) = (curve.Length, Smoothed(curve, metres));
        var turned = new float[steps + 1];
        for (var i = 0; i < steps; i++) turned[i + 1] = turned[i] + float.RadiansToDegrees(bend[i] * metres);
        // It need not be 360 degrees: a car on steep banking feels only a part of them. Of a lap without a direction nothing is known, and a figure of eight comes to nothing.
        var (around, side) = (MathF.Abs(turned[steps]), turned[steps] > 0 ? 1 : -1);
        if (around is not (> 200 and < 500) || bends.Sum(one => one.Left == side > 0 ? 0 : MathF.Abs(one.Degrees)) >= RealCorner) return null;
        var (straight, longest) = (steps / 2, 0);
        for (int i = 0, from = 0; i < steps; i++)
        {
            if (IsBend(i)) from = i + 1;
            else if (i - from > longest && (i + from) / 2f / steps is > farFrom and < farUntil) (straight, longest) = ((i + from) / 2, i - from);
        }
        var turns = new List<RoadBend>();
        if (count == 3) turns.AddRange(Triangle());
        else for (var quarter = -2; quarter < 2; quarter++) turns.Add(Between(Way(straight) + (quarter * around / 4), Way(straight) + ((quarter + 1) * around / 4)));
        turns.Sort((a, b) => a.Tightest.CompareTo(b.Tightest));
        return turns;

        // Degrees from the line, counted on over it in both directions.
        float Way(int step) => (MathF.Floor(step / (float)steps) * around) + (turned[((step % steps) + steps) % steps] * side);

        // It turns more than the lap does on average.
        bool IsBend(int step) => Way(step + 1) - Way(step) > around / steps / 2;

        RoadBend Between(float first, float last)
        {
            var (from, until, middle) = (At(first + inside), At(last - inside), At((first + last) / 2));
            while (from > -steps && IsBend(from - 1) && Way(from - 1) > first) from--;
            while (until < 2 * steps && IsBend(until) && Way(until + 1) < last) until++;
            var shift = middle < 0 ? steps : middle >= steps ? -steps : 0;
            return new RoadBend(from + shift, middle + shift, until + shift, (Way(until) - Way(from)) * side);
        }

        int At(float degrees)
        {
            var step = -steps;
            while (step < 2 * steps && Way(step) < degrees) step++;
            return step;
        }

        // Three corners with straights between them.
        IEnumerable<RoadBend> Triangle()
        {
            var pieces = new List<(int From, int Until)>();
            foreach (var one in bends)
            {
                if (pieces.Count > 0 && (one.Start - pieces[^1].Until) * metres < Apart) pieces[^1] = pieces[^1] with { Until = one.End };
                else pieces.Add((one.Start, one.End));
            }
            return pieces.OrderByDescending(piece => Way(piece.Until) - Way(piece.From)).Take(3).Select(piece => Between(Way(piece.From), Way(piece.Until)));
        }
    }

    /// <summary>Where a long bend falls apart into corners of its own, counted from its beginning.</summary>
    private static List<int> CutsIn(ReadOnlySpan<float> piece, float metres)
    {
        var cuts = new List<int>();
        var peak = -1;
        for (var i = 1; i < piece.Length - 1; i++)
        {
            var here = MathF.Abs(piece[i]);
            if (here < MathF.Abs(piece[i - 1]) || here <= MathF.Abs(piece[i + 1])) continue;
            if (peak < 0)
            {
                peak = i;
                continue;
            }
            var low = peak;
            for (var k = peak; k <= i; k++)
                if (MathF.Abs(piece[k]) < MathF.Abs(piece[low])) low = k;
            if ((i - peak) * metres > Apart && MathF.Abs(piece[low]) < Valley * Math.Min(MathF.Abs(piece[peak]), here))
            {
                cuts.Add(low);
                peak = i;
            }
            else if (here > MathF.Abs(piece[peak])) peak = i;
        }
        return cuts;
    }

    private static float[] Smoothed(ReadOnlySpan<float> curve, float metres)
    {
        var half = Math.Max(1, (int)MathF.Round(Smooth / metres) / 2);
        var smooth = new float[curve.Length];
        for (var i = 0; i < smooth.Length; i++)
        {
            var (sum, weights) = (0f, 0f);
            for (var k = -half; k <= half; k++)
            {
                var weight = 1 + MathF.Cos(MathF.PI * k / (half + 1));
                sum += curve[(i + k + curve.Length) % curve.Length] * weight;
                weights += weight;
            }
            smooth[i] = sum / weights;
        }
        return smooth;
    }

    /// <summary>The bends that count as corners. A kink in the straight that is taken flat out is none, unless the circuit gives it a number.</summary>
    /// <param name="fit">From <see cref="TrackTurns.Fit"/> for these bends.</param>
    /// <param name="normal">Null when nobody knows yet where the driver slows down.</param>
    public static List<RoadBend> Choose(IReadOnlyList<RoadBend> bends, KnownTurn?[] fit, TrackLap? normal)
    {
        var corners = normal is null ? null : Drive(bends, normal);
        return [.. bends.Where((bend, i) => corners?[i].Slows == true || (fit.Length > 0 ? fit[i] is not null : MathF.Abs(bend.Degrees) >= NoCorner))];
    }

    /// <summary>The corners as the driver takes them on this lap: where he brakes, turns, is slowest and has his foot down again.</summary>
    public static Corner[] Drive(IReadOnlyList<RoadBend> bends, TrackLap lap)
    {
        var steps = lap.Steps;
        var corners = new Corner[bends.Count];
        var apexes = new int[bends.Count];
        for (var i = 0; i < apexes.Length; i++)
        {
            // Where a bend leads into a slower one, or out of one, the car is slowest at its edge: then the tightest place is the apex.
            var (bend, slowest) = (bends[i], bends[i].Start);
            for (var step = bend.Start; step < bend.End; step++)
                if (SpeedAt(step) < SpeedAt(slowest)) slowest = step;
            apexes[i] = slowest > bend.Start + 1 && slowest < bend.End - 2 ? slowest : bend.Tightest;
        }
        for (var i = 0; i < corners.Length; i++)
        {
            var (bend, apex, before) = (bends[i], apexes[i], apexes[(i + apexes.Length - 1) % apexes.Length]);
            if (before >= apex) before -= steps;
            var fastest = before;
            for (var step = before; step <= apex; step++)
                if (SpeedAt(step) > SpeedAt(fastest)) fastest = step;
            var from = Math.Max(before, fastest - 2);
            var slows = First(from, apex, TrackLap.Braking) ?? First(from, apex, TrackLap.Lifting);
            var exit = Math.Max(apex, bend.End);
            while (exit < bend.End + (steps / 2) && (lap.Work[At(exit)] & TrackLap.Lifting) != 0) exit++;
            if (slows is null) apex = bend.Tightest;
            corners[i] = new Corner
            {
                Number = i + 1, BrakingStart = Place(slows ?? bend.Start), Entry = Place(bend.Start), Apex = Place(apex), Exit = Place(exit),
                Left = bend.Left, Turn = MathF.Abs(bend.Degrees), ApexSpeed = SpeedAt(apex), Slows = slows is not null,
            };
        }
        for (var i = 0; i < corners.Length && corners.Length > 1; i++)
        {
            // Where the foot never comes down again, the next corner begins.
            var next = corners[(i + 1) % corners.Length].BrakingStart;
            if (LapPlace.Ahead(corners[i].Apex, corners[i].Exit) > LapPlace.Ahead(corners[i].Apex, next)) corners[i] = corners[i] with { Exit = next };
        }
        return corners;

        int At(int step) => ((step % steps) + steps) % steps;
        float Place(int step) => At(step) / (float)steps;
        float SpeedAt(int step) => lap.SpeedAt(At(step));

        int? First(int from, int until, byte work)
        {
            for (var i = from; i <= until; i++)
                if ((lap.Work[At(i)] & work) != 0) return i;
            return null;
        }
    }

    /// <summary>
    /// Where the lap is cut so that every corner has a section of its own: in the middle of the straight before it. Then a slow
    /// exit counts for the corner that caused it. Never inside a bend.
    /// </summary>
    public static float[] Cut(IReadOnlyList<RoadBend> bends, Corner[] corners, int steps)
    {
        return [.. corners.Select((corner, i) =>
        {
            var (before, last) = (bends[(i + bends.Count - 1) % bends.Count], corners[(i + corners.Length - 1) % corners.Length]);
            var middle = last.Exit + (LapPlace.Ahead(last.Exit, corner.BrakingStart) / 2);
            var (from, until) = (before.End / (float)steps, bends[i].Start / (float)steps);
            return LapPlace.Within(from + Math.Min(LapPlace.Ahead(from, middle) is var way && way > 0.9f ? 0 : way, LapPlace.Ahead(from, until)));
        })];
    }
}
