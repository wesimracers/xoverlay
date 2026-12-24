using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// When the race ends for the player. A timed race ends when the overall leader crosses the line for the first time after
/// the clock reached zero; everybody else finishes at their next crossing. A lap limit counts too, whichever comes first.
/// Stops the leader still needs count too: <see cref="StrategyDesk.PlanOf"/> and <see cref="StrategyDesk.PitLoss"/>, one frame old.
/// iRacing shows the chequered flag up to 7 s before the leader crosses the line: a car that crosses in that time has not finished.
/// </summary>
public sealed class RaceFinish : RaceModule
{
    /// <summary>Below this chance the second number is shown too; from this one on it is the last lap; a number with less than NoChance is left out.</summary>
    private const double Sure = 0.85, SureOfLastLap = 0.95, NoChance = 0.03;
    /// <summary>Another number takes over only when it is so much more likely: a total that jumps to and fro helps nobody.</summary>
    private const double Better = 0.3;
    /// <summary>Different lap counts looked at, and different races of the leader.</summary>
    private const int Counts = 16, Runs = 40;
    /// <summary>A stint and the loss of a stop while nobody has shown them yet.</summary>
    private const double UsualStint = 3000, UsualLoss = 65;
    /// <summary>What a stop takes even when only a drop of fuel is missing, as a share of a full one; and seconds that nobody knows of every stop.</summary>
    private const double ShortStop = 0.43, StopNoise = 12;
    /// <summary>How much the pace of the rest of the race can differ from now on a wet track.</summary>
    private const float WetDoubt = 0.03f;
    /// <summary>Chance per lap of damage that takes minutes to repair. With it every number said before is wrong.</summary>
    private const double Repairs = 0.006;
    /// <summary>Seconds after which a player whose car is gone does not race any more as far as we know. When he comes back everything is known again.</summary>
    private const double LongAway = 180;
    /// <summary>So many seconds after the line the game may not have said yet that the race of a car is over.</summary>
    private const double JustOver = 2;
    /// <summary>A hair before the line a place is 1 as a float. For the pace curves 1 is the same as 0, and a lap that is not counted is not over.</summary>
    internal const float JustBefore = 0.9999999f;
    private readonly (double Distance, double At)[] _seen = new (double, double)[Frame.MaxCars];
    private readonly double[] _chances = new double[Counts];
    /// <summary>The chance of a smaller number than the first one looked at.</summary>
    private double _below;
    /// <summary>When to look again, and the session time at which the clock runs out.</summary>
    private double _next, _zero;

    public RaceFinish(RaceState race) : base(race) => Reset();

    /// <summary>Laps the player will most likely have done at the finish, -1 when unknown. It stays until another number is clearly more likely.</summary>
    public int LapsTotal { get; private set; }
    /// <summary>The next most likely number, equal to <see cref="LapsTotal"/> when only an accident could change it.</summary>
    public int LapsTotalOther { get; private set; }
    /// <summary>The largest number that is still reached with a chance of more than 3%. Fuel and energy are planned for this one: the extra lap costs a second, running dry costs the race.</summary>
    public int LapsTotalSafe { get; private set; }
    /// <summary>Chance that <see cref="LapsTotal"/> is right, 0..1. Far from the end it is never near 1: a repair can still come.</summary>
    public float Certainty { get; private set; }
    /// <summary>Laps still to drive including the rest of this one, as a decimal number. NaN when unknown.</summary>
    public float LapsToGo { get; private set; }
    /// <summary>Seconds until the player crosses the line for the last time.</summary>
    public float SecondsToGo { get; private set; }
    /// <summary>The car that ends the race, -1 when unknown.</summary>
    public int Leader { get; private set; }
    public float LeaderLapsToGo { get; private set; }
    /// <summary>The player is on the last lap.</summary>
    public bool LastLap { get; private set; }
    /// <summary>The player has taken the flag.</summary>
    public bool Finished { get; private set; }

    public override void Reset()
    {
        Array.Fill(_seen, (double.NaN, double.NaN));
        (_next, _zero, Leader, LeaderLapsToGo) = (0, double.NaN, -1, float.NaN);
        Finished = false;
        Know(-1);
    }

    public override void Forget(int car) => _seen[car] = (double.NaN, double.NaN);

    public override void Update()
    {
        if (!Race.Session.IsRace) return;
        var me = Race.Me;
        if (Finished) CorrectTotal(me);
        else if (me >= 0 && Race.Laps[me].Finished) Finish(me);
        else if (Race.Now >= _next)
        {
            _next = Race.Now + 1;
            Look();
            Forecast(me);
        }
    }

    private void Finish(int me)
    {
        Finished = true;
        var (laps, part) = (Math.Floor(_seen[me].Distance), _seen[me].Distance % 1);
        // The game may say it a moment after the line.
        if (!double.IsNaN(laps)) Know((int)laps + (part < 0.1 ? 0 : 1));
        (LapsToGo, SecondsToGo, LeaderLapsToGo) = (0, 0, 0);
        Race.Events.Add(RaceEventKind.PlayerFinished, me, lap: LapsTotal);
    }

    /// <summary>Some seconds after the flag the last lap is in the book, with the number the game gave it.</summary>
    private void CorrectTotal(int me)
    {
        if (me >= 0 && Race.Laps[me].All is [.., var last] && last.EndedAt > Race.Session.WonAt - 2) LapsTotal = LapsTotalOther = LapsTotalSafe = last.Number;
    }

    private void Know(int total)
    {
        (LapsTotal, LapsTotalOther, LapsTotalSafe, Certainty) = (total, total, total, total < 0 ? float.NaN : 1);
        (LapsToGo, SecondsToGo, LastLap) = (float.NaN, float.NaN, false);
    }

    /// <summary>
    /// How far every car is, in laps, with the running one as a share of its time: half way round is not half of the lap time.
    /// In the formation lap all are at the line: that is where the race will begin.
    /// A car out of sight goes on at its pace: it blinks, or it is too far away for iRacing to send it, and then only its
    /// counted laps arrive. Without another lap it does not get beyond the next line.
    /// </summary>
    private void Look()
    {
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (sample.InWorld) _seen[car] = (Race.Session.Phase < SessionPhase.Racing ? 0 : sample.LapsCompleted + ShareOfLap(car, sample.LapFraction), sample.SeenAt);
            else if (sample.LapsCompleted > _seen[car].Distance) _seen[car] = (sample.LapsCompleted, Frame.SessionTime);
        }
    }

    private double ShareOfLap(int car, float place)
    {
        place = Math.Min(place, JustBefore);
        var (gone, half, rest) = (Race.Curves.Seconds(car, 0, place).Value, Race.Curves.Seconds(car, 0, 0.5f).Value, Race.Curves.Seconds(car, 0.5f, 0).Value);
        var share = gone / (half + rest);
        return share is >= 0 and < 1 ? share : place;
    }

    private double DistanceOf(int car, double pace)
    {
        var (distance, at) = _seen[car];
        var away = Frame.SessionTime - at;
        return away < 1 ? distance : Math.Min(distance + (away / pace), Math.Floor(distance) + 0.999);
    }

    private void Forecast(int me)
    {
        var there = me >= 0 && Frame.SessionTime - _seen[me].At < LongAway;
        if (!there) Know(-1);
        if (!double.IsNaN(Race.Session.WonAt))
        {
            LeaderLapsToGo = 0;
            if (there) AfterTheWinner(me);
            return;
        }
        var left = SecondsLeft();
        var limit = Frame.LapLimit > 0 ? Frame.LapLimit : int.MaxValue;
        if (double.IsNaN(left) && limit < int.MaxValue) left = double.PositiveInfinity;
        Leader = double.IsNaN(left) ? -1 : LeaderAt(left, limit);
        if (Leader < 0)
        {
            LeaderLapsToGo = float.NaN;
            Know(-1);
            return;
        }
        var first = PlanOf(Leader);
        // Over the line with the clock at zero or all laps done: LMU and rFactor 2 say one timing table later that he has finished.
        // Until then nothing changes, or he would seem to need another lap.
        if ((left == 0 || first.Distance >= limit) && first.Distance % 1 * first.Pace < JustOver) return;
        LeaderLapsToGo = (float)(EndOf(first, left, limit, 0, out var end) - first.Distance);
        if (!there || PlanOf(me) is not { Pace: > 0 } mine) return;
        var done = (int)Math.Floor(mine.Distance);
        // Numbers around the likely one, never one that is too small already.
        var likely = Leader == me ? first.Distance + LeaderLapsToGo : mine.Distance + LapsIn(mine, end, out _);
        var least = Math.Max(done, 0) + 1;
        var from = Math.Max(least, (int)Math.Floor(likely) - (Counts / 2));
        Weigh(first, mine, Leader == me, left, limit, from, least);
        Choose(from);
        Certainty *= (float)Math.Exp(-Repairs * (LapsTotal - mine.Distance));
        LastLap = LapsTotal == done + 1 && done >= 0 && Certainty >= SureOfLastLap;
        CountDown(me, mine);
    }

    /// <summary>The next time at the line is the last one.</summary>
    private void AfterTheWinner(int me)
    {
        LapsTotal = LapsTotalOther = LapsTotalSafe = Math.Max(0, (int)Math.Floor(_seen[me].Distance)) + 1;
        (Certainty, LastLap) = (1, true);
        CountDown(me, PlanOf(me));
    }

    private void CountDown(int me, in Plan mine)
    {
        LapsToGo = (float)(LapsTotal - (Frame.Cars[me].InWorld ? Frame.Cars[me].RaceDistance : _seen[me].Distance));
        var driving = (LapsTotal - mine.Distance) * mine.Pace;
        SecondsToGo = mine.Pace > 0 ? (float)Math.Max(0, driving + Lost(mine, driving, 0, out _)) : float.NaN;
    }

    /// <summary>
    /// The formation lap comes before the clock starts. After the green flag games have moments without a clock, and after
    /// zero they show another one or none.
    /// </summary>
    private double SecondsLeft()
    {
        var session = Race.Session;
        if (session.Phase < SessionPhase.Racing) return session.TimeLimit;
        if (session.Phase > SessionPhase.Racing) return 0;
        if (!double.IsNaN(session.TimeLeft)) _zero = Frame.SessionTime + session.TimeLeft;
        else if (double.IsNaN(_zero)) _zero = session.GreenAt + session.TimeLimit;
        return Math.Max(0, _zero - Frame.SessionTime);
    }

    /// <summary>
    /// The chances of all lap counts. The leader's race is played with a number of paces, each as likely as the others; for each
    /// of them the end of the race is known, and with it how likely the player is on which lap.
    /// </summary>
    private void Weigh(in Plan first, in Plan mine, bool leading, double left, int limit, int from, int least)
    {
        _chances.AsSpan().Clear();
        _below = 0;
        for (var run = 0; run < Runs; run++)
        {
            var last = EndOf(first, left, limit, Bell((run + 0.5) / Runs), out var end);
            var (driven, spread) = leading ? (last - 0.5, 0.01) : (mine.Distance + LapsIn(mine, end, out var laps), laps);
            var before = from <= least ? 0 : Chance((from - 1 - driven) / spread);
            _below += before / Runs;
            for (var i = 0; i < Counts; i++)
            {
                // Nobody drives more laps than the winner: who could would be the winner.
                var below = from + i >= last ? 1 : Chance((from + i - driven) / spread);
                _chances[i] += Math.Max(0, below - before) / Runs;
                before = below;
            }
        }
    }

    private void Choose(int from)
    {
        var (best, second, safe, below) = (0, -1, 0, _below);
        for (var i = 0; i < Counts; i++)
        {
            if (1 - below > NoChance) safe = i;
            below += _chances[i];
            if (_chances[i] > _chances[best]) best = i;
        }
        var kept = LapsTotal - from;
        if (kept is >= 0 and < Counts && _chances[kept] > _chances[best] - Better) best = kept;
        for (var i = 0; i < Counts; i++)
            if (i != best && (second < 0 || _chances[i] > _chances[second])) second = i;
        (LapsTotal, LapsTotalSafe, Certainty) = (from + best, from + Math.Max(best, safe), (float)_chances[best]);
        LapsTotalOther = Certainty >= Sure ? LapsTotal : from + second;
    }

    // ---- the race of one car ----

    /// <summary>What decides how far a car gets. Pace in seconds per lap, Stint and Fresh in seconds: a full tank and what is left of this one.</summary>
    private readonly record struct Plan(double Distance, double Pace, double Doubt, double Noise, double Stint, double Fresh, double Loss, double InLane, float Owed);

    /// <summary>Whoever will have driven farthest when the clock is over. A car that is laps down cannot be it, whatever its numbers say.</summary>
    private int LeaderAt(double left, int limit)
    {
        var farthest = double.NegativeInfinity;
        for (var car = 0; car < Frame.CarCount; car++)
            if (Info.Driver(car) is { IsPaceCar: false, IsSpectator: false } && _seen[car].Distance > farthest) farthest = _seen[car].Distance;
        var (leader, best) = (-1, double.NegativeInfinity);
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (Info.Driver(car) is not { IsPaceCar: false, IsSpectator: false } || !(_seen[car].Distance > farthest - 2) || PlanOf(car) is not { Pace: > 0 } plan) continue;
            var distance = plan.Distance + LapsIn(plan, double.IsInfinity(left) ? (limit - farthest) * plan.Pace : left, out _);
            if (distance > best) (leader, best) = (car, distance);
        }
        return leader;
    }

    /// <summary>The lap with which this car ends the race when it leads, and in how many seconds. Luck in standard deviations, positive = slower.</summary>
    private double EndOf(in Plan plan, double left, int limit, double luck, out double seconds)
    {
        var endless = double.IsInfinity(left);
        var lost = Lost(plan, endless ? (limit - plan.Distance) * plan.Pace : left, luck, out _);
        var laps = endless ? limit : Math.Min(limit, Math.Floor(plan.Distance + ((left - lost) / plan.Pace)) + 1);
        laps = Math.Max(laps, Math.Floor(plan.Distance) + 1);
        seconds = Math.Max(0, ((laps - plan.Distance) * plan.Pace) + lost);
        return laps;
    }

    /// <summary>Laps this car drives in so many seconds, and their standard deviation.</summary>
    private double LapsIn(in Plan plan, double seconds, out double spread)
    {
        var lost = Lost(plan, seconds, 0, out spread);
        spread /= plan.Pace;
        return (seconds - lost) / plan.Pace;
    }

    /// <summary>
    /// Seconds that go to stops and bad luck while the race goes on for so long. A stop that is going on has cost a part of it already.
    /// The spread grows faster than the square root of the laps: slow laps come in groups, and a pace known from few laps is wrong
    /// on every lap. Measured on recorded races.
    /// </summary>
    private double Lost(in Plan plan, double seconds, double luck, out double spread)
    {
        // Full tanks still needed: 1.3 = one full stop and a short one.
        var stops = !float.IsNaN(plan.Owed) ? plan.Owed : Math.Max(0, (seconds + (plan.Pace / 2) - plan.Fresh) / plan.Stint);
        var stopping = Math.Max(0, (plan.Loss * ((ShortStop * Math.Ceiling(stops)) + ((1 - ShortStop) * stops))) - plan.InLane);
        var laps = Math.Max((seconds - stopping) / plan.Pace, 0.05);
        var driving = 1.4 * plan.Noise * Math.Pow(laps, 0.68);
        spread = Math.Sqrt((driving * driving) + (plan.Doubt * laps * plan.Doubt * laps) + (StopNoise * StopNoise * Math.Ceiling(stops)));
        return stopping + (luck * spread);
    }

    private Plan PlanOf(int car)
    {
        var classId = Info.Driver(car)?.ClassId ?? -1;
        var pace = PaceOf(car, classId, out var doubt);
        if (!(pace > 0)) return default;
        var pits = Race.Pits[car];
        var stint = StintOf(classId, pace);
        var distance = DistanceOf(car, pace);
        var age = pits.StintLaps < 0 ? stint / 2 : (pits.StintLaps + distance - Math.Floor(distance)) * pace;
        var rival = Race.Strategy.PlanOf(car);
        var owed = car == Race.Me && OwnStops() is >= 0 and var own ? own : rival.Trust == Trust.Unknown ? float.NaN : rival.StopsOwed;
        var noise = Race.Pace[car].Noise > 0 ? Race.Pace[car].Noise : pace * 0.006;
        return new Plan(distance, pace, doubt, noise, stint, Math.Max(0, stint - age), LossOf(classId), pits is { Visiting: true, LaneSeconds: > 0 } ? pits.LaneSeconds : 0, owed);
    }

    /// <summary>
    /// Order of trust: the car's own laps, even a single one, its class today, its class here in an earlier session, the game's
    /// reference lap. NaN when there is none of them: the first lap of a race contains the start and says nothing.
    /// Doubt is how many seconds per lap it may be wrong.
    /// </summary>
    private double PaceOf(int car, int classId, out double doubt)
    {
        var (pace, wet) = (Race.Pace[car], Frame.Weather.Wetness >= 3);
        var known = pace.Forecast;
        doubt = pace.Noise / Math.Sqrt(Math.Max(1, pace.CleanLaps));
        if (!(known > 0))
        {
            known = pace.Early > 0 ? pace.Early : Race.Pace.ClassGuess(classId);
            if (!(known > 0) && !wet) known = Race.Pace.Learned(classId);
            doubt = known * 0.01;
        }
        if (!(known > 0))
        {
            // Nobody drives the reference lap in traffic and with a full tank; on a wet track iRacing makes it slower by less than cars really lose.
            known = Info.Driver(car)?.ReferenceLap * (wet ? 1.08f : 1.04f) ?? float.NaN;
            doubt = known * 0.025;
        }
        // Nobody knows how long a track stays wet.
        if (wet) doubt = Math.Max(doubt, known * WetDoubt);
        return known;
    }

    /// <summary>Own fuel and energy are known exactly. -1 when they are not.</summary>
    private float OwnStops()
    {
        var most = -1f;
        foreach (var plan in (ReadOnlySpan<ResourcePlan>)[Race.Fuel, Race.Energy])
            if (plan is { Available: true, PerLap: > 0, Capacity: > 0 } && LapsToGo >= 0) most = Math.Max(most, Math.Max(0, ((LapsToGo * plan.PerLap) - plan.Level) / plan.Capacity));
        return most;
    }

    /// <summary>
    /// Seconds a full tank lasts: a long stint of the class so far (upper quarter). Cars that came in early with damage say
    /// nothing about it.
    /// </summary>
    private double StintOf(int classId, double pace)
    {
        Span<float> laps = stackalloc float[Frame.MaxCars * 2];
        var count = 0;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (Info.Driver(car)?.ClassId != classId || !Race.Pits[car].Complete) continue;
            var from = 0;
            foreach (var stop in Race.Pits[car].Stops)
            {
                if (stop.DriveThrough) continue;
                var stint = stop.Lap - from;
                from = stop.Lap;
                if (stint * pace > UsualStint * 0.6 && count < laps.Length) laps[count++] = stint;
            }
        }
        if (count < 3) return UsualStint;
        laps[..count].Sort();
        return laps[count * 3 / 4] * pace;
    }

    /// <summary>What a full stop costs: the strategist's number, else the time in the lane plus what braking and starting take.</summary>
    private double LossOf(int classId)
    {
        if (Race.Strategy.PitLoss is { IsKnown: true, Value: > 0 } known) return known.Value;
        Span<float> lanes = stackalloc float[Frame.MaxCars * 2];
        var count = 0;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (Info.Driver(car)?.ClassId != classId) continue;
            foreach (var stop in Race.Pits[car].Stops)
                if (stop is { DriveThrough: false, LaneSeconds: > 30 and < 100 } && count < lanes.Length) lanes[count++] = stop.LaneSeconds;
        }
        if (count < 3) return UsualLoss;
        lanes[..count].Sort();
        return lanes[count / 2] + 2;
    }

    // Logistic instead of normal: one formula each way, and rare big surprises are more likely, as in real races.
    private static double Chance(double deviations) => 1 / (1 + Math.Exp(-1.7 * deviations));

    private static double Bell(double chance) => Math.Log(chance / (1 - chance)) / 1.7;
}
