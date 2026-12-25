using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The talk after a race. In the garage he asks "how was it?" first, and tells what the numbers say when the driver has answered, or has asked
/// himself: the place, where the time went, and the one thing for next time. For whoever has no microphone he tells it without being asked.
/// </summary>
/// <param name="hasToWait">Something else was asked and is not answered yet.</param>
internal sealed class RaceTalk(IRaceArchive? archive, Func<AppSettings> settings, Func<bool> hasToWait) : DeskNotice("debrief")
{
    /// <summary>Seconds: until he has got out of the car and the entry of the race is written; how long his question stays open; and how long there is something to tell.</summary>
    private const double Settled = 12, StaysOpen = 90, InPeace = 600;
    /// <summary>Laps. After a crash in the first corner nobody wants to talk about the race.</summary>
    private const int EnoughLaps = 3;
    /// <summary>In which a brain gets the race that is over beside the picture of now.</summary>
    private const double Fresh = 1800;
    /// <summary>How often he looks for the entry of the race before he gives up: whoever keeps no races has none.</summary>
    private const int Looks = 12;

    private readonly Queue<(string Call, FactSheet Facts)> _next = new();
    private static readonly TimeSpan JustNow = TimeSpan.FromMinutes(10);
    private double _outSince = double.NaN, _askedAt = double.NegativeInfinity, _overAt = double.NegativeInfinity, _nextLook;
    private bool _asked, _isLooking;
    private int _looks;
    /// <summary>The race that is over, as facts. Null until its entry has been read.</summary>
    private FactSheet? _story;
    /// <summary>His last sessions on this track in this car, the newest first, and what they were read for.</summary>
    private IReadOnlyList<SessionRecord> _earlier = [];
    /// <summary>The small file of the last race here, see <see cref="RaceSummary"/>.</summary>
    private string _lastRace = "";
    private (string Track, string Car, int Version) _earlierOf;

    public bool Hears { get; set; }

    /// <summary>The text about a session is ready. He says once where it is: after that the driver knows.</summary>
    public bool HasWritten { get; set; }
    private bool _hasToldWhere;

    /// <summary>He has asked how it was, and the driver has not answered yet.</summary>
    public bool IsAsking(RaceState race) => race.Now - _askedAt < StaysOpen;

    public override double Every => 1;

    public override void Reset() => (_outSince, _askedAt, _overAt, _nextLook, _looks, _asked, _isLooking, _story) = (double.NaN, double.NegativeInfinity, double.NegativeInfinity, 0, 0, false, false, null);

    public override void Look(RaceState race)
    {
        if (race.Frame.Player.Driving)
        {
            (_outSince, _askedAt) = (double.NaN, double.NegativeInfinity);
            _next.Clear();
            Drop();
            return;
        }
        if (double.IsNaN(_outSince)) _outSince = race.Now;
        if (HasWritten && !_hasToldWhere && Waits is null && _next.Count == 0 && !IsAsking(race))
        {
            _hasToldWhere = true;
            Say(race, "summary.ready", Empty, InPeace, urgency: 4);
        }
        if (_asked || hasToWait() || archive is null || race.Me < 0 || !race.Session.IsRace || race.Now - _outSince < Settled || race.Frame.Player.InReplay) return;
        if (!IsOver(race) || race.Laps[race.Me].All.Length < EnoughLaps || race.Now < _nextLook || _looks >= Looks) return;
        (_nextLook, _looks) = (race.Now + 10, _looks + 1);
        ReadStory(race, isAsked: false);
    }

    /// <summary>For the driver: he has seen the flag, or the winner has and he himself is out of it.</summary>
    internal static bool IsOver(RaceState race) => race.Session.IsRace && race.Me >= 0 && (race.Laps[race.Me].Finished || race.Session.Phase >= SessionPhase.Checkered);

    /// <summary>What the driver says after "how was it?", or his own question. False = not for this talk.</summary>
    /// <param name="canThink">A brain answers whatever he tells or asks beside the one question that has a fixed answer.</param>
    public bool Take(GarageWords words, RaceState race, bool canThink)
    {
        var asks = words.Any(Says.Race);
        // As long as it goes on nobody can tell how it was.
        if ((!asks && !IsAsking(race)) || (race.Session.IsRace && !IsOver(race))) return false;
        if (!asks && words.Any(Says.No | Says.Wait) && (words.Has & ~(Says.No | Says.NotNow | Says.Wait | Says.Not)) == 0 && words.Unknown == 0)
        {
            // "Not now." He knows where to find him.
            _askedAt = double.NegativeInfinity;
            _next.Enqueue(("radio.copy", Empty));
            return true;
        }
        if (!asks && canThink) return false;
        TellNow(race);
        return true;
    }

    /// <summary>He has said what there was to say about it: now he hears what the numbers say.</summary>
    public void TellNow(RaceState race)
    {
        _askedAt = double.NegativeInfinity;
        if (_story is { } known) Tell(known, isOld: false);
        else if (archive is null) _next.Enqueue(("debrief.none", Empty));
        else ReadStory(race, isAsked: true);
    }

    /// <summary>He has answered with something that means nothing to us: then he hears the numbers all the same.</summary>
    /// <param name="isForBrain">There is more in it, and somebody who understands it.</param>
    public bool TakeAnything(RaceState race, bool isForBrain) => IsAsking(race) && !isForBrain && Take(new GarageWords { Has = Says.Race }, race, canThink: false);

    public IReadOnlyList<(string Call, FactSheet Facts)> TakeReplies()
    {
        List<(string, FactSheet)> replies = [.. _next];
        _next.Clear();
        return replies;
    }

    private FactSheet Empty => new(default, sendNames: false);

    /// <summary>His last sessions here, and what he himself has written after the last race. They are files, so they are read on the worker and are there for the next question.</summary>
    public void TellEarlier(FactSheet known, RaceState race)
    {
        const int most = 5, looked = 60;
        if (archive is null || race.Info.Track.Key.Length == 0) return;
        var here = (Track: race.Info.Track.Key, Car: race.Info.PlayerCar.Path, archive.Version);
        if (here != _earlierOf)
        {
            if ((here.Track, here.Car) != (_earlierOf.Track, _earlierOf.Car)) (_earlier, _lastRace) = ([], "");
            _earlierOf = here;
            var sim = race.Info.Sim;
            race.InBackground(() => (Sessions: archive.Newest(looked).Where(session => session.TrackKey == here.Track && session.CarPath == here.Car && session.Laps > 0).Take(most).ToList(),
                Race: archive.EarlierRaces(sim, here.Track, here.Car, 1).FirstOrDefault("")), found =>
            {
                if (here == _earlierOf) (_earlier, _lastRace) = found;
            });
        }
        foreach (var (number, session) in _earlier.Index())
        {
            known.Block($"earlier_session_{number + 1}").Word("date", session.At.ToString("yyyy-MM-dd")).Word("kind", session.Kind.ToString().ToLowerInvariant()).Add("laps", session.Laps, FactKind.Count);
            if (session.BestLap > 0) known.Add("best_lap_time", session.BestLap, FactKind.LapTime);
            if (session.ClassPlace > 0) known.Add("place", session.ClassPlace, FactKind.Place).Add("cars", session.CarsInClass, FactKind.Count);
            if (session.Incidents >= 0) known.Add("points", session.Incidents, FactKind.Points);
        }
        if (_lastRace.Length > 0) PastRaceTalk.NoteFrom(known, "last_race_here", _lastRace);
    }

    /// <summary>The entry of a race and its numbers are files: on the worker. The one that has just ended is the newest.</summary>
    private void ReadStory(RaceState race, bool isAsked)
    {
        if (_isLooking) return;
        _isLooking = true;
        var (look, isOver) = (settings().Look, IsOver(race));
        var units = new Units(look.MetricUnits, look.Celsius);
        race.InBackground(() =>
        {
            var last = archive!.Newest(20).FirstOrDefault(session => session is { Kind: SessionKind.Race, Laps: >= EnoughLaps });
            // The entry of the race that has just ended comes some seconds after the flag. Before that the newest one is of another day.
            var isThis = isOver && last is not null && DateTimeOffset.Now - last.At.AddMinutes(last.Minutes) < JustNow;
            return (Story: last is null ? null : RaceStory.Of(last, archive.NumbersOf(last), units), IsThis: isThis);
        }, found =>
        {
            _isLooking = false;
            var (story, isNow) = found;
            if (story is not null && isNow) (_story, _overAt) = (story, race.Now);
            if (!isAsked && !isNow) return;
            _asked = true;
            if (isAsked)
            {
                if (story is null) Say(race, "debrief.none", Empty, InPeace);
                else Tell(story, isOld: !isNow);
            }
            else if (Hears)
            {
                _askedAt = race.Now;
                Say(race, "debrief.ask", Empty, InPeace, urgency: 3);
            }
            else Tell(story!, isOld: false);
            if (Waits is null && _next.TryDequeue(out var first)) Say(race, first.Call, first.Facts, InPeace);
        }, () => _isLooking = false);
    }

    /// <summary>Two or three sentences: more than that he asks for. The gap to the winner only when he has not heard it after the flag.</summary>
    private void Tell(FactSheet story, bool isOld)
    {
        _next.Clear();
        if (isOld) _next.Enqueue(("debrief.old", story));
        _next.Enqueue(("debrief.result", story));
        if (isOld || !Log.All.Any(remark => remark is { Call: "race.bill", Fate: Fate.Said })) _next.Enqueue(("race.bill", story));
        _next.Enqueue(("debrief.next", story));
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.CutOff) _next.Clear();
        else if (_next.TryDequeue(out var next)) Say(race, next.Call, next.Facts, InPeace);
    }

    /// <summary>For a brain, beside the picture of now: the race that has just ended.</summary>
    public void Tell(FactSheet picture, RaceState race)
    {
        if (_story is null || race.Now - _overAt > Fresh || race.Frame.Player.Driving) return;
        foreach (var fact in _story.Facts)
            if (fact.Path.Split('.')[0] is var block && (block is "race" or "corner_1" or "corner_2" or "spot_1" or "trouble" || block.StartsWith("bill", StringComparison.Ordinal))) picture.Take(fact);
    }
}
