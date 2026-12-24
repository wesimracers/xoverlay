using Wsr.Core.Util;

namespace Wsr.Core.Review;

/// <summary>What this app did at the time of a hitch.</summary>
public enum OwnWork : byte
{
    /// <summary>Nothing at all.</summary>
    Asleep,
    /// <summary>No more than in all other seconds.</summary>
    AsAlways,
    /// <summary>It had something longer to do, but it was kept waiting itself: the whole PC stood.</summary>
    KeptWaiting,
    // One of these took long at that moment.
    Drawing, Reading, InBackground, CleaningUp,
}

/// <summary>A moment in which the game did not run smoothly, and what else went on then. At the same time, never because of it: nobody can know that.</summary>
/// <param name="Rate">Pictures per second in that second, NaN where the game does not tell or when they were as many as always.</param>
/// <param name="Usual">Pictures per second in the half minute before.</param>
/// <param name="Stood">Seconds the clock of the game stood still, NaN where the game tells its pictures per second.</param>
/// <param name="OwnMs">Milliseconds of the longest piece of work of this app.</param>
/// <param name="Memory">How full the memory of the PC was, percent; 0 = not known.</param>
/// <param name="Program">Another program that was busy, empty = none.</param>
/// <param name="Paging">The game fetched much of its memory from the disk.</param>
public sealed record Hitch(int Lap, float Rate, float Usual, float Stood, OwnWork Own, float OwnMs, int Memory = 0, string Program = "", bool Paging = false)
{
    public bool WeWereBusy => Own >= OwnWork.Drawing;

    /// <summary>"84 fps instead of 120, memory 94 % full, OBS busy".</summary>
    public string Detail => string.Join(", ", new[]
    {
        Stood > 0 ? $"the game stood for {Stood:F2} s" : !float.IsNaN(Rate) ? $"{Rate:F0} fps instead of {Usual:F0}" : Paging ? "the game waited for memory from the disk" : "the clock of the game jumped",
        Memory > 0 ? $"memory {Memory} % full" : "", Program.Length > 0 ? $"{(Program.StartsWith("The ", StringComparison.Ordinal) ? $"t{Program[1..]}" : Program)} busy" : "", WeWereBusy ? $"this app {SmoothnessReport.Doing(Own)} for {OwnMs:F0} ms" : "",
    }.Where(part => part.Length > 0));
}

/// <summary>How smoothly the game ran in a session.</summary>
/// <param name="Minutes">Watched while the driver was on the track.</param>
/// <param name="Hitches">Oldest first.</param>
/// <param name="More">Hitches that found no room in the list any more.</param>
public sealed record SmoothnessReport(float Minutes, IReadOnlyList<Hitch> Hitches, int More = 0)
{
    private const int FullMemory = 90;

    /// <summary>Two parts of one session, because the app was started again in between.</summary>
    public static SmoothnessReport? Join(SmoothnessReport? one, SmoothnessReport? two) => one is null || two is null ? one ?? two : new(one.Minutes + two.Minutes, [.. one.Hitches, .. two.Hitches], one.More + two.More);

    /// <summary>"Two hitches, on laps 14 and 31. Memory was 94 % full both times. This app was asleep."</summary>
    public string Line
    {
        get
        {
            if (Hitches.Count == 0) return "No hitches seen.";
            var (count, laps) = (Hitches.Count + More, Hitches.Select(hitch => hitch.Lap).Distinct().ToList());
            var where = laps.Count == 1 ? $"lap {laps[0]}" : laps.Count <= 4 ? $"laps {Format.List([.. laps.Select(lap => $"{lap}")])}" : $"{(More > 0 ? "at least " : "")}{laps.Count} laps";
            var what = $"{(count switch { 1 => "One hitch", 2 => "Two hitches", 3 => "Three hitches", _ => $"{count} hitches" })}, on {where}";
            if (count == 1 && Hitches[0].WeWereBusy) what += $", while this app was {Doing(Hitches[0].Own)}";
            return string.Join(' ', new[] { what + ".", Memory(), Others(), Ours() }.Where(sentence => sentence.Length > 0));
        }
    }

    private string Memory()
    {
        var full = Hitches.Where(hitch => hitch.Memory >= FullMemory).ToList();
        return full.Count == 0 ? "" : $"Memory was {full.Max(hitch => hitch.Memory)} % full{Times(full.Count)}.";
    }

    /// <summary>The program that was busy most often.</summary>
    private string Others()
    {
        var most = Hitches.Where(hitch => hitch.Program.Length > 0).GroupBy(hitch => hitch.Program).MaxBy(group => group.Count());
        return most is null ? "" : $"{most.Key} was busy at the same time{Times(most.Count())}.";
    }

    private string Ours()
    {
        var busy = Hitches.Where(hitch => hitch.WeWereBusy).Select(hitch => hitch.Own).ToList();
        if (busy.Count == 0) return Hitches.All(hitch => hitch.Own == OwnWork.Asleep) ? "This app was asleep." : Hitches.Any(hitch => hitch.Own == OwnWork.KeptWaiting) ? "This app was held up too." : "This app did no more than always.";
        if (Hitches.Count == 1) return "";
        return $"This app was {(busy.Distinct().Count() == 1 ? Doing(busy[0]) : "busy")} at the same time{Times(busy.Count)}{(busy.Count == Hitches.Count ? "" : ", otherwise it did no more than always")}.";
    }

    /// <summary>" both times", " once", " 3 times"; nothing when there was only one hitch.</summary>
    private string Times(int count) => Hitches.Count == 1 ? "" : (count == Hitches.Count, count) switch { (true, 2) => " both times", (true, _) => " every time", (_, 1) => " once", (_, 2) => " twice", _ => $" {count} times" };

    internal static string Doing(OwnWork work) => work switch { OwnWork.Drawing => "drawing", OwnWork.Reading => "reading the game", OwnWork.InBackground => "working in the background", _ => "tidying up its memory" };
}
