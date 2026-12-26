using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Has the driver ears now, and for how long? After a corner plus his delay, never over braking, in a race never with a car beside him. Where nobody
/// has learned the track yet only what he does at this moment counts, and only for something short.
/// </summary>
internal sealed class Moment
{
    /// <summary>Seconds. On a track that is not known yet nobody can say how long the straight is: something short, and only right after a corner.</summary>
    private const float ShortWithoutMap = 3.5f, AfterCornerWithoutMap = 0.5f, FreshWithoutMap = 1;
    /// <summary>Another car that is so close (seconds) leaves room for a short sentence only.</summary>
    private const float Near = 1;
    /// <summary>A faster car that is with the driver in so many seconds: then only what is over soon.</summary>
    private const float Arrives = 3;
    /// <summary>
    /// Seconds. A rival closer than Near is a fight after FightFor, and one that has gone on in the same order until Train is none any
    /// more: whoever follows somebody for ten laps still wants to hear the rest of the race. A rival who falls back is gone at Away.
    /// </summary>
    private const float FightFor = 5, Train = 60, Away = 1.5f;
    /// <summary>Laps. So far he was slow from the start on the first one, and brakes at places where he had not to.</summary>
    private const float SeenAtSpeed = 1.25f;
    /// <summary>In the last two laps, or minutes where a lap is longer, only what is over soon, and the fight for a place.</summary>
    private const float LastLaps = 2, LastSeconds = 240;
    /// <summary>iRacing's own spotter speaks when a car comes beside or is gone again. In practice a car that stays beside him is company and no fight.</summary>
    private const double Spotter = 1, StaysBeside = 3;
    private const double AfterTrouble = 10, OnlyTheOrder = 20;
    /// <summary>Seconds. Before the ticks that lead him to a braking point he wants silence, and nothing worth saying is shorter than this.</summary>
    private const float BeforeTicks = 0.8f, Shortest = 2.5f;
    /// <summary>Nobody knows how long the crew will need, and the silence before "go".</summary>
    private const float UnknownWork = 5, BeforeGo = 2;

    private SideBySide _beside;
    private double _besideAt, _troubleAt, _neutralAt, _fightSince;
    /// <summary>The rivals close to him, -1 = none.</summary>
    private int _ahead, _behind;
    private float _delay, _boxFor, _ticksIn;
    private SpeakPlace _where;
    /// <summary>On the second lap of a race on a new track all that is known of the straights is how he drove on the first one, in a crowd: so many times the room has to be there for what can wait.</summary>
    private float _doubt;

    /// <summary>There is nothing to drive: he stands in his box, in the garage or on the grid, rolls behind the safety car, or has seen the flag.</summary>
    public bool Free { get; private set; }
    /// <summary>Only what cannot wait.</summary>
    public bool Shut { get; private set; }
    /// <summary>Why nothing else is said, for the log.</summary>
    public string Why { get; private set; } = "";
    /// <summary>A car is close: short sentences.</summary>
    public bool Traffic { get; private set; }
    /// <summary>He has to brake, or fights with the wheel. A foot on the brake in the box or behind the safety car is no work.</summary>
    public bool Busy { get; private set; }
    /// <summary>He stands in his box while the crew works: time for what had to wait.</summary>
    public bool InBox { get; private set; }
    private bool _fight, _arrives, _ends;
    private TrackModel _track = null!;

    public void Reset() => (_beside, _besideAt, _troubleAt, _neutralAt, _fightSince, _ahead, _behind) = (SideBySide.Unknown, double.NegativeInfinity, double.NegativeInfinity, double.NaN, 0, -1, -1);

    /// <summary>The driver has touched something or spun: he does not want to hear about tyres now.</summary>
    public void Trouble(double clock) => _troubleAt = clock;

    public void Look(RaceState race, EngineerSettings settings)
    {
        (_track, _delay, _where) = (race.Track, settings.SpeakDelay, settings.SpeakPlace);
        var (now, player) = (race.Now, race.Frame.Player);
        if (player.Beside != _beside) (_beside, _besideAt) = (player.Beside, now);
        if (!race.Session.Neutralised) _neutralAt = double.NaN;
        else if (double.IsNaN(_neutralAt)) _neutralAt = now;
        LookAround(race, now);
        _doubt = race.Session.IsRace && !race.Track.Ready && race.Me >= 0 && race.Frame.PlayerCar.RaceDistance < 2 ? 2 : 1;
        _ends = Ends(race);
        _ticksIn = race.Target.Next is { Kind: not CueKind.None } cue && (!race.Session.IsRace || race.Settings.Target.SoundInRaces) ? (float)(cue.At - CueCaller.Lead - BeforeTicks - now) : float.PositiveInfinity;
        var pits = race.Me >= 0 ? race.Pits[race.Me] : null;
        var isOver = !player.Driving || race.Finish.Finished;
        var standing = pits is { InLane: true, Standing: true } || player.InPitStall || (race.Session is { IsRace: true, Phase: SessionPhase.Garage or SessionPhase.WarmUp } && player.Speed < 1);
        InBox = player.Driving && race.Pits.Mine.Step == StopStep.Work;
        // "Go" must not cut off anything.
        _boxFor = InBox ? float.IsNaN(race.Pits.Mine.WorkLeft) ? UnknownWork : race.Pits.Mine.WorkLeft - BeforeGo : float.PositiveInfinity;
        Free = isOver || standing || now - _neutralAt > OnlyTheOrder;
        Busy = !Free && _where != SpeakPlace.Anywhere && _track.Load >= 3;
        Why = player.InReplay ? "a replay was running"
            : isOver || standing ? ""
            : pits is { InLane: true } ? "he was in the pit lane"
            : now - _troubleAt < AfterTrouble ? "something had just happened to him"
            // Two by two behind the safety car is no fight.
            : now - _neutralAt > OnlyTheOrder ? ""
            : _beside is not (SideBySide.Unknown or SideBySide.Clear) && (race.Session.IsRace || now - _besideAt < StaysBeside) ? "a car was beside him"
            : now - _besideAt < Spotter ? "the spotter was speaking"
            : now - _neutralAt <= OnlyTheOrder ? "the yellow had just come out"
            : FirstLap(race) ? "the race had just begun"
            : FastLap(race) ? "he was on a qualifying lap"
            : "";
        Shut = Why.Length > 0;
    }

    /// <summary>The race is nearly over: he has something else in his head now.</summary>
    public static bool Ends(RaceState race) => race.Session.IsRace && race.Finish is { Finished: false, LapsToGo: < LastLaps } && !(race.Finish.SecondsToGo >= LastSeconds);

    private void LookAround(RaceState race, double now)
    {
        Traffic = race.Session.IsRace && (race.Relative.Ahead is [{ Interval: < Near }, ..] || race.Relative.Behind is [{ Interval: > -Near }, ..]);
        var (ahead, behind) = (CloseRival(race.Relative.Ahead, _ahead), CloseRival(race.Relative.Behind, _behind));
        // Somebody new, or one who was on the other side before.
        if ((ahead >= 0 && ahead != _ahead) || (behind >= 0 && behind != _behind)) _fightSince = now;
        (_ahead, _behind) = (ahead, behind);
        _fight = race is { Session.IsRace: true, Finish.Finished: false } && (ahead >= 0 || behind >= 0) && now - _fightSince is > FightFor and < Train;
        _arrives = race.Traffic.FasterBehind is [{ MeetsIn: < Arrives }, ..];

        static int CloseRival(ReadOnlySpan<RelativeRow> rows, int known) => rows is [{ Role: RelativeRole.Rival } row, ..] && MathF.Abs(row.Interval) < (row.Car == known ? Away : Near) ? row.Car : -1;
    }

    /// <summary>On a new track a little more than that: how he brakes for the first corners nobody has seen yet, because he came there from the start.</summary>
    private static bool FirstLap(RaceState race) => race.Session.IsRace && race.Me >= 0
        && (race.Session.Phase == SessionPhase.Formation || (race.Session.Phase == SessionPhase.Racing && (race.Track.Ready ? race.Frame.PlayerCar.LapsCompleted < 1 : race.Frame.PlayerCar.RaceDistance < SeenAtSpeed)));

    /// <summary>Everything between the pit exit and the lap on which he slows down for the pits.</summary>
    private static bool FastLap(RaceState race) => race.Session.Kind == SessionKind.Qualifying && race.Me >= 0 && race.Frame.PlayerCar.LapsCompleted >= 0
        && (race.Laps[race.Me].RunningMarks & (LapMarks.Out | LapMarks.In | LapMarks.Slow)) == 0 && race.Status[race.Me] != CarStatus.Slow;

    /// <summary>Seconds he can listen from now on, NaN when this is no moment for something so urgent that takes so long: then <see cref="Why"/> may say more.</summary>
    /// <param name="aboutThis">It is about the fight or the car that comes: then these are no reason to wait.</param>
    public float Room(int urgency, float seconds, bool aboutThis)
    {
        if (Shut) return float.NaN;
        if (Free) return seconds <= _boxFor ? _boxFor : float.NaN;
        Why = aboutThis ? "" : _arrives ? "a faster car was coming" : _fight && urgency > 2 ? "he was in a fight" : _ends && urgency > 2 ? "the race was nearly over" : "";
        if (Why.Length > 0) return float.NaN;
        // What can wait does not talk into the ticks of a target lap.
        var ticksIn = urgency > 2 ? _ticksIn : float.PositiveInfinity;
        if (ticksIn < Math.Max(seconds, Shortest)) return float.NaN;
        if (_where == SpeakPlace.Anywhere) return ticksIn;
        // Flat out through a long bend is no work, but on the wish of the driver only a straight will do.
        var most = _where == SpeakPlace.Straights ? 0 : 1;
        if (_track.Load > most) return float.NaN;
        var doubt = urgency > 2 ? _doubt : 1;
        var quiet = _track.NextQuiet(seconds * doubt);
        if (float.IsNaN(quiet.StartsIn))
        {
            if (doubt > 1) return float.NaN;
            var from = Math.Max(_delay, AfterCornerWithoutMap);
            return _track.Load == 0 && _track.SecondsSinceExit >= from && _track.SecondsSinceExit <= from + FreshWithoutMap && seconds <= ShortWithoutMap ? ShortWithoutMap : float.NaN;
        }
        return quiet.StartsIn <= 0 && _track.SecondsSinceExit >= _delay ? Math.Min(quiet.Seconds / doubt, ticksIn) : float.NaN;
    }

    /// <summary>Seconds until there will probably be room for something that takes so long, and how much. NaN when nobody knows.</summary>
    public QuietStretch Next(int urgency, float seconds)
    {
        if (_where == SpeakPlace.Anywhere) return new QuietStretch(0, float.PositiveInfinity);
        var doubt = urgency > 2 ? _doubt : 1;
        var quiet = Late(_track.NextQuiet(seconds * doubt));
        return quiet with { Seconds = quiet.Seconds / doubt };
    }

    /// <summary>The last chance for something that takes so long before he brakes at this place, and how much room there is from its beginning.</summary>
    public QuietStretch Last(float place, float seconds) => _track.LastQuiet(place, seconds + _delay) is { StartsIn: > 0 } later ? Late(later) : _track.LastQuiet(place, seconds);

    private QuietStretch Late(QuietStretch quiet) => quiet.StartsIn > 0 ? new QuietStretch(quiet.StartsIn + _delay, quiet.Seconds - _delay) : quiet;
}
