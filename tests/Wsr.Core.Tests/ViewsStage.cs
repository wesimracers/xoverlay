using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>An invented race with three small classes, and overlays drawn from it.</summary>
internal sealed class ViewsStage
{
    public static readonly DemoScript Script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 6), (DemoScript.Lmp2, 5), (DemoScript.Gt3, 6)], Player = 8, Formation = 20 };
    private readonly RaceSimulator _truth;
    private readonly Frame _frame = new();
    private readonly double _step;

    /// <summary>What the strategist would say a test puts there itself.</summary>
    public ViewsStage(double seconds, DemoScript? script = null, double perSecond = 4) : this(new RaceState(NoKnowledge.Instance).WithoutStrategist())
    {
        (_truth, _step) = (new RaceSimulator(script ?? Script), 1 / perSecond);
        Run(seconds);
    }

    /// <summary>For a race that somebody else plays.</summary>
    public ViewsStage(RaceState race) => (Context, _truth) = (new OverlayContext(race), null!);

    public FontSet Fonts { get; } = new([new BuiltInFonts()], BuiltInFonts.Family);
    public OverlayContext Context { get; }
    public RaceState Race => Context.Race;
    public Frame Frame => _frame;
    /// <summary>Changes what the game shows before the race state sees it.</summary>
    public Action<Frame>? Edit { get; set; }
    public RaceInfo Info => Others ?? _truth.Info;
    /// <summary>Who is there, when it shall not be only the cars of the script.</summary>
    public RaceInfo? Others { get; set; }

    public void Run(double until, Action? each = null) => _truth.RunUntil(until, _step, _frame, frame =>
    {
        Edit?.Invoke(frame);
        Race.Update(frame, Info);
        each?.Invoke();
    });

    /// <summary>What a module has concluded, put there without waiting for it.</summary>
    public static void Put<T>(object module, string name, T value) => module.GetType().GetProperty(name)!.SetValue(module, value);

    /// <summary>The car of the player's class with this place.</summary>
    public int CarAt(int place) => Enumerable.Range(0, _frame.CarCount).First(car => Race.SameClass(car, Race.Me) && _frame.Cars[car].ClassPosition == place);

    public OverlayStyle Style(Overlay overlay, float pixels = 15, LookSettings? look = null, OverlaySettings? settings = null) => new(overlay.Spec, settings ?? new OverlaySettings(), look ?? new LookSettings(), Race.Info, Fonts, pixels);

    public DisplayList Draw(Overlay overlay, OverlayStyle? style = null, Action<OverlayStyle, DisplayList>? compose = null)
    {
        style ??= Style(overlay);
        var (width, height) = overlay.Measure(Context, style);
        var list = new DisplayList();
        list.Begin(width, height, style.Background);
        if (compose is null) overlay.Compose(Context, style, list);
        else compose(style, list);
        return list;
    }

    public static string[] Texts(DisplayList list) => [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => list.TextOf(command).ToString())];

    /// <summary>Everything written, from left to right and from top to bottom, with a bar between two texts.</summary>
    public static string[] Rows(DisplayList list) =>
        [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).GroupBy(command => (command.Box.Y + (command.Box.Height / 2)) / 8).OrderBy(row => row.Key)
            .Select(row => string.Join("|", row.OrderBy(command => command.Align == TextAlign.Right ? command.Box.Right : command.Box.X).Select(command => list.TextOf(command).ToString())))];

    /// <summary>Texts that are cut off, and anything that sticks out of the window.</summary>
    public IEnumerable<string> Faults(DisplayList list)
    {
        var window = new Box(0, 0, list.Width, list.Height);
        foreach (var command in list.Commands.ToArray())
        {
            var text = command.Kind == DrawKind.Text ? list.TextOf(command).ToString() : command.Kind.ToString();
            if (command.Box.Intersect(window) != command.Box) yield return $"{text} sticks out: {command.Box} of {window}";
            if (command.Kind == DrawKind.Text && Fonts.ById(command.Resource).Measure(text) > command.Box.Width + 0.5f) yield return $"{text} is cut off at {command.Box.Width}";
        }
    }

    /// <summary>Drawing it a hundred times leaves nothing behind. Pools and letters may grow before that.</summary>
    public void AssertNoGarbage(Overlay overlay, Action<OverlayStyle, DisplayList>? compose = null, OverlayStyle? style = null)
    {
        style ??= Style(overlay);
        compose ??= (chosen, list) => overlay.Compose(Context, chosen, list);
        var (width, height) = overlay.Measure(Context, style);
        var list = new DisplayList();
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                list.Begin(width, height, style.Background);
                compose(style, list);
            }
        }));
    }
}
