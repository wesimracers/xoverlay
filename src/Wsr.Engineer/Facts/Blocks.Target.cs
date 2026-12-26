using Wsr.Core.Race;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Facts;

/// <summary>
/// The driver against his target lap. A lap of somebody else is treated like a bought setup: until the driver opens it nothing of it
/// goes to an AI, not even a difference. Our own sentences may say it, on this PC: see <see cref="FactSheet.StaysHere"/>.
/// </summary>
internal sealed partial class Blocks
{
    public const string AgainstTarget = "against_target";
    private const string InCorner = "target_corner";
    /// <summary>Seconds and metres: what is less is no difference that anybody could feel.</summary>
    private const float FeltSeconds = 0.05f, FeltMetres = 4;

    /// <summary>He drives against a lap that is not his to pass on, and he has not opened it for the AI.</summary>
    public static bool IsClosed(RaceState race) => race.Target.Lap is { Bought: true } && !race.Settings.Target.BoughtAllowed;

    /// <summary>For the picture: against which lap he drives, and how far he is away from it. In a race he has other things to think of, and can still ask.</summary>
    public void Target()
    {
        if (race.Target.Lap is not { } target) return;
        if (race.Session.IsRace)
        {
            // What he loses in a corner says something only beside the name of the lap that it is held against.
            if (IsClosed(race) || race.Target.Worst.Count == 0) return;
            Sheet.Block(AgainstTarget).Word("is", NameOf(target));
            Put("lap_time", target.Time, FactKind.LapTime);
        }
        else if (IsClosed(race)) Sheet.Block(AgainstTarget).Word("is", "a lap of somebody else, and you do not get to see it").Word("say", "compare_target answers him all the same");
        else WholeLap();
    }

    /// <summary>The answer to the look-up. A lap that is closed is handled before it gets here.</summary>
    /// <param name="corner">The number or the name of a corner, empty = where he loses most.</param>
    public void CompareTarget(string corner)
    {
        // const string noTarget = "He has no target lap for this car on this track yet. A clean lap of his own is one, or a lap file that he adds on the page Target lap.";  // 261226-174142 CLA
        const string noTarget = "He has no target lap for this car on this track yet. A clean lap of his own is one, or a lap file that he adds on the page Overlays, Inputs.";  // 261226-174142 CLA
        if (IsClosed(race)) Problem("not_for_you", "This lap belongs to somebody else and stays on his PC.");
        else if (race.Target.IsTooWet) Problem("wet", "The track is wet and the target lap was driven in the dry: it says nothing now.");
        else if (race.Target.Lap is null) Problem("no_target", noTarget);
        else if (race.Target.Corners.Count == 0) Problem("no_data_yet", "I need three laps without a mistake before I can compare him with the target.");
        else
        {
            WholeLap();
            if (corner.Length == 0)
            {
                for (var i = 0; i < race.Target.Worst.Count; i++) Whole(race.Target.Worst[i], $"{InCorner}_{i + 1}");
                if (race.Target.Worst.Count == 0) Sheet.Block(InCorner).Word("is", "no corner stands out");
            }
            else if (CornerWords.Of(corner, race.Track) is not { } asked) UnknownCorner();
            else if (race.Target.Corners.FirstOrDefault(one => one.Corner.Number == asked.Number) is { } found) Whole(found, InCorner);
            else Problem("not_compared", "Both take this bend flat out, so there is nothing to compare: its time belongs to the corner before.");
        }
    }

    private static string NameOf(TargetLap lap) => lap.Source == TargetSource.OwnBest ? "own_best" : "another_lap";

    /// <summary>For a call: the whole lap, or what keeps us from comparing.</summary>
    private void WholeLap()
    {
        Sheet.Block(AgainstTarget);
        if (race.Target.Lap is not { } target)
        {
            if (race.Target.IsTooWet) Sheet.Word("not_now", "wet");
            return;
        }
        if (IsClosed(race)) Sheet.KeepHere();
        Sheet.Word("is", NameOf(target));
        Put("lap_time", target.Time, FactKind.LapTime);
        var corners = race.Target.Corners;
        if (corners.Count == 0)
        {
            Number("needs", race.Target.LapsMissing, FactKind.Laps);
            return;
        }
        var (lost, covered) = (0f, 0f);
        foreach (var corner in corners)
        {
            var part = corner.Until - corner.From;
            (lost, covered) = (lost + corner.Lost, covered + (part > 0 ? part : part + 1));
        }
        // Where a corner is missing, the others are not the whole lap.
        if (covered < 0.98f) return;
        Difference(lost);
        var everywhere = race.Target.Everywhere * target.Time;
        if (everywhere < FeltSeconds) return;
        Put("lost_everywhere", everywhere, FactKind.Seconds, 1);
        // More than in any single corner.
        if (race.Target.Worst is [var worst, ..] && everywhere >= worst.Worth) Sheet.Word("most", "everywhere");
    }

    /// <summary>For a call: the corner it is about, or the worst one and the next.</summary>
    /// <param name="next">0 = the worst, 1 = the one after it.</param>
    private void CornerAgainstTarget(in CallSubject subject, string block, int next)
    {
        Sheet.Block(block);
        if (IsClosed(race)) Sheet.KeepHere();
        if (subject.Place.Kind == PlaceKind.Unknown)
        {
            if (next < race.Target.Worst.Count) Compared(race.Target.Worst[next], block);
            return;
        }
        if (next > 0 || race.Target.Corners.Count == 0) return;
        var asked = float.IsNaN(subject.Place.Fraction) ? race.Track.CornerWith(subject.Place.Turn) : race.Track.CornerAt(subject.Place.Fraction);
        if (asked is null || race.Target.Corners.FirstOrDefault(corner => corner.Corner.Number == asked.Number) is not { } found) Sheet.Word("compared", "no");
        else Compared(found, block);
    }

    /// <summary>The same for somebody who has asked for this corner: also what both do alike, because that says where it cannot come from, and the speeds themselves.</summary>
    private void Whole(TargetCorner corner, string block)
    {
        Compared(corner, block);
        if (MathF.Abs(corner.BrakesLater) < FeltMetres) Sheet.Word("brakes", "at the same place");
        if (MathF.Abs(corner.ThrottleEarlier) < FeltMetres) Sheet.Word("throttle", "at the same place");
        if (race.Driving.BestAndUsual(corner.Corner.Number) is not var (_, usual) || !float.IsFinite(corner.SlowestFaster)) return;
        Put("my_slowest", usual.ApexSpeed, FactKind.Speed);
        Put("target_slowest", usual.ApexSpeed + corner.SlowestFaster, FactKind.Speed);
    }

    /// <summary>One corner. Every difference says what the target does. Nobody brakes to the metre: metres come in steps of five.</summary>
    private void Compared(TargetCorner corner, string block)
    {
        const float faster = 0.4f;
        Sheet.Block(block);
        At("where", race.Track.PlaceOfCorner(corner.Corner.Number));
        // As on the page: what he loses here on top of what he loses everywhere, so that all of it together is the whole lap.
        if (corner.Lost >= FeltSeconds && corner.Worth < FeltSeconds) Sheet.Word("lost", "as_everywhere");
        else Difference(corner.Lost < FeltSeconds ? corner.Lost : corner.Worth);
        Word("cause", corner.Worth < FeltSeconds ? null : corner.Cause switch
        {
            TargetCause.BrakesLater => "brakes_later", TargetCause.BrakesLess => "brakes_less", TargetCause.CarriesSpeed => "more_speed_inside", TargetCause.ThrottleEarlier => "throttle_earlier",
            TargetCause.OtherGear => "other_gear", TargetCause.SpeedOnTheStraight => "on_the_straight", _ => null,
        });
        Metres(corner.BrakesLater, "brake_later", "brake_earlier");
        Metres(corner.ThrottleEarlier, "throttle_earlier", "throttle_later");
        if (MathF.Abs(corner.SlowestFaster) >= faster) Put(corner.SlowestFaster > 0 ? "faster_inside" : "slower_inside", MathF.Abs(corner.SlowestFaster), FactKind.Speed);
        if (corner.HisGear > 0) Sheet.Add("gear", corner.HisGear, FactKind.Gear);
        if (corner.Gear > 0 && corner.Gear != corner.HisGear) Sheet.Add("my_gear", corner.Gear, FactKind.Gear);

        void Metres(float metres, string more, string less)
        {
            const float step = 5;
            if (MathF.Abs(metres) >= FeltMetres) Put(metres > 0 ? more : less, MathF.Max(1, MathF.Round(MathF.Abs(metres) / step)) * step, FactKind.Metres);
        }
    }

    /// <summary>Never a negative number: the word says who was quicker.</summary>
    private void Difference(float lost)
    {
        if (MathF.Abs(lost) < FeltSeconds) Sheet.Word("level", "yes");
        else Put(lost > 0 ? "lost" : "won", MathF.Abs(lost), FactKind.Seconds, 1);
    }

    private void UnknownCorner()
    {
        var known = race.Track.Corners.Select(corner => corner.Official).Where(number => number > 0).Distinct().ToList();
        Problem("unknown_corner", "I do not know this corner by its number.", known.Count > 0 ? "turns I know: " + string.Join(", ", known) : "ask for corner 0: where he loses most");
    }
}
