using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// When the race ends for the player. A timed race ends when the overall leader crosses the line for the first time after
/// the clock reached zero; everybody else finishes at their next crossing. A lap limit counts too, whichever comes first.
/// Stops the leader still needs count too: <see cref="StrategyDesk.OwedFor"/> and <see cref="StrategyDesk.PitLoss"/>, one frame old.
/// iRacing shows the chequered flag up to 7 s before the leader crosses the line: a car that crosses in that time has not finished.
/// </summary>
public sealed class RaceFinish : RaceModule
{
    /// <summary>Below this chance the second number is shown too, at once below Open; from SureOfLastLap on it is the last lap; a number with less than NoChance is left out.</summary>
    private const double Sure = 0.85, Open = 0.7, SureOfLastLap = 0.95, NoChance = 0.03;
    /// <summary>Another number takes over after it has been the most likely one for so many seconds, or at once when it is so many times as likely: a total that jumps to and fro helps nobody.</summary>
    private const double Patience = 120, Clearly = 3;
    /// <summary>So many different races of the leader are played, and at most so many numbers above and below the mean are looked at.</summary>
    private const int Runs = 40, Widest = 200;
    /// <summary>Seconds: a stint and the loss of a stop while nobody of the class has shown them yet.</summary>
    internal const float UsualStint = 3000;
    private const double UsualLoss = 65;
    /// <summary>What a stop takes even when only a drop of fuel is missing, as a share of a full one; what a car takes at least that has come in, needed or not, as a share of a tank; and seconds that nobody knows of every stop.</summary>
    private const double ShortStop = 0.43, AnyStop = 0.5, StopNoise = 12;
    /// <summary>Share of a lap that a car on dry tyres still gains until the track is dry. One step of wetness takes at least DryingStep seconds, and until then the pace may be wrong by WetDoubt.</summary>
    private const double DampGain = 0.02, DryingStep = 400, WetDoubt = 0.03;
    /// <summary>Chance per lap of damage that takes minutes to repair. With it every number said before is wrong.</summary>
    internal const float Repairs = 0.006f;
    /// <summary>After so many laps out of sight a car does not race any more as far as we know. When it comes back everything is known again.</summary>
    private const double LongAway = 1.5;
    /// <summary>So many seconds after the line the game may not have said yet that the race of a car is over.</summary>
    private const double JustOver = 2;
    private readonly (double Distance, double At)[] _seen = new (double, double)[Frame.MaxCars];
    private readonly Plan[] _plans = new Plan[Frame.MaxCars];
    /// <summary>What is usual in every class so far, collected anew at every look.</summary>
    private readonly Dictionary<int, Usual> _classes = [];
    /// <summary>What came out of every race that was played: laps of the winner, how far the player was at that moment, and how wrong that may be.</summary>
    private readonly (double Winner, double Mine, double Spread)[] _runs = new (double, double, double)[Runs];
    /// <summary>When to look again, the session time at which the clock runs out, and when each of the two numbers on show was the right one for the last time.</summary>
    private double _next, _zero, _fitted, _otherFitted;
    /// <summary>No second number is likely enough to be shown.</summary>
    private Steady<bool> _alone;

    public RaceFinish(RaceState race) : base(race) => Reset();

    /// <summary>Laps the player will most likely have done at the finish, -1 when unknown. Another number has to be more likely for two minutes before it is shown.</summary>
    public int LapsTotal { get; private set; }
    /// <summary>The next most likely number, with the same patience, equal to <see cref="LapsTotal"/> when only an accident could change it.</summary>
    public int LapsTotalOther { get; private set; }
    /// <summary>
    /// The largest number that is still reached with a chance of more than 3%. Fuel and energy are planned for this one: the
    /// extra lap costs a second, running dry costs the race. On a wet track it counts with one that dries. In a race over laps it
    /// is known before the other two.
    /// </summary>
    public int LapsTotalSafe { get; private set; }
    /// <summary>Chance that <see cref="LapsTotal"/> is right, 0..1. Far from the end it is never near 1: a repair can still come.</summary>
    public float Certainty { get; private set; }
    /// <summary>Laps still to drive including the rest of this one, as a decimal number. NaN when unknown.</summary>
    public float LapsToGo { get; private set; }
    /// <summary>Seconds until the player crosses the line for the last time.</summary>
    public float SecondsToGo { get; private set; }
    /// <summary>The car that ends the race, -1 when unknown.</summary>
    public int Leader { get; private set; }
    /// <summary>The player is on the last lap.</summary>
    public bool LastLap { get; private set; }
    /// <summary>By the likeliest number the flag falls at the end of this lap: nobody comes in any more. The laps to go may be a second old.</summary>
    internal bool EndsWithThisLap => LapsToGo <= 1.05f - Frame.PlayerCar.LapFraction;
    /// <summary>The player has taken the flag.</summary>
    public bool Finished { get; private set; }

    public override void Reset()
    {
        Array.Fill(_seen, (double.NaN, double.NaN));
        Array.Clear(_plans);
        (_next, _zero, _fitted, _otherFitted, _alone) = (0, double.NaN, 0, 0, default);
        (Leader, Finished) = (-1, false);
        Know(-1);
    }

    public override void Forget(int car) => _seen[car] = (double.NaN, double.NaN);

    public override void Update()
    {
        if (!Race.Session.IsRace) return;
        var me = Race.Me;
        if (Finished) CorrectTotal(me);
        else if (me >= 0 && Race.Laps[me].Finished) Finish(me);
        else
        {
            if (Race.Now >= _next)
            {
                _next = Race.Now + 1;
                Look();
                Forecast(me);
            }
            // In every frame: whoever compares it with the fuel must not be a second behind.
            if (LapsTotal > 0 && me >= 0 && Frame.Cars[me].InWorld) LapsToGo = (float)Math.Max(0, LapsTotal - Frame.Cars[me].RaceDistance);
        }
    }

    private void Finish(int me)
    {
        Finished = true;
        var (laps, part) = (Math.Floor(_seen[me].Distance), _seen[me].Distance % 1);
        // The game may say it a moment after the line.
        if (!double.IsNaN(laps)) Know((int)laps + (part < 0.1 ? 0 : 1));
        (LapsToGo, SecondsToGo) = (0, 0);
        Race.Events.Add(RaceEventKind.PlayerFinished, me, lap: LapsTotal);
    }

    /// <summary>Some seconds after the flag the last lap is in the book, with the number the game gave it.</summary>
    private void CorrectTotal(int me)
    {
        if (me >= 0 && Race.Laps[me].All is [.., var last] && last.EndedAt > Race.Session.WonAt - 2) (LapsTotal, LapsTotalOther, LapsTotalSafe, Certainty) = (last.Number, last.Number, last.Number, 1);
    }

    private void Know(int total)
    {
        (LapsTotal, LapsTotalOther, LapsTotalSafe, Certainty) = (total, total, total, total < 0 ? float.NaN : 1);
        (LapsToGo, SecondsToGo, LastLap) = (float.NaN, float.NaN, false);
    }

    /// <summary>
    /// How far every car is, in laps, with the running one as a share of its time: half way round is not half of the lap time.
    /// In the formation lap all are at the line: that is where the race will begin.
    /// </summary>
    private void Look()
    {
        _classes.Clear();
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            // Behind some laps a float has no room any more for the hair before the line.
            if (sample.InWorld) _seen[car] = (Race.Session.Phase < SessionPhase.Racing ? 0 : sample.LapsCompleted + sample.Miscount + (double)Race.Curves.ShareOfLap(car, sample.LapFraction), sample.SeenAt);
            else if (sample.LapsCompleted > _seen[car].Distance) _seen[car] = (sample.LapsCompleted, Frame.SessionTime);
            _plans[car] = Info.Driver(car) is { IsPaceCar: false, IsSpectator: false } driver ? PlanOf(car, driver) : default;
        }
    }

    private void Forecast(int me)
    {
        var mine = me < 0 ? default : _plans[me];
        if (!mine.IsRacing) Know(-1);
        if (!double.IsNaN(Race.Session.WonAt))
        {
            if (mine.IsRacing) AfterTheWinner(mine);
            return;
        }
        var (left, limit) = (SecondsLeft(), LapLimit);
        if (double.IsNaN(left) && limit < int.MaxValue) left = double.PositiveInfinity;
        Leader = double.IsNaN(left) ? -1 : LeaderAt(left, limit);
        if (Leader < 0)
        {
            Know(-1);
            if (mine.IsRacing && double.IsInfinity(left)) BeforeAnyLap(me, limit);
            return;
        }
        var first = _plans[Leader];
        // Over the line with the clock at zero or all laps done: LMU and rFactor 2 say one timing table later that he has finished.
        // Until then nothing changes, or he would seem to need another lap.
        if ((left == 0 || first.Distance >= limit) && first.Distance % 1 * first.Pace < JustOver) return;
        if (!(mine.Pace > 0))
        {
            // The number of laps still holds. How long they take nobody knows without a pace: the last number would stand still.
            SecondsToGo = float.NaN;
            return;
        }
        Play(first, mine, Leader == me, left, limit);
        Choose(least: Math.Max((int)Math.Floor(mine.Distance), 0) + 1);
        Certainty *= (float)Math.Exp(-Repairs * (LapsTotal - mine.Distance));
        LastLap = LapsTotal == Math.Floor(mine.Distance) + 1 && Certainty >= SureOfLastLap;
        CountDown(mine);
    }

    /// <summary>The next time at the line is the last one.</summary>
    private void AfterTheWinner(in Plan mine)
    {
        LapsTotal = LapsTotalOther = LapsTotalSafe = Math.Max(0, (int)Math.Floor(mine.Distance)) + 1;
        (Certainty, LastLap) = (1, true);
        CountDown(mine);
    }

    /// <summary>A race over laps before anybody knows a lap time: nobody drives more than all of them, and only the fastest class will certainly do that.</summary>
    private void BeforeAnyLap(int me, int limit)
    {
        LapsTotalSafe = limit;
        var mine = Info.Driver(me)!;
        foreach (var other in Info.Drivers)
            if (other is { IsPaceCar: false, IsSpectator: false } && other.ClassId != mine.ClassId && other.ClassSpeed >= mine.ClassSpeed) return;
        (LapsTotal, LapsTotalOther, Certainty) = (limit, limit, (float)Math.Exp(-Repairs * limit));
        CountDown(_plans[me]);
    }

    private void CountDown(in Plan mine)
    {
        LapsToGo = (float)(LapsTotal - mine.Distance);
        // The way to the line is known to the metre. The half lap that a tank must last beyond a clock would be one stop too many here, for whoever
        // has filled just enough. And on the last lap nobody comes in any more, however long he has been out.
        var driving = LapsToGo * mine.Pace;
        var stops = LapsToGo > 1 || mine.InLane > 0 ? Lost(mine, driving - (mine.Pace / 2), 0, out _) : 0;
        SecondsToGo = (float)Math.Max(0, driving + stops);
    }

    private int LapLimit => Frame.LapLimit > 0 ? Frame.LapLimit : int.MaxValue;

    /// <summary>
    /// The formation lap comes before the clock starts. After the green flag games have moments without a clock, and after
    /// zero they show another one or none.
    /// </summary>
    private double SecondsLeft()
    {
        var session = Race.Session;
        if (session.Phase < SessionPhase.Racing) return session.TimeLimit;
        if (session.Phase > SessionPhase.Racing) return 0;
        if (session.TimeLeft < double.PositiveInfinity) _zero = Frame.SessionTime + session.TimeLeft;
        else if (double.IsNaN(_zero)) _zero = session.GreenAt + session.TimeLimit;
        return Math.Max(0, _zero - Frame.SessionTime);
    }

    // ---- the chances of all numbers ----

    /// <summary>
    /// Plays the leader's race with a number of paces, each as likely as the others. For each of them the end of the race is
    /// known, and with it how far the player is then. The leader himself is on his last lap when the clock runs out.
    /// </summary>
    private void Play(in Plan first, in Plan mine, bool leading, double left, int limit)
    {
        for (var run = 0; run < Runs; run++)
        {
            var dry = DryShare(run, left);
            var (winner, end) = ((double)limit, left);
            if (!leading) winner = EndOf(first.WhenDry(dry), left, limit, Bell((run + 0.5) / Runs), out end);
            _runs[run] = double.IsInfinity(end) ? (limit, limit - 0.5, 0.01) : (winner, mine.Distance + LapsIn(mine.WhenDry(dry), end, out var spread), spread);
        }
    }

    /// <summary>
    /// Nobody knows how long a track stays wet: in half of the races it dries, each time at another moment, in all of them when it
    /// is drying already, in none while it gets wetter. On a track that is nearly dry wet tyres come off soon.
    /// </summary>
    private double DryShare(int run, double left)
    {
        var (wetness, trend) = (Frame.Weather.Wetness, Race.Weather.Track);
        if (wetness == 0 || trend == TrackTrend.GettingWetter) return 0;
        if (wetness < 3) return 1;
        // Steps of the golden section spread the moments evenly and do not go along with the paces.
        var from = ((wetness - 3) * DryingStep / Math.Max(1, left)) + (run * 0.6180339887 % 1 * (trend == TrackTrend.Drying ? 1 : 2));
        return Math.Max(0, 1 - from);
    }

    /// <summary>The chance that the player has done no more than so many laps at the flag. Nobody drives more than the winner: who could would be the winner.</summary>
    private double AtMost(int laps)
    {
        var chance = 0.0;
        foreach (var (winner, mine, spread) in _runs) chance += laps >= winner ? 1 : Chance((laps - mine) / spread);
        return chance / Runs;
    }

    /// <param name="least">Smaller numbers are impossible by now.</param>
    private void Choose(int least)
    {
        var mean = 0.0;
        foreach (var (winner, mine, _) in _runs) mean += Math.Min(winner, mine) / Runs;
        var likely = Math.Max(least, (int)mean);
        var laps = likely;
        while (laps > least && laps > likely - Widest && AtMost(laps - 1) > NoChance) laps--;
        (int Laps, double Chance) best = (0, 0), second = (0, 0), shown = (LapsTotal, 0), other = (LapsTotalOther, 0);
        for (var below = laps > least ? AtMost(laps - 1) : 0; below < 1 - NoChance && laps < likely + Widest; laps++)
        {
            var next = (Laps: laps, Chance: AtMost(laps) - below);
            below += next.Chance;
            if (laps == LapsTotal) shown = next;
            if (laps == LapsTotalOther) other = next;
            if (next.Chance > best.Chance) (best, second) = (next, best);
            else if (next.Chance > second.Chance) second = next;
            LapsTotalSafe = laps;
        }
        if (best.Laps == shown.Laps || best.Chance > shown.Chance * Clearly || Race.Now - _fitted > Patience) _fitted = Race.Now;
        else (best, second) = (shown, best);
        // One lap more is often about as likely as one lap less: without patience the two would take turns every few seconds, or come and go.
        if (other.Laps == second.Laps || other.Laps == best.Laps || second.Chance > other.Chance * Clearly || Race.Now - _otherFitted > Patience) _otherFitted = Race.Now;
        else second = other;
        _alone.Take(best.Chance >= Sure, Race.Now, best.Chance is >= SureOfLastLap or < Open ? 0 : Patience, out _);
        (LapsTotal, LapsTotalOther, Certainty) = (best.Laps, _alone.Value || second.Laps == 0 ? best.Laps : second.Laps, (float)best.Chance);
    }

    /// <summary>Who will be the first to have done all laps of the race. A car that is laps down cannot be it, whatever its numbers say.</summary>
    private int LeaderAt(double left, int limit)
    {
        var plans = _plans.AsSpan(0, Frame.CarCount);
        var farthest = double.NegativeInfinity;
        foreach (ref readonly var plan in plans)
            if (plan.Pace > 0) farthest = Math.Max(farthest, plan.Distance);
        var (leader, laps, soonest) = (-1, 0.0, 0.0);
        for (var car = 0; car < plans.Length; car++)
        {
            if (!(plans[car].Pace > 0) || plans[car].Distance < farthest - 2) continue;
            var last = EndOf(plans[car], left, limit, 0, out var seconds);
            if (last > laps || (last == laps && seconds < soonest)) (leader, laps, soonest) = (car, last, seconds);
        }
        return leader;
    }

    // ---- the race of one car ----

    /// <summary>
    /// What decides how far a car gets. Pace in seconds per lap, NaN when unknown and 0 for a car that does not race (any more).
    /// Stint and Fresh in seconds: a full tank, and what is left of this one. Owed: full tanks still needed when the strategist knows it.
    /// Gain: how much of a lap it would be faster on a dry track. KnowsTank: stint and fresh are those of the player's own tank.
    /// </summary>
    private readonly record struct Plan(double Distance, double Pace, double Doubt, double Noise, double Stint, double Fresh, double Loss, double InLane, float Owed, double Gain, bool KnowsTank)
    {
        public bool IsRacing => Pace != 0;

        /// <summary>The same race when the track is dry for this share of it.</summary>
        public Plan WhenDry(double share) => this with { Pace = Pace * (1 - (share * Gain)) };
    }

    /// <summary>The lap with which this car ends the race when it leads, and in how many seconds. Luck in standard deviations, positive = slower.</summary>
    private static double EndOf(in Plan plan, double left, int limit, double luck, out double seconds)
    {
        var endless = double.IsInfinity(left);
        var lost = Lost(plan, endless ? (limit - plan.Distance) * plan.Pace : left, luck, out _);
        var laps = endless ? limit : Math.Min(limit, Math.Floor(plan.Distance + ((left - lost) / plan.Pace)) + 1);
        laps = Math.Max(laps, Math.Floor(plan.Distance) + 1);
        seconds = Math.Max(0, ((laps - plan.Distance) * plan.Pace) + lost);
        return laps;
    }

    /// <summary>Laps this car drives in so many seconds, and their standard deviation.</summary>
    private static double LapsIn(in Plan plan, double seconds, out double spread)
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
    private static double Lost(in Plan plan, double seconds, double luck, out double spread)
    {
        var stops = Math.Max(plan.InLane > 0 ? AnyStop : 0, !float.IsNaN(plan.Owed) ? plan.Owed : TanksFor(plan, seconds));
        var stopping = Stopping(plan, stops);
        var laps = Math.Max((seconds - stopping) / plan.Pace, 0.05);
        var driving = 1.4 * plan.Noise * Math.Pow(laps, 0.68);
        spread = Math.Sqrt((driving * driving) + (plan.Doubt * laps * plan.Doubt * laps) + (StopNoise * StopNoise * Math.Ceiling(stops)));
        return stopping + (luck * spread);
    }

    private static double Stopping(in Plan plan, double stops) => Math.Max(0, (plan.Loss * ((ShortStop * Math.Ceiling(stops)) + ((1 - ShortStop) * stops))) - plan.InLane);

    /// <summary>
    /// Full tanks still needed: 1.3 = one full stop and a short one. A stop that the player needs only for the lap it would cost him is none: he drives on,
    /// and has that lap to drive. With the shorter number nobody would tell him that his tank does not last.
    /// </summary>
    private static double TanksFor(in Plan plan, double seconds)
    {
        var tanks = (seconds + (plan.Pace / 2) - plan.Fresh) / plan.Stint;
        if (!plan.KnowsTank || !(tanks > 0)) return tanks;
        var (full, laps) = (Math.Ceiling(tanks) - 1, Math.Floor(plan.Distance + ((seconds - Stopping(plan, tanks)) / plan.Pace)) + 1 - plan.Distance);
        return laps * plan.Pace <= plan.Fresh + (full * plan.Stint) ? full : tanks;
    }

    /// <summary>
    /// A car out of sight goes on at its pace: it blinks, or it is too far away for iRacing to send it, and then only its
    /// counted laps arrive. Without another lap it does not get beyond the next line.
    /// </summary>
    private Plan PlanOf(int car, DriverEntry driver)
    {
        var usual = UsualOf(driver.ClassId);
        var pace = PaceOf(car, driver, usual, out var doubt);
        var (distance, at) = _seen[car];
        var away = Frame.SessionTime - at;
        if (!(away < LongAway * (pace > 0 ? pace : 120))) return default;
        if (away > 1 && pace > 0) distance = Math.Min(distance + (away / pace), Math.Floor(distance) + 0.999);

        var (pits, stint, loss) = (Race.Pits[car], usual.Stint, usual.Loss);
        var fresh = pits.StintLaps < 0 ? stint / 2 : stint - ((pits.StintLaps + distance - Math.Floor(distance)) * pace);
        var knowsTank = car == Race.Me && TakeOwnTank(pace, ref stint, ref fresh);
        var owed = car == Race.Me ? float.NaN : Race.Strategy.OwedFor(car, (float)LapsAsLeader(distance, pace));
        // iRacing can show wet tyres for hours that a car does not have. Then the tyre book knows better.
        var onWets = Race.Pace[car].Tyre == TyreKind.Wet && !(Race.Tyres.Kind(car) == TyreKind.Dry && TyreMark.KindOf(Frame.Cars[car].Tyre) == TyreKind.Wet);
        return new Plan(distance, pace, doubt, Race.Pace[car].Noise is > 0 and var noise ? noise : pace * 0.006, stint, Math.Max(0, fresh), loss,
            pits is { Visiting: true, LaneSeconds: > 0 } ? Math.Min(pits.LaneSeconds, loss) : 0, owed,
            onWets ? PaceBook.DryGain : Frame.Weather.IsWet ? DampGain : 0, knowsTank);
    }

    /// <summary>
    /// Laps a car still drives when it is the one that ends the race. What it needs for them says nothing about our own forecast, and that is the
    /// point: asked for the race that is forecast, a leader who is short of fuel needs a stop in the longer race and leads it no more, and needs
    /// none in the shorter one. In a recorded race the number of laps jumped to and fro every second, and the last lap was told one lap too early.
    /// </summary>
    private double LapsAsLeader(double distance, double pace) =>
        (SecondsLeft() is var left && double.IsFinite(left) ? Math.Min(LapLimit, Math.Floor(distance + (left / pace)) + 1) : LapLimit) - distance;

    /// <summary>
    /// Order of trust: the car's own laps, even a single one, its class today, its class here in an earlier session, the game's
    /// reference lap. NaN when there is none of them: LMU and rFactor 2 have no reference lap, and the first lap of a race contains
    /// the start and says nothing.
    /// Doubt is how many seconds per lap it may be wrong.
    /// </summary>
    private double PaceOf(int car, DriverEntry driver, in Usual usual, out double doubt)
    {
        var pace = Race.Pace[car];
        var known = pace.Forecast;
        // More than nineteen laps are not behind it: the older ones hardly count any more.
        doubt = pace.Noise / Math.Sqrt(Math.Clamp(pace.CleanLaps, 1, 19));
        if (!(known > 0))
        {
            known = pace.Early > 0 ? pace.Early : usual.Pace;
            doubt = known * 0.01;
        }
        if (!(known > 0))
        {
            known = Race.Pace.Beforehand(driver, out var isLearned);
            doubt = known * (isLearned ? 0.01 : 0.025);
        }
        // Nobody knows how long a track stays wet.
        if (Frame.Weather.IsWet) doubt = Math.Max(doubt, known * WetDoubt);
        return known;
    }

    /// <summary>The player's fuel and energy, whichever runs out first. False when they are not known.</summary>
    private bool TakeOwnTank(double pace, ref double stint, ref double fresh)
    {
        var (full, now) = (double.PositiveInfinity, double.PositiveInfinity);
        foreach (var plan in (ReadOnlySpan<ResourcePlan>)[Race.Fuel, Race.Energy])
            if (plan is { Available: true, PerLap: > 0, Capacity: > 0 }) (full, now) = (Math.Min(full, plan.Capacity / plan.PerLap), Math.Min(now, plan.Level / plan.PerLap));
        if (double.IsInfinity(full)) return false;
        (stint, fresh) = (full * pace, now * pace);
        return true;
    }

    /// <param name="Pace">Seconds per lap of a normal car of the class, NaN when unknown.</param>
    /// <param name="Stint">Seconds that a full tank lasts.</param>
    /// <param name="Loss">Seconds that a full stop costs.</param>
    private readonly record struct Usual(float Pace, double Stint, double Loss);

    /// <summary>
    /// How long a full tank lasts in this class: the longest stint of every car, the running one included, and of these the middle
    /// one. It is believed once half of the cars have come in for fuel: the first ones have damage and say nothing about it, and in
    /// changing weather all come for tyres. And what a full stop costs: the strategist's number, else the usual time in the lane.
    /// Braking, starting and cold tyres cost as much as the road beside the lane, within two seconds in two recorded races.
    /// </summary>
    private Usual UsualOf(int classId)
    {
        if (_classes.TryGetValue(classId, out var known)) return known;
        Span<float> stints = stackalloc float[Frame.MaxCars], lanes = stackalloc float[Frame.MaxCars * 2];
        var (stintCount, laneCount, emptied) = (0, 0, 0);
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (Info.Driver(car)?.ClassId != classId || !_plans[car].IsRacing) continue;
            var pits = Race.Pits[car];
            var (from, longest, isEmptied) = (pits.Complete ? Race.Session.GreenAt : double.NaN, 0f, 0);
            foreach (ref readonly var stop in pits.Stops)
            {
                if (stop.DriveThrough) continue;
                if (stop.EnteredAt - from > longest && TyreMark.KindOf(stop.TyreBefore) == TyreMark.KindOf(stop.TyreAfter)) (longest, isEmptied) = ((float)(stop.EnteredAt - from), 1);
                if (stop.LaneSeconds < 100 && laneCount < lanes.Length) lanes[laneCount++] = stop.LaneSeconds;
                from = stop.EnteredAt + stop.LaneSeconds;
            }
            if (Frame.SessionTime - from > longest) longest = (float)(Frame.SessionTime - from);
            if (longest > 0) stints[stintCount++] = longest;
            emptied += isEmptied;
        }
        stints[..stintCount].Sort();
        lanes[..laneCount].Sort();
        var stint = stintCount == 0 ? UsualStint : stints[stintCount / 2];
        return _classes[classId] = new Usual(Race.Pace.ClassGuess(classId), emptied >= 3 && emptied * 2 >= stintCount ? stint : Math.Max(UsualStint, stint),
            Race.Strategy.PitLoss is { IsKnown: true, Value: > 0 } told ? told.Value : laneCount < 3 ? UsualLoss : lanes[laneCount / 2]);
    }

    // Logistic instead of normal: one formula each way, and rare big surprises are more likely, as in real races.
    private static double Chance(double deviations) => 1 / (1 + Math.Exp(-1.7 * deviations));

    private static double Bell(double chance) => Math.Log(chance / (1 - chance)) / 1.7;
}
