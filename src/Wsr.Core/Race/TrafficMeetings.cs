using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// When and where two cars will be side by side: both are moved on with their own pace. The same forecast is made in
/// silence for all cars of different classes and compared with what happens, so the app knows how good it is here today.
/// </summary>
internal sealed class TrafficMeetings(RaceState race, TrafficTrail trail)
{
    /// <summary>Seconds before the meeting from which a place may be named: earlier it is too often wrong.</summary>
    public const float NameFrom = 8;
    /// <summary>Shares of the lap: how far a forecast may be off and still count as right, how far cars are moved on at once, and how far apart two can be that meet in eight seconds.</summary>
    private const float RightWithin = 0.03f, Step = 0.01f, Farthest = 0.06f;
    /// <summary>Seconds after its time when a car that did not come by was a wrong forecast.</summary>
    private const double GiveUp = 8;
    /// <summary>Checked forecasts that are needed for a judgement, and how many are remembered.</summary>
    private const int Enough = 30, Most = 200;

    private readonly Forecast[] _open = new Forecast[256];
    /// <summary>By pair of classes: two that differ little in speed meet at places that nobody can foresee.</summary>
    private readonly Dictionary<(int, int), Score> _scores = [];
    private int _openCount;
    private double _next;

    /// <summary>Forecasts for these two classes have named the right place often enough today.</summary>
    public bool AreTrusted(int one, int other) => _scores.TryGetValue(PairOf(one, other), out var score) && score.Trusted;

    private static (int, int) PairOf(int one, int other) => (Math.Min(one, other), Math.Max(one, other));

    public void Clear()
    {
        _scores.Clear();
        (_openCount, _next) = (0, 0);
    }

    /// <summary>Seconds and lap fraction at which the car behind reaches the one ahead. False when it does not within the horizon.</summary>
    /// <param name="slower">The car ahead needs this many times as long as usual.</param>
    public bool Meet(int behind, int ahead, float horizon, out float seconds, out float place, float slower = 1)
    {
        var from = race.Frame.Cars[ahead].LapFraction;
        var lead = race.Curves.Gap(behind, ahead).Value;
        (seconds, place) = (0, from);
        while (seconds <= horizon && lead > 0)
        {
            var (his, mine) = (race.Curves.Seconds(ahead, place, place + Step).Value * slower, race.Curves.Seconds(behind, place, place + Step).Value);
            var left = lead + mine - his;
            var share = left > 0 ? 1 : lead / (lead - left);
            (seconds, place, lead) = (seconds + (his * share), place + (Step * share), left);
        }
        place -= MathF.Floor(place);
        // Unknown times make the comparison above false at once.
        return lead <= 0 && seconds <= horizon;
    }

    /// <summary>Twice per second: checks the open forecasts and makes new ones.</summary>
    public void Follow()
    {
        if (race.Now < _next) return;
        _next = race.Now + 0.5;
        for (var i = _openCount - 1; i >= 0; i--)
            if (IsDone(ref _open[i])) _open[i] = _open[--_openCount];
        var frame = race.Frame;
        for (var fast = 0; fast < frame.CarCount; fast++)
        {
            if (race.Info.Driver(fast) is not { } driver || !trail.OnTrack(frame, fast)) continue;
            for (var slow = 0; slow < frame.CarCount; slow++)
            {
                var road = TrafficTrail.Way(frame.Cars[fast].LapFraction, frame.Cars[slow].LapFraction);
                if (!(road > 0 && road < Farthest) || race.Info.Driver(slow) is not { } other || RelativeBoard.RoleOf(other, driver, 0) != RelativeRole.FasterClass || IsOpen(fast, slow) || !trail.OnTrack(frame, slow)) continue;
                if (_openCount == _open.Length || !Meet(fast, slow, NameFrom + 0.25f, out var seconds, out var place) || seconds < NameFrom - 2) continue;
                _open[_openCount++] = new Forecast(fast, slow, frame.SessionTime + seconds, place, road, frame.Cars[slow].LapFraction);
            }
        }
    }

    private bool IsOpen(int fast, int slow)
    {
        for (var i = 0; i < _openCount; i++)
            if (_open[i].Fast == fast && _open[i].Slow == slow) return true;
        return false;
    }

    /// <summary>Passed, given up, or one of the two went to the pits or away: that says nothing about the forecast.</summary>
    private bool IsDone(ref Forecast open)
    {
        if (!trail.OnTrack(race.Frame, open.Fast) || !trail.OnTrack(race.Frame, open.Slow)) return true;
        var (now, here) = (race.Frame.SessionTime, race.Frame.Cars[open.Slow].LapFraction);
        var road = TrafficTrail.Way(race.Frame.Cars[open.Fast].LapFraction, here);
        if (road > 0)
        {
            open = open with { Road = road, Place = here };
            if (now < open.Due + GiveUp) return false;
            Note(open, false);
            return true;
        }
        // Between two looks: where the distance between them became nothing.
        var place = open.Place + (TrafficTrail.Way(open.Place, here) * open.Road / (open.Road - road));
        Note(open, MathF.Abs(TrafficTrail.Way(open.Expected, place)) <= RightWithin);
        return true;
    }

    private void Note(in Forecast open, bool right)
    {
        if (race.Info.Driver(open.Fast) is not { } fast || race.Info.Driver(open.Slow) is not { } slow) return;
        var pair = PairOf(fast.ClassId, slow.ClassId);
        if (!_scores.TryGetValue(pair, out var score)) _scores[pair] = score = new Score();
        // Old results count less and less: the track dries, the field thins out.
        if (score.Checked >= Most) (score.Checked, score.Right) = (score.Checked / 2, score.Right / 2);
        score.Checked++;
        if (right) score.Right++;
        score.Trusted = score.Checked >= Enough && score.Right >= score.Checked * (score.Trusted ? 0.65f : 0.7f);
    }

    private sealed class Score
    {
        public float Checked, Right;
        public bool Trusted;
    }

    /// <summary>A meeting that should take place at session time <paramref name="Due"/> and lap fraction <paramref name="Expected"/>.</summary>
    /// <param name="Road">What was between the two at the last look, and <paramref name="Place"/> where the slower car was.</param>
    private readonly record struct Forecast(int Fast, int Slow, double Due, float Expected, float Road, float Place);
}
