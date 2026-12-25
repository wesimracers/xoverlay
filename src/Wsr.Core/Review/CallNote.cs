using System.Text.Json.Serialization;

namespace Wsr.Core.Review;

/// <summary>Something the engineer said on his own in a session, or kept to himself.</summary>
/// <param name="HeldBack">Why he kept it to himself, in a few words. Empty when he said it.</param>
/// <param name="Right">Whether it came true, null when nobody could check that.</param>
/// <param name="Off">By how much a wrong forecast missed, for the driver: "1.2 laps off".</param>
/// <param name="Miss">The same as a multiple of what would still have been right: it finds the worst one.</param>
public sealed record CallNote(int Lap, string Words, string HeldBack, bool? Right, string Off = "", float Miss = 0)
{
    /// <summary>What the strategist went by when he advised this, see <see cref="Race.StrategyDesk.Reasons"/>: a later version can look at old races again. Null for everything else.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Reasons { get; init; }

    /// <summary>'31 calls. 22 could be checked, 19 were right. The worst was on lap 41: "Fuel for six more laps." It was 1.2 laps off. 12 were held back.' Empty when he had nothing to say.</summary>
    public static string Sum(IReadOnlyList<CallNote> calls)
    {
        if (calls.Count == 0) return "";
        var said = calls.Where(call => call.HeldBack.Length == 0).ToList();
        var (known, right, held) = (said.Count(call => call.Right is not null), said.Count(call => call.Right == true), calls.Count - said.Count);
        var text = said.Count switch { 0 => "He said nothing on his own.", 1 => "One call.", _ => $"{said.Count} calls." };
        if (known > 0) text += said.Count == 1 ? $" It was {(right == 1 ? "right" : "wrong")}." : $" {(known == said.Count ? "All" : $"{known}")} could be checked, {right} {(right == 1 ? "was" : "were")} right.";
        if (said.Where(call => call is { Right: false, Off.Length: > 0 }).MaxBy(call => call.Miss) is { } worst) text += $" The worst was on lap {worst.Lap}: \"{worst.Words}\" It was {worst.Off}.";
        return held == 0 ? text : $"{text} {held} {(held == 1 ? "was" : "were")} held back.";
    }
}
