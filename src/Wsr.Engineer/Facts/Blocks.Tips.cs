using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>What there is to say about a lap that has just ended and about the one corner that he and the driver work on. Worked out once, by whoever follows him round the track.</summary>
public sealed record LapTalk
{
    /// <summary>Seconds, NaN when nobody speaks of the lap; and how much slower it was than his best one before it, below 0 = quicker, NaN when it is the first.</summary>
    public float Time { get; init; } = float.NaN;
    public float Off { get; init; } = float.NaN;
    /// <summary>False = the game does not count it.</summary>
    public bool Counts { get; init; } = true;
    /// <summary>The quickest of his class so far.</summary>
    public bool OfClass { get; init; }
    /// <summary>What the corner costs him and why. Null = nothing to say about one.</summary>
    public TargetLoss? Loss { get; init; }
    public Place Place { get; init; }
    /// <summary>He was told of it before; and what to do there he hears later, right before the place.</summary>
    public bool Again { get; init; }
    public bool Later { get; init; }
    /// <summary>Seconds that this pass was better than what he did before, and that are still to be found; NaN = not measured, or not worth a number.</summary>
    public float Gained { get; init; } = float.NaN;
    public float Left { get; init; } = float.NaN;
    /// <summary>Which of the words for the same thing it is the turn of.</summary>
    public int Turn { get; init; }
}

/// <summary>The lap and the corner, for the calls "lap." and "tip.".</summary>
internal sealed partial class Blocks
{
    /// <summary>So many ways there are to say what he does in a corner, and what to do there. See the end of the word files.</summary>
    private const int Ways = 3;

    private void LapJustEnded(LapTalk? talk)
    {
        // The first laps are always much slower than the next ones: that is no progress to count.
        const float progress = 2;
        Sheet.Block("lap");
        if (talk is null || !(talk.Time > 0)) return;
        Put("time", talk.Time, FactKind.LapTime);
        if (!talk.Counts) Sheet.Word("counts", "no");
        else if (float.IsNaN(talk.Off)) Sheet.Word("first", "yes");
        else if (talk.Off < 0) Sheet.Word("best", talk.OfClass ? "of_class" : "yes");
        else if (talk.Off < FeltSeconds) Sheet.Word("level", "yes");
        if (MathF.Abs(talk.Off) >= FeltSeconds && talk.Off > -progress) Put(talk.Off < 0 ? "better" : "off", MathF.Abs(talk.Off), FactKind.Seconds, 1);
    }

    /// <summary>The corner, and one thing to do there. Metres come in steps of five and never more of them at once than a driver dares.</summary>
    private void TipFor(LapTalk? talk)
    {
        const float step = 5, dares = 15, daresOfOthers = 10, dose = 20, feltSpeed = 0.5f, touch = 8, rolls = 0.3f;
        Sheet.Block("tip");
        if (talk?.Loss is not { } loss) return;
        // A lap of somebody else stays here, and so does every word that comes from it.
        if (loss.Against.Bought && !race.Settings.Target.BoughtAllowed) Sheet.KeepHere();
        var corner = loss.Corner;
        At("corner", talk.Place);
        At("where", talk.Place);
        Put("lost", loss.IsSlip ? loss.Now : corner.Worth, FactKind.Seconds, 1);
        Yes("again", talk.Again);
        Put("gained", talk.Gained, FactKind.Seconds, 1);
        Put("left", talk.Left, FactKind.Seconds, 1);
        if (loss.IsSlip)
        {
            Sheet.Word("slip", "yes");
            return;
        }
        var (does, shall) = corner.Cause switch
        {
            TargetCause.BrakesLater => (corner.BrakesLater < touch ? "brakes_a_touch_early" : "brakes_early", "brake_later"), TargetCause.CarriesSpeed => ("slow_inside", "more_speed"),
            TargetCause.ThrottleEarlier => (corner.RollsLess >= rolls ? "rolls" : "late_throttle", "throttle_earlier"), TargetCause.LiftsLater => ("lifts", "keep_down"), TargetCause.SpeedOnTheStraight => ("slow_exit", ""), _ => ("", ""),
        };
        if (does.Length > 0)
        {
            Sheet.Word("is", $"{does}_{(talk.Turn % Ways) + 1}");
            if (shall.Length > 0 && !talk.Later) Sheet.Word("do", $"{shall}_{(talk.Turn % Ways) + 1}");
        }
        if (corner.Cause == TargetCause.BrakesLater) Metres("brake_later", corner.BrakesLater, loss.Against.Source == TargetSource.OwnBest ? dares : daresOfOthers);
        if (corner.Cause == TargetCause.ThrottleEarlier) Metres("throttle_earlier", corner.ThrottleEarlier, dose);
        if (corner.Cause == TargetCause.CarriesSpeed && corner.SlowestFaster >= feltSpeed) Put("faster_inside", corner.SlowestFaster, FactKind.Speed);
        if (corner.Cause == TargetCause.OtherGear && corner.HisGear > 0) Sheet.Add("gear", corner.HisGear, FactKind.Gear);

        void Metres(string key, float metres, float most) => Put(key, Math.Min(most, MathF.Max(1, MathF.Round(metres / step)) * step), FactKind.Metres);
    }

    /// <summary>So many laps in a row lie so close together.</summary>
    private void Rhythm(LapTalk? talk)
    {
        Sheet.Block("rhythm");
        if (talk is not { Turn: > 0, Off: >= 0 }) return;
        Sheet.Add("even", talk.Turn, FactKind.Laps);
        Sheet.Add("within", MathF.Max(0.1f, MathF.Ceiling(talk.Off * 10) / 10), FactKind.Seconds, 1);
    }
}
