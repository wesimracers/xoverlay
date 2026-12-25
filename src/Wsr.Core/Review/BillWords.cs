using Wsr.Core.History;
using Wsr.Core.Util;

namespace Wsr.Core.Review;

/// <summary>The bill in words, for the page, the picture and whoever tells it. It says where the time went and never why.</summary>
public static class BillWords
{
    /// <summary>The one thing to know, then what decided it: "96.4 s behind the winner.", or "Your race ended on lap 46." and how it stood then.</summary>
    public static string[] Headline(SessionRecord race, RaceBill bill)
    {
        var result = $"{Result(race, bill)}.";
        return EndedEarly(race) is { Length: > 0 } early ? [early, $"At that time: {char.ToLowerInvariant(result[0])}{result[1..]}", Reason(bill)] : [result, Reason(bill)];
    }

    /// <summary>Empty for a race that was driven to the flag.</summary>
    public static string EndedEarly(SessionRecord race) => race.End switch
    {
        SessionEnd.Disqualified => "You were disqualified.",
        SessionEnd.Retired => $"Your race ended on lap {race.Laps + 1}.",
        SessionEnd.Left => $"You left on lap {race.Laps + 1}.",
        _ => "",
    };

    /// <summary>"133.0 s behind the winner", "You won by 12.4 s".</summary>
    public static string Result(SessionRecord race, RaceBill bill) => bill.Gap switch
    {
        > 0 => $"{Seconds(bill.Gap)} behind {Other(race, bill)}",
        < 0 when race is { End: SessionEnd.Finished, ClassPlace: 1 } && bill.Place == 2 => $"You won by {Seconds(bill.Gap)}",
        < 0 => $"{Seconds(bill.Gap)} ahead of {Other(race, bill)}",
        _ => $"Level with {Other(race, bill)} at the line",
    };

    /// <summary>What decided it, and what worked against that when it was much: "Pace cost the most: 1.6 s on every normal lap. The pit lane gave 6.2 s back."</summary>
    public static string Reason(RaceBill bill)
    {
        const float much = 0.25f, least = 1;
        var unseen = bill.Lines.FirstOrDefault(line => line.Part == BillPart.NotSeen);
        var missed = Math.Max(unseen.MyCount, unseen.TheirCount);
        // With the stops of one car among the laps nobody saw, every other line can mislead.
        if (missed > bill.Laps * much) return $"The app saw only {bill.Laps - missed} of {bill.Laps} laps, too few to say what decided it.";
        var exact = bill.Lines.Where(line => !line.IsEstimate).ToList();
        var (lost, won) = (exact.MaxBy(line => line.Seconds), exact.MinBy(line => line.Seconds));
        var behind = bill.Gap > 0 || (bill.Gap == 0 && lost.Seconds >= -won.Seconds);
        var (most, back) = behind ? (lost, won) : (won, lost);
        if (most.Seconds == 0) return "Nothing between the two of you.";
        var first = $"{Subject(most.Part)} {(behind ? "cost" : "brought")} the most: {Amount(most, bill.Laps)}.";
        var against = MathF.Abs(back.Seconds) >= least && MathF.Sign(back.Seconds) != MathF.Sign(most.Seconds) && MathF.Abs(back.Seconds) >= much * MathF.Abs(most.Seconds);
        return !against ? first : $"{first} {Subject(back.Part)} {(behind ? $"gave {Seconds(back.Seconds)} back" : $"took {Seconds(back.Seconds)}")}.";
    }

    /// <summary>What the comparison leaves out: laps that only one of the two has driven, and laps that nobody saw. Empty when there is nothing of that.</summary>
    public static string Reach(RaceBill bill, int myLaps)
    {
        var sentences = new List<string>(2);
        var unseen = bill.Lines.FirstOrDefault(line => line.Part == BillPart.NotSeen);
        if (bill.TheirLaps > bill.Laps && myLaps > bill.Laps) sentences.Add($"After lap {bill.Laps} the app has not seen both of you at the line.");
        else if (bill.TheirLaps > bill.Laps) sentences.Add($"The other car drove {Format.Count(bill.TheirLaps - bill.Laps, "more lap")} after that.");
        else if (myLaps > bill.Laps) sentences.Add($"The other car did not drive further, you drove {Format.Count(myLaps - bill.Laps, "more lap")}.");
        if (unseen.MyCount + unseen.TheirCount > 0) sentences.Add("The app has not seen every lap. What was lost or won there has a line of its own.");
        return string.Join(' ', sentences);
    }

    /// <summary>
    /// "Much of the pace you lost is in turn 5 and after turn 9." How much it was stands in the bill, and one number for it is enough.
    /// Empty while nobody knows, and when the laps that were compared tell another story than the whole race.
    /// </summary>
    public static string OnTheLap(RaceBill bill)
    {
        const float level = 0.05f;
        if (bill.Sections.Count == 0) return "";
        var (each, pace) = (bill.Sections.Sum(), bill.Lines.FirstOrDefault(line => line.Part == BillPart.Pace).Seconds / bill.Laps);
        if (MathF.Abs(each) < level && MathF.Abs(pace) < level) return "On a normal lap there was next to nothing between the two of you.";
        if (each / pace is not (> 0.5f and < 2)) return "";
        var what = $"pace you {(each > 0 ? "lost" : "won")}";
        return bill.Places.Count == 0 ? $"The {what} is spread over the whole lap." : $"Much of the {what} is {Format.List([.. bill.Places.Select(Where)])}.";
    }

    private static string Where(Race.Place place) => SessionNumbers.WordsFor(place) is not { } words ? $"at {place.Fraction * 100:F0} % of the lap" : place.Kind == Race.PlaceKind.Turn ? $"in {words}" : words;

    public static string Title(BillPart part) => part switch
    {
        BillPart.Pace => "Pace", BillPart.SlowLaps => "Slow laps", BillPart.LapToLap => "Lap to lap", BillPart.PitLane => "Pit lane", BillPart.InAndOutLaps => "In and out laps", BillPart.FirstLap => "First lap",
        BillPart.Yellow => "Under yellow", BillPart.NotSeen => "Laps not seen", BillPart.Traffic => "Other classes", _ => "Penalties",
    };

    /// <summary>What stands behind a line: both cars beside each other, or what it measures where only the difference means something.</summary>
    public static string Detail(BillLine line) => line.Part switch
    {
        BillPart.Pace => $"{Side(line, mine: true)} against {Side(line, mine: false)} on a normal lap",
        BillPart.LapToLap => "The small rest of all other laps",
        BillPart.InAndOutLaps => "What they cost outside the pit lane",
        BillPart.FirstLap => "From the green flag on, grid included",
        BillPart.NotSeen => $"{line.MyCount} of yours, {line.TheirCount} of theirs",
        _ => $"{Side(line, mine: true)} against {Side(line, mine: false)}",
    };

    /// <summary>How it is counted, one line for each part. For people who want to know it exactly.</summary>
    public static IReadOnlyList<string> Rules { get; } =
    [
        "Pace: the normal lap of a car is the middle one of the nine nearest free laps, so it moves with tyres, fuel and weather.",
        "Slow laps: more than 3 % slower than the car's own normal lap. What they cost beyond it stands here.",
        "Pit lane: from the entry line to the exit line, less what the road beside it takes at normal pace.",
        "The lines add up to the gap, to the tenth. They say where the time went, never why.",
    ];

    /// <summary>One car's side of a line: "1:36.2", "4 laps, 21.0 s", "3 visits, 95.2 s".</summary>
    private static string Side(BillLine line, bool mine)
    {
        var (seconds, count) = mine ? (line.Mine, line.MyCount) : (line.Theirs, line.TheirCount);
        Span<char> buffer = stackalloc char[16];
        return line.Part switch
        {
            // Two cars that are nearly the same must not look the same.
            BillPart.Pace => Format.LapTime(buffer, seconds, MathF.Abs(line.Mine - line.Theirs) < 0.1f ? 2 : 1).ToString(),
            _ when count == 0 => "none",
            BillPart.PitLane => $"{Format.Count(count, "visit")}, {Seconds(seconds)}",
            _ => $"{Format.Count(count, "lap")}, {Seconds(seconds)}",
        };
    }

    /// <summary>What is hidden in the lines above, as far as anybody can tell: "In all this, other classes cost you about 31 s, the winner about 19 s." Empty when it cost nobody anything.</summary>
    public static string Estimate(SessionRecord race, RaceBill bill, BillLine line)
    {
        const float least = 0.5f;
        return line.Mine < least && line.Theirs < least ? "" : $"In all this, {(line.Part == BillPart.Traffic ? "other classes" : "penalties")} cost you {About(line.Mine)}, {Other(race, bill)} {About(line.Theirs)}.";

        static string About(float seconds) => seconds < least ? "nothing" : $"about {seconds:F0} s";
    }

    /// <summary>"the winner", "P4", or the number when the place is not known. Who left earlier does not know who has won.</summary>
    private static string Other(SessionRecord race, RaceBill bill) =>
        bill.Place switch { 1 => race.End == SessionEnd.Finished ? "the winner" : "the leader", > 1 => $"P{bill.Place}", _ => bill.Number.Length > 0 ? $"car {bill.Number}" : "another car" };

    /// <summary>Without its sign, because the words around it say who was faster.</summary>
    public static string Seconds(float seconds) => $"{MathF.Abs(seconds):F1} s";

    private static string Subject(BillPart part) => part switch { BillPart.PitLane => "The pit lane", BillPart.InAndOutLaps => "The in and out laps", BillPart.FirstLap => "The first lap", BillPart.Yellow => "The laps under yellow", BillPart.NotSeen => "Laps that the app did not see", BillPart.LapToLap => "Small things from lap to lap", _ => Title(part) };

    private static string Amount(BillLine line, int laps) => line.Part switch
    {
        BillPart.Pace => MathF.Abs(line.Seconds / laps) is var each && each < 0.095f ? $"{each:F2} s on every normal lap" : $"{each:F1} s on every normal lap",
        BillPart.SlowLaps => $"{Seconds(line.Seconds)}, {Against(line, "lap")}",
        BillPart.PitLane => $"{Seconds(line.Seconds)}, {Against(line, "visit")}",
        _ => Seconds(line.Seconds),
    };

    /// <summary>"4 visits against 3", "1 lap against none", "3 visits each".</summary>
    private static string Against(BillLine line, string what) =>
        line.MyCount == line.TheirCount ? $"{Format.Count(line.MyCount, what)} each" : line.MyCount == 0 ? $"none against {Format.Count(line.TheirCount, what)}" : $"{Format.Count(line.MyCount, what)} against {(line.TheirCount == 0 ? "none" : $"{line.TheirCount}")}";
}
