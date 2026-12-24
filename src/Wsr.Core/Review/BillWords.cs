using Wsr.Core.History;
using Wsr.Core.Util;

namespace Wsr.Core.Review;

/// <summary>The bill in words, for the page, the picture and whoever tells it. It says where the time went and never why.</summary>
public static class BillWords
{
    /// <summary>"133.0 s behind the winner", "You won by 12.4 s".</summary>
    public static string Result(RaceBill bill, int myPlace) => bill.Gap switch
    {
        > 0 => $"{Seconds(bill.Gap)} behind {Other(bill)}",
        < 0 when myPlace == 1 => $"You won by {Seconds(bill.Gap)}",
        < 0 => $"{Seconds(bill.Gap)} ahead of {Other(bill)}",
        _ => $"Level with {Other(bill)} at the line",
    };

    /// <summary>What decided it, and what worked against that when it was much: "Pace cost the most: 1.6 s on every normal lap. The pit lane gave 6.2 s back."</summary>
    public static string Reason(RaceBill bill)
    {
        const float much = 0.25f, least = 1;
        var exact = bill.Lines.Where(line => !line.IsEstimate).ToList();
        var (lost, won) = (exact.MaxBy(line => line.Seconds), exact.MinBy(line => line.Seconds));
        var behind = bill.Gap > 0 || (bill.Gap == 0 && lost.Seconds >= -won.Seconds);
        var (most, back) = behind ? (lost, won) : (won, lost);
        if (most.Seconds == 0) return "Nothing between the two of you.";
        var first = $"{Subject(most.Part)} {(behind ? "cost" : "brought")} the most: {Amount(most, bill.Laps)}.";
        var against = MathF.Abs(back.Seconds) >= least && MathF.Sign(back.Seconds) != MathF.Sign(most.Seconds) && MathF.Abs(back.Seconds) >= much * MathF.Abs(most.Seconds);
        return !against ? first : $"{first} {Subject(back.Part)} {(behind ? $"gave {Seconds(back.Seconds)} back" : $"took {Seconds(back.Seconds)}")}.";
    }

    /// <summary>How far the comparison goes and what is missing in it.</summary>
    public static string Reach(RaceBill bill)
    {
        var compared = $"Compared over {Count(bill.Laps, "lap")}, up to the last line that both cars have crossed.";
        var unseen = bill.Lines.FirstOrDefault(line => line.Part == BillPart.NotSeen);
        if (unseen.MyCount + unseen.TheirCount == 0) return compared;
        var whose = Format.List([.. new[] { unseen.MyCount > 0 ? $"{unseen.MyCount} of yours" : "", unseen.TheirCount > 0 ? $"{unseen.TheirCount} of the other car" : "" }.Where(part => part.Length > 0)]);
        return $"{compared} The app has not seen every lap, {whose} {(unseen.MyCount + unseen.TheirCount == 1 ? "is" : "are")} missing: what happened there has a line of its own.";
    }

    /// <summary>"Much of it in turn 5 and after turn 9." Empty while nobody knows.</summary>
    public static string OnTheLap(RaceBill bill) => bill.Sections.Count == 0 ? "" : bill.Places.Count == 0 ? "It is spread over the whole lap."
        : $"Much of it sits {Format.List([.. bill.Places.Select(Where)])}.";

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
        BillPart.InAndOutLaps => "What they cost beside the lane",
        BillPart.FirstLap => "From the green flag on, with the place on the grid",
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
            BillPart.Pace => Format.LapTime(buffer, seconds, 1).ToString(),
            _ when count == 0 => "none",
            BillPart.PitLane => $"{Count(count, "visit")}, {Seconds(seconds)}",
            _ => $"{Count(count, "lap")}, {Seconds(seconds)}",
        };
    }

    /// <summary>What is hidden in the lines above, as far as anybody can tell: "Other classes cost you about 31 s, the winner about 19 s."</summary>
    public static string Estimate(RaceBill bill, BillLine line)
    {
        var what = line.Part == BillPart.Traffic ? "Other classes cost" : "Penalties cost";
        return $"{what} you {About(line.Mine)}, {Other(bill)} {About(line.Theirs)}.";

        static string About(float seconds) => seconds < 0.5f ? "nothing" : $"about {seconds:F0} s";
    }

    /// <summary>"the winner", "P4", or the number when the place is not known.</summary>
    public static string Other(RaceBill bill) => bill.Place switch { 1 => "the winner", > 1 => $"P{bill.Place}", _ => bill.Number.Length > 0 ? $"car {bill.Number}" : "another car" };

    /// <summary>Without its sign, because the words around it say who was faster.</summary>
    public static string Seconds(float seconds) => $"{MathF.Abs(seconds):F1} s";

    private static string Subject(BillPart part) => part switch { BillPart.PitLane => "The pit lane", BillPart.InAndOutLaps => "The in and out laps", BillPart.FirstLap => "The first lap", BillPart.Yellow => "The laps under yellow", BillPart.NotSeen => "Laps that the app did not see", BillPart.LapToLap => "Small things from lap to lap", _ => Title(part) };

    private static string Amount(BillLine line, int laps) => line.Part switch
    {
        BillPart.Pace => MathF.Abs(line.Seconds / laps) is var each && each < 0.095f ? $"{each:F2} s on every normal lap" : $"{each:F1} s on every normal lap",
        BillPart.SlowLaps or BillPart.PitLane => $"{Seconds(line.Seconds)}, {line.MyCount} of yours against {line.TheirCount}",
        _ => Seconds(line.Seconds),
    };

    private static string Count(int number, string what) => $"{number} {what}{(number == 1 ? "" : "s")}";
}
