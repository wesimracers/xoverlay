using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui;

/// <summary>
/// What the pages may see and do. The app implements it; tests and the picture tool use a stand-in, so every page can be
/// drawn without Windows and without a game.
/// </summary>
public interface IAppModel
{
    /// <summary>Change it freely, then call <see cref="Save"/>.</summary>
    AppSettings Settings { get; }

    /// <summary>Applies and stores the changes. <paramref name="sameStep"/> joins them with the last ones for undo (dragging a slider).</summary>
    void Save(bool sameStep = false);

    void Undo();

    void Do(AppCommand command);

    AppStatus Status { get; }

    IReadOnlyList<Overlay> Overlays { get; }

    /// <summary>A part of the app that a page needs, by its interface. Every page declares the interface it wants next to itself.</summary>
    T Service<T>() where T : class;
}

public enum Health : byte { Off, Good, Waiting, Attention, Broken }

/// <param name="Text">One short sentence: what is going on, and what to do if something is wrong.</param>
public sealed record PartStatus(string Name, Health Health, string Text);

/// <summary>The state of everything at a glance. Replaced as a whole about once per second.</summary>
public sealed record AppStatus
{
    public static readonly AppStatus Empty = new();

    public string Game { get; init; } = "";
    public bool Connected { get; init; }
    public string Problem { get; init; } = "";
    public string Track { get; init; } = "";
    public string Session { get; init; } = "";
    public string Car { get; init; } = "";
    public float CpuPercent { get; init; }
    public float MemoryMb { get; init; }
    public IReadOnlyList<PartStatus> Parts { get; init; } = [];
}

/// <summary>One screen of the settings window. Draw runs after every event and must not wait for anything.</summary>
public abstract class Page
{
    public abstract string Title { get; }
    public abstract int Icon { get; }

    public abstract void Draw(Ui ui, IAppModel app);

    /// <summary>Seconds until the page wants to be drawn again by itself, for example to show live values. Infinity = never.</summary>
    public virtual double RefreshEvery => double.PositiveInfinity;
}
