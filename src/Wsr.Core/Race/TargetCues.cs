using Wsr.Core.Settings;

namespace Wsr.Core.Race;

/// <summary>
/// Where the driver is asked to brake and to put his foot down. At first where he does it anyway, then a little closer to the
/// place of the target after every pass that went well, and back again when he has asked too much of the car. Never behind the
/// target's place, and never so late that he would have to brake much harder than he has shown: a full tank, old tyres, a hot road
/// and a tow all make the way longer, and in doubt the sound comes earlier. Where nobody has seen him brake yet there is none.
/// </summary>
internal sealed class TargetCues
{
    /// <summary>Share of the target's braking: the worst that is believed.</summary>
    private const float Weakest = 0.4f;
    /// <summary>Like the target he is asked for a touch more than he has shown. Whoever brakes no harder than he has to would otherwise hear the ticks earlier and earlier.</summary>
    private const float Touch = 1.02f;
    /// <summary>Seconds from the tone for the throttle to the next braking: its ticks begin 1.2 s before it, and a moment of silence belongs in between.</summary>
    private const float Apart = 1.8f;
    private readonly Dictionary<int, Steps> _steps = [];
    private TargetComparison _found = TargetComparison.None;
    /// <summary>The places with a sound when he wants it only where it is worth most, by their number.</summary>
    private int[] _worth = [];
    private float _length;
    /// <summary>What was said last, and the cue whose moment is over: it does not come again at once when its place moves a little.</summary>
    private (int Corner, CueKind Kind) _next, _over;

    public void Reset()
    {
        _steps.Clear();
        (_found, _worth, _next, _over) = (TargetComparison.None, [], default, default);
    }

    /// <summary>After every lap: the places as they are now, and how he got on with the last ones.</summary>
    public void Take(TargetComparison found, float length)
    {
        (_found, _length) = (found, length);
        foreach (var at in found.Points)
        {
            if (float.IsNaN(at.Mine.From)) continue;
            var usual = Math.Max(0, Metres(at.Mine.From, at.His.From));
            if (_steps.TryGetValue(at.Corner, out var steps)) steps.Take(at.Last, Metres(at.LastBrakes, at.His.From), usual);
            else steps = _steps[at.Corner] = new Steps { Early = usual };
            steps.Shown = Math.Clamp(at.Mine.Slows(_length) / at.His.Slows(_length), Weakest, 1);
        }
        foreach (var at in found.Points)
            if (_steps.TryGetValue(at.Corner, out var steps)) steps.Able = Math.Min(1, Math.Max(steps.Shown, Elsewhere(at)) * Touch);
        // He learns to wait for the ticks, and would brake too late where they stay away. So a corner keeps them as long as there is
        // anything to find, or until another one is worth twice as much.
        TargetCorner[] worst = [.. found.Corners.Where(corner => corner.Worth > (HasSound(corner) ? 0 : TargetReview.Least) && found.Points.Any(at => IsIn(corner, at)))
            .OrderByDescending(corner => corner.Worth * (HasSound(corner) ? 2 : 1)).Take(TargetReview.MostWorst)];
        _worth = [.. found.Points.Where(at => worst.Any(corner => IsIn(corner, at))).Select(at => at.Corner)];

        bool HasSound(TargetCorner corner) => _worth.Contains(corner.Corner.Number);

        // Two brakings can belong to one corner.
        static bool IsIn(TargetCorner corner, TargetPoints at) => TrackCorners.Ahead(corner.From, at.His.From) < TrackCorners.Ahead(corner.From, corner.Until);
    }

    /// <summary>
    /// How hard he can brake here, as a share of the target, by what he does in other corners. Not by the best of them, that may have
    /// been luck. Where the target brakes softly everybody can do the same: that proves only as much force as it takes there.
    /// </summary>
    private float Elsewhere(TargetPoints here)
    {
        var shown = _found.Points.Where(at => at != here && _steps.ContainsKey(at.Corner)).Select(at => _steps[at.Corner].Shown * Math.Min(1, at.His.Slows(_length) / here.His.Slows(_length)));
        return shown.OrderDescending().ElementAtOrDefault(1);
    }

    /// <summary>The short way from one place to another, below 0 = back.</summary>
    private float Metres(float from, float to) => (to - from - MathF.Round(to - from)) * _length;

    /// <summary>One corner, step by step. Metres are counted from the target's place backwards.</summary>
    private sealed class Steps
    {
        /// <summary>The pass belongs to the sound when he braked between so much before it and so much behind it.</summary>
        private const float Earlier = 8, Later = 5;
        private const float First = 4, Careful = 2, Close = 5, Back = 6, SamePlace = 4;
        private const int Often = 3;
        private float _least, _missedAt = float.NaN;
        private int _misses, _inARow;

        public float Early { get; set; }

        /// <summary>How hard he brakes in this corner, and how hard he could by all that is known of him. Shares of the target.</summary>
        public float Shown { get; set; }
        public float Able { get; set; }

        /// <summary>How fast he comes, against his usual lap at the same place: a better exit, a tow or the wind.</summary>
        public float Faster { get; private set; } = 1;

        /// <summary>On the way to the corner, until the ticks begin: from then on the place holds still.</summary>
        /// <param name="metres">To the place where one of the two brakes.</param>
        public void Compare(float speed, float usual, float metres)
        {
            const float ticks = 1.3f, near = 600;
            if (metres < near && metres > speed * ticks) Faster = speed / usual;
        }

        /// <param name="braked">Where he did it this time, NaN when he did not brake.</param>
        /// <param name="usual">Where he usually does.</param>
        public void Take(TargetPass went, float braked, float usual)
        {
            var off = braked - Early;
            if (went == TargetPass.Good && off is < Earlier and > -Later)
            {
                // Large steps until something goes wrong for the first time, small ones close to the end.
                Early -= float.IsNaN(_missedAt) && Early > Close ? First : Careful;
                _inARow = 0;
            }
            else if (went == TargetPass.Bad && off < Earlier)
            {
                _misses = MathF.Abs(Early - _missedAt) < SamePlace ? _misses + 1 : 1;
                _missedAt = Early;
                Early += Back;
                if (++_inARow > 1) Early = Math.Max(Early, usual);
                // Again and again at the same place: more is not possible today.
                if (_misses == Often) _least = _missedAt + Back;
            }
            // Whoever brakes later on his own is not called back, unless he has shown that it does not work.
            Early = Math.Max(_least, Math.Min(Early, usual));
        }
    }

    // ---- on every frame ----

    public TargetCue Next(RaceState race, TargetLap target)
    {
        var (settings, here, points) = (race.Settings.Target, race.Track.Here, _found.Points);
        if (!settings.Sound || points.Count == 0 || float.IsNaN(here) || race.Frame.PlayerCar.OnPitRoad) return TargetCue.None;
        var (first, braking, grip) = (new Cue(default, 0, 2), new Cue(default, 0, 2), GripOf(race, _found.On));
        for (var i = 0; i < points.Count; i++)
        {
            var at = points[i];
            if (settings.OnlyTheWorst && !_worth.AsSpan().Contains(at.Corner)) continue;
            // After three clean passes it is known where he brakes and how hard. Before that nobody asks him for anything.
            if (!_steps.TryGetValue(at.Corner, out var steps)) continue;
            var stepByStep = settings.Pace == CuePace.StepByStep;
            if (at.Usual is { } usual) steps.Compare(race.Frame.Player.Speed, usual.SpeedAt(here), Math.Min(TrackCorners.Ahead(here, at.Mine.From), TrackCorners.Ahead(here, at.His.From)) * _length);
            // Step by step he is asked for a little more than he has shown in this corner, at once for what he can do in others.
            var (safe, more) = Early(at, grip * (stepByStep ? steps.Shown : steps.Able), grip, steps.Faster);
            var brakes = at.His.From - ((stepByStep ? Math.Max(safe - 8, steps.Early + more) : safe) / _length);
            Try(new Cue((at.Corner, CueKind.Brake), brakes, TrackCorners.Ahead(here, brakes)), ref braking);
            if (!settings.ThrottleSound || float.IsNaN(at.HisOpens)) continue;
            // What the car cannot do on the way in, it cannot do on the way out either.
            var opens = at.HisOpens + (Math.Max(safe, stepByStep ? float.MaxNumber(0, Metres(at.HisOpens, at.Opens) - 4) : 0) / _length);
            Try(new Cue((at.Corner, CueKind.Throttle), opens, TrackCorners.Ahead(here, opens)), ref first);
        }
        if (braking.Way < first.Way || (first.Way < 1 && Between(target, first.Place, braking.Place) < Apart)) first = braking;
        _next = first.Id;
        return first.Way > 1 ? TargetCue.None : new TargetCue(first.Id.Kind, race.Now + SecondsTo(race, target, here, first), first.Id.Corner);
    }

    /// <param name="Way">To go, as a share of the lap.</param>
    private readonly record struct Cue((int Corner, CueKind Kind) Id, float Place, float Way);

    private void Try(in Cue cue, ref Cue first)
    {
        const float justNow = 0.8f;
        if (cue.Id == _next && cue.Way > justNow) _over = _next;
        if (cue.Id == _over)
        {
            if (cue.Way < 1 - justNow) return;
            if (cue.Way < justNow) _over = default;
        }
        if (cue.Way < first.Way) first = cue;
    }

    /// <summary>Metres before the target's place where he has to brake today at the latest, and how much of that is new since the laps that we know.</summary>
    /// <param name="able">How hard he can brake now, as a share of the target.</param>
    /// <param name="grip">What tank, tyres and road have left of it.</param>
    /// <param name="faster">How fast he comes, against his usual lap.</param>
    private (float Safe, float More) Early(TargetPoints at, float able, float grip, float faster)
    {
        var (his, usual) = (at.His, float.IsNaN(at.Mine.From) ? at.His.SpeedFrom : at.Mine.SpeedFrom);
        var needs = Way(usual * Math.Clamp(faster, 0.9f, 1.15f), able);
        return (Math.Max(0, needs - Way(his.SpeedFrom, 1)), Math.Max(0, needs - Way(usual, able / grip)));

        float Way(float speed, float share) => Math.Max(0, (speed * speed) - (his.SpeedUntil * his.SpeedUntil)) / (2 * his.Slows(_length) * share);
    }

    /// <summary>What is left of the grip he had in the laps that we know. Never more than then: from a lighter car nobody asks more.</summary>
    private static float GripOf(RaceState race, LapRecord? on)
    {
        const float litre = 0.0005f, lap = 0.002f, degree = 0.004f, coldTyres = 0.95f, dampRoad = 0.9f;
        if (on is not { } then) return 1;
        var grip = 1 - (litre * More(race.Frame.Player.FuelLitres, then.FuelLeft)) - (lap * More(race.Tyres.Laps, then.TyreLaps)) - (degree * More(race.Frame.Weather.TrackTemp, then.TrackTemp));
        if (race.Laps[race.Me].All is [.., var last] && (last.Marks & LapMarks.Out) != 0) grip *= coldTyres;
        // The first drops, or a road that is still drying: nobody calls it wet yet.
        if (race.Frame.Weather.Wetness >= 2 && then.Wetness < 2) grip *= dampRoad;
        return Math.Max(Weakest, grip);

        // Unknown counts as unchanged.
        static float More(float now, float then) => now > then ? now - then : 0;
    }

    // ---- when he will be there ----

    private float SecondsTo(RaceState race, TargetLap target, float here, in Cue cue)
    {
        const float soon = 2, crawls = 5, pullMost = 6, brakesMost = -12;
        var (speed, metres) = (Math.Max(crawls, race.Frame.Player.Speed), cue.Way * _length);
        // Far away the target's clock is good enough, slowed down to the pace of the driver.
        if (metres > speed * soon) return Between(target, here, cue.Place) * Math.Clamp(target.SpeedAt(here) / speed, 0.5f, 3);
        // Close by his own speed and how it changes: the target's clock alone would be off by hundredths at the end.
        var pull = Math.Clamp(PullOf(race.Track.Trace), brakesMost, pullMost);
        var atPlace = (speed * speed) + (2 * pull * metres);
        return atPlace > 1 ? 2 * metres / (speed + MathF.Sqrt(atPlace)) : metres / speed;
    }

    /// <summary>Seconds the target needs from one place to the next one.</summary>
    private static float Between(TargetLap target, float from, float to)
    {
        var seconds = target.SecondsAt(to - MathF.Floor(to)) - target.SecondsAt(from - MathF.Floor(from));
        return seconds < 0 ? seconds + target.Time : seconds;
    }

    /// <summary>m/s2 over the last moment. The game's own number would also feel the hill.</summary>
    private static float PullOf(TrackTrace trace)
    {
        const double moment = 0.15;
        for (var i = trace.Count - 2; i >= trace.First; i--)
        {
            if (trace[i + 1].Is(TraceMarks.Gap)) return 0;
            var passed = trace.Last.Time - trace[i].Time;
            if (passed >= moment) return (trace.Last.Speed - trace[i].Speed) / (float)passed;
        }
        return 0;
    }
}
