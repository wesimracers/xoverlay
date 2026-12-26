using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>One corner, two ways: "third gear in turn five". For fixed setups it is all there is to tune. Which way comes next is said on the straight before, so nobody has to count laps.</summary>
internal sealed partial class SetupTalk
{
    /// <summary>Seconds before the corner, and after it the time in which it is too early for the next lap.</summary>
    private const float SaysItBefore = 9, AtLeastBefore = 3;
    /// <summary>Laps after which he says it once more when the driver has not done it, and how often.</summary>
    private const int SaysItAgainAfter = 2, Reminders = 2;

    private GarageWords? _wantsTrial;
    /// <summary>What he does in the corner: the way that was told last, null at the beginning.</summary>
    private bool? _toldSecond;
    private int _toldOnLap, _reminded;
    /// <summary>He was on the track for it, and has not heard yet what came out of it.</summary>
    private bool _hasDriven;

    private bool TakeTrial(GarageWords words, RaceState race)
    {
        // "Let me try third in Karussell."
        if (words is { Gear: 0, OtherGear: > 0 } && words.Any(Says.Try | Says.Test) && CornerIn(words, race) > 0) words = words with { Gear = words.OtherGear };
        // "Second or third gear in turn five?" says it all. Metres alone can be anything.
        var isTrial = (words.Gear > 0 && (words.Turn > 0 || CornerIn(words, race) > 0)) || (words.Any(Says.Try | Says.Later | Says.Earlier | Says.Braking) && (words.Gear > 0 || words.Metres > 0));
        if (!isTrial) return false;
        if (race.Session.IsRace)
        {
            Say("setup.race");
            return true;
        }
        _wantsTrial = words;
        if (CornerIn(words, race) is > 0 and var corner) return StartTrial(race, corner);
        Ask(race, Asks.TrialWhere, "trial.where");
        return true;
    }

    private bool StartTrial(RaceState race, int corner)
    {
        Close();
        if (_wantsTrial is not { } wish) return false;
        _wantsTrial = null;
        if (!_lab.Habits.TryGetValue(corner, out var habit) || habit.Gear < 1) Say("trial.unknown");
        else
        {
            // "Second or third gear?" The other one is the one that he does not take today.
            var gear = wish.Gear == habit.Gear && wish.OtherGear > 0 ? wish.OtherGear : wish.Gear;
            // Later = nearer to the corner. Without a word for it, metres mean later: nobody asks to brake earlier by accident.
            var plan = gear > 0 ? new TrialPlan(corner, TrialKind.Gear, habit.Gear, gear)
                : new TrialPlan(corner, TrialKind.BrakePoint, habit.BrakePoint, habit.BrakePoint - (wish.Any(Says.Earlier) ? -wish.Metres : wish.Metres));
            if (plan.First == plan.Second) Say("trial.same");
            else if (float.IsNaN(plan.Second)) Say("trial.unknown");
            else
            {
                (_toldSecond, _reminded, _hasDriven) = (null, 0, false);
                // One thing at a time: what he wants to try himself comes before what he was led to.
                LeaveDials();
                lab.Start(plan);
                Say(("trial.start", Sheet("trial").Where("where", race.Track.PlaceOfCorner(corner))));
            }
        }
        return true;
    }

    private void FollowTrial(RaceState race)
    {
        if (_lab is not { Trial: { } trial, TrialResult: { } result }) return;
        if (!race.Frame.Player.Driving)
        {
            if (!_hasDriven || race.Now - _outSince < Settled) return;
            _hasDriven = false;
            Say(("trial.result", ResultOf(trial, result, race)));
            return;
        }
        _hasDriven = true;
        // He has not done it: perhaps he has not heard it, or has forgotten it.
        if (_toldSecond is not null && !_lab.LastPassCounted && LapOf(race) - _toldOnLap >= SaysItAgainAfter && _reminded < Reminders) (_toldSecond, _reminded) = (null, _reminded + 1);
        // Said once for each change of the way, on the straight before the corner.
        if (_toldSecond == _lab.WantsSecond || (_toldSecond is null && !_lab.WantsSecond) || Waits is not null || race.Track.PlaceOfCorner(trial.Corner) is not { Kind: PlaceKind.Turn } place) return;
        if (SecondsTo(race, place.Fraction) is not (> AtLeastBefore and < SaysItBefore)) return;
        (_toldSecond, _toldOnLap) = (_lab.WantsSecond, LapOf(race));
        var facts = Sheet("trial");
        if (!_lab.WantsSecond) facts.Word("back", "yes");
        else if (trial.Kind == TrialKind.Gear) facts.Add("gear", trial.Second, FactKind.Gear).Where("where", place);
        else facts.Add("brake", trial.First - trial.Second, FactKind.Metres).Where("where", place);
        SayNow("trial.now", facts, 2);
    }

    private FactSheet ResultOf(TrialPlan trial, TrialResult result, RaceState race)
    {
        var facts = Sheet("trial").Where("where", race.Track.PlaceOfCorner(trial.Corner)).Word("verdict", result.Verdict switch
        {
            Verdict.TooEarly or Verdict.NotComparable => result.Second == 0 && _toldSecond == true ? "not-done" : "early", Verdict.NoRealDifference => "same", Verdict.ProvenBetter or Verdict.ProvenWorse => "proven", _ => "open",
        });
        return float.IsNaN(result.Gain) || result.Verdict == Verdict.NoRealDifference ? facts : facts.Add(result.Gain > 0 ? "better_by" : "worse_by", MathF.Abs(result.Gain), FactKind.Seconds, 2);
    }
}
