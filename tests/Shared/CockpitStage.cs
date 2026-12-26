using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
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
    /// <summary>Fonts keep what they have measured and belong to one thread, but test classes run side by side.</summary>
    [ThreadStatic]
    private static FontSet? s_fonts;
    private static readonly Place Turn9 = new(PlaceKind.Turn, 9, "", 0.6f), Turn5 = new(PlaceKind.Turn, 5, "", 0.3f), Named = new(PlaceKind.StraightAfterTurn, 0, "Eau Rouge", 0.1f);
    private static readonly PaceGoal Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4);
    private static readonly NextMark Window = new(NextKind.StopWindow, 24, 29, -1);
    private readonly RaceSimulator _simulator;
    private readonly Frame _frame = new();

    public CockpitStage(Sim sim = Sim.IRacing, double seconds = 75, Func<RaceInfo, RaceInfo>? change = null, int player = 7)
    {
        _simulator = new RaceSimulator(DemoScript.Busy with { Sim = sim, Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 6)], Player = player, Incidents = [] });
        Info = change?.Invoke(_simulator.Info) ?? _simulator.Info;
        Race = new RaceState(NoKnowledge.Instance).WithoutStrategist();
        Context = new OverlayContext(Race);
        Run(seconds);
    }

    public static FontSet Fonts => s_fonts ??= new FontSet([new BuiltInFonts()], BuiltInFonts.Family);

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

    /// <summary>To the next moment at which the driver has a look to spare.</summary>
    public CockpitStage Calm()
    {
        while (Race.Track.Busy) Run(0.1);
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

    /// <summary>What is wrong on the road ahead, the nearest first.</summary>
    public CockpitStage Hazards(params TrafficItem[] items)
    {
        items.CopyTo(HazardsOf(Race.Traffic), 0);
        HazardCountOf(Race.Traffic) = items.Length;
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

    public CockpitStage Says(string text = "", string proposal = "", string tap = "", bool listens = false, bool thinks = false, params string[] proof)
    {
        Context.Card = EngineerCard.Empty with { Text = text, Proposal = proposal, Listening = listens, Thinking = thinks, Proof = proof, Clock = Race.Now };
        Context.Tap = tap;
        return this;
    }

    // ---- pictures ----

    public static OverlayStyle Dress(Overlay overlay, RaceInfo info, float valuePixels = 15, OverlaySettings? settings = null, LookSettings? look = null) =>
        new(overlay.Spec, settings ?? new(), look ?? new(), info, Fonts, valuePixels);

    public DisplayList Draw(Overlay overlay, float valuePixels = 15, OverlaySettings? settings = null, LookSettings? look = null) =>
        Draw(overlay, Dress(overlay, Info, valuePixels, settings, look), new DisplayList());

    public DisplayList Draw(Overlay overlay, OverlayStyle style, DisplayList list) => Draw(Context, overlay, style, list);

    /// <summary>How high a curve is in the middle of each pixel column of its box, 0 to 65535.</summary>
    public static ushort[] Columns(DisplayList list, in DrawCommand command)
    {
        var (points, heights, at) = (list.CurveOf(command).ToArray(), new ushort[command.Box.Width], 0);
        for (var x = 0; x < heights.Length; x++)
        {
            while (at + 2 < points.Length && points[at + 1].X < x + 0.5f) at++;
            var (from, to) = (points[at], points[at + 1]);
            heights[x] = (ushort)((from.Y + ((to.Y - from.Y) * Math.Clamp((x + 0.5f - from.X) / Math.Max(0.001f, to.X - from.X), 0, 1))) * ushort.MaxValue);
        }
        return heights;
    }

    public static DisplayList Draw(OverlayContext context, Overlay overlay, OverlayStyle style, DisplayList list)
    {
        var (width, height) = overlay.Measure(context, style);
        list.Begin(width, height, style.Background);
        overlay.Compose(context, style, list);
        return list;
    }

    /// <summary>Everything that is written on it, from top left to bottom right.</summary>
    public static string TextsOf(DisplayList list)
    {
        var texts = new List<(int Line, int Left, string Text)>();
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text) texts.Add(((command.Box.Y + (command.Box.Height / 2)) / 12, InkOf(list, command).X, list.TextOf(command).ToString()));
        return string.Join(" | ", texts.OrderBy(text => text.Line).ThenBy(text => text.Left).Select(text => text.Text));
    }

    /// <summary>Where something really is: a text is often shorter than its box.</summary>
    public static Box InkOf(DisplayList list, in DrawCommand command)
    {
        if (command.Kind != DrawKind.Text) return command.Box;
        var (font, box) = (Fonts.ById(command.Resource), command.Box);
        var wide = Math.Min((int)font.Measure(list.TextOf(command)), box.Width);
        var free = box.Width - wide;
        return new Box(box.X + (command.Align switch { TextAlign.Right => free, TextAlign.Center => free / 2, _ => 0 }), box.Y + ((box.Height - font.CapHeight) / 2), wide, font.CapHeight);
    }

    /// <summary>Texts that something else is written over or painted over.</summary>
    public static List<string> Covered(DisplayList list)
    {
        var (covered, seen) = (new List<string>(), new List<(Box Box, string Text)>());
        foreach (ref readonly var command in list.Commands)
        {
            var box = InkOf(list, command);
            foreach (var (other, text) in seen)
                if (!box.Intersect(other).IsEmpty) covered.Add(text);
            if (command.Kind == DrawKind.Text) seen.Add((box, list.TextOf(command).ToString()));
        }
        return covered;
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

    // ---- moments ----

    private static CockpitStage At(Sim sim = Sim.IRacing, Action<Frame>? game = null)
    {
        var stage = new CockpitStage(sim, 70);
        stage.Game = game;
        return stage.Run(5).Calm().Topic(NowTopic.None);
    }

    private static NowTopic Of(NowKind kind, int car = -1, int count = 0, float seconds = float.NaN, Place place = default, float value = float.NaN, float before = float.NaN,
        Trust trust = Trust.Measured) => new(kind, car, count, seconds, place, value, before, trust);

    /// <summary>Every topic of the Now panel and every state of its other lines.</summary>
    public static IEnumerable<(string Title, CockpitStage Stage)> Moments()
    {
        yield return ("Nothing matters", At());
        yield return ("On the grid, all is well", OnTheGrid());
        yield return ("On the grid, something is wrong", OnTheGrid(new Finding(true, "Not enough fuel for the race", "45 litres are about 3 laps short. With about 9 litres more you would not have to stop."),
            new Finding(true, "Windows saves power", "That slows the game down.")));
        yield return ("Only the quiet line", At().Plan(Hold, Window));
        yield return ("Faster cars, the engineer speaks", At().Topic(Of(NowKind.FasterBehind, 0, 2, 8, Turn9, 1)).Plan(Hold, Window).Says("Two GTPs, eight seconds.", tap: "say again"));
        yield return ("Mixed group, place not sure", At().Topic(Of(NowKind.FasterBehind, 0, 12, 11, default, 2)).Plan(Hold, Window));
        yield return ("Slower cars at a named corner", At().Topic(Of(NowKind.SlowerAhead, 9, 3, 6, Named, 1))
            .Plan(new(GoalKind.Push, GoalReason.CarBehindIsAThreat, 8, 3, 2, float.NaN, 4), new NextMark(NextKind.RivalStop, 25, 27, 8)));
        yield return ("Now", At().Topic(Of(NowKind.FasterBehind, 5, 1, 0, Turn9, 1)));
        yield return ("Slippery", At().Topic(Of(NowKind.Slippery, -1, 5, 12, Turn5, 0.6f)).Plan(new(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 9, 8, 0.12f, 4), Window));
        yield return ("Fight", At().Topic(Of(NowKind.Fight, 8, 0, 0.8f, Turn5, 4, 0)).Plan(Hold, new NextMark(NextKind.LastLap, 41, 41, -1)));
        yield return ("Fight, his pace not known", At().Topic(Of(NowKind.Fight, 8, 0, -0.9f, default, 5, 0, Trust.Estimated)));
        yield return ("Not your race", At().Topic(Of(NowKind.NotYourRace, 8, 0, -0.6f, default, 6, -1)).Plan(Hold, Window));
        yield return ("Changed", At().Topic(Of(NowKind.Changed, 8, 0, float.NaN, default, 8, 11)).Plan(Hold, Window));
        yield return ("Changed for the worse", At().Topic(Of(NowKind.Changed, -1, 0, float.NaN, default, 11, 4)).Plan(Hold, Window));
        yield return ("Other tyres", At().Topic(Of(NowKind.OtherTyres, -1, 5, float.NaN, default, 1.2f, (float)TyreKind.Dry)).Plan(Hold, Window));
        yield return ("Other tyres, not sure", At().Topic(Of(NowKind.OtherTyres, -1, 1, float.NaN, default, 2.4f, (float)TyreKind.Wet, Trust.Estimated)));
        yield return ("Stop window", At().Topic(Of(NowKind.StopWindow, -1, 0, float.NaN, default, 29, 24)).Plan(Hold, Window));
        yield return ("Box this lap", At().Topic(Of(NowKind.BoxThisLap, 7, 0, 25, default, 62, trust: Trust.Estimated)).Plan((24, 29), new StopOption { Stops = [new PlannedStop(24, 62, float.NaN, 'D')] }).Plan(Hold, Window));
        yield return ("Box this lap, no fuel", At().Topic(Of(NowKind.BoxThisLap, 7, 0, 25, default, 89)));
        yield return ("Box this lap, LMU", At(Sim.LeMansUltimate).Topic(Of(NowKind.BoxThisLap, 7, 0, 25, default, 62, 88)).Says("Box this lap. Box.", tap: "confirm"));
        yield return ("Drive-through", At(Sim.LeMansUltimate, frame => Punish(frame, PenaltyKind.DriveThrough, PenaltyReason.PitSpeeding)).Topic(Of(NowKind.Penalty, 7, 1))
            .Plan(Hold, Window).Says(tap: "what was that"));
        yield return ("Stop and go", At(Sim.LeMansUltimate, frame => Punish(frame, PenaltyKind.StopAndGo, PenaltyReason.TrackLimits)).Topic(Of(NowKind.Penalty, 7, 2, value: 10)));
        yield return ("Repair flag", At(Sim.IRacing, frame => frame.Cars[7].Flags |= CarFlags.Repair).Topic(Of(NowKind.Penalty, 7)));
        yield return ("Cut", At(Sim.IRacing, frame => frame.Cars[7].Flags |= CarFlags.Warning).Topic(Of(NowKind.Penalty, 7)));
        foreach (var metres in (float[])[85, 40, 15])
            yield return ($"Pit lane, {metres} m", At().Topic(Of(NowKind.PitLane, 7, value: metres))
                .Stop(OwnStop.None with { Step = StopStep.In, ToBox = metres, ToBrake = (metres - 30) / 16 }).Plan(Hold, Window).Says("Copy.", tap: "say again"));
        yield return ("Pit lane, nothing ordered", At(Sim.IRacing, frame => frame.Known |= KnownFacts.PitRequest).Topic(Of(NowKind.PitLane, 7, value: 85)).Stop(OwnStop.None with { Step = StopStep.In, ToBox = 85, ToBrake = 3 }));
        yield return ("Pit lane for the first time", At().Topic(Of(NowKind.PitLane, 7, value: 85, trust: Trust.Estimated)).Stop(OwnStop.None with { Step = StopStep.In, ToBox = 85, ToBrake = 3 }));
        yield return ("Too far left", At(Sim.IRacing, frame => frame.Player.StallStatus = PitStallStatus.TooFarLeft).Topic(Of(NowKind.PitLane, 7)).Stop(OwnStop.None with { Step = StopStep.Misplaced }));
        yield return ("The crew works", At().Topic(Of(NowKind.PitLane, 7, value: 14, trust: Trust.Estimated)).Stop(OwnStop.None with { Step = StopStep.Work, WorkLeft = 14 }).Says("You are fighting the car in P four."));
        yield return ("Go", At().Topic(Of(NowKind.PitLane, 7)).Stop(OwnStop.None with { Step = StopStep.Go, Enough = true }));
        yield return ("Go or repair", At().Topic(Of(NowKind.PitLane, 7, value: 32, trust: Trust.Estimated)).Stop(OwnStop.None with { Step = StopStep.Optional, WorkLeft = 32 }));
        yield return ("Way out", At().Topic(Of(NowKind.PitLane, 7, value: 120, trust: Trust.Estimated)).Stop(OwnStop.None with { Step = StopStep.Out, ToExit = 120 }));
        yield return ("Proof", At().Plan(Hold, Window).Says("He stops first.", proof: ["gap 6.4 s", "pace \u22120.3", "~stop L31"]));
        yield return ("Proof in two rows", At().Plan(Hold, Window).Says("He stops first.", tap: "say again", proof: ["gap ahead 6.4 s", "~trend ahead \u22120.3 s a lap", "tyres left front 62% (3 min old)"]));
        yield return ("A sentence that needs the whole line", At().Topic(Of(NowKind.FasterBehind, 0, 2, 8, Turn9, 1)).Plan(Hold, Window).Says("Box this lap. Four new tyres and about sixty litres.", tap: "say again"));
        yield return ("A long sentence", At().Topic(Of(NowKind.Fight, 8, 0, 0.8f, Turn5, 4, 0)).Plan(Hold, Window)
            .Says("Hold this pace. Thirty-five seconds to the car ahead and fifty-three to the one behind.", tap: "say again"));
        yield return ("The longest one", At().Plan(Hold, Window)
            .Says("Cuatro vueltas con estos neum\u00E1ticos. El m\u00E1s gastado es el delantero izquierdo, al cuarenta y cinco por ciento. A\u00FAn duran cuatro vueltas.", tap: "what did I miss"));
        yield return ("He thinks", At().Says(thinks: true));
        yield return ("A proposal waits", At().Plan(Hold, Window).Says(proposal: "62 L and new dry tyres?", tap: "set it"));
        yield return ("He listens", At().Topic(Of(NowKind.Fight, 8, 0, -0.4f, default, 5, 0)).Plan(Hold, Window).Says(listens: true));
    }

    /// <summary>In the car before the start, with what the doctor has found.</summary>
    private static CockpitStage OnTheGrid(params Finding[] findings)
    {
        var stage = new CockpitStage(seconds: 20) { Game = frame => frame.Player.Speed = 0 }.Run(1);
        stage.Context.CheckUp = new CheckUp(findings);
        return stage;
    }

    private static void Punish(Frame frame, PenaltyKind kind, PenaltyReason reason)
    {
        frame.Cars[7].PenaltyCount = 1;
        if (frame.SessionTime is > 72 and < 72.15) frame.Report(new GameReport(GameReportKind.PenaltyGiven, 7, Value: 10, Penalty: kind, Reason: reason));
    }

    /// <summary>Every state of the small overlays around the wheel.</summary>
    public static IEnumerable<(string Title, Overlay Overlay, CockpitStage Stage, OverlaySettings? Settings)> Signs()
    {
        (string, TrackFlags)[] all =
        [
            ("Red", TrackFlags.Red), ("Caution", TrackFlags.Caution), ("Green next lap", TrackFlags.Caution | TrackFlags.OneToGreen), ("Yellow", TrackFlags.Yellow),
            ("Debris", TrackFlags.Debris), ("Blue", TrackFlags.Blue),
        ];
        foreach (var (title, flags) in all)
            yield return ("Alert: " + title, new AlertsOverlay(), new CockpitStage(seconds: 95) { Game = frame => frame.Flags = flags }.Run(1), null);
        foreach (var (title, flag) in ((string, CarFlags)[])[("Penalty", CarFlags.Black), ("Repair", CarFlags.Repair)])
            yield return ("Alert: " + title, new AlertsOverlay(), At(Sim.IRacing, frame => frame.Cars[7].Flags |= flag), null);
        yield return ("Alert: stopped car", new AlertsOverlay(), Ahead(6.5, stage => stage.Stopped(600)), null);
        yield return ("Alert: closing", new AlertsOverlay(), Ahead(2.4, stage => stage.ComesBack(300, 28)), null);
        yield return ("Alert: example", new AlertsOverlay(), With(At(), context => context.Example = true), null);
        foreach (var side in (SideBySide[])[SideBySide.Left, SideBySide.Both, SideBySide.TwoRight, SideBySide.Unknown])
            yield return ($"Side bars: {side}", new RadarOverlay(), At(Sim.IRacing, frame => Beside(frame, side)), null);
        yield return ("Side bars: a quick car from behind", new RadarOverlay(), At(Sim.IRacing, Rushed), null);
        foreach (var share in (float[])[0.6f, 0.8f, 0.93f, 1.01f])
            yield return ($"RPM {share * 100:0}%", new RpmOverlay(), At(Sim.IRacing, frame => frame.Player.Rpm = 8700 * share), null);
        yield return ("Pit lane", new RpmOverlay(), At(Sim.IRacing, frame => InLane(frame, 22)), null);
        yield return ("Pit lane, too fast", new RpmOverlay(), At(Sim.IRacing, frame => InLane(frame, 24)), null);
        yield return ("Limiter forgotten", new RpmOverlay(), At(Sim.IRacing, frame => frame.Player.PitLimiter = true), null);
        yield return ("Delta, nothing known", new DeltaOverlay(), At(), null);
        foreach (var seconds in (float[])[260, 300, 330])
            yield return ("Delta with everything", new DeltaOverlay(), new CockpitStage(seconds: seconds), new OverlaySettings { Options = { ["lap"] = "on", ["last-race"] = "on" } });
        yield return ("Inputs", new InputsOverlay(), new CockpitStage(seconds: 160), null);
        foreach (var (kmh, from) in ((float, float)[])[(7, 250), (12, 40), (18, 170), (18, 0)])
            yield return ($"Wind {kmh} km/h from {from}", new WindOverlay(), At(Sim.IRacing, frame => Blow(frame, from, kmh / 3.6f)), null);
        yield return ("Wind with its speed", new WindOverlay(), At(Sim.IRacing, frame => Blow(frame, 300, 12 / 3.6f)), new OverlaySettings { Options = { ["number"] = "on" } });
        foreach (var number in (string[])["off", "on"])
            yield return ($"Wind, pointer only, speed {number}", new WindOverlay(), At(Sim.IRacing, frame => Blow(frame, 300, 12 / 3.6f)), new OverlaySettings { Options = { ["look"] = "line", ["number"] = number } });
        yield return ("Heart, for comparison", new HeartOverlay(), With(At(), context => context.Heart = new HeartRate(142, context.Race.Now)), null);
        foreach (var beats in (int[])[96, 142, 171, 0])
            yield return ($"Heart in a box, {beats}", new HeartOverlay(), With(At(), context => context.Heart = new HeartRate(beats, context.Race.Now)), new OverlaySettings { Options = { ["look"] = "box", ["highest"] = "175" } });
    }

    /// <summary>Something happens in front of him, and this many seconds later we look.</summary>
    private static CockpitStage Ahead(double seconds, Func<CockpitStage, Action<Frame>> game)
    {
        var stage = new CockpitStage(seconds: 130);
        stage.Race.Settings.ClosingRate = 0.3f;
        stage.Game = game(stage);
        return stage.Run(seconds);
    }

    private static CockpitStage With(CockpitStage stage, Action<OverlayContext> change)
    {
        change(stage.Context);
        return stage;
    }

    /// <summary>Puts car 2 next to the player, its middle so many metres in front of his.</summary>
    public static void Beside(Frame frame, SideBySide side, float metres = -1.6f)
    {
        frame.Player.Beside = side;
        var (mine, other) = (frame.Cars[7], frame.Cars[2]);
        (other.LapFraction, other.LapsCompleted, other.Spot) = (mine.LapFraction + (metres / DemoTrack.Default.Length), mine.LapsCompleted, TrackSpot.OnTrack);
        (other.OnPitRoad, other.Speed) = (false, frame.Player.Speed);
        frame.Cars[2] = other;
    }

    public static void Rushed(Frame frame)
    {
        Beside(frame, SideBySide.Clear, -18);
        frame.Cars[2].Speed += 12;
    }

    /// <summary>Car 2 stands on the road, this many metres in front of where the player is now.</summary>
    public Action<Frame> Stopped(float metres)
    {
        var place = Race.Frame.PlayerCar.LapFraction + (metres / DemoTrack.Default.Length);
        return frame =>
        {
            Beside(frame, SideBySide.Clear);
            (frame.Cars[2].LapFraction, frame.Cars[2].Speed) = (place, 0);
        };
    }

    /// <summary>Car 2 is in front of the player and this much slower, m/s.</summary>
    public Action<Frame> ComesBack(float metres, float slower)
    {
        var from = _simulator.Time;
        return frame =>
        {
            Beside(frame, SideBySide.Clear, metres - (float)((frame.SessionTime - from) * slower));
            frame.Cars[2].Speed -= slower;
        };
    }

    /// <summary>Wind from so many degrees clockwise from straight ahead, metres per second.</summary>
    public static void Blow(Frame frame, float degrees, float speed) => (frame.Weather.WindFrom, frame.Weather.WindSpeed) = (frame.Player.Heading + float.DegreesToRadians(degrees), speed);

    private static void InLane(Frame frame, float speed) => (frame.Cars[7].OnPitRoad, frame.Cars[7].Spot, frame.Player.PitLimiter, frame.Player.Speed) = (true, TrackSpot.PitLane, true, speed);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Topic")]
    private static extern void Set(NowBoard board, NowTopic topic);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_hazards")]
    private static extern ref TrafficItem[] HazardsOf(TrafficRadar radar);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_hazardCount")]
    private static extern ref int HazardCountOf(TrafficRadar radar);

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
