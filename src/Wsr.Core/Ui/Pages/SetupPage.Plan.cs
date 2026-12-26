using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What shall be tested, and how long will he drive? The page says at once what can come out of it.</summary>
public sealed partial class SetupPage
{
    private enum Wish : byte { Setups, Changes, Corner }

    private const int MostOffers = 6;

    private Wish _wish;
    private int _minutes = 45;
    private bool _isThorough;
    private long _first;
    private Feeling _complaint = Feeling.Good;
    private FeelingPhase _where = FeelingPhase.Everywhere;
    /// <summary>Switched on or off by the driver, by name. Everything else follows from the time there is.</summary>
    private readonly Dictionary<string, bool> _wanted = [];
    private readonly List<(string Id, int Up)> _ownIdeas = [];
    private string _newName = "";

    private TrialKind _kind;
    private InCarControl _control = InCarControl.BrakeBias;
    private int _corner;
    private float _today = 2, _instead = 3;

    /// <summary>Everything that a plan is made from. The page is drawn again with every movement of the mouse, but only thinks when something here is new.</summary>
    private readonly record struct PlanKey(IReadOnlyList<ShelfEntry> Setups, long First, Wish Wish, Feeling Complaint, FeelingPhase Where, string Wanted, int Minutes, bool IsThorough);

    private (PlanKey Key, IReadOnlyList<Contender> Offers, IReadOnlyList<Contender> Chosen, Route Route, IReadOnlyList<((string, int), string)> Ideas) _plan;

    private static readonly (Feeling, string)[] Complaints =
    [
        (Feeling.Good, "Nothing special, make it faster"), (Feeling.Understeer, "It does not turn (understeer)"), (Feeling.Oversteer, "The rear steps out (oversteer)"), (Feeling.Snappy, "The rear goes all of a sudden"),
        (Feeling.NoTraction, "No traction out of corners"), (Feeling.UnstableBraking, "It moves around under braking"), (Feeling.LocksFront, "The front wheels lock"), (Feeling.LocksRear, "The rear wheels lock"),
        (Feeling.SlowToReact, "It reacts slowly"), (Feeling.Bottoms, "It hits the ground"), (Feeling.Bouncy, "It bounces"), (Feeling.NoGrip, "It has no grip, front and rear"),
    ];

    private bool HasPlace => _complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.Snappy;

    private void DrawPlan(Ui ui, IAppModel app, SetupLab lab, LabView view)
    {
        using (ui.Card())
        {
            ui.Segments("What shall we test?", ref _wish, [(Wish.Setups, "Setups"), (Wish.Changes, "Changes"), (Wish.Corner, "One corner")]);
            if (_wish != Wish.Corner)
            {
                ui.Slider("How long will you drive?", ref _minutes, 15, 180, "min", "With the time in the garage.");
                ui.Segments("How?", ref _isThorough, [(false, "Quick"), (true, "Thorough")], "Quick tries more and shows a direction. Thorough repeats one thing until it is sure.");
            }
        }
        if (_wish == Wish.Corner)
        {
            DrawCornerPlan(ui, lab, view);
            return;
        }
        if (view.IsFixed)
        {
            ui.Notice("This session has a fixed setup, so nothing can be changed in the garage. A test of one corner works here too.", UiTheme.Warn, Shapes.Info);
            return;
        }
        if (view.Setups.Count == 0)
        {
            using (ui.Card()) DrawNoSetups(ui, lab, view);
            return;
        }
        if (view.Entry(_first) is null) _first = Proposals.First(view)!.Setup.Print;
        Think(view);
        if (_plan.Offers.Count == 0 || ui.Width < ui.Px(700))
        {
            DrawOffers(ui, lab, view);
            if (_plan.Offers.Count > 0) DrawRight();
            return;
        }
        var columns = ui.Split(6, 5);
        using (columns.Next()) DrawOffers(ui, lab, view);
        using (columns.Next()) DrawRight();
        columns.Done();

        void DrawRight()
        {
            DrawRoute(ui, lab, view);
            DrawWheelHint(ui, app);
        }
    }

    // ---- what is tried ----

    private void DrawOffers(Ui ui, SetupLab lab, LabView view)
    {
        if (_wish == Wish.Setups)
        {
            using var card = ui.Card("Setups");
            ui.Choice("Compare with", ref _first, [.. view.Setups.Select(entry => (entry.Setup.Print, entry.Title))], "You come back to this one after every other.");
            if (view.Setups.Count == 1) ui.Paragraph("Load another setup of this car in the garage once, then it appears here.", UiTheme.Soft);
            foreach (var other in _plan.Offers.Take(MostOffers)) DrawOffer(ui, other, Proposals.KnownOf(view, SetupReader.PrintOf(other.Sheet)) is { } known ? $"{WordsOf(known.Verdict)} so far, {Format.Count(known.Laps, "lap")}" : "Not compared here yet");
            if (view.Place!.Sim == Sim.RFactor2) DrawAddByName(ui, lab);
            return;
        }
        using (ui.Card("Changes"))
        {
            if (!view.Setups.Any(HasValues))
            {
                ui.Paragraph("This game does not show what is in a setup, so there are no ideas for changes. Compare two setups instead.", UiTheme.Soft);
                return;
            }
            ui.Choice("Starting from", ref _first, [.. view.Setups.Where(HasValues).Select(entry => (entry.Setup.Print, entry.Title))]);
            if (ui.Choice("What bothers you?", ref _complaint, Complaints)) _wanted.Clear();
            if (HasPlace && ui.Segments("Where?", ref _where, [(FeelingPhase.Everywhere, "All"), (FeelingPhase.Entry, "Entry"), (FeelingPhase.Middle, "Middle"), (FeelingPhase.Exit, "Exit")])) _wanted.Clear();
            ui.Divider();
            if (_plan.Offers.Count == 0) ui.Paragraph(view.Facts is null ? "Nothing is known about this car, and without that nobody can say which way to turn. Choose a change yourself." : "No idea for this one. Choose a change yourself.", UiTheme.Soft);
            if (_complaint == Feeling.Good && view.Facts?.ManualOrder is [var first, ..] && _plan.Offers.Count > 0 && _plan.Offers[0].SettingId != first) ui.Paragraph($"The manual of this car would begin with the {SettingNames.InSentence(SettingNames.NameOf(first))}.", UiTheme.Soft);
            foreach (var idea in _plan.Offers.Take(MostOffers)) DrawOffer(ui, idea, string.Join(".  ", idea.Changes.Select((change, i) => i == 0 ? WayOf(change) : $"{change.Name} {WayOf(change)}")));
            var next = ("", 0);
            if (ui.Choice("Your own idea", ref next, _plan.Ideas))
            {
                _ownIdeas.Remove(next);
                _ownIdeas.Insert(0, next);
            }
        }
    }

    private static bool HasValues(ShelfEntry entry) => entry.Setup.Sheet.Values.Count > 1;

    /// <summary>Every setting of the car, one step both ways.</summary>
    private static List<((string, int), string)> IdeasFor(SetupSheet sheet, LabView view)
    {
        var ideas = new List<((string, int), string)>();
        foreach (var line in Recipes.Offered(sheet).Where(line => line.Meaning.Area < Area.Other).OrderBy(line => Recipes.OrderOf(line, view.Facts)))
            foreach (var up in (int[])[1, -1])
                if (Proposals.Change(view, sheet, line.Meaning.Id, up) is { } idea) ideas.Add(((line.Meaning.Id, up), idea.Changes[0].Until.Height.Length > 0 ? idea.Name : $"{SettingNames.NameOf(line.Meaning.Id)}: {WayOf(idea.Changes[0])}"));
        return ideas;
    }

    private void DrawOffer(Ui ui, Contender offer, string help)
    {
        var on = _plan.Chosen.Contains(offer);
        if (ui.Toggle(offer.Name, ref on, help)) _wanted[offer.Name] = on;
    }

    private void DrawNoSetups(Ui ui, SetupLab lab, LabView view)
    {
        if (view.Place!.Sim == Sim.RFactor2) DrawAddByName(ui, lab);
        else ui.Paragraph("No setup of this car has been seen yet. Load one in the garage, then it appears here.", UiTheme.Soft);
    }

    /// <summary>rFactor 2 does not show its setups: the driver names them, and the rest works the same.</summary>
    private void DrawAddByName(Ui ui, SetupLab lab)
    {
        if (!ui.TextBox("Add a setup", ref _newName, "Its name", "This game does not tell which setup is on the car. Give yours a name, and load them yourself when it is their turn.") || _newName.Trim() is not { Length: > 0 } name) return;
        Ask(ui, () => lab.AddByName(name));
        _newName = "";
    }

    // ---- the plan ----

    private void Think(LabView view)
    {
        var wanted = string.Join('|', _wanted.Select(pair => $"{pair.Key}={pair.Value}").Concat(_ownIdeas.Select(idea => $"{idea.Id}{idea.Up}")));
        var key = new PlanKey(view.Setups, _first, _wish, _complaint, _where, wanted, _minutes, _isThorough);
        if (_plan.Key == key) return;
        var entry = view.Entry(_first)!;
        var first = Proposals.Whole(entry);
        IReadOnlyList<Contender> offers = _wish == Wish.Setups ? Proposals.Setups(view, entry)
            : [.. _ownIdeas.Select(idea => Proposals.Change(view, first.Sheet, idea.Id, idea.Up)).OfType<Contender>().Concat(Proposals.Changes(view, entry, _complaint, HasPlace ? _where : FeelingPhase.Everywhere)).DistinctBy(change => change.Name)];
        // Without a word from the driver as many as there is time for.
        var room = Math.Max(1, Plan(offers).Turns.Distinct().Count());
        var chosen = offers.Where((offer, i) => _wanted.TryGetValue(offer.Name, out var wish) ? wish : i < room).ToList();
        _plan = (key, offers, chosen, Plan(chosen), _wish == Wish.Changes ? IdeasFor(first.Sheet, view) : []);

        Route Plan(IReadOnlyList<Contender> others) => Proposals.Plan(view, first, others, _minutes, _isThorough);
    }

    private void DrawRoute(Ui ui, SetupLab lab, LabView view)
    {
        var route = _plan.Route;
        using var card = ui.Card();
        if (route.Turns.Count == 0)
        {
            Headline(ui, _plan.Chosen.Count == 0 ? "Choose what to try" : "Too short", largest: 26);
            if (_plan.Chosen.Count > 0) ui.Paragraph($"There, over to the other one and back takes at least {TestPlanner.LeastMinutes(view.Lap)} minutes here. Without the way back you would only see that you are getting faster yourself.", UiTheme.Soft);
            return;
        }
        if (float.IsNaN(route.SmallestGain))
        {
            Headline(ui, "A direction, no proof", largest: 26);
            ui.Paragraph($"Differences from about {route.SmallestHint:0.0} s a lap show. To be sure, go there and back twice, or drive the same again on another evening.", UiTheme.Soft);
        }
        else
        {
            Headline(ui, $"This can prove {route.SmallestGain:0.0} s a lap", largest: 26);
            ui.Paragraph($"Smaller differences, from about {route.SmallestHint:0.0} s, still show a direction.", UiTheme.Soft);
        }
        ui.Space(8);
        DrawRuns(ui, route.Runs, route.First, -1);
        ui.Space(6);
        var left = _plan.Chosen.Count - route.Turns.Distinct().Count();
        ui.Paragraph($"{Format.Count(route.Laps, "clean lap")} each, about {route.Minutes} minutes in all.{(left > 0 ? $" No time for {left} of them." : "")}{(double.IsNaN(view.Noise) ? " It is not known yet how much your laps vary, so this counts with what is usual." : "")}", UiTheme.Soft);
        ui.Space(4);
        if (!ui.Button("Start", ButtonLook.Primary, Shapes.Play)) return;
        Ask(ui, () => lab.Start(route, _minutes, _wish == Wish.Changes ? _complaint : Feeling.Good, HasPlace ? _where : FeelingPhase.Everywhere));
        _wanted.Clear();
        _ownIdeas.Clear();
    }

    // ---- one corner ----

    private static readonly InCarControl[] Knobs = [InCarControl.BrakeBias, InCarControl.TractionControl, InCarControl.TractionControl2, InCarControl.Abs, InCarControl.AntiRollFront, InCarControl.AntiRollRear, InCarControl.EngineMap, InCarControl.ThrottleShape];

    private static string ControlName(InCarControl control) => control switch
    {
        InCarControl.TractionControl2 => "second traction control",
        InCarControl.Abs => "ABS",
        InCarControl.AntiRollFront => "front anti-roll bar",
        InCarControl.AntiRollRear => "rear anti-roll bar",
        _ => SettingNames.Words(control.ToString(), begins: false),
    };

    /// <summary>What he does now, so that he only has to say what he wants to try. NaN when it was not measured.</summary>
    private float TodayOf(LabView view)
    {
        var (gear, brakePoint) = view.Habits.GetValueOrDefault(_corner, (0, float.NaN));
        return _kind switch
        {
            TrialKind.Gear => gear > 0 ? gear : float.NaN,
            TrialKind.BrakePoint => MathF.Round(brakePoint / 5) * 5,
            _ => ValueOf(view, _control),
        };
    }

    private static float ValueOf(LabView view, InCarControl knob) => (int)knob < view.Controls.Count ? view.Controls[(int)knob] : float.NaN;

    private void DrawCornerPlan(Ui ui, SetupLab lab, LabView view)
    {
        using var card = ui.Card("One corner");
        if (view.Corners.Count == 0)
        {
            ui.Paragraph("Drive a few clean laps first, then the corners of this track are known.", UiTheme.Soft);
            return;
        }
        var isNew = !view.Corners.ContainsKey(_corner);
        if (isNew) _corner = view.Corners.Keys.Min();
        isNew |= ui.Choice("Which corner?", ref _corner, [.. view.Corners.OrderBy(corner => corner.Key).Select(corner => (corner.Key, corner.Value))]);
        isNew |= ui.Segments("What do you want to try?", ref _kind, [(TrialKind.Gear, "Gear"), (TrialKind.BrakePoint, "Braking point"), (TrialKind.Control, "A knob")]);
        if (_kind == TrialKind.Control)
        {
            var onCar = Knobs.Where(knob => !float.IsNaN(ValueOf(view, knob))).ToList();
            isNew |= ui.Choice("Which knob?", ref _control, [.. (onCar.Count > 0 ? onCar : (IReadOnlyList<InCarControl>)Knobs).Select(knob => (knob, Format.Capital(ControlName(knob))))]);
        }
        var today = TodayOf(view);
        // Fine steps need a short scale: five percent to both sides of where the bias is.
        var bias = float.IsNaN(today) ? 52 : MathF.Round(today);
        var (least, most, step, unit) = _kind switch { TrialKind.Gear => (1f, 8f, 1f, ""), TrialKind.BrakePoint => (10f, 300f, 5f, "m"), _ => _control == InCarControl.BrakeBias ? (bias - 5, bias + 5, 0.05f, "%") : (0f, 12f, 1f, "") };
        if (isNew)
        {
            var by = _kind switch { TrialKind.Gear => 1, TrialKind.BrakePoint => -10, _ => _control == InCarControl.BrakeBias ? -0.5f : -1 };
            _today = !float.IsNaN(today) ? today : _kind switch { TrialKind.Gear => 2, TrialKind.BrakePoint => 100, _ => _control == InCarControl.BrakeBias ? bias : 4 };
            _instead = _today + by >= least && _today + by <= most ? _today + by : _today - by;
        }
        ui.Slider("What you do today", ref _today, least, most, step, unit, float.IsNaN(today) ? "" : "Measured in your last laps.");
        ui.Slider("What you want to try", ref _instead, least, most, step, unit);
        ui.Space(6);
        ui.Paragraph("Two laps as today, four the new way, two as today. Only this corner is timed, so two tenths show after eight laps.", UiTheme.Soft);
        ui.Space(4);
        if (ui.Button("Start", ButtonLook.Primary, Shapes.Play, enabled: _today != _instead)) Ask(ui, () => lab.Start(new TrialPlan(_corner, _kind, _today, _instead, _kind == TrialKind.Control ? _control : InCarControl.Count)));
    }
}
