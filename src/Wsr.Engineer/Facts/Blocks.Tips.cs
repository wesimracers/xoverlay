using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>What there is to say about a lap that has just ended and about the one corner that he and the driver work on. Worked out once, by whoever follows him round the track.</summary>
public sealed record LapTalk
{
    /// <summary>Seconds, NaN when nobody speaks of the lap; and how much slower it was than his best one before it, below 0 = quicker, NaN when it is the first.</summary>
    public float Time { get; init; } = float.NaN;
    public float Off { get; init; } = float.NaN;
    /// <summary>And than the lap before, NaN when he has not heard the time of that one.</summary>
    public float Since { get; init; } = float.NaN;
    /// <summary>False = the game does not count it.</summary>
    public bool Counts { get; init; } = true;
    /// <summary>The quickest of his class so far.</summary>
    public bool OfClass { get; init; }
    /// <summary>What the corner costs him and why. Null = nothing to say about one.</summary>
    public TargetLoss? Loss { get; init; }
    public Place Place { get; init; }
    /// <summary>He was told of it before; what to do there he hears later, right before the place; and this is so early that another corner comes first.</summary>
    public bool Again { get; init; }
    public bool Later { get; init; }
    public bool IsEarly { get; init; }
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
        // The first time he hears it he does not know the minute yet.
        if (talk.Counts && float.IsNaN(talk.Off)) Put("whole_time", talk.Time, FactKind.LapTime);
        if (MathF.Abs(talk.Off) >= FeltSeconds && talk.Off > -progress) Put(talk.Off < 0 ? "better" : "off", MathF.Abs(talk.Off), FactKind.Seconds, 1);
        else if (talk.Off is < 0 and > -FeltSeconds) Sheet.Word("just", "yes");
        // How far off he is he has just heard: a driver who drives the same again does not want to hear it again. The same is what sounds the same.
        if (talk.Off >= FeltSeconds && MathF.Round(talk.Time * 10) == MathF.Round((talk.Time - talk.Since) * 10)) Sheet.Word("again", "yes");
    }

    /// <summary>The corner, and one thing to do there. Metres come in steps of five and never more of them at once than a driver dares.</summary>
    private void TipFor(LapTalk? talk)
    {
        const float step = 5, dares = 15, daresOfOthers = 10, dose = 20, touch = 8, rolls = 0.3f;
        Sheet.Block("tip");
        if (talk?.Loss is not { } loss) return;
        // A lap of somebody else stays here, and so does every word that comes from it.
        if (loss.Against.Bought && !race.Settings.Target.BoughtAllowed) Sheet.KeepHere();
        var corner = loss.Corner;
        if (talk.Place.HasName())
        {
            At("corner", talk.Place);
            At("where", talk.Place);
        }
        // Where another corner lies in between he has to hear which one is meant.
        Yes("after_this", talk.IsEarly);
        Sheet.Word("passed", LastSlowed() is { } last && last.Number != corner.Corner.Number ? "yes" : "no");
        // What it has cost on the lap he has just driven: that he can see on his delta too. "Four tenths off. Still turn seven." is enough when it is the same number.
        if (!(talk.Again && MathF.Round(loss.Now * 10) == MathF.Round(talk.Off * 10))) Put("lost", loss.Now, FactKind.Seconds, 1);
        Yes("again", talk.Again);
        Put("gained", talk.Gained, FactKind.Seconds, 1);
        Put("left", talk.Left, FactKind.Seconds, 1);
        if (loss.IsSlip)
        {
            Sheet.Word(loss.Spoiled ? "wide" : "slip", "yes");
            return;
        }
        // What he shall do there, and which of the ways to say it is the shortest one.
        var (does, shall, briefly) = corner.Cause switch
        {
            TargetCause.BrakesLater => (corner.BrakesLater < touch ? "brakes_a_touch_early" : "brakes_early", "brake_later", 1), TargetCause.CarriesSpeed => ("slow_inside", "more_speed", 2),
            TargetCause.ThrottleEarlier => (corner.RollsLess >= rolls ? "rolls" : "late_throttle", "throttle_earlier", 1), TargetCause.LiftsLater => ("lifts", "keep_down", 2),
            TargetCause.SpeedOnTheStraight => ("slow_exit", "", 0), _ => ("", "", 0),
        };
        if (does.Length > 0) Sheet.Word("is", $"{does}_{(talk.Turn % Ways) + 1}");
        if (shall.Length > 0 && !talk.Later) Sheet.Word("do", $"{shall}_{(talk.Turn % Ways) + 1}").Word("briefly", $"{shall}_{briefly}");
        if (corner.Cause == TargetCause.BrakesLater) Metres("brake_later", corner.BrakesLater, loss.Against.Source == TargetSource.OwnBest ? dares : daresOfOthers);
        if (corner.Cause == TargetCause.ThrottleEarlier) Metres("throttle_earlier", corner.ThrottleEarlier, dose);
        if (corner.Cause == TargetCause.OtherGear && corner.HisGear > 0) Sheet.Add("gear", corner.HisGear, FactKind.Gear);

        void Metres(string key, float metres, float most) => Put(key, Math.Min(most, MathF.Max(1, MathF.Round(metres / step)) * step), FactKind.Metres);
    }

    /// <summary>The corner that he has slowed down for last.</summary>
    private Corner? LastSlowed()
    {
        var (last, here) = ((Corner?)null, HasMe ? Frame.PlayerCar.LapFraction : 0);
        foreach (var corner in race.Track.Corners)
            if (corner.Slows && (last is null || LapPlace.Ahead(corner.BrakingStart, here) < LapPlace.Ahead(last.BrakingStart, here))) last = corner;
        return last;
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
