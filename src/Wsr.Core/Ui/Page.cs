using Wsr.Core.Model;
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
/// <param name="Page">Title of its page, empty when it has none.</param>
public sealed record PartStatus(string Name, Health Health, string Text, string Page = "");

/// <summary>The state of everything at a glance. Replaced as a whole about once per second.</summary>
public sealed record AppStatus
{
    public static readonly AppStatus Empty = new();

    /// <summary>The game that runs, also while the driver is only in its menu.</summary>
    public Sim Sim { get; init; }
    /// <summary>Its name for the driver.</summary>
    public string Game { get; init; } = "";
    /// <summary>It gives data: a session is loaded.</summary>
    public bool Connected { get; init; }
    public string Problem { get; init; } = "";
    /// <summary>The newest problem that has gone away again, with the time it was last seen. Empty = none since the start.</summary>
    public string PastProblem { get; init; } = "";
    /// <summary>Something worth knowing about the running session, in one line. Usually empty.</summary>
    public string Note { get; init; } = "";
    public string Track { get; init; } = "";
    public string Session { get; init; } = "";
    public string Car { get; init; } = "";
    /// <summary>The game's name for the car, as the settings use it.</summary>
    public string CarPath { get; init; } = "";
    /// <summary>The shift point the game gives for this car, NaN when it gives none.</summary>
    public float ShiftRpm { get; init; } = float.NaN;
    /// <summary>The overlays can be moved on the screen right now.</summary>
    public bool Arranging { get; init; }
    /// <summary>Whose places are moved then, "iRacing" or "the layout Night race". Empty as long as there is only one set of places.</summary>
    public string ArrangedFor { get; init; } = "";
    /// <summary>Name of the layout that is on the screen, empty = the normal one.</summary>
    public string Layout { get; init; } = "";
    /// <summary>The car drives: then no overlay may catch the mouse, so they cannot be moved.</summary>
    public bool Moving { get; init; }
    /// <summary>All overlays are off for the moment, by a button.</summary>
    public bool Hidden { get; init; }
    public float CpuPercent { get; init; }
    public float MemoryMb { get; init; }
    /// <summary>The part of the memory that the free ears have, 0 while they sleep.</summary>
    public float EarsMb { get; init; }
    /// <summary>The part that the film of the last seconds has, 0 while there is none.</summary>
    public float ClipMb { get; init; }
    /// <summary>"Debug is on: 1.2 GB". Stands in the menu and on Home, so that nobody forgets it. Empty while it is off.</summary>
    public string Debug { get; init; } = "";
    public IReadOnlyList<PartStatus> Parts { get; init; } = [];
}

/// <summary>One screen of the settings window. Draw runs after every event and must not wait for anything.</summary>
public abstract class Page
{
    public abstract string Title { get; }
    /// <summary>Picture in the menu, -1 = not in the menu.</summary>
    public abstract int Icon { get; }

    /// <summary>Pages with the same one are one entry in the menu, called like this, and tabs beside each other when it is open. Empty = an entry of its own.</summary>
    public virtual string Family => "";
    /// <summary>What it is called among those tabs.</summary>
    public virtual string TabName => Title;

    /// <summary>A little room above it in the menu: something else begins here.</summary>
    public virtual bool StartsGroup => false;

    public abstract void Draw(Ui ui, IAppModel app);

    /// <summary>True while this page takes the whole window and nothing else can be opened: the first start.</summary>
    public virtual bool Covers(IAppModel app) => false;

    /// <summary>What stands here as text or button and is no setting, with the words people search it by. The search leads to the page.</summary>
    public virtual IReadOnlyList<(string What, string Words)> Topics => [];

    /// <summary>Its search results come after those of all other pages, because there can be very many.</summary>
    public virtual bool ManyResults => false;

    /// <summary>Seconds until the page wants to be drawn again by itself, for example to show live values. Infinity = never.</summary>
    public virtual double RefreshEvery => double.PositiveInfinity;
}
