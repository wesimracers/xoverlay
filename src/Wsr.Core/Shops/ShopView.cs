namespace Wsr.Core.Shops;

/// <summary>Files that lie in their folder now, one line in the list.</summary>
/// <param name="Text">"3 setups for the BMW M4 GT3 EVO at Monza".</param>
/// <param name="Place">Name of the folder, "MON".</param>
/// <param name="From">The shop or the add-on, empty when nobody knows.</param>
/// <param name="NeedsGarage">Setups of iRacing: the game tells their values when they are loaded there.</param>
internal sealed record PlacedView(long Id, DateTimeOffset At, string Text, string Place, string From, bool NeedsGarage)
{
    public string Sentence => $"{Text} {(Text.StartsWith("A ", StringComparison.Ordinal) && !Text.Contains(" and ", StringComparison.Ordinal) ? "is" : "are")} in place ({Place}).";
}

/// <summary>A car or a track that a file could be for.</summary>
/// <param name="Id">Folder of the car, code of the track.</param>
/// <param name="IsLikely">The name of the file could mean it, or he drives it.</param>
internal readonly record struct Candidate(string Id, string Name, bool IsLikely);

/// <summary>A question: where do these files belong?</summary>
/// <param name="Car">Name of the car when it is known, else empty. The same for the track.</param>
/// <param name="Cars">The likely ones first. Empty when the car is known.</param>
/// <param name="Tracks">The likely ones first. Empty when the track is known.</param>
/// <param name="Missing">Why an answer does not help now. Empty = it does.</param>
internal sealed record WaitingView(long Id, IReadOnlyList<string> Files, string From, string Car, IReadOnlyList<Candidate> Cars, string Track, IReadOnlyList<Candidate> Tracks, string Missing);

/// <param name="IsAllowed">The driver has allowed exactly these files.</param>
/// <param name="WasAllowed">He has allowed an older state of it.</param>
/// <param name="IsDone">Nothing more to do in this week.</param>
/// <param name="Said">Its last lines, without login.</param>
internal sealed record AddOnView(AddOn AddOn, bool IsAllowed, bool WasAllowed, bool HasLogin, bool IsRunning, bool IsDone, string Result, DateTimeOffset Started, IReadOnlyList<string> Said);

/// <summary>What the pages see. Made on the worker and replaced as a whole.</summary>
internal sealed record ShopView
{
    public static readonly ShopView Empty = new();

    public bool HasGame { get; init; }
    /// <summary>New setups in the downloads while the driver has not said yet whether they shall be sorted.</summary>
    public int Offered { get; init; }
    /// <summary>The newest first.</summary>
    public IReadOnlyList<PlacedView> Placed { get; init; } = [];
    public IReadOnlyList<WaitingView> Waiting { get; init; } = [];
    public IReadOnlyList<AddOnView> AddOns { get; init; } = [];
    /// <summary>What went wrong the last time, one sentence. Empty = nothing.</summary>
    public string Problem { get; init; } = "";
    /// <summary>The race week about which he has been reminded.</summary>
    public DateOnly Reminded { get; init; }
}
