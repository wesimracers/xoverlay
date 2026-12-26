using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Strategy, map and engineer card in every situation of a race that is hard to wait for, one picture file each.</summary>
internal static class ViewSheet
{
    public static int Run(string folder, float scale, string only, bool blind, string ground)
    {
        Directory.CreateDirectory(folder);
        var context = Play(DemoScript.Busy with { Player = 45 }, 900);
        var look = new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard };
        if (only.Length == 0 || only.Contains("strategy", StringComparison.Ordinal)) Save("strategy", Strategies(context.Race, look, scale));
        if (only.Length == 0 || only.Contains("map", StringComparison.Ordinal)) Save("map", Maps(look, scale));
        if (only.Length == 0 || only.Contains("engineer", StringComparison.Ordinal)) Save("engineer", Cards(context, look, scale));
        return 0;

        void Save(string name, IEnumerable<(string, DisplayList)> pictures)
        {
            var size = OverlaySheet.Save(Path.Combine(folder, name + ".png"), [.. pictures], (int)(1100 * scale), ground switch { "bright" => OverlaySheet.Bright, "dark" => OverlaySheet.Night, _ => OverlaySheet.Noon });
            Console.WriteLine($"{name}: {size.Width} x {size.Height}");
        }
    }

    /// <summary>At the size that it starts with.</summary>
    private static OverlayStyle Style(Overlay overlay, RaceState race, LookSettings look, float scale, OverlaySettings? settings = null)
    {
        settings?.TextSize = overlay.Spec.HundredPercent;
        return CockpitStage.Dress(overlay, race.Info, 15 * scale, settings, look);
    }

    private static IEnumerable<(string, DisplayList)> Cards(OverlayContext context, LookSettings look, float scale)
    {
        var overlay = new EngineerOverlay();
        var now = context.Race.Now;
        context.Example = false;
        var said = new EngineerCard("Stop any time from lap 24 to 29.", "", false, false, "", [], [], now - 4);
        const string answer = "The rear is loose in fast corners because the wing is low for this track. Two clicks more wing cost about 3 km/h on the straight and give you the confidence back in turns three and ten. "
            + "Change only that first, drive four clean laps, then we compare. If it is still loose on entry afterwards, we look at the rear roll bar.";
        CardStep[] steps = [new("Rear wing", "6", "8", true), new("Front roll bar", "3 (P2)", "2 (P1)", false), new("Brake bias", "54.5%", "54.0%", null), new("Traction control", "", "4", null)];
        yield return Draw("Nothing said yet", EngineerCard.Empty);
        yield return Draw("Just said", said);
        yield return Draw("Half a minute ago", said with { Clock = now - 34, Text = "Carro mais lento, GT3, oito segundos. Você chega nele na curva onze. Planeja a passagem e não perde o embalo, tem mais dois logo na frente dele e um atrás de você." });
        yield return Draw("Four minutes ago", said with { Clock = now - 250 });
        yield return Draw("Listening", said with { Listening = true, Clock = now - 34 });
        yield return Draw("Thinking", said with { Thinking = true, Clock = now - 34 });
        yield return Draw("Proposes something", said with { Proposal = "62 L and four new tyres" });
        yield return Draw("Proposes something, one button", said with { Proposal = "62 L, four new tyres and the windscreen, no repair" }, tap: "set it");
        yield return Draw("He has ordered it with his voice", said with { Text = "Thirty litres, no tyres. Yes?", Proposal = "30 L, no tyres", ByVoice = true }, tap: "say again");
        yield return Draw("A dial to turn", said with { Text = "That's for a calmer rear. Two laps, then tell me.", InCar = true, Steps = [new("Brake bias", "52.5", "53.5", null)] });
        yield return Draw("A dial to turn, and one back", said with { Text = "Then this one comes off again. I'd increase the traction control. From four to five.", InCar = true, Steps = [new("Traction control", "4", "5", null), new("Brake bias", "53.5", "52.5", null)] });
        yield return Draw("Prove it", said with { Proof = ["gap ahead 6.4 s", "~pace trend \u22120.3 s a lap", "tyres tread 82% (3 min old)"] });
        yield return Draw("Garage, long answer", said with { Text = answer, Clock = now - 90 }, garage: true);
        yield return Draw("Garage, a list", said with { Text = "Two clicks more wing. Then four clean laps.", Steps = steps, Clock = now - 400 }, garage: true);
        yield return Draw("Garage, everything", said with { Text = answer, Proposal = "62 L and four new tyres", Steps = [.. steps, .. steps, .. steps], Proof = ["gap ahead 6.4 s", "tyres tread 82% (3 min old)"] }, garage: true);
        const string passage = "Heave perch offset sets the preload of the heave spring. More of it raises the front of the car. The heave spring carries the car against the aerodynamic load on both wheels at once: a stiffer one keeps the platform "
            + "steady at high speed and costs grip over bumps. After every change check the ride height again.";
        (string, string) better = ("Feels better", "Before"), worse = ("Feels worse", "After"), unsure = ("Next test step", "I cannot tell");
        yield return Draw("Garage, a question", said with { Text = "Does it push before or after you touch the throttle?", Keys = [better, worse, unsure] }, garage: true);
        yield return Draw("Garage, how it feels", said with { Text = "How does the car feel? Does it push, or does the rear step out?", Keys = [("Feels better", "The front"), ("Feels worse", "The rear"), ("Feels the same", "It is fine")] }, garage: true);
        yield return Draw("Garage, how long", said with { Text = "How long do you have for testing?", Proposal = "45 minutes", Keys = [("Feels better", "Longer"), ("Feels worse", "Shorter")] }, garage: true);
        yield return Draw("Garage, what he would try", said with
        {
            Text = "Four changes quickly, for a direction, or one properly, to prove seven tenths or more?", Proposal = "Quick tests, 90 minutes", Title = "WORTH TRYING, by the manual: front ride height, rear ride height, rear wing",
            Keys = [("Feels worse", "One of them, properly")],
            Steps = [new("Rear wing", "7 degrees", "6 degrees", null), new("Rear ride height", "66.0 mm", "about 69.0 mm", null), new("Front ride height", "50.0 mm", "about 48.0 mm", null), new("Differential preload", "100 Nm", "120 Nm", null), new("Front spring", "230 N/mm", "about 207 N/mm", null)],
        }, garage: true);
        yield return Draw("Garage, what to do", said with
        {
            Text = "Now lower the rear wing, from seven to six. What goes with it is on your screen.",
            Steps = [new("Rear wing", "7 degrees", "6 degrees", true), new("Rear pushrod, until the ride height shows", "", "51.8 mm", null), new("Load race_v3", "", "", null)],
        }, garage: true);
        yield return Draw("Garage, better or worse", said with { Text = "And? Better, the same or worse than before?", Keys = [("Feels better", "Better"), ("Feels the same", "The same"), ("Feels worse", "Worse"), unsure] }, garage: true);
        yield return Draw("Garage, from the manual", said with { Text = "That's on page twelve of the manual. The text is on your screen.", Title = "MANUAL, PAGE 12", Passage = passage }, garage: true);
        context.Example = true;
        yield return Draw("Example", EngineerCard.Empty);

        (string, DisplayList) Draw(string title, EngineerCard card, bool garage = false, string tap = "")
        {
            (context.Card, context.Garage, context.Tap) = (card, garage, tap);
            var style = Style(overlay, context.Race, look, scale);
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            return ($"{title}  {list.Width} x {list.Height}", list);
        }
    }

    private static OverlayContext Play(DemoScript script, double seconds, RaceInfo? others = null, Action<Frame>? change = null)
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script), new Frame());
        simulator.RunUntil(seconds, 0.25, frame, now =>
        {
            change?.Invoke(now);
            race.Update(now, others ?? simulator.Info);
        });
        return new OverlayContext(race);
    }

    private static IEnumerable<(string, DisplayList)> Maps(LookSettings look, float scale)
    {
        var wet = new TrackView { Damp = 0b11110011100000UL, Slippery = new SlipperyStretch[] { new(0.62f, 0.70f, 0.09f, 6, 0) }, Traps = new TrapPlace[] { new(0.345f, 9, 6), new(0.88f, 5, 4) } };
        var pictures = new List<(string, DisplayList)>();
        var busy = DemoScript.Busy with { Player = 45 };
        Both("Three classes", Play(busy, 900), default);
        Both("Wet and slippery places, traps, a stop near", Play(busy with { Sim = Sim.LeMansUltimate }, 700), wet, stop: 35);
        Both("Two wrecks and the safety car", Trouble(busy), default);
        Both("One class", Play(DemoScript.Dry with { Field = [(DemoScript.Gt3, 24)], Player = 7 }, 700), default, stop: 35);
        Both("First lap", Play(busy, 100), default);
        Add("See-through, a quarter turned", Play(busy, 900), wet, 35, new OverlaySettings { Options = { ["turned"] = "90" }, SeeThrough = true });
        Add("Strip, see-through", Play(busy, 900), wet, 35, new OverlaySettings { Options = { ["shape"] = "strip" }, SeeThrough = true });
        return pictures;

        void Both(string title, OverlayContext context, TrackView special, float? stop = null)
        {
            Add($"{title}, map", context, special, stop, new OverlaySettings());
            Add($"{title}, strip", context, special, stop, new OverlaySettings { Options = { ["shape"] = "strip" } });
        }

        void Add(string title, OverlayContext context, TrackView special, float? stop, OverlaySettings settings)
        {
            var overlay = new MapOverlay();
            var style = Style(overlay, context.Race, look, scale, settings);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Draw(TrackView.Of(context.Race) with { StopLoss = stop, Damp = special.Damp, Slippery = special.Slippery, Traps = special.Traps }, context, style, list);
            pictures.Add(($"{title}  {width} x {height}, {list.Count} pieces", list));
        }
    }

    /// <summary>One car has crashed and shows its repair flag, one has spun off, and the safety car is out.</summary>
    private static OverlayContext Trouble(DemoScript script)
    {
        var drivers = new RaceSimulator(script).Info;
        var pace = drivers.Drivers.Count;
        return Play(script, 900, drivers with { Version = 99, Drivers = [.. drivers.Drivers, new DriverEntry { CarIndex = pace, EntryId = 1, Name = "Safety car", IsPaceCar = true, ClassId = 77 }] }, frame =>
        {
            if (frame.SessionTime < 880) return;
            (frame.Cars[3].LapFraction, frame.Cars[3].Flags, frame.Cars[3].Speed) = (0.31f, CarFlags.Repair, 0);
            (frame.Cars[50].LapFraction, frame.Cars[50].Spot, frame.Cars[50].Speed) = (0.71f, TrackSpot.OffTrack, 0);
            frame.CarCount = pace + 1;
            frame.Cars[pace] = CarSample.Unknown with { Spot = TrackSpot.OnTrack, LapFraction = (float)(frame.SessionTime / 140 % 1), SeenAt = frame.SessionTime, Lap = 1, LapsCompleted = 0 };
        });
    }

    private static IEnumerable<(string, DisplayList)> Strategies(RaceState race, LookSettings look, float scale)
    {
        var overlay = new StrategyOverlay();
        int[] rival = [.. new[] { -2, -1, 1, 2 }.Select(places => Enumerable.Range(0, race.Frame.CarCount).First(car => race.SameClass(car, race.Me) && race.Frame.Cars[car].ClassPosition == race.Frame.PlayerCar.ClassPosition + places))];
        int Of(string name) => Enumerable.Range(0, race.Frame.CarCount).First(car => race.Info.Driver(car)!.ClassName == name);
        var (gt3, lmp2) = (Of("GT3"), Of("LMP2"));
        StopOption Plan(float cost, params PlannedStop[] stops) => new() { Cost = cost, Stops = stops };
        RejoinForecast Back(int place, float traffic, int train = 0, Trust trust = Trust.Estimated) => new() { ClassPosition = place, TrafficCost = traffic, TrainAhead = train, CarAhead = train > 2 ? gt3 : lmp2, GapAhead = 0.8f, Trust = trust };
        var a = Plan(0, new(19, 62, float.NaN, 'M'), new(38, 48, float.NaN, '\0'));
        var b = Plan(4, new(14, 62, float.NaN, 'M'), new(27, 62, float.NaN, 'M'), new(40, 20, float.NaN, '\0'));
        var c = Plan(12, new PlannedStop(17, 62, float.NaN, 'W'));
        (char, StopOption)[] letters = [('A', a), ('B', b), ('C', c)];
        var hold = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 10);
        var before = new Outlook(12, 57)
        {
            Plan = a, Options = [a, b, c], Window = (17, 21), Letters = letters, Goal = hold, NetPosition = 7,
            Rejoin = [Back(14, 2.2f, 4), Back(14, 1.4f, 3), Back(13, 0.9f), Back(12, 0.2f), Back(11, 0.1f), Back(11, 0.1f), Back(10, 0.3f), Back(9, 0.1f)],
            Next = [new(NextKind.RivalStop, 18, 20, rival[1]), new(NextKind.RivalStop, 21, 23, rival[2]), new(NextKind.RivalStop, 14, 16, rival[0]), new(NextKind.LeaderLapsMe, 25, 25, 0)],
            Doors = [new(DoorKind.SkipAStop, 21, 22, 0.03f)],
        };
        var six = Plan(0, new PlannedStop(26, 58, float.NaN, 'M'));
        var window = before with
        {
            Lap = 24, Plan = six, Options = [], Window = (24, 29), Letters = [], NetPosition = 8, Goal = new(GoalKind.Push, GoalReason.CarAheadIsInReach, rival[1], 3, 8, float.NaN, 22),
            Rejoin = [Back(11, 1.8f, 4, Trust.Measured), Back(10, 1.1f, 2, Trust.Measured), Back(9, 0.2f, 0, Trust.Measured)],
            Next = [new(NextKind.RivalStop, 25, 27, rival[1]), new(NextKind.RivalStop, 26, 28, rival[2]), new(NextKind.RivalStop, 30, 32, rival[3]), new(NextKind.LowSun, 31, 38, -1)],
            Doors = [new(DoorKind.SkipAStop, 25, 9, 0.03f), new(DoorKind.OtherTyres, 28, 14, float.NaN), new(DoorKind.LongerStint, 27, 6, float.NaN)],
            Orders = [new(OrderWhen.OnLap, 34, "fuel")],
        };
        yield return Draw("Nothing known yet", new Outlook(3, 57));
        yield return Draw("Before the window, plan A", before);
        yield return Draw("In the window", window);
        yield return Draw("Box this lap", window with { Lap = 26, Doors = [], Orders = [new(OrderWhen.GapUnder, 2, Side: Side.Ahead), new(OrderWhen.RainStarts)] });
        yield return Draw("The strategist has not caught up", window with { Lap = 27, Orders = [] });
        yield return Draw("The stop is far away, plan B after one stop", before with
        {
            Lap = 16, Made = 1, Plan = b with { Stops = [new(29, 61, float.NaN, 'M'), new(43, 22, float.NaN, '\0')] }, Options = [b with { Stops = [new(29, 61, float.NaN, 'M'), new(43, 22, float.NaN, '\0')] }, a with { Stops = [new(36, 70, float.NaN, 'M')], Cost = 9 }],
            Window = (27, 31), Doors = [new(DoorKind.SkipAStop, 16, 14, 0.07f)], Goal = PaceGoal.None, Rejoin = [], Next = [new(NextKind.RivalStop, 17, 19, rival[1])],
        });
        yield return Draw("Saving to the flag", window with
        {
            Lap = 52, Plan = Plan(0), Window = (0, 0), NetPosition = 6, Doors = [], Rejoin = [Back(15, 0.9f)], Goal = new(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 30, 40, 0.1f, 50),
            Next = [new(NextKind.LastLap, 57, 57, -1), new(NextKind.LeaderLapsMe, 54, 54, 0)], Orders = [new(OrderWhen.LastLap), new(OrderWhen.FuelUnder, 2)],
        });
        yield return Draw("Lap 148 of a long race, gallons", window with
        {
            Lap = 148, MostLaps = 400, Plan = Plan(0, new PlannedStop(150, 88, float.NaN, 'H')), Window = (148, 153), Orders = [],
            Next = [new(NextKind.RivalStop, 149, 151, rival[1]), new(NextKind.RivalStop, 152, 154, rival[2])], Doors = [new(DoorKind.LongerStint, 149, 11, float.NaN)],
        }, new LookSettings { Colors = look.Colors, MetricUnits = false });
        yield return Draw("Virtual energy, points nearly gone", before with
        {
            Plan = Plan(0, new PlannedStop(19, 0, 64, '\0')), Options = [], Letters = [], Goal = new(GoalKind.Hold, GoalReason.PointsNearlyGone, -1, 12, 9, float.NaN, 10), Orders = [new(OrderWhen.EveryLaps, 2, "gap-behind"), new(OrderWhen.CanDrink)],
        });
        yield return Draw("Only the decision", before, look, new OverlaySettings { Options = { ["strip"] = "off", ["choices"] = "0" } });
        yield return Draw("See-through", before, look, new OverlaySettings { SeeThrough = true });

        (string, DisplayList) Draw(string title, Outlook now, LookSettings? other = null, OverlaySettings? settings = null)
        {
            var style = Style(overlay, race, other ?? look, scale, settings);
            var (width, height) = overlay.Measure(new OverlayContext(race), style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            StrategyOverlay.Draw(now, race, style, list);
            return ($"{title}  {width} x {height}", list);
        }
    }
}
