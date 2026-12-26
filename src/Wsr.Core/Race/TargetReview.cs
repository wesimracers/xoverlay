namespace Wsr.Core.Race;

/// <summary>A lap of the driver, ready to be compared with others.</summary>
/// <param name="Marks">At every step. Traffic = somebody was close, OffTrack = the car was off the road or slid: such a pass does not show how he takes the corner.</param>
/// <param name="Passes">By corner, null where he did not drive through it as a whole. They belong to the corners with this <see cref="TrackModel.Version"/>.</param>
internal sealed record TargetDrive(TargetLap Lap, LapRecord Record, TraceMarks[] Marks, CornerPass?[] Passes, int Version);

/// <summary>One braking: from where the pedal comes on to where it is let go, lap fractions, and how fast the car was there, m/s.</summary>
internal readonly record struct TargetBrake(float From, float Until, float SpeedFrom, float SpeedUntil)
{
    /// <summary>How hard it was on average, m/s2. NaN when he did not brake.</summary>
    public float Slows(float length) => ((SpeedFrom * SpeedFrom) - (SpeedUntil * SpeedUntil)) / (2 * length * LapPlace.Ahead(From, Until));
}

/// <summary>How the newest pass of a corner went, for whoever wants to ask more of him next time.</summary>
internal enum TargetPass : byte { Unknown, Good, Bad }

/// <summary>The places of a corner that a sound can belong to. Lap fractions, NaN = he does not do it there, or it is not known yet.</summary>
/// <param name="Corner">See <see cref="Race.Corner.Number"/>. Below 1 = a braking of the target that belongs to no corner alone.</param>
/// <param name="His">The target's braking.</param>
/// <param name="Mine">The driver's: the middle of his passes, but braked as hard as he has shown that he can.</param>
/// <param name="Opens">Where his foot usually goes down again, <paramref name="HisOpens"/> the target's.</param>
/// <param name="LastBrakes">Where he braked in the newest pass, and how that one went.</param>
/// <param name="Usual">His lap with the typical pass, null when there are too few.</param>
internal sealed record TargetPoints(int Corner, TargetBrake His, TargetBrake Mine, float HisOpens, float Opens, float LastBrakes, TargetPass Last, TargetLap? Usual);

/// <param name="Corners">In driving order. Empty with fewer than three passes to compare.</param>
/// <param name="Worst">Of those the ones worth working on, the most expensive first.</param>
/// <param name="Points">Every braking of the target, whether there is anything to compare with or not.</param>
/// <param name="Everywhere">Share of the time by which the driver is slower in all corners alike.</param>
/// <param name="On">The lap in the middle of those that were compared: tank, tyres and warmth are those of this one.</param>
internal sealed record TargetComparison(IReadOnlyList<TargetCorner> Corners, IReadOnlyList<TargetCorner> Worst, IReadOnlyList<TargetPoints> Points, float Everywhere, LapRecord? On)
{
    public static readonly TargetComparison None = new([], [], [], 0, null);
}

/// <summary>
/// The driver's laps against one other lap, corner by corner. Runs in the background, knows nothing but what it is given.
/// Both go through the same measurement, <see cref="DrivingReview"/>. A corner gets everything from just before the braking to
/// just before the next braking: so what is lost on a straight counts for the corner that led onto it, and all corners
/// together are exactly the difference of the lap times.
/// </summary>
internal static partial class TargetReview
{
    public const int FewestPasses = 3;
    /// <summary>
    /// A corner is only named without being asked after so many passes, and when it costs so many times more than chance explains. After
    /// every lap all corners are looked at again, so with less somebody without any fault would hear of one in every fourth practice.
    /// </summary>
    private const int EnoughPasses = 5;
    private const float Sure = 5.5f;
    public const int MostWorst = 3;
    /// <summary>Litres between two laps that are put together. More laps make the picture sharper, and the tank costs the same everywhere.</summary>
    private const float MostFuel = 30;
    /// <summary>Metres before the braking where the corner begins.</summary>
    internal const float Before = 15;
    /// <summary>Seconds beside another car or in a slide after which a pass does not count, as in <see cref="DrivingReview"/>.</summary>
    private const float Spoils = 0.3f;
    private const TraceMarks Spoiled = TraceMarks.Traffic | TraceMarks.HeldUp | TraceMarks.OffTrack | TraceMarks.Pits;
    private const byte On = TargetBraking.On, Down = TargetBraking.FootDown;
    /// <summary>Seconds. Less is not worth a word.</summary>
    public const float Least = 0.05f;

    /// <summary>One corner between two cuts, as numbers of steps counted on over the line.</summary>
    /// <param name="Index">In the list of all corners.</param>
    /// <param name="Behind">The middle of the corner before: whoever has not had his foot down since then comes out of that one.</param>
    private sealed record Section(int Index, Corner Corner, float Behind, int From, int Until, CornerPass His);

    /// <param name="drives">Oldest first. The newest one says what is like now; laps with another tank or on another road are left out.</param>
    public static TargetComparison Compare(TargetLap target, IReadOnlyList<TargetDrive> drives, IReadOnlyList<Corner> corners, IReadOnlyList<float> cuts)
    {
        if (drives.Count > 0) target = target.InSteps(drives[^1].Lap.Steps);
        var his = PassesOf(target, null, corners, cuts);
        TargetDrive[] alike = [.. drives.Where(drive => AreAlike(drive.Record, drives[^1].Record))];
        var (found, points) = (new List<Found>(), new List<TargetPoints>());
        foreach (var section in Divide(target, alike, corners, cuts, his))
        {
            TargetDrive[] clean = [.. alike.Where(drive => drive.Passes[section.Index] is not null && (drive.Record.Marks & LapMarks.Slow) == 0 && SecondsWith(Spoiled, drive, section) <= Spoils)];
            if (clean.Length >= FewestPasses) found.Add(One(target, section, clean));
            else clean = [];
            if (PointsOf(target, section, clean, alike, clean.Length > 0 ? found[^1].Corner.Mine : null) is { } places) points.Add(places);
        }
        // A second braking in the same corner, or one where we know no corner: whoever has the sound everywhere waits for it there too.
        foreach (var (number, braking) in TargetBraking.In(target).Index())
            if (points.TrueForAll(at => LapPlace.Apart(at.His.From, braking.From) * target.Length > Before)) points.Add(PointsOf(target, -number, braking, alike));
        if (found.Count == 0) return TargetComparison.None with { Points = points };
        var all = Judged(found, out var everywhere);
        return new TargetComparison(all, [.. all.Where(corner => corner.Worth > Least).OrderByDescending(corner => corner.Worth).Take(MostWorst)], points, everywhere, alike[alike.Length / 2].Record);
    }

    /// <summary>What each corner costs on top of what is lost everywhere, and why.</summary>
    /// <param name="everywhere">Share of the time by which he is slower in all of them alike.</param>
    private static TargetCorner[] Judged(List<Found> found, out float everywhere)
    {
        HandBack(found);
        var (shared, usual) = (Math.Max(0, Shared(found, 0.25f)), Math.Max(0, Shared(found, 0.5f)));
        // With few passes his own scatter in a corner may look small by chance. Seconds times speed is much the same in all of them: metres.
        var scatter = MiddleOf(found.Select(one => one.Scatter * one.Speed));
        var common = Shares.Middle([.. found.Select(one => one.Parts.Times(1 / one.Seconds))]);
        everywhere = shared;
        return [.. found.Select(Judge)];

        TargetCorner Judge(Found one)
        {
            var worth = one.Corner.Lost - (shared * one.Seconds);
            // It stands out when it costs clearly more than the middle one of all corners, and when chance does not explain it.
            var more = one.Corner.Lost - (1.5f * usual * one.Seconds);
            // Where there is more to it than elsewhere, the reason is asked for that.
            var parts = worth > Least ? one.Parts.Without(common.Times(one.Seconds)) : one.Parts;
            var chance = Sure * Math.Max(one.Scatter, scatter / one.Speed) / MathF.Sqrt(one.Corner.Passes);
            return one.Corner with { Worth = worth, Clear = one.Corner.Passes >= EnoughPasses && more > Math.Max(Least, chance), Cause = CauseOf(one.Corner, parts) };
        }
    }

    private static bool AreAlike(in LapRecord one, in LapRecord two) =>
        (DrivingConditions.Of(one) with { Fuel = float.NaN }).AreLike(DrivingConditions.Of(two)) && !(MathF.Abs(one.FuelLeft - two.FuelLeft) > MostFuel);

    /// <summary>One corner, compared.</summary>
    /// <param name="Seconds">That the target needs for it.</param>
    /// <param name="Scatter">Seconds by which his passes differ, like a standard deviation.</param>
    /// <param name="Speed">m/s at the slowest point.</param>
    private sealed record Found(TargetCorner Corner, float Seconds, float Scatter, float Speed, Shares Parts, Shares Exit);

    /// <summary>Who comes slowly to the braking loses time there, but it is the corner before that costs it.</summary>
    private static void HandBack(List<Found> found)
    {
        if (found.Count < 2) return;
        Found[] first = [.. found];
        for (var i = 0; i < first.Length; i++)
        {
            var (lost, own) = (first[(i + 1) % first.Length].Parts.Carried, first[i].Parts);
            found[i] = first[i] with { Corner = first[i].Corner with { Lost = first[i].Corner.Lost - own.Carried + lost }, Parts = own.Without(new Shares(0, 0, 0, 0, own.Carried)).With(first[i].Exit.Times(lost)) };
        }
    }

    /// <summary>
    /// The share of the time that is lost in all but this part of the lap. A quarter: what everybody loses with a full tank, old
    /// tyres or on another day. Three quarters of the lap must be lost at least so much, or it is a matter of single corners.
    /// </summary>
    private static float Shared(List<Found> corners, float part)
    {
        var (sum, all) = (0f, corners.Sum(corner => corner.Seconds));
        foreach (var corner in corners.OrderBy(corner => corner.Corner.Lost / corner.Seconds))
            if ((sum += corner.Seconds) >= all * part) return corner.Corner.Lost / corner.Seconds;
        return 0;
    }

    // ---- the same measurement for everybody ----

    /// <summary>By corner, null for one that is not whole.</summary>
    public static CornerPass?[] PassesOf(TargetLap lap, TraceMarks[]? marks, IReadOnlyList<Corner> corners, IReadOnlyList<float> cuts)
    {
        // Half a lap more at both ends, as if he had driven the same lap again: a corner across the line is whole then.
        var (steps, half) = (lap.Steps, lap.Steps / 2);
        var samples = TrackTrace.Rent(steps + (2 * half));
        for (var i = 0; i < samples.Count; i++)
        {
            var (step, round) = ((i - half + steps) % steps, i < half ? -1 : i < half + steps ? 0 : 1);
            samples[i] = new TraceSample
            {
                Time = lap.Seconds[step] + (round * (double)lap.Time), Place = step / (float)steps, Speed = lap.SpeedAt(step / (float)steps), Throttle = lap.Throttle[step] / 255f, Brake = lap.Brake[step] / 255f,
                Gear = lap.Gear[step], Forward = float.NaN, Side = float.NaN, Yaw = float.NaN, Heading = float.NaN, Pitch = float.NaN, Steering = float.NaN, Marks = marks?[step] ?? TraceMarks.None,
            };
        }
        var passes = DrivingReview.PassesOf(new LapToReview(samples, half - 1, half + steps, default, lap.Length, corners, cuts, default, [float.NaN, float.NaN, float.NaN], [], 0, []));
        TrackTrace.GiveBack(samples);
        return passes;
    }

    /// <summary>Cuts the lap where somebody begins to slow down. A bend that both take flat out belongs to the straight around it.</summary>
    private static List<Section> Divide(TargetLap target, TargetDrive[] drives, IReadOnlyList<Corner> corners, IReadOnlyList<float> cuts, CornerPass?[] his)
    {
        var steps = target.Steps;
        var chosen = new List<(int Index, float Slowest, float Back, float Latest)>();
        for (var i = 0; i < corners.Count; i++)
        {
            if (his[i] is not { } pass) continue;
            var (corner, cut, behind) = (corners[i], cuts[i], Behind(corners, i));
            var first = SlowsAt(target, pass, corner, cut, behind);
            var own = MiddleOf(drives.Select(drive => drive.Passes[i] is { } known ? BackTo(SlowsAt(drive.Lap, known, corner, cut, behind)) : float.NaN));
            if (float.IsNaN(first) && !(corner.Slows && !float.IsNaN(own))) continue;
            // As a way back from the slowest point, because the line may lie in between.
            var late = MiddleOf(drives.Select(drive => drive.Passes[i] is { } known ? LapPlace.Way(pass.SlowestAt, known.SlowestAt) : float.NaN));
            chosen.Add((i, pass.SlowestAt, float.MaxNumber(BackTo(first), own) + (Before / target.Length), pass.SlowestAt + float.MaxNumber(0, late)));

            float BackTo(float place) => LapPlace.Ahead(place, pass.SlowestAt) is var way && way < 0.5f ? way : float.IsNaN(place) ? place : 0;
        }
        var from = new int[chosen.Count];
        for (var i = 0; i < from.Length; i++)
        {
            // Never before the slowest point of the corner before: there both would claim the same road.
            var most = from.Length == 1 ? 1 : LapPlace.Ahead(chosen[(i + from.Length - 1) % from.Length].Latest, chosen[i].Slowest);
            from[i] = (int)MathF.Round((chosen[i].Slowest - Math.Min(chosen[i].Back, most)) * steps);
        }
        var sections = new List<Section>();
        for (var i = 0; i < from.Length; i++)
        {
            var until = i + 1 < from.Length ? from[i + 1] : from[0] + steps;
            if (until > from[i]) sections.Add(new Section(chosen[i].Index, corners[chosen[i].Index], Behind(corners, chosen[i].Index), from[i], until, his[chosen[i].Index]!));
        }
        return sections;
    }

    private static float Behind(IReadOnlyList<Corner> corners, int index) => corners[(index + corners.Count - 1) % corners.Count].Apex;

    /// <summary>Lap fraction where he brakes for the first time behind the cut, or lifts: before that, or when he does not brake. NaN = flat out.</summary>
    private static float SlowsAt(TargetLap lap, CornerPass pass, Corner corner, float cut, float behind)
    {
        if (!float.IsNaN(pass.BrakePoint))
        {
            var brakes = FirstBrake(lap, cut, BrakesAt(lap, pass, corner));
            return LapPlace.Within(brakes - (RollsBefore(lap, behind, brakes) / lap.Length));
        }
        if (float.IsNaN(pass.ThrottlePoint)) return float.NaN;
        var step = (int)MathF.Round(pass.SlowestAt * lap.Steps);
        for (var back = 0; back < lap.Steps / 4; back++)
            if (lap.Throttle[Step(lap, step - back)] > Down) return LapPlace.Within((step - back) / (float)lap.Steps);
        return pass.SlowestAt;
    }

    /// <summary>Two bends that are one corner to us can have a braking each, and measured is the harder one. What is lost at the first one is no fault of the corner before.</summary>
    private static float FirstBrake(TargetLap lap, float cut, float measured)
    {
        for (var step = (int)(cut * lap.Steps) + 1; LapPlace.Way(step / (float)lap.Steps, measured) > 0; step++)
            if (lap.Brake[Step(lap, step)] >= TargetBraking.Real) return LapPlace.Within(step / (float)lap.Steps);
        return measured;
    }

    /// <summary>
    /// Metres from where his foot has left the throttle to where he brakes, and on a short straight that can be before the middle of it. 0 when it was not down since the corner
    /// before: then he comes out of that one.
    /// </summary>
    private static float RollsBefore(TargetLap lap, float behind, float brakes)
    {
        var (step, most) = ((int)(brakes * lap.Steps), (int)(LapPlace.Ahead(behind, brakes) * lap.Steps));
        for (var back = 0; back < most; back++)
            if (lap.Throttle[Step(lap, step - back)] > Down) return MathF.Max(0, LapPlace.Way((step - back) / (float)lap.Steps, brakes) * lap.Length);
        return 0;
    }

    private static float BrakesAt(TargetLap lap, CornerPass pass, Corner corner) => LapPlace.Within(corner.Entry - (pass.BrakePoint / lap.Length));

    private static float OpensAt(TargetLap lap, CornerPass pass) => LapPlace.Within(pass.SlowestAt + (pass.ThrottlePoint / lap.Length));

    private static float SecondsWith(TraceMarks marks, TargetDrive drive, Section section)
    {
        var seconds = 0f;
        for (var i = section.From; i < section.Until; i++)
            if ((drive.Marks[Step(drive.Lap, i)] & marks) != 0) seconds += Takes(drive.Lap, i);
        return seconds;
    }

    // ---- one corner ----

    private static Found One(TargetLap target, Section section, TargetDrive[] clean)
    {
        var (corner, his, from, until) = (section.Corner, section.His, section.From, section.Until);
        TargetLap[] laps = [.. clean.Select(drive => drive.Lap)];
        CornerPass[] passes = [.. clean.Select(drive => drive.Passes[section.Index]!)];
        float[] times = [.. laps.Select(lap => Takes(lap, from, until))];
        var ((typical, spread), takes) = (Typical(times), Takes(target, from, until));
        var usual = new Usual(laps, from, until);
        var (slowest, brakes) = (MiddleOf(passes.Select(pass => pass.ApexSpeed)), MiddleOf(passes.Select(pass => pass.BrakePoint)));
        // The slowest points of both, in steps behind the beginning. Between them it is said of nobody that he is on his way in or out.
        var (mineAt, hisAt) = (MiddleOf(passes.Select(pass => (float)StepsTo(target, from, pass.SlowestAt))), StepsTo(target, from, his.SlowestAt));
        var (parts, exit) = usual.Explain(target, (int)((mineAt + hisAt) / 2), slowest, his.ApexSpeed);
        var found = new TargetCorner(corner, typical - takes, 0, brakes - his.BrakePoint, his.ApexSpeed - slowest, usual.FullMetres(target, (int)Math.Min(mineAt, hisAt)),
            passes.GroupBy(pass => pass.Gear).MaxBy(gear => gear.Count())!.Key, his.Gear, TargetCause.None, passes.Length)
        {
            // Of two in the middle the quicker one.
            Mine = laps[Array.IndexOf(times, times.Order().ElementAt((times.Length - 1) / 2))], LiftsLater = MiddleOf(clean.Zip(passes, (drive, pass) => Rolls(drive.Lap, pass))) - Rolls(target, his),
            RollsLess = MiddleOf(passes.Select(pass => pass.CoastSeconds)) - his.CoastSeconds, From = LapPlace.Within(from / (float)target.Steps), Until = LapPlace.Within(until / (float)target.Steps),
        };
        return new Found(found, takes, spread, Math.Max(slowest, 5), parts, exit);

        float Rolls(TargetLap lap, CornerPass pass) => float.IsNaN(pass.BrakePoint) ? float.NaN : RollsBefore(lap, section.Behind, BrakesAt(lap, pass, corner));
    }

    /// <summary>
    /// The one difference that explains most of the time. The same number of metres can be worth a tenth in one corner and nothing in
    /// another, so the seconds decide; and a difference that nobody could feel explains nothing.
    /// </summary>
    private static TargetCause CauseOf(TargetCorner corner, in Shares parts)
    {
        const float metres = 4, speed = 0.4f, felt = 0.03f, rolls = 15;
        if (corner.Lost < felt) return TargetCause.None;
        var all = Math.Max(0, parts.Brakes) + Math.Max(0, parts.Inside) + Math.Max(0, parts.Throttle) + Math.Max(0, parts.Straight);
        var most = Math.Max(Math.Max(parts.Brakes, parts.Inside), Math.Max(parts.Throttle, parts.Straight));
        if (most <= 0 || most < all * 0.5f) return TargetCause.None;
        if (most == parts.Inside) return corner.SlowestFaster > speed ? TargetCause.CarriesSpeed : TargetCause.None;
        if (most == parts.Brakes) return corner.LiftsLater > Math.Max(rolls, corner.BrakesLater) ? TargetCause.LiftsLater : corner.BrakesLater > metres ? TargetCause.BrakesLater : TargetCause.BrakesLess;
        if (most == parts.Throttle && corner.ThrottleEarlier > metres) return TargetCause.ThrottleEarlier;
        return corner.Gear != corner.HisGear ? TargetCause.OtherGear : most == parts.Straight ? TargetCause.SpeedOnTheStraight : TargetCause.None;
    }

    // ---- the places a sound belongs to ----

    private static readonly TargetBrake NotMeasured = new(float.NaN, float.NaN, float.NaN, float.NaN);

    /// <summary>Null for a corner the target does not brake for.</summary>
    /// <param name="clean">Empty when there are too few.</param>
    private static TargetPoints? PointsOf(TargetLap target, Section section, TargetDrive[] clean, TargetDrive[] alike, TargetLap? usual)
    {
        var (his, corner) = (section.His, section.Corner);
        if (float.IsNaN(his.BrakePoint)) return null;
        var braking = BrakeOf(target, his, corner);
        if (clean.Length == 0) return new TargetPoints(corner.Number, braking, NotMeasured, OpensAt(target, his), float.NaN, float.NaN, TargetPass.Unknown, null);
        CornerPass[] passes = [.. clean.Select(drive => drive.Passes[section.Index]!)];
        TargetBrake[] brakings = [.. clean.Zip(passes).Where(pair => !float.IsNaN(pair.Second.BrakePoint)).Select(pair => BrakeOf(pair.First.Lap, pair.Second, corner))];
        var mine = brakings.Length > 0 ? AsOne(brakings, his.SlowestAt, target.Length) : NotMeasured;
        var opens = LapPlace.Within(his.SlowestAt + MiddleOf(passes.Select(pass => LapPlace.Way(his.SlowestAt, OpensAt(target, pass)))));
        var newest = alike[^1].Passes[section.Index];
        return new TargetPoints(corner.Number, braking, mine, OpensAt(target, his), opens, newest is null || float.IsNaN(newest.BrakePoint) ? float.NaN : BrakesAt(target, newest, corner), How(alike[^1], newest, section, clean, passes), usual);
    }

    /// <summary>A braking that belongs to no corner alone: only where he does it himself and how hard. Whether it went well nobody can say there.</summary>
    private static TargetPoints PointsOf(TargetLap target, int number, TargetBraking braking, TargetDrive[] alike)
    {
        const float same = 100;
        TargetBrake[] brakings = [.. alike.Where(drive => (drive.Record.Marks & LapMarks.Slow) == 0).SelectMany(drive => TargetBraking.In(drive.Lap)
            .OrderBy(one => LapPlace.Apart(braking.From, one.From)).Take(1).Where(one => LapPlace.Apart(braking.From, one.From) * target.Length < same).Select(one => BrakeOf(drive.Lap, one)))];
        return new TargetPoints(number, BrakeOf(target, braking), brakings.Length < FewestPasses ? NotMeasured : AsOne(brakings, braking.Slowest, target.Length), float.NaN, float.NaN, float.NaN, TargetPass.Unknown, null);

        static TargetBrake BrakeOf(TargetLap lap, TargetBraking one) => new(one.From, one.Slowest, lap.SpeedAt(one.From), lap.SpeedAt(one.Slowest));
    }

    /// <summary>His last brakings for a corner as one: the middle of them, but as hard as he has shown that he can.</summary>
    /// <param name="near">A place in the corner: the line may lie before it.</param>
    private static TargetBrake AsOne(TargetBrake[] brakings, float near, float length)
    {
        const int shown = 5;
        // Not the best one of all: that may have been luck.
        var hard = brakings.TakeLast(shown).Select(one => one.Slows(length)).OrderDescending().Take(2).Last();
        var (from, speed, slow) = (near + MiddleOf(brakings.Select(one => LapPlace.Way(near, one.From))), MiddleOf(brakings.Select(one => one.SpeedFrom)), MiddleOf(brakings.Select(one => one.SpeedUntil)));
        return new TargetBrake(LapPlace.Within(from), LapPlace.Within(from + (((speed * speed) - (slow * slow)) / (2 * hard * length))), speed, slow);
    }

    /// <summary>Good = nothing went wrong and nothing was lost. Bad = he has asked too much of the car. Unknown = somebody was in the way, or something in between.</summary>
    private static TargetPass How(TargetDrive newest, CornerPass? pass, Section section, TargetDrive[] clean, CornerPass[] passes)
    {
        const float slower = 0.8f, late = 10, lost = 0.05f, muchLost = 0.1f;
        if (pass is null) return TargetPass.Unknown;
        if (SecondsWith(TraceMarks.OffTrack, newest, section) > Spoils) return TargetPass.Bad;
        if (SecondsWith(Spoiled, newest, section) > Spoils) return TargetPass.Unknown;
        var (typical, spread) = Typical([.. clean.Select(drive => Takes(drive.Lap, section.From, section.Until))]);
        var time = Takes(newest.Lap, section.From, section.Until) - typical;
        var behind = LapPlace.Way(MiddleOf(passes.Select(known => LapPlace.Way(section.His.SlowestAt, known.SlowestAt))), LapPlace.Way(section.His.SlowestAt, pass.SlowestAt)) * newest.Lap.Length;
        // A slow pass alone says little: his passes differ by a tenth without any reason.
        if (behind > late || time > Math.Max(muchLost, 2.5f * spread)) return TargetPass.Bad;
        return time <= Math.Max(lost, spread) && pass.ApexSpeed >= MiddleOf(passes.Select(known => known.ApexSpeed)) - slower ? TargetPass.Good : TargetPass.Unknown;
    }

    /// <summary>The middle one, and how far the others are away from it: like a standard deviation, but one bad moment does not count more than any other.</summary>
    private static (float Middle, float Spread) Typical(float[] times)
    {
        var middle = MiddleOf(times);
        return (middle, 1.4826f * MiddleOf(times.Select(time => MathF.Abs(time - middle))));
    }

    private static TargetBrake BrakeOf(TargetLap lap, CornerPass pass, Corner corner)
    {
        // Trailed into the corner it can still be on a little behind the slowest point.
        const float behind = 20;
        var (from, slowest) = (BrakesAt(lap, pass, corner), (int)MathF.Round((pass.SlowestAt + (behind / lap.Length)) * lap.Steps));
        var most = (int)(LapPlace.Ahead(from, pass.SlowestAt + (behind / lap.Length)) * lap.Steps);
        for (var back = 0; back < most; back++)
        {
            if (lap.Brake[Step(lap, slowest - back)] < On) continue;
            var until = Step(lap, slowest - back) / (float)lap.Steps;
            return new TargetBrake(from, until, lap.SpeedAt(from), lap.SpeedAt(until));
        }
        return new TargetBrake(from, pass.SlowestAt, lap.SpeedAt(from), pass.ApexSpeed);
    }

    // ---- where the time went ----

    /// <summary>Seconds of the loss, by what they come from.</summary>
    /// <param name="Inside">From being slower in the middle of the corner.</param>
    /// <param name="Carried">From having come slowly to the braking already.</param>
    private readonly record struct Shares(float Brakes, float Inside, float Throttle, float Straight, float Carried)
    {
        public Shares With(in Shares other) => new(Brakes + other.Brakes, Inside + other.Inside, Throttle + other.Throttle, Straight + other.Straight, Carried + other.Carried);

        public Shares Times(float factor) => new(Brakes * factor, Inside * factor, Throttle * factor, Straight * factor, Carried * factor);

        public Shares Without(in Shares other) => With(other.Times(-1));

        /// <summary>Every part for itself.</summary>
        public static Shares Middle(Shares[] all) =>
            new(MiddleOf(all.Select(one => one.Brakes)), MiddleOf(all.Select(one => one.Inside)), MiddleOf(all.Select(one => one.Throttle)), MiddleOf(all.Select(one => one.Straight)), 0);
    }

    /// <summary>The driver's passes as one: at every step the middle one of them, so one bad moment leaves no trace.</summary>
    private sealed class Usual
    {
        private readonly int _from;
        private readonly float[] _takes, _speed, _throttle;

        public Usual(TargetLap[] laps, int from, int until)
        {
            _from = from;
            (_takes, _speed, _throttle) = (new float[until - from], new float[until - from], new float[until - from]);
            Span<float> values = stackalloc float[laps.Length];
            for (var i = 0; i < _takes.Length; i++)
            {
                for (var lap = 0; lap < laps.Length; lap++) values[lap] = Takes(laps[lap], from + i);
                _takes[i] = TrackLap.MiddleOf(values);
                for (var lap = 0; lap < laps.Length; lap++) values[lap] = SpeedAt(laps[lap], from + i);
                _speed[i] = TrackLap.MiddleOf(values);
                for (var lap = 0; lap < laps.Length; lap++) values[lap] = laps[lap].Throttle[Step(laps[lap], from + i)];
                _throttle[i] = TrackLap.MiddleOf(values);
            }
        }

        /// <summary>Metres at full throttle that the target has more, from the middle of the corner until both have the foot down: half throttle counts half.</summary>
        public float FullMetres(TargetLap target, int middle)
        {
            var sum = 0f;
            for (var (i, down) = (middle, BothDown(target, middle)); i < down; i++) sum += target.Throttle[Step(target, _from + i)] - _throttle[i];
            return sum / 255 * target.Length / target.Steps;
        }

        /// <summary>The first step from which on both have the foot down.</summary>
        private int BothDown(TargetLap target, int middle)
        {
            for (var i = Math.Max(0, middle); i < _throttle.Length; i++)
                if (_throttle[i] > Down && target.Throttle[Step(target, _from + i)] > Down) return i;
            return _throttle.Length;
        }

        /// <summary>
        /// Takes the lost time apart. The measure is the energy that is missing at every step, half the difference of the squares of
        /// both speeds: once both drive with the foot down, it stays almost what it was. What is missing in the middle of the corner
        /// is there because he is slower there. What is missing on top of it comes on the way in from braking, or he has brought it
        /// along from the corner before; on the way out from the throttle; and what still grows on the straight from the car or the
        /// gear.
        /// </summary>
        /// <param name="middle">Step of the slowest point.</param>
        /// <returns>And what the energy is made of that is still missing at the end, as shares of 1.</returns>
        public (Shares Lost, Shares Exit) Explain(TargetLap target, int middle, float slowest, float hisSlowest)
        {
            var (inside, brought) = (Missing(slowest, hisSlowest), Math.Max(0, Missing(_speed[0], SpeedAt(target, _from))));
            var down = Math.Min(BothDown(target, middle), _takes.Length - 1);
            var atDown = Missing(_speed[down], SpeedAt(target, _from + down));
            var (sum, exit) = (default(Shares), default(Shares));
            for (var i = 0; i < _takes.Length; i++)
            {
                var (lost, missing) = (_takes[i] - Takes(target, _from + i), Missing(_speed[i], SpeedAt(target, _from + i)));
                var parts = default(Shares);
                if (i < middle)
                {
                    // Whoever comes slowly is as slow as he should be a little earlier: until the middle it is made good.
                    var carried = missing > 0 ? Math.Min(1, brought * (middle - i) / middle / missing) : 0;
                    var ofIt = Share(inside, missing * (1 - carried)) * (1 - carried);
                    parts = new Shares(1 - carried - ofIt, ofIt, 0, 0, carried);
                }
                else
                {
                    var more = i > down && missing > atDown && missing > 0 ? (missing - Math.Max(0, atDown)) / missing : 0;
                    var ofIt = Share(inside, i > down ? atDown : missing) * (1 - more);
                    parts = exit = new Shares(0, ofIt, 1 - more - ofIt, more, 0);
                }
                sum = sum.With(parts.Times(lost));
            }
            return (sum, exit);

            static float Missing(float mine, float his) => ((his * his) - (mine * mine)) / 2;
            static float Share(float part, float whole) => part * whole > 0 ? Math.Min(1, part / whole) : 0;
        }
    }

    // ---- steps, also across the line ----

    private static int Step(TargetLap lap, int step) => ((step % lap.Steps) + lap.Steps) % lap.Steps;

    /// <summary>Seconds from this step to the next one.</summary>
    private static float Takes(TargetLap lap, int step) => lap.Seconds[Step(lap, step) + 1] - lap.Seconds[Step(lap, step)];

    private static float Takes(TargetLap lap, int from, int until)
    {
        var (a, b) = (Step(lap, from), Step(lap, until));
        return lap.Seconds[b] - lap.Seconds[a] + (b > a ? 0 : lap.Time);
    }

    private static float SpeedAt(TargetLap lap, int step) => lap.SpeedAt(Step(lap, step) / (float)lap.Steps);

    private static int StepsTo(TargetLap lap, int from, float place) => Step(lap, (int)MathF.Round(place * lap.Steps) - from);

    /// <summary>NaN values do not count. NaN when there are no others.</summary>
    private static float MiddleOf(IEnumerable<float> values) => TrackLap.MiddleOf([.. values.Where(value => !float.IsNaN(value))]);
}
