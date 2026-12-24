using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The talk after a race. In the garage he asks "how was it?" first, and tells what the numbers say when the driver has answered, or has asked
/// himself: the place, where the time went, and the one thing for next time. For whoever has no microphone he tells it without being asked.
/// </summary>
internal sealed class RaceTalk(IRaceArchive? archive, Func<AppSettings> settings) : GarageNotice("debrief")
{
    /// <summary>Seconds: until he has got out of the car and the entry of the race is written; how long his question stays open; and how long there is something to tell.</summary>
    private const double Settled = 12, StaysOpen = 90, InPeace = 600;
    /// <summary>Laps. After a crash in the first corner nobody wants to talk about the race.</summary>
    private const int EnoughLaps = 3;
    /// <summary>Minutes in which a brain gets the race that is over beside the picture of now.</summary>
    private const double Fresh = 1800;

    private readonly Queue<(string Call, FactSheet Facts)> _next = new();
    private static readonly TimeSpan JustNow = TimeSpan.FromMinutes(10);
    private double _outSince = double.NaN, _askedAt = double.NegativeInfinity, _overAt = double.NegativeInfinity, _nextLook;
    private bool _asked, _isLooking;
    /// <summary>The race that is over, as facts. Null until its entry has been read.</summary>
    private FactSheet? _story;

    public bool Hears { get; set; }

    /// <summary>The text about a session is ready. He says once where it is: after that the driver knows.</summary>
    public bool HasWritten { get; set; }
    private bool _hasToldWhere;

    /// <summary>He has asked how it was, and the driver has not answered yet.</summary>
    public bool IsAsking(RaceState race) => race.Now - _askedAt < StaysOpen;

    public override double Every => 1;

    public override void Reset() => (_outSince, _askedAt, _overAt, _nextLook, _asked, _isLooking, _story) = (double.NaN, double.NegativeInfinity, double.NegativeInfinity, 0, false, false, null);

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
        if (_asked || archive is null || race.Me < 0 || !race.Session.IsRace || race.Now - _outSince < Settled || race.Frame.Player.InReplay) return;
        if (!IsOver(race) || race.Laps[race.Me].All.Length < EnoughLaps || race.Now < _nextLook) return;
        _nextLook = race.Now + 10;
        ReadStory(race, isAsked: false);
    }

    private static bool IsOver(RaceState race) => race.Session.IsRace && race.Me >= 0 && (race.Laps[race.Me].Finished || race.Session.Phase >= SessionPhase.Checkered);

    /// <summary>What the driver says after "how was it?", or his own question. False = not for this talk.</summary>
    /// <param name="canThink">A brain answers whatever he tells or asks beside the one question that has a fixed answer.</param>
    public bool Take(GarageWords words, RaceState race, bool canThink)
    {
        var asks = words.Any(Says.Race);
        // As long as it goes on nobody can tell how it was.
        if ((!asks && (!IsAsking(race) || canThink)) || (race.Session.IsRace && !IsOver(race))) return false;
        _askedAt = double.NegativeInfinity;
        if (_story is { } known) Tell(known, isOld: false);
        else if (archive is null) _next.Enqueue(("debrief.none", Empty));
        else ReadStory(race, isAsked: true);
        return true;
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
