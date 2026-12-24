using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>One corner, two ways: "third gear in turn five". For fixed setups it is all there is to tune. Which way comes next is said on the straight before, so nobody has to count laps.</summary>
internal sealed partial class SetupTalk
{
    /// <summary>Seconds before the corner, and after it the time in which it is too early for the next lap.</summary>
    private const float SaysItBefore = 9, AtLeastBefore = 3;
    /// <summary>Passes after which he says what came out of it, if it is not proven before.</summary>
    private const int EnoughPasses = 16;

    private GarageWords? _wantsTrial;
    /// <summary>What he does in the corner: the way that was told last, null at the beginning.</summary>
    private bool? _toldSecond;
    private int _judged;

    private bool TakeTrial(GarageWords words, RaceState race)
    {
        if (!words.Any(Says.Try | Says.Later | Says.Earlier | Says.Braking) || (words.Gear == 0 && float.IsNaN(words.Metres))) return false;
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
            // Later = nearer to the corner. Without a word for it, metres mean later: nobody asks to brake earlier by accident.
            var plan = wish.Gear > 0 ? new TrialPlan(corner, TrialKind.Gear, habit.Gear, wish.Gear) : new TrialPlan(corner, TrialKind.BrakePoint, habit.BrakePoint, habit.BrakePoint - (wish.Any(Says.Earlier) ? -wish.Metres : wish.Metres));
            if (plan.First == plan.Second || float.IsNaN(plan.Second)) Say("trial.unknown");
            else
            {
                (_toldSecond, _judged) = (null, 0);
                lab.Start(plan);
                Say(("trial.start", Sheet("trial").Where("where", PlaceOfCorner(race, corner))));
            }
        }
        return true;
    }

    private void FollowTrial(RaceState race)
    {
        if (_lab is not { Trial: { } trial, TrialResult: { } result }) return;
        if (!race.Frame.Player.Driving)
        {
            var passes = result.First + result.Second;
            if (passes <= _judged || race.Now - _outSince < Settled) return;
            _judged = passes;
            Say(("trial.result", ResultOf(trial, result, race)));
            return;
        }
        // Said once for each change of the way, on the straight before the corner.
        if (_toldSecond == _lab.WantsSecond || (_toldSecond is null && !_lab.WantsSecond) || Waits is not null || PlaceOfCorner(race, trial.Corner) is not { Kind: PlaceKind.Turn } place) return;
        if (SecondsTo(race, place.Fraction) is not (> AtLeastBefore and < SaysItBefore)) return;
        _toldSecond = _lab.WantsSecond;
        var facts = Sheet("trial");
        if (!_lab.WantsSecond) facts.Word("back", "yes");
        else if (trial.Kind == TrialKind.Gear) facts.Add("gear", trial.Second, FactKind.Gear).Where("where", place);
        else facts.Add("brake", trial.First - trial.Second, FactKind.Metres).Where("where", place);
        SayNow("trial.now", facts, 2);
    }

    private FactSheet ResultOf(TrialPlan trial, TrialResult result, RaceState race)
    {
        var facts = Sheet("trial").Where("where", PlaceOfCorner(race, trial.Corner)).Word("verdict", result.Verdict switch
        {
            Verdict.TooEarly or Verdict.NotComparable => "early", Verdict.NoRealDifference => "same", Verdict.ProvenBetter or Verdict.ProvenWorse => "proven", _ => "open",
        });
        return float.IsNaN(result.Gain) || result.Verdict == Verdict.NoRealDifference ? facts : facts.Add(result.Gain > 0 ? "better_by" : "worse_by", MathF.Abs(result.Gain), FactKind.Seconds, 2);
    }
}
