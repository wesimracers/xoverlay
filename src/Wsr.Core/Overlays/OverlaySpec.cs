using Wsr.Core.Drawing;
using Wsr.Core.Model;

namespace Wsr.Core.Overlays;

/// <summary>A column of a table overlay.</summary>
/// <param name="Id">Never changes: settings files use it.</param>
/// <param name="Header">Short label in capitals, at most five letters.</param>
/// <param name="Title">Full name for the settings screen.</param>
/// <param name="Digits">Width measured in digits of the value font, so it fits every text size: as wide as what can really stand in it, and not wider.</param>
/// <param name="Only">The one game that has this data; the column takes no space in others. None = every game.</param>
/// <param name="Not">The one game that does not have it.</param>
public sealed record ColumnSpec(string Id, string Header, string Title, float Digits, bool OnByDefault = true, TextAlign Align = TextAlign.Right, Sim Only = Sim.None, Audience Audience = Audience.Everybody, Sim Not = Sim.None)
{
    /// <summary>It is about this sector. Many ovals have only two, and an empty column looks like a fault.</summary>
    public int Sector { get; init; }
    /// <summary>More digits for numbers that only a long event has. Whoever drives an hour gets no empty place for the last lap of 24 hours.</summary>
    public Func<RaceInfo, float>? More { get; init; }
    /// <summary>Text of any length. When the driver has made the overlay wider this column gets the room first, up to twice its width.</summary>
    public bool IsLong { get; init; }

    public bool IsIn(Sim game) => game == Sim.None || (Not != game && (Only == Sim.None || Only == game));

    /// <summary>Where the game does not say how many there are, all columns stay.</summary>
    public bool IsOn(TrackInfo track) => track.SectorStarts.Count < 2 || Sector <= track.SectorStarts.Count;
}

/// <summary>Who may see it. The stream page leaves the rest out by itself, so no overlay has to remember it.</summary>
public enum Audience : byte
{
    Everybody,
    /// <summary>Fuel, stops, strategy: viewers may be rivals. Hidden from them while <see cref="Settings.StreamSettings.HideStrategy"/> is on.</summary>
    NotRivals,
    /// <summary>Marks and notes about people, engineer text, chat drafts.</summary>
    DriverOnly,
}

/// <summary>A setting of an overlay. The settings screen builds the right control from it.</summary>
// public abstract record OptionSpec(string Id, string Title, string Help);  // 261226-134130 CLA
public abstract record OptionSpec(string Id, string Title, string Help)  // 261226-134130 CLA
{
    /// <summary>It changes nothing while another option has this value, so the page leaves it out.</summary>
    public (string Option, string Value) MeansNothingWhile { get; init; }
}

public sealed record SwitchOption(string Id, string Title, string Help, bool Default) : OptionSpec(Id, Title, Help);

public sealed record NumberOption(string Id, string Title, string Help, float Default, float Min, float Max, float Step, string Unit = "") : OptionSpec(Id, Title, Help);

public sealed record ChoiceOption(string Id, string Title, string Help, string Default, IReadOnlyList<(string Value, string Title)> Choices) : OptionSpec(Id, Title, Help);

/// <summary>Some things in one row, each with a tick: which lines of a graph he wants. All are ticked at first. Stored as the ids that are, separated by commas.</summary>
public sealed record TicksOption(string Id, string Title, string Help, IReadOnlyList<(string Value, string Title)> Items) : OptionSpec(Id, Title, Help);

/// <summary>A list the driver can reorder, for example which alert wins. Stored as ids separated by commas.</summary>
public sealed record OrderOption(string Id, string Title, string Help, IReadOnlyList<(string Value, string Title)> Items) : OptionSpec(Id, Title, Help);

/// <summary>How thick the bar of a shift light or of a delta is, one for all of them.</summary>
internal static class BarThickness
{
    public const string Id = "bar";
    private const int Most = 60;

    /// <summary>For an overlay that has a window of its own. That stays large enough to be taken with the mouse.</summary>
    public static readonly NumberOption Own = new(Id, "Thickness of the bar", "From very thin to thick. 0 = as high as its window.", 0, 0, Most, 1, "px");

    public static NumberOption In(string place, string title, int start, string off) => new($"{place}-{Id}", title, "", start, 1, Most, 1, "px") { MeansNothingWhile = (place, off) };

    /// <summary>The bar in the middle of its window.</summary>
    public static Box Of(OverlayStyle style, Box window) => (int)style.Number(Id) is > 0 and var high && high < window.Height ? window with { Y = window.Y + ((window.Height - high) / 2), Height = high } : window;

    /// <summary>What is dark behind the bar: a little more than itself.</summary>
    public static Box Ground(Box bar, Box window) => bar == window ? window : bar.Inset(0, -Math.Max(1, bar.Height / 6)).Intersect(window);
}

/// <summary>Everything about an overlay that never changes while the app runs.</summary>
public sealed record OverlaySpec
{
    /// <summary>Never changes: settings files and commands use it.</summary>
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>The question it answers, one short sentence for the settings screen.</summary>
    public required string Purpose { get; init; }
    /// <summary>Most repaints per second: 30, 15, 10, 5, 2 or 1, so that all overlays share one clock. Or <see cref="Overlay.WithTheGame"/>, for a curve that runs.</summary>
    public required int Rate { get; init; }
    public bool OnByDefault { get; init; }
    /// <summary>Start value of "show when not driving".</summary>
    public bool InGarageByDefault { get; init; }
    /// <summary>What it shows comes from somewhere else than the game, for example the chat: a page on a phone or in OBS has it all the time. On the screen it goes with the game like every other one.</summary>
    public bool WorksWithoutGame { get; init; }
    /// <summary>What <see cref="HundredPercent"/> is for most of them.</summary>
    public const float Ordinary = 1.1f;
    /// <summary>The size it starts with, which the pages call 100 %. See <see cref="Settings.OverlaySize.TextSize"/>.</summary>
    public float HundredPercent { get; init; } = Ordinary;
    /// <summary>Start size at a text size of 15 pixels, for content that fills any size (RPM, inputs, map, delta, chat). (0, 0) = as large as its columns and rows.</summary>
    public (int Width, int Height) FreeSize { get; init; }
    /// <summary>
    /// How narrow and how low the driver can make it before its text gets smaller, in shares of what it needs by itself or of its start size. A table never gets less than its columns and rows, a graph or a
    /// text gets by with half.
    /// </summary>
    public (float Wide, float High) Least { get => _least ?? (FreeSize.Width > 0 ? (0.5f, 0.5f) : (1, 1)); init => _least = value; }
    private readonly (float Wide, float High)? _least;
    /// <summary>Another start size while an option has this value: a strip needs another room than a map.</summary>
    public (string Option, string Value, int Width, int Height) OtherSize { get; init; }
    /// <summary>It draws its panel itself, because that is not a whole box: it has round corners, or ends where nothing more is to be said. So its window is never a plain one, also when the panel is solid.</summary>
    public bool DrawsPanel { get; init; }
    /// <summary>Its upper edge stays where he has put it, wherever that is on the screen: what is more comes below.</summary>
    public bool GrowsDown { get; init; }
    /// <summary>Drawn over the game picture without a panel. The driver can choose a solid panel instead.</summary>
    public bool SeeThrough { get; init; }
    /// <summary>Keeps still while the driver brakes or turns hard.</summary>
    public bool HoldsWhenBusy { get; init; } = true;
    public Audience Audience { get; init; }
    public IReadOnlyList<ColumnSpec> Columns { get; init; } = [];
    public IReadOnlyList<OptionSpec> Options { get; init; } = [];

    /// <summary><see cref="FreeSize"/> or <see cref="OtherSize"/>, as the driver has chosen.</summary>
    public (int Width, int Height) StartSize(IReadOnlyDictionary<string, string> options) =>
        OtherSize.Option is { } option && options.GetValueOrDefault(option) == OtherSize.Value ? (OtherSize.Width, OtherSize.Height) : FreeSize;
}
