using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Tests;

/// <summary>
/// The driver's view at moments made by hand. A short invented race gives cars, classes and names; what the modules would say
/// about it is put in directly, so every topic and every sign can be drawn and tested without waiting for it to happen.
/// </summary>
internal sealed class CockpitStage
{
    private static readonly FontSet Fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
    private readonly RaceSimulator _simulator;
    private readonly Frame _frame = new();

    public CockpitStage(Sim sim = Sim.IRacing, double seconds = 75, Func<RaceInfo, RaceInfo>? change = null, int player = 7)
    {
        _simulator = new RaceSimulator(DemoScript.Busy with { Sim = sim, Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 6)], Player = player, Incidents = [] });
        Info = change?.Invoke(_simulator.Info) ?? _simulator.Info;
        Race = new RaceState(NoKnowledge.Instance);
        Context = new OverlayContext(Race);
        Run(seconds);
    }

    public RaceState Race { get; }
    public RaceInfo Info { get; }
    public OverlayContext Context { get; }
    /// <summary>Has the last word on what the game shows.</summary>
    public Action<Frame>? Game { get; set; }

    public CockpitStage Run(double seconds, double step = 0.1)
    {
        _simulator.RunUntil(_simulator.Time + seconds, step, _frame, frame =>
        {
            Game?.Invoke(frame);
            Race.Update(frame, Info);
        });
        return this;
    }

    // What the modules say.
    public CockpitStage Topic(NowTopic topic)
    {
        Set(Race.Moment, topic);
        return this;
    }

    public CockpitStage Stop(OwnStop stop)
    {
        Set(Race.Pits, stop);
        return this;
    }

    public CockpitStage Plan(PaceGoal goal, params NextMark[] next)
    {
        Set(Race.Strategy, goal);
        Set(Race.Strategy, next);
        return this;
    }

    public CockpitStage Plan((int, int) window, StopOption? plan = null)
    {
        Set(Race.Strategy, window);
        Set(Race.Strategy, plan);
        return this;
    }

    public CockpitStage Says(string text = "", string proposal = "", string tap = "", bool listens = false, params string[] proof)
    {
        Context.Card = EngineerCard.Empty with { Text = text, Proposal = proposal, Listening = listens, Proof = proof, Clock = Race.Now };
        Context.Tap = tap;
        return this;
    }

    // ---- pictures ----

    public static OverlayStyle Dress(Overlay overlay, RaceInfo info, float valuePixels = 15, OverlaySettings? settings = null, LookSettings? look = null) => new(overlay.Spec, settings ?? new(), look ?? new(), info, Fonts, valuePixels);

    public DisplayList Draw(Overlay overlay, float valuePixels = 15, OverlaySettings? settings = null, LookSettings? look = null) => Draw(overlay, Dress(overlay, Info, valuePixels, settings, look), new DisplayList());

    public DisplayList Draw(Overlay overlay, OverlayStyle style, DisplayList list)
    {
        var (width, height) = overlay.Measure(Context, style);
        list.Begin(width, height, style.Background);
        overlay.Compose(Context, style, list);
        return list;
    }

    /// <summary>Everything that is written on it, from top left to bottom right.</summary>
    public static string TextsOf(DisplayList list)
    {
        var texts = new List<(Box Box, string Text)>();
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text) texts.Add((command.Box, list.TextOf(command).ToString()));
        return string.Join(" | ", texts.OrderBy(text => text.Box.Y / 12).ThenBy(text => text.Box.X).Select(text => text.Text));
    }

    /// <summary>Texts that are longer than their place and end with dots.</summary>
    public static List<string> CutOff(DisplayList list)
    {
        var cut = new List<string>();
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text && Fonts.ById(command.Resource).Measure(list.TextOf(command)) > command.Box.Width + 0.5f) cut.Add(list.TextOf(command).ToString());
        return cut;
    }

    public static void Paint(DisplayList list, string path)
    {
        using var surface = new Surface(list.Width, list.Height);
        Painter.PaintAll(surface, list, Fonts);
        Png.Save(path, surface);
    }

    public static SizedFont Font(int size) => Fonts.Get(BuiltInFonts.Family, 500, size);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Topic")]
    private static extern void Set(NowBoard board, NowTopic topic);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Mine")]
    private static extern void Set(PitBook book, OwnStop stop);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Goal")]
    private static extern void Set(StrategyDesk desk, PaceGoal goal);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Next")]
    private static extern void Set(StrategyDesk desk, IReadOnlyList<NextMark> next);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Window")]
    private static extern void Set(StrategyDesk desk, (int, int) window);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Plan")]
    private static extern void Set(StrategyDesk desk, StopOption? plan);
}
