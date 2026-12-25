using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Garage;

/// <summary>
/// Too much steering: the front tyres are turned beyond the angle at which they grip best, again and again in the same corner. In practice and
/// testing only, right after that corner, one corner at a time. When it is gone he says so once, and only then looks at the next one.
/// </summary>
internal sealed class WheelNotice(Func<bool> isTaken) : Notice("too-much-wheel")
{
    /// <summary>Seconds in a corner that are too long, and that are as good as none.</summary>
    private const float TooLong = 0.3f, Gone = 0.1f;
    /// <summary>Of the last five passes, how often; laps until he says it again, and until he gives up on a corner.</summary>
    private const int Often = 3, Of = 5, LapsBetween = 4, GivesUp = 12;
    /// <summary>
    /// Seconds after the end of the corner in which he begins to look for a quiet place, and until he has found one: a second later comes
    /// the next corner, but he still knows which one is meant.
    /// </summary>
    private const float RightAfter = 4, StillFresh = 12;

    private readonly Dictionary<int, List<(float Seconds, float Degrees)>> _passes = [];
    /// <summary>The corner he works on, 0 = none, and whether he has told it by now.</summary>
    private int _corner, _toldOnLap, _tellsPraise;
    private bool _isTold;
    private float _degrees;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;
    /// <summary>It has its own pace: four laps between two words about his hands.</summary>
    public override bool Counts => false;

    public override void Reset()
    {
        _passes.Clear();
        (_corner, _toldOnLap, _tellsPraise, _isTold) = (0, -LapsBetween, 0, false);
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind != RaceEventKind.LapAnalysed || race.Session.Kind is not (SessionKind.Practice or SessionKind.Testing)) return;
        foreach (var pass in race.Driving.LastPasses)
        {
            if (float.IsNaN(pass.FrontOverSlip)) continue;
            if (!_passes.TryGetValue(pass.Corner, out var known)) _passes[pass.Corner] = known = [];
            known.Add((pass.FrontOverSlip, pass.FrontOverAngle));
            if (known.Count > Of) known.RemoveAt(0);
        }
        var lap = LapOf(race);
        if (_corner > 0 && _isTold)
        {
            // Two clean ones in a row after he was told: that was it.
            if (_passes.GetValueOrDefault(_corner) is [.., var before, var last] && before.Seconds < Gone && last.Seconds < Gone && lap - _toldOnLap >= 2) (_tellsPraise, _corner) = (_corner, 0);
            else if (lap - _toldOnLap > GivesUp) _corner = 0;
            return;
        }
        if (lap - _toldOnLap < LapsBetween) return;
        var worst = 0f;
        _corner = 0;
        foreach (var (corner, passes) in _passes)
            if (passes.Count(pass => pass.Seconds > TooLong) >= Often && passes[^1].Seconds > TooLong && passes.Sum(pass => pass.Seconds) is var sum && sum > worst && race.Track.PlaceOfCorner(corner).HasName())
                (worst, _corner, _degrees) = (sum, corner, passes.Where(pass => pass.Seconds > TooLong).Average(pass => pass.Degrees));
    }

    public override void Look(RaceState race)
    {
        var corner = _tellsPraise > 0 ? _tellsPraise : _isTold ? 0 : _corner;
        if (corner == 0 || Waits is not null || !race.Frame.Player.Driving || isTaken()) return;
        // When he has just come out of it, he still feels it in his hands.
        if (race.Track.CornerBefore(race.Frame.PlayerCar.LapFraction)?.Number != corner || race.Track.SecondsSinceExit is not (>= 0 and < RightAfter) || race.Track.Load > 1) return;
        var facts = new FactSheet(default, sendNames: false).Block("wheel");
        if (_tellsPraise == 0) facts.Add("over", _degrees * (MathF.PI / 180), FactKind.Angle).Where("where", race.Track.PlaceOfCorner(corner));
        Want(race, _tellsPraise > 0 ? "wheel.better" : "wheel.too-much", StillFresh, new CallSubject(-1, Event: new RaceEvent { Number = corner }) { Facts = facts }, urgency: 3, tries: true);
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate != Fate.Said) return;
        if (_tellsPraise > 0) (_tellsPraise, _toldOnLap, _isTold) = (0, LapOf(race), false);
        else (_isTold, _toldOnLap) = (true, LapOf(race));
        _passes.Remove((int)remark.Subject.Event.Number);
    }
}

/// <summary>Four clicks in the cockpit that brought nothing, one after the other: time to go back to where he began. Said once. What a single click brought he only hears when he asks.</summary>
internal sealed class ClickNotice(Func<bool> doNotHelp) : Notice("clicks")
{
    private bool _told;

    public override double Every => 5;
    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _told = false;

    public override void Look(RaceState race)
    {
        if (!_told && race.Session.Kind is SessionKind.Practice or SessionKind.Testing && doNotHelp()) Want(race, "click.no-help", 200, new CallSubject(-1) { Facts = new FactSheet(default, sendNames: false) });
    }

    protected override void Over(RaceState race, Remark remark) => _told = true;
}
