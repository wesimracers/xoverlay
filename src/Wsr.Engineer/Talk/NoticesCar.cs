using Wsr.Core.Doctor;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Flags that change what he has to do. A local yellow and a blue flag are on the screen: he sees them sooner than anybody can say it.
/// After the last one, once: the time to the winner of his class and what cost him the most of it, or how clearly he has won.
/// </summary>
internal sealed class FlagNotice() : Notice("flags")
{
    private const double BillIsNews = 150;
    private TrackFlags _seen;
    /// <summary>When he heard of the end of his race, NaN before that and when the bill has been told.</summary>
    private double _overAt;

    public override bool Counts => false;
    /// <summary>Many leave the car within seconds of the line. The time to the winner they hear in the talk about the race.</summary>
    public override bool InGarage => Waits is { Call: "flag.finish" };
    public override bool GameSaysIt(Remark remark) => remark.Call is not ("flag.last-lap" or "flag.finish" or "race.bill");
    public override bool AnyWords => false;

    public override void Reset() => (_seen, _overAt) = (TrackFlags.None, double.NaN);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        switch (happened.Kind)
        {
            case RaceEventKind.CautionStarted: Want(race, "flag.caution", 15); break;
            case RaceEventKind.CautionEnded: Want(race, "flag.green", 5); break;
            // Beside another car there may be no quiet place for a minute, and later on the lap it is still news.
            case RaceEventKind.LastLap when happened.Car == race.Me: Want(race, "flag.last-lap", Math.Max(45, LapTime(race) * 0.6)); break;
            case RaceEventKind.PlayerFinished: Want(race, "flag.finish", 60); break;
        }
    }

    public override void Look(RaceState race)
    {
        var flags = race.Frame.Flags;
        var fresh = flags & ~_seen;
        _seen = flags;
        if (race.Now - _overAt < BillIsNews && Waits is null && OtherOnTheBill(race) is >= 0 and var other && race.Laps[other].Finished) Want(race, "race.bill", BillIsNews, new(other));
        if (!IsRacing(race)) return;
        if ((fresh & TrackFlags.Red) != 0) Want(race, "flag.red", 10);
        else if ((fresh & TrackFlags.OneToGreen) != 0) Want(race, "flag.green-next", 20);
    }

    /// <summary>The winner, or the second when he has won himself.</summary>
    private static int OtherOnTheBill(RaceState race) => race.Standings.Mine is not { } mine ? -1 : mine.Rows is [{ Car: var first }, ..] && first != race.Me ? first : mine.Rows is [_, { Car: var second }, ..] ? second : -1;

    protected override void Over(RaceState race, Remark remark) => _overAt = remark.Call == "flag.finish" ? race.Now : remark.Call == "race.bill" ? double.NaN : _overAt;
}

/// <summary>A penalty when it is given, once more before the pits as long as it is not served, and when it is done.</summary>
internal sealed class PenaltyNotice() : Notice("penalties")
{
    private const float NewsFor = 45, BeforePits = 45, TooLate = 7;
    private const int Reminders = 2;
    private int _givenOn, _remindedOn, _reminders;
    private bool _repair;

    public override bool Counts => false;
    /// <summary>When it is given. That it is still open the game does not say again.</summary>
    public override bool GameSaysIt(Remark remark) => remark.Call != "flag.black";
    public override bool AnyWords => false;
    public override bool MayBeSilenced(Remark remark) => false;

    public override void Reset() => (_givenOn, _remindedOn, _reminders, _repair) = (-1, -1, 0, false);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || race.Me < 0) return;
        if (happened.Kind == RaceEventKind.PenaltyServed) Want(race, "penalty.served", 90, new(-1, Event: happened), urgency: 2);
        if (happened.Kind != RaceEventKind.PenaltyGiven) return;
        (_givenOn, _reminders) = (LapOf(race), 0);
        if (race.Status.LastPenalty(race.Me).Kind == PenaltyKind.Disqualified) Want(race, "flag.disqualified", 60);
        // In the crowd of the first lap he does not hear it: then it is told at the beginning of the second one.
        else Want(race, "penalty.given", race.Frame.PlayerCar.LapsCompleted < 1 ? LapTime(race) + NewsFor : NewsFor, new(-1, Event: happened), orElse: "flag.black");
    }

    public override void Look(RaceState race)
    {
        if (!IsRacing(race)) return;
        var status = race.Status[race.Me];
        // Who stands in the pits already is not called in: he hears of it when he drives off without the repair.
        var repair = status == CarStatus.MustRepair && !race.Pits[race.Me].InLane;
        if (repair && !_repair) (_givenOn, _reminders) = (LapOf(race), 0);
        if (repair && !_repair) Want(race, "flag.repair", NewsFor);
        _repair = repair;
        if (status is not (CarStatus.Penalty or CarStatus.MustRepair))
        {
            if (Waits is { Urgency: 0 }) Drop();
            return;
        }
        var lap = LapOf(race);
        // His stop waits for it, see StopNotice.
        var isUrgent = ServesFirst(race) && race.Strategy.CallsIn;
        if (race.Pits[race.Me].InLane || lap <= _givenOn || lap == _remindedOn || (_reminders >= Reminders && !isUrgent)) return;
        if (SecondsToPits(race) is not (> TooLate and < BeforePits and var seconds)) return;
        _remindedOn = lap;
        _reminders++;
        Want(race, repair ? "flag.repair" : "flag.black", seconds - TooLate, latest: seconds - (2 * TooLate));
    }
}

/// <summary>
/// Does it last to the flag? Only when no other stop is planned: before that the strategist has it in his plan. A number is told only when
/// the length of the race is sure. As long as one lap more is possible it is "tight": a lap that never comes must not cost him the race.
/// </summary>
internal sealed class FuelNotice() : Notice("fuel")
{
    private enum Outlook : byte { Unknown, Enough, ToSpare, Tight, Short }

    private const float Missing = 0.3f, Spare = 0.5f, Worse = 0.5f;
    /// <summary>Share of every lap to go. With less to save there is time, and until then the length of the race gets surer.</summary>
    private const float WorthSaving = 0.03f;
    private const int AgainAfter = 5, EnoughLaps = 5;
    /// <summary>Seconds. The forecast of the last lap can jump to and fro for a moment.</summary>
    private const double Settled = 40;
    private Outlook _outlook;
    private double _since;
    private float _short;
    private int _shortOn, _lowOn;

    public override bool MayBeSilenced(Remark remark) => remark.Urgency > 2;

    public override void Reset() => (_outlook, _since, _short, _shortOn, _lowOn) = (Outlook.Unknown, 0, 0, -1, -1);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || !IsRacing(race)) return;
        if (happened.Kind == RaceEventKind.PitExited) (_outlook, _short, _shortOn) = (Outlook.Unknown, 0, -1);
        if (happened.Kind != RaceEventKind.TankLow || race.Pits[race.Me].InLane || LapOf(race) - _lowOn < AgainAfter) return;
        // With a stop in the plan before the tank is dry this is no news, and when it is dry on the next lap he is called in. Without any stop the finish counts.
        var (left, plan) = (race.Scarcer.LapsLeft, race.Strategy.Plan);
        if (race.Finish.LapsToGo <= left || race.Scarcer.RunsDry(toTheLastDrop: false) || plan is { Stops.Count: 0 } || (plan is { Stops: [var next, ..] } && next.Lap <= LapOf(race) + left)
            || race.Strategy.Window is { First: > 0 and var first } && first <= LapOf(race)) return;
        Want(race, Name(race, "fuel.low", "energy.low"), 90);
    }

    private static string Name(RaceState race, string fuel, string energy) => race.Energy.Limiting ? energy : fuel;

    public override void Look(RaceState race)
    {
        var plan = race.Scarcer;
        // "Save fuel, so we reach the flag": then the strategist has said it.
        if (!IsRacing(race) || race.Pits[race.Me] is { InLane: true } or { StintLaps: < 1 } || !plan.Available || plan.LapsKnown < EnoughLaps || race.Strategy.Plan is not { Stops.Count: 0 } || race.Strategy.Goal.Kind == GoalKind.Save)
        {
            _outlook = Outlook.Unknown;
            // Then he also waits to hear that it is enough.
            if (race.Strategy.Goal is { Kind: GoalKind.Save, Reason: GoalReason.SavingReachesTheFlag }) _shortOn = LapOf(race);
            if (Waits is not { Call: "fuel.low" or "energy.low" }) Drop();
            return;
        }
        var outlook = OutlookOf(race, plan);
        if (outlook != _outlook) (_outlook, _since) = (outlook, race.Now);
        if (race.Now - _since < Settled || outlook == Outlook.Enough) Drop();
        else if (outlook == Outlook.Short && (_shortOn < 0 || (LapOf(race) - _shortOn >= AgainAfter && -plan.Margin > _short + Worse))) Want(race, Name(race, "fuel.short", "energy.short"), AsLongAsTrue);
        else if (outlook == Outlook.Tight && _shortOn < 0) Want(race, Name(race, "fuel.tight", "energy.tight"), AsLongAsTrue);
        // Only as an answer to "short", and as urgent: until then he lifts and loses time.
        else if (outlook == Outlook.ToSpare && _shortOn >= 0) Want(race, Name(race, "fuel.good", "energy.good"), AsLongAsTrue, forecast: new(race.Finish.SecondsToGo + 60, Low: race.Pits[race.Me].RealStops), urgency: 2);
        else Drop();
    }

    private static Outlook OutlookOf(RaceState race, ResourcePlan plan)
    {
        if (!(plan.Margin < -Missing)) return plan.Margin > Spare ? Outlook.ToSpare : Outlook.Enough;
        // The margin counts the longest race that is still possible, and for a while longer than the forecast itself.
        var toGo = race.Finish.LapsToGo;
        var isSure = plan.LapsLeft - plan.Margin - toGo < 0.5f;
        // The use of every lap varies a little, and over many laps to go that adds up.
        var doubt = 2 * plan.Noise / plan.PerLap * MathF.Sqrt(Math.Max(1, toGo));
        return isSure ? plan.Margin < -float.MaxNumber(Missing, doubt) ? Outlook.Short : Outlook.Enough : -plan.Margin > WorthSaving * toGo ? Outlook.Tight : Outlook.Enough;
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Call is "fuel.low" or "energy.low") _lowOn = LapOf(race);
        // As long as no number was told, the first one is news.
        else (_short, _shortOn) = remark.Call is "fuel.good" or "energy.good" ? (0, -1) : (remark.Call is "fuel.short" or "energy.short" ? -race.Scarcer.Margin : 0, LapOf(race));
    }

    /// <summary>"Good to the end": he has come home without another stop.</summary>
    public override Verdict? Judge(RaceState race, Remark remark) =>
        race.Me < 0 ? null : race.Pits[race.Me].RealStops > remark.Forecast!.Value.Low ? false : race.Laps[race.Me].Finished ? true : null;
}

/// <summary>The air is out of a tyre, as LMU and rFactor 2 report it: once, and at once.</summary>
internal sealed class FlatTyreNotice() : Notice("damage")
{
    private bool _told;

    public override bool Counts => false;
    public override bool AnyWords => false;

    public override void Reset() => _told = false;

    public override void Look(RaceState race)
    {
        var isFlat = race.Me >= 0 && race.Frame.Player is { Driving: true } player && (player.Trouble & CarTrouble.FlatTyre) != 0 && !race.Laps[race.Me].Finished;
        _told &= isFlat;
        if (!isFlat || race.Pits[race.Me].InLane) Drop();
        else if (!_told) Want(race, "tyre.flat", AsLongAsTrue);
    }

    protected override void Over(RaceState race, Remark remark) => _told = true;
}

/// <summary>Is the car hurt? Asked by himself only when a stop is near and something has touched the car since the last one.</summary>
internal sealed class DamageNotice() : Notice("damage")
{
    private const int LapsBefore = 3;
    private int _toldFor;

    public override void Reset() => _toldFor = -1;

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Strategy.Plan is not { Stops: [var next, ..] })
        {
            Drop();
            return;
        }
        var (check, pits) = (race.Driving.Health, race.Pits[race.Me]);
        if (check.Trust == Trust.Unknown || check.SinceLap <= pits.LastStopLap || next.Lap - LapOf(race) > LapsBefore || _toldFor == pits.RealStops) Drop();
        else Want(race, "answer.damage", AsLongAsTrue, urgency: 3);
    }

    protected override void Over(RaceState race, Remark remark) => _toldFor = race.Pits[race.Me].RealStops;
}

/// <summary>The rules he made for himself before the race: read back when one is about to be broken, at most twice.</summary>
internal sealed class RuleNotice() : Notice("own-rules")
{
    /// <summary>For all tracks together; and how often he hears one of them.</summary>
    private const int MostRules = 64, MostTimes = 2;
    private const double Between = 600, Presses = 5;
    private const float OnHisBumper = 0.6f, NextToHim = 1.2f, BeforeTurn = 9, TooLate = 3;
    private readonly (int Times, double At)[] _told = new (int, double)[MostRules];
    private double _pressing;
    private bool _trouble;

    public override bool IsAboutTraffic => true;
    public override bool AnyWords => false;

    public override void Reset()
    {
        Array.Fill(_told, (0, double.NegativeInfinity));
        (_pressing, _trouble) = (double.NaN, false);
    }

    public override void Hear(RaceState race, in RaceEvent happened) => _trouble |= happened.Car == race.Me && happened.Kind is RaceEventKind.IncidentPoints or RaceEventKind.OffTrack or RaceEventKind.NearMiss;

    public override void Look(RaceState race)
    {
        var (rules, track) = (race.Settings.OwnRules, race.Info.Track.Key);
        if (!IsRacing(race))
        {
            Drop();
            return;
        }
        var presses = race.Relative.Ahead is [{ Role: RelativeRole.Rival or RelativeRole.SameClassOtherLap, Interval: < OnHisBumper }, ..];
        if (!presses) _pressing = double.NaN;
        else if (double.IsNaN(_pressing)) _pressing = race.Now;
        for (var i = 0; i < Math.Min(rules.Count, MostRules); i++)
        {
            var (times, at) = _told[i];
            if (times >= MostTimes || race.Now - at < Between || !rules[i].HoldsAt(track) || !IsAtStake(race, rules[i], out var lasts)) continue;
            Want(race, "rule.due", lasts, new(-1, Event: new RaceEvent { Number = i + 1 }, Rule: rules[i]));
            break;
        }
        _trouble = false;
    }

    private bool IsAtStake(RaceState race, OwnRule rule, out float lasts)
    {
        lasts = 30;
        var lap = LapOf(race);
        switch (rule.Kind)
        {
            case OwnRuleKind.CalmUntilLap: return lap <= rule.Value && (_trouble || race.Now - _pressing > Presses);
            case OwnRuleKind.CarefulFromPoints: return race.Incidents.Points >= rule.Value && (_trouble || race.Now - _pressing > Presses);
            case OwnRuleKind.StopNoLaterThanLap: return lap >= rule.Value - 1 && lap <= rule.Value && race.Pits[race.Me].RealStops == 0 && !race.Pits[race.Me].InLane;
            default:
                lasts = race.Track.CornerWith(rule.Value) is { } corner ? SecondsTo(race, corner.BrakingStart) - TooLate : float.NaN;
                return lasts is > 0 and < BeforeTurn && (IsNext(race.Relative.Ahead) || IsNext(race.Relative.Behind));
        }

        static bool IsNext(ReadOnlySpan<RelativeRow> rows) => rows is [var row, ..] && MathF.Abs(row.Interval) < NextToHim;
    }

    protected override void Over(RaceState race, Remark remark)
    {
        ref var told = ref _told[remark.Subject.Event.Number - 1];
        // Without a quiet place it was not said: then it may come again at the next reason.
        told = remark.Fate == Fate.HeldBack ? (told.Times, race.Now - Between + 60) : (told.Times + 1, race.Now);
    }

    /// <summary>"Not this again" is about this one rule.</summary>
    public override bool Forget(Remark remark)
    {
        _told[remark.Subject.Event.Number - 1].Times = MostTimes;
        return true;
    }
}

/// <summary>A switch that stands otherwise than he himself normally drives, after a stop or a yellow.</summary>
internal sealed class SwitchNotice() : Notice("switches")
{
    private InCarControl _told = InCarControl.Count;

    /// <summary>It may be a value of a setup that must not leave this PC.</summary>
    public override bool AnyWords => false;

    public override void Reset() => _told = InCarControl.Count;

    public override void Look(RaceState race)
    {
        if (race.Cockpit.Forgotten == InCarControl.Count || !IsRacing(race)) Drop();
        else if (_told != race.Cockpit.Forgotten) Want(race, "cockpit.forgotten", AsLongAsTrue);
    }

    protected override void Over(RaceState race, Remark remark) => _told = race.Cockpit.Forgotten;
}

/// <summary>
/// On the grid, only when something is wrong: fuel is missing for a race that needs no stop, the setup is made for something else, other pit rules than last time, or
/// a tank that is not full before a stop (in a recorded race that cost six seconds there). The panel shows the same. And a word about the first lap to whom it often goes wrong: in five of eleven recorded
/// races he had a contact there, once it cost him seventeen seconds.
/// </summary>
internal sealed class CheckNotice() : Notice("checks")
{
    private const double Settled = 10;
    private double _since;
    private bool _fuel, _setup, _rules, _firstLap;

    public override double Every => 2;
    public override bool Counts => false;
    public override bool AnyWords => false;

    public override void Reset() => (_since, _fuel, _setup, _rules, _firstLap) = (double.NaN, false, false, false, false);

    public override void Look(RaceState race)
    {
        if (race.Me < 0 || !race.Session.IsRace || race.Session.Phase is not (SessionPhase.Garage or SessionPhase.WarmUp or SessionPhase.Formation) || !race.Frame.Player.Driving)
        {
            Drop();
            return;
        }
        if (double.IsNaN(_since)) _since = race.Now;
        if (race.Now - _since < Settled) return;
        var tank = _fuel ? null : GridCheck.Tank(race, metric: true);
        if (tank is { Serious: true }) Want(race, "check.fuel", AsLongAsTrue);
        // In the formation lap it is too late for another one.
        else if (!_setup && race.Session.Phase != SessionPhase.Formation && GridCheck.WrongSetup(race).Length > 0) Want(race, "check.setup", AsLongAsTrue);
        else if (!_rules)
        {
            _rules = true;
            var before = race.Knowledge.Load(new("pit-rules", race.Info.Sim, Car: race.Info.PlayerCar.Path), GridJson.Default.LastPitRules)?.SeriesTag;
            if (Checks.PitRules(race.Info.Rules.SeriesTag, before, stops: race.Fuel.Margin < 0) is not null) Want(race, "check.pit-rules", AsLongAsTrue);
        }
        else if (tank is not null) Want(race, "check.tank", AsLongAsTrue);
        // Three of the last ones, and at least one of three: less than that happens to everybody.
        else if (!_firstLap && Waits is null && race.Incidents.FirstLaps is { Trouble: >= 3 } last && last.Trouble * 3 >= last.Races) Want(race, "check.first-lap", AsLongAsTrue);
    }

    protected override void Over(RaceState race, Remark remark) => (_fuel, _setup, _firstLap) = (_fuel | remark.Call is "check.fuel" or "check.tank", _setup | remark.Call == "check.setup", _firstLap | remark.Call == "check.first-lap");
}
