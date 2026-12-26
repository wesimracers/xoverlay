using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// One kind of thing he says on his own. It watches the race for a reason to speak and knows when the reason is gone; whether and when it
/// is said is decided by the <see cref="Director"/>. A kind has one remark at a time: what is newer takes the place of what still waits.
/// </summary>
internal abstract class Notice(string kind)
{
    /// <summary>Its word in <see cref="EngineerSettings.SilentKinds"/> and in the log: "last-chances".</summary>
    public string Kind { get; } = kind;
    /// <summary>What the driver switches off with "not this again" after this one: the whole kind, or a part of it that has a word of its own.</summary>
    public virtual string KindOf(Remark remark) => Kind;
    /// <summary>False for what the driver must hear: box, penalties, the end of the fuel, his own orders.</summary>
    public virtual bool MayBeSilenced(Remark remark) => true;
    /// <summary>The lowest talk level at which something so urgent of this kind is said.</summary>
    public virtual TalkLevel From(int urgency) => urgency <= 2 ? TalkLevel.Quiet : urgency == 3 ? TalkLevel.Normal : TalkLevel.Talkative;
    /// <summary>It uses up his share of calls.</summary>
    public virtual bool Counts => true;
    /// <summary>Also when the driver is not in the car.</summary>
    public virtual bool InGarage => false;
    /// <summary>LMU's race director says it too.</summary>
    public virtual bool GameSaysIt(Remark remark) => false;
    /// <summary>It is about the car beside or behind him: that car is no reason to wait.</summary>
    public virtual bool IsAboutTraffic => false;
    /// <summary>He has just said or pressed something, and this is the answer to it: he does not wait for it until the next straight.</summary>
    public virtual bool IsAnswer(Remark remark) => false;
    /// <summary>The AI may find its own words for it.</summary>
    public virtual bool AnyWords => true;
    /// <summary>A new kind of forecast that must earn its first word.</summary>
    public virtual bool StartsSilent(Remark remark) => false;
    /// <summary>Seconds between two looks, 0 = every frame.</summary>
    public virtual double Every => 0.25;

    /// <summary>What waits to be said, or is being said.</summary>
    public Remark? Waits { get; private set; }

    /// <summary>Seconds. What was true for a shorter time never had a chance to be said, and is nothing to write down.</summary>
    private const double Blink = 3;
    /// <summary>Seconds. For what is news as long as it is true: the notice drops it itself when it is not any more.</summary>
    protected const double AsLongAsTrue = 900;

    /// <summary>Kept by the director. Lead = seconds from his decision to the first sound.</summary>
    internal CallLog Log { get; set; } = null!;
    internal double Clock { get; set; }
    internal float Lead { get; set; }
    internal TalkLevel Level { get; set; }
    /// <summary>Seconds since anybody has said anything, or since the session began.</summary>
    internal double Silence { get; set; }
    internal double NextLook { get; set; }
    internal int Faults { get; set; }

    /// <summary>Another session: nothing has been said yet.</summary>
    public virtual void Reset()
    {
    }

    /// <summary>Another session. What waits is held back, and what is being said just now belongs to nobody any more: it would be "being said" for ever.</summary>
    internal void Begin()
    {
        Drop("another session began");
        Waits = null;
        Reset();
        (NextLook, Faults) = (0, 0);
    }

    /// <summary>Everything that happens, once.</summary>
    public virtual void Hear(RaceState race, in RaceEvent happened)
    {
    }

    /// <summary>Is there something to say, and is it still true? Allocates nothing as long as nothing changes.</summary>
    public virtual void Look(RaceState race)
    {
    }

    /// <summary>The remark was heard, or its time has passed without a quiet place. Either way it is not to be said again.</summary>
    protected virtual void Over(RaceState race, Remark remark)
    {
    }

    /// <summary>Has the forecast come true? Null = nobody can tell yet.</summary>
    public virtual Verdict? Judge(RaceState race, Remark remark) => null;

    /// <summary>"Not this again." True when only this one thing is meant and not the whole kind.</summary>
    public virtual bool Forget(Remark remark) => false;

    /// <summary>There is a reason to say this. As long as the same thing waits, asking again changes nothing.</summary>
    /// <param name="lasts">Seconds after which it is old news.</param>
    /// <param name="orElse">A plainer call, for the case that a fact for this one is missing.</param>
    /// <param name="latest">For what cannot wait: seconds until it must begin, whatever the driver does.</param>
    /// <param name="forecast">It says something that will be right or wrong.</param>
    /// <param name="urgency">When it is another one here than in Words/Data: an answer that nobody has asked for.</param>
    /// <param name="tries">It has a moment on every lap: what was said is noted, and why he was silent only once in a row, not on every lap.</param>
    /// <param name="before">Where he begins to brake, for a word that belongs right before that.</param>
    protected void Want(RaceState race, string call, double lasts, CallSubject? about = null, string orElse = "", double latest = 1, Forecast? forecast = null, int urgency = -1, bool tries = false, float before = float.NaN)
    {
        var subject = about ?? new CallSubject(-1);
        if (Waits is { } now && now.Call == call && now.Subject.Car == subject.Car && now.Subject.Event.Number == subject.Event.Number && ReferenceEquals(now.Subject.Lap, subject.Lap)) return;
        Drop("something newer took its place");
        Waits = new Remark
        {
            Kind = Kind, Call = call, OrElse = orElse, Clock = race.Now, Lap = race.Me < 0 ? -1 : race.Frame.PlayerCar.Lap, Subject = subject, Urgency = urgency < 0 ? Phrases.Find(call).Urgency : urgency,
            Until = race.Now + lasts, Latest = race.Now + latest, Forecast = forecast, Before = before,
        };
        _isNoted = !tries;
        if (_isNoted) Log.Add(this, Waits);
    }

    private bool _isNoted;
    /// <summary>Why the last one of those that come on every lap was not said.</summary>
    private string _silentWhy = "";

    /// <summary>The reason is gone. What is being said just now goes on, but when the driver cuts it off it is not said again.</summary>
    public void Drop(string why = "not true any more")
    {
        if (Waits is not { } gone) return;
        gone.Again = true;
        if (gone.Fate != Fate.Waits) return;
        (gone.Fate, gone.Why, gone.Text, Waits) = (Fate.HeldBack, why, gone.Made?.Line?.Text ?? "", null);
        if (Clock - gone.Clock < Blink) Log.Remove(gone);
        else if (_isNoted) Log.Keep(gone, Clock);
    }

    /// <summary>The director has done with it.</summary>
    public void Close(RaceState race, Remark remark, Fate fate, string text, string why = "")
    {
        (remark.Fate, remark.Text, remark.Why) = (fate, text.Length > 0 ? text : remark.Made?.Line?.Text ?? "", why);
        var isFirst = !_isNoted && (fate != Fate.HeldBack || (_silentWhy != why && remark.Text.Length > 0));
        _silentWhy = why;
        if (isFirst) Log.Add(this, remark);
        if (_isNoted || isFirst || fate == Fate.CutOff) Log.Keep(remark, race.Now);
        if (ReferenceEquals(Waits, remark)) Waits = null;
        try
        {
            Over(race, remark);
        }
        catch (Exception error)
        {
            Core.Util.Log.Error($"director, {Kind}", error);
            Faults++;
        }
    }

    // ---- what several kinds need to know ----

    protected static int LapOf(RaceState race) => race.Me < 0 ? -1 : race.Frame.PlayerCar.Lap;

    /// <summary>Seconds of a normal lap of his; until he has shown one, of a usual track, or what the game expects on a short oval.</summary>
    internal static float LapTime(RaceState race) => race.Me < 0 ? 100 : race.Pace[race.Me].Typical is > 0 and var known ? known : race.Info.Driver(race.Me)?.ReferenceLap is > 0 and < ShortLap and var expected ? expected : 100;

    /// <summary>Seconds: a race that is over before a stop, the fuel or a tyre decides anything.</summary>
    private const double Sprint = 1500;
    /// <summary>Seconds: on such a lap everything comes twice as often as elsewhere.</summary>
    internal const float ShortLap = 60;
    /// <summary>Seconds: on a lap shorter than this he has half as much to say.</summary>
    internal const float HalfLap = 50;

    /// <summary>Nothing was said for a whole lap, for two short ones, or for some minutes on a long one: a driver who hears nothing for longer feels alone.</summary>
    /// <param name="laps">Or for so much of it.</param>
    protected bool IsTooQuiet(RaceState race, float laps = 1) => Silence > laps * LongAsOne(race) * (LapTime(race) < HalfLap ? 2 : 1);

    /// <summary>Seconds of a lap, or of the part of a very long one after which it is time for a word again.</summary>
    protected static float LongAsOne(RaceState race) => Math.Min(LapTime(race), Director.LongestLap);

    /// <summary>He races, and it is a short one.</summary>
    protected static bool IsSprint(RaceState race) => IsRacing(race) && race.Session.TimeGone + race.Finish.SecondsToGo < Sprint;

    /// <summary>The same for a long race on a short oval.</summary>
    protected static bool IsQuick(RaceState race) => IsSprint(race) || (IsRacing(race) && LapTime(race) < ShortLap);

    /// <summary>The race is on and the driver is still in it.</summary>
    protected static bool IsRacing(RaceState race) => race.Me >= 0 && race.Session is { IsRace: true, Phase: SessionPhase.Racing } && !race.Laps[race.Me].Finished;

    /// <summary>The first lap after a stop. The strategist needs a moment: until then his plan may still hold the stop that is over. The stop itself is booked a second after the exit.</summary>
    protected static bool IsOutLap(RaceState race)
    {
        const double untilBooked = 10;
        var pits = race.Pits[race.Me];
        return pits is { StintLaps: 0, Stops: [_, ..] } || race.Frame.SessionTime - pits.EnteredAt - pits.LaneSeconds < untilBooked;
    }

    /// <summary>He is on his way in, in his box, or on the first lap after it: how to drive this stint and what to decide in it is over, and the next one has not begun.</summary>
    protected static bool IsBetweenStints(RaceState race) => race.Pits[race.Me].InLane || IsOutLap(race) || race.Strategy.Plan is { Stops: [var next, ..] } && next.Lap <= LapOf(race);

    /// <summary>
    /// In LMU and rFactor 2 the crew does nothing else at a stop as long as such a penalty is open. Seconds that LMU adds are served beside its work, and
    /// it does not always say which kind it is.
    /// </summary>
    protected static bool ServesFirst(RaceState race) => race.Status.OpenPenalties(race.Me) > 0
        && (race.Info.Sim == Sim.RFactor2 || (race.Info.Sim == Sim.LeMansUltimate && race.Status.LastPenalty(race.Me).Kind is PenaltyKind.DriveThrough or PenaltyKind.StopAndGo));

    /// <summary>He serves a penalty without standing. Whether iRacing's black flag asks for a stop nobody tells us: most do not.</summary>
    protected static bool DrivesThrough(RaceState race) => race.Status.OpenPenalties(race.Me) > 0 && race.Status.LastPenalty(race.Me).Kind != PenaltyKind.StopAndGo;

    /// <summary>Seconds until the driver gets to this place of the lap.</summary>
    protected static float SecondsTo(RaceState race, float place) => race.Me < 0 ? float.NaN : race.Curves.Seconds(race.Me, race.Frame.PlayerCar.LapFraction, place).Value;

    /// <summary>Seconds to the pit entry, NaN when it is behind him.</summary>
    protected static float SecondsToPits(RaceState race) => race.Track.WayToPits is > 0 and var way ? SecondsTo(race, race.Frame.PlayerCar.LapFraction + way) : float.NaN;

    /// <summary>The car so many places in front (-) or behind (+) in the class that is still on the road, -1 when there is none and outside a race.</summary>
    protected static int Neighbour(RaceState race, int step)
    {
        if (!race.Session.IsRace || race.Standings.Mine is not { } mine) return -1;
        var rows = mine.Rows;
        var (side, me) = (Math.Sign(step), 0);
        while (me < rows.Length && rows[me].Car != race.Me) me++;
        if (me == rows.Length) return -1;
        for (var at = me + side; (uint)at < (uint)rows.Length; at += side)
            if (!race.Laps[rows[at].Car].Finished && !double.IsNaN(race.Frame.Cars[rows[at].Car].RaceDistance) && (step -= side) == 0) return rows[at].Car;
        return -1;
    }

    /// <summary>
    /// A rival comes in. While he is in the lane others change places around him, so what counts is who he was for the driver at this moment:
    /// in Value (a <see cref="Side"/>), and in Before the laps of his stint.
    /// </summary>
    protected static CallSubject Pitted(RaceState race, int car, in RaceEvent happened) =>
        new(car, Event: happened with { Value = (float)(car == Neighbour(race, -1) ? Side.Ahead : car == Neighbour(race, 1) ? Side.Behind : Side.Leader), Before = race.Pits[car].StintLaps });

    /// <summary>Seconds between the driver and a car of his class in the race, NaN when they are on different laps or nobody knows.</summary>
    protected static float GapTo(RaceState race, int car)
    {
        if (!race.Standings.TryRow(car, out var his) || !race.Standings.TryRow(race.Me, out var mine) || his.LapsDown != mine.LapsDown) return float.NaN;
        return MathF.Abs((float.IsNaN(his.GapToLeader) ? 0 : his.GapToLeader) - (float.IsNaN(mine.GapToLeader) ? 0 : mine.GapToLeader));
    }

    /// <summary>The time a forecast had is over.</summary>
    protected static bool IsDue(RaceState race, Remark remark) => race.Now - remark.Clock >= remark.Forecast!.Value.Due;
}
