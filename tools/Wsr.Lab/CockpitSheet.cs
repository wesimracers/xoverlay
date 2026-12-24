using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Every topic of the Now panel and every state of the small overlays around the wheel in one picture, over a bright or a dark game.</summary>
internal static class CockpitSheet
{
    private static readonly Place Turn9 = new(PlaceKind.Turn, 9, "", 0.6f), Turn5 = new(PlaceKind.Turn, 5, "", 0.3f), Named = new(PlaceKind.StraightAfterTurn, 0, "Eau Rouge", 0.1f);
    private static readonly PaceGoal Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4);
    private static readonly NextMark Window = new(NextKind.StopWindow, 24, 29, -1);

    /// <param name="what">now, small, or empty for both.</param>
    /// <param name="ground">bright or dark.</param>
    public static int Run(string output, string what, float scale, string ground, bool blind)
    {
        var look = new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard };
        var pictures = new List<(string Title, DisplayList List)>();
        if (what is "" or "now")
            foreach (var (title, stage) in Moments()) pictures.Add((title, stage.Draw(new NowOverlay(), 15 * scale, null, look)));
        if (what is "" or "small")
            foreach (var (title, overlay, stage, settings) in Small())
            {
                // Some remember what they have seen, and what is there for a moment only is no warning.
                stage.Draw(overlay, 15 * scale, settings, look);
                stage.Run(0.4).Draw(overlay, 15 * scale, settings, look);
                pictures.Add((title, stage.Run(0.8).Draw(overlay, 15 * scale, settings, look)));
            }
        CockpitStage.Paint(Sheet(pictures, scale, ground == "bright"), output);
        Console.WriteLine($"{pictures.Count} pictures");
        return 0;
    }

    private static CockpitStage Stage(Sim sim = Sim.IRacing, Action<Frame>? game = null)
    {
        var stage = new CockpitStage(sim, 70);
        stage.Game = game;
        return stage.Run(5).Topic(NowTopic.None);
    }

    private static NowTopic Of(NowKind kind, int car = -1, int count = 0, float seconds = float.NaN, Place place = default, float value = float.NaN, float before = float.NaN, Trust trust = Trust.Measured) => new(kind, car, count, seconds, place, value, before, trust);

    private static IEnumerable<(string Title, CockpitStage Stage)> Moments()
    {
        yield return ("Nothing matters", Stage());
        yield return ("Only the quiet line", Stage().Plan(Hold, Window));
        yield return ("Faster cars, the engineer speaks", Stage().Topic(Of(NowKind.FasterBehind, 0, 2, 8, Turn9, 1)).Plan(Hold, Window).Says("Two GTPs, eight seconds.", tap: "say again"));
        yield return ("Mixed group, place not sure", Stage().Topic(Of(NowKind.FasterBehind, 0, 12, 11, default, 2)).Plan(Hold, Window));
        yield return ("Slower cars at a named corner", Stage().Topic(Of(NowKind.SlowerAhead, 9, 3, 6, Named, 1)).Plan(new(GoalKind.Push, GoalReason.CarBehindIsAThreat, 8, 3, 2, float.NaN, 4), new NextMark(NextKind.RivalStop, 25, 27, 8)));
        yield return ("Now", Stage().Topic(Of(NowKind.FasterBehind, 5, 1, 0, Turn9, 1)));
        yield return ("Slippery", Stage().Topic(Of(NowKind.Slippery, -1, 5, 12, Turn5, 0.6f)).Plan(new(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 9, 8, 0.12f, 4), Window));
        yield return ("Fight", Stage().Topic(Of(NowKind.Fight, 8, 0, 0.8f, Turn5, 4, 0)).Plan(Hold, new NextMark(NextKind.LastLap, 41, 41, -1)));
        yield return ("Not your race", Stage().Topic(Of(NowKind.NotYourRace, 8, 0, -0.6f, default, 6, -1)).Plan(Hold, Window));
        yield return ("Changed", Stage().Topic(Of(NowKind.Changed, 8, 0, float.NaN, default, 8, 11)).Plan(Hold, Window));
        yield return ("Changed for the worse", Stage().Topic(Of(NowKind.Changed, -1, 0, float.NaN, default, 11, 4)).Plan(Hold, Window));
        yield return ("Other tyres", Stage().Topic(Of(NowKind.OtherTyres, -1, 5, float.NaN, default, 1.2f, (float)TyreKind.Dry)).Plan(Hold, Window));
        yield return ("Other tyres, not sure", Stage().Topic(Of(NowKind.OtherTyres, -1, 1, float.NaN, default, 2.4f, (float)TyreKind.Wet, Trust.Estimated)));
        yield return ("Stop window", Stage().Topic(Of(NowKind.StopWindow, -1, 0, float.NaN, default, 29, 24)).Plan(Hold, Window));
        yield return ("Box this lap", Stage().Topic(Of(NowKind.BoxThisLap, 7, 0, 25, default, 62)).Plan((24, 29), new StopOption { Stops = [new PlannedStop(24, 62, float.NaN, 'D')] }).Plan(Hold, Window));
        yield return ("Box this lap, LMU", Stage(Sim.LeMansUltimate).Topic(Of(NowKind.BoxThisLap, 7, 0, 25, default, 62, 88)).Says("Box this lap. Box.", tap: "confirm"));
        yield return ("Drive-through", Stage(Sim.LeMansUltimate, frame => Punish(frame, PenaltyKind.DriveThrough, PenaltyReason.PitSpeeding)).Topic(Of(NowKind.Penalty, 7, 1)).Plan(Hold, Window).Says(tap: "what was that"));
        yield return ("Stop and go", Stage(Sim.LeMansUltimate, frame => Punish(frame, PenaltyKind.StopAndGo, PenaltyReason.TrackLimits)).Topic(Of(NowKind.Penalty, 7, 2, value: 10)));
        yield return ("Repair flag", Stage(Sim.IRacing, frame => frame.Cars[7].Flags |= CarFlags.Repair).Topic(Of(NowKind.Penalty, 7)));
        yield return ("Cut", Stage(Sim.IRacing, frame => frame.Cars[7].Flags |= CarFlags.Warning).Topic(Of(NowKind.Penalty, 7)));
        foreach (var metres in (float[])[85, 40, 15])
            yield return ($"Pit lane, {metres} m", Stage().Topic(Of(NowKind.PitLane, 7, value: metres)).Stop(OwnStop.None with { Step = StopStep.In, ToBox = metres, ToBrake = (metres - 30) / 16 }).Plan(Hold, Window));
        yield return ("Too far left", Stage(Sim.IRacing, frame => frame.Player.StallStatus = PitStallStatus.TooFarLeft).Topic(Of(NowKind.PitLane, 7)).Stop(OwnStop.None with { Step = StopStep.Misplaced }));
        yield return ("The crew works", Stage().Topic(Of(NowKind.PitLane, 7, value: 14)).Stop(OwnStop.None with { Step = StopStep.Work, WorkLeft = 14 }).Says("You are fighting the car in P four."));
        yield return ("Go", Stage().Topic(Of(NowKind.PitLane, 7)).Stop(OwnStop.None with { Step = StopStep.Go, Enough = true }));
        yield return ("Go or repair", Stage().Topic(Of(NowKind.PitLane, 7, value: 32)).Stop(OwnStop.None with { Step = StopStep.Optional, WorkLeft = 32 }));
        yield return ("Way out", Stage().Topic(Of(NowKind.PitLane, 7, value: 120)).Stop(OwnStop.None with { Step = StopStep.Out, ToExit = 120 }));
        yield return ("Proof", Stage().Plan(Hold, Window).Says("He stops first.", proof: ["gap 6.4 s", "pace \u22120.3", "~stop L31", "tread 62% (3 laps)"]));
        yield return ("A proposal waits", Stage().Plan(Hold, Window).Says(proposal: "62 L and new dry tyres?", tap: "set it"));
        yield return ("He listens", Stage().Topic(Of(NowKind.Fight, 8, 0, -0.4f, default, 5, 0)).Plan(Hold, Window).Says(listens: true));
    }

    private static void Punish(Frame frame, PenaltyKind kind, PenaltyReason reason)
    {
        frame.Cars[7].PenaltyCount = 1;
        if (frame.SessionTime is > 72 and < 72.15) frame.Report(new GameReport(GameReportKind.PenaltyGiven, 7, Value: 10, Penalty: kind, Reason: reason));
    }

    private static IEnumerable<(string Title, Overlay Overlay, CockpitStage Stage, OverlaySettings? Settings)> Small()
    {
        foreach (var (title, flags) in ((string, TrackFlags)[])[("Red", TrackFlags.Red), ("Caution", TrackFlags.Caution), ("Green next lap", TrackFlags.Caution | TrackFlags.OneToGreen), ("Yellow", TrackFlags.Yellow), ("Debris", TrackFlags.Debris), ("Blue", TrackFlags.Blue)])
            yield return ("Alert: " + title, new AlertsOverlay(), new CockpitStage(seconds: 92) { Game = frame => frame.Flags = flags }.Run(1), null);
        foreach (var (title, flag) in ((string, CarFlags)[])[("Penalty", CarFlags.Black), ("Repair", CarFlags.Repair)])
            yield return ("Alert: " + title, new AlertsOverlay(), Stage(Sim.IRacing, frame => frame.Cars[7].Flags |= flag), null);
        yield return ("Alert: example", new AlertsOverlay(), With(Stage(), context => context.Example = true), null);
        foreach (var side in (SideBySide[])[SideBySide.Left, SideBySide.Both, SideBySide.TwoRight, SideBySide.Unknown])
            yield return ($"Side bars: {side}", new RadarOverlay(), Stage(Sim.IRacing, frame => Beside(frame, side)), null);
        yield return ("Side bars: a quick car from behind", new RadarOverlay(), Stage(Sim.IRacing, Rushed), null);
        foreach (var share in (float[])[0.6f, 0.8f, 0.93f, 1.01f])
            yield return ($"RPM {share * 100:0}%", new RpmOverlay(), Stage(Sim.IRacing, frame => frame.Player.Rpm = 8700 * share), null);
        yield return ("Pit lane", new RpmOverlay(), Stage(Sim.IRacing, frame => InLane(frame, 22)), null);
        yield return ("Pit lane, too fast", new RpmOverlay(), Stage(Sim.IRacing, frame => InLane(frame, 24)), null);
        yield return ("Limiter forgotten", new RpmOverlay(), Stage(Sim.IRacing, frame => frame.Player.PitLimiter = true), null);
        yield return ("Delta, nothing known", new DeltaOverlay(), Stage(), null);
        foreach (var seconds in (float[])[260, 300, 330])
            yield return ("Delta with everything", new DeltaOverlay(), new CockpitStage(seconds: seconds), new OverlaySettings { Options = { ["lap"] = "on", ["last-race"] = "on" } });
        yield return ("Inputs", new InputsOverlay(), new CockpitStage(seconds: 160), null);
        foreach (var from in (float[])[0, 40, 170, 250])
            yield return ($"Wind from {from}", new WindOverlay(), Stage(Sim.IRacing, frame => (frame.Weather.WindFrom, frame.Weather.WindSpeed) = (frame.Player.Heading + float.DegreesToRadians(from), from == 0 ? 9 : 4)), null);
        yield return ("Wind in one line", new WindOverlay(), Stage(), new OverlaySettings { Options = { ["look"] = "line" } });
        yield return ("Heart, for comparison", new HeartOverlay(), With(Stage(), context => context.Heart = new HeartRate(142, context.Race.Now)), null);
    }

    private static CockpitStage With(CockpitStage stage, Action<OverlayContext> change)
    {
        change(stage.Context);
        return stage;
    }

    private static void Beside(Frame frame, SideBySide side)
    {
        frame.Player.Beside = side;
        var (mine, other) = (frame.Cars[7], frame.Cars[2]);
        (other.LapFraction, other.LapsCompleted, other.Spot, other.OnPitRoad) = (mine.LapFraction - (1.6f / 5000), mine.LapsCompleted, TrackSpot.OnTrack, false);
        frame.Cars[2] = other;
    }

    private static void Rushed(Frame frame)
    {
        Beside(frame, SideBySide.Clear);
        frame.Cars[2].LapFraction = frame.Cars[7].LapFraction - (18f / 5000);
        frame.Cars[2].Speed = frame.Player.Speed + 12;
    }

    private static void InLane(Frame frame, float speed) => (frame.Cars[7].OnPitRoad, frame.Cars[7].Spot, frame.Player.PitLimiter, frame.Player.Speed) = (true, TrackSpot.PitLane, true, speed);

    private static DisplayList Sheet(List<(string Title, DisplayList List)> pictures, float scale, bool bright)
    {
        const int titleHeight = 18;
        var gap = (int)(18 * scale);
        var font = CockpitStage.Font(13);
        var places = new List<(string Title, DisplayList List, int X, int Y)>();
        int x = gap, y = gap, right = 0, bottom = 0;
        var limit = Math.Max(1500, (int)(1100 * scale));
        foreach (var (title, list) in pictures)
        {
            if (y > gap && y + titleHeight + list.Height > limit) (x, y) = (right + gap, gap);
            places.Add((title, list, x, y));
            right = Math.Max(right, x + Math.Max(list.Width, 180));
            y += titleHeight + list.Height + gap;
            bottom = Math.Max(bottom, y);
        }
        var sheet = new DisplayList();
        sheet.Begin(right + gap, bottom, Rgba.Black);
        var (top, ground) = bright ? (Rgba.Rgb(0xCFE3F2), Rgba.Rgb(0x9A9C98)) : (Rgba.Rgb(0x1B222C), Rgba.Rgb(0x0A0B0D));
        for (var i = 0; i < 24; i++) sheet.Fill(new Box(0, sheet.Height * i / 24, sheet.Width, (sheet.Height / 24) + 1), top.Mix(ground, i / 23f));
        foreach (var (title, list, left, above) in places)
        {
            sheet.Text(new Box(left, above, 700, titleHeight), title, font, bright ? Rgba.Black : Rgba.White);
            sheet.Include(list, left, above + titleHeight);
        }
        return sheet;
    }
}
