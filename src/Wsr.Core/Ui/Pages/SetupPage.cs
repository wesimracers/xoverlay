using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>
/// The setup lab: plan an evening, be led through it, keep setups apart, see what is proven, and what is known about the car.
/// While a test runs, the next step stands there in large letters, because the driver reads it from the seat and answers with
/// his wheel.
/// </summary>
public sealed partial class SetupPage : Page
{
    // private enum Tab : byte { Test, Setups, Results, Laps, Car, Shops }  // 261226-201731 CLA
    private enum Tab : byte { Test, Setups, Results, Laps, Car, Cars, Shops }  // 261226-201731 CLA

    private readonly CarPanel _car = new();
    private readonly LapPanel _laps = new();
    private Tab _tab;
    private readonly GameSetupCard _game = new();
    /// <summary>What the first part has shown last: the plan, a test in this phase, or one corner.</summary>
    private (TestPhase? Test, bool Corner) _shown;

    public override string Title => "Setup";
    public override int Icon => Shapes.Wrench;
    public override double RefreshEvery => 0.5;
    public override IReadOnlyList<(string What, string Words)> Topics =>
        // [("Laps and ride heights", "telemetry files ibt splitter bottoming review"), ("Your own words for the car", "slang language feels meaning say")];  // 261226-201731 CLA
        [("Laps and ride heights", "telemetry files ibt splitter bottoming review"), ("Your own words for the car", "slang language feels meaning say"), ("iRacing's own setups, car beside car", "default fixed baseline ringmeister compare cars TC traction control ABS wing")];  // 261226-201731 CLA

    public override void Draw(Ui ui, IAppModel app)
    {
        var (lab, shops) = (app.Service<SetupLab>(), app.Service<ShopDesk>());
        var view = lab.View;
        var isSearch = ui.Filter.Length > 0;
        if (!isSearch) ui.PageTitle("Setup");
        if (!isSearch && shops.OpensPage) (_tab, shops.OpensPage) = (Tab.Shops, false);
        if (isSearch || view.Place is not { } place)
        {
            // Without a car there is nothing to test yet, and in the search only what somebody could look for.
            // if (!isSearch) DrawTabs(ui, shops, [Tab.Test, Tab.Laps, Tab.Shops]);  // 261226-201731 CLA
            if (!isSearch) DrawTabs(ui, shops, [Tab.Test, Tab.Laps, Tab.Cars, Tab.Shops]);  // 261226-201731 CLA
            if (!isSearch && _tab == Tab.Laps) DrawLaps(ui, app);
            if (!isSearch && _tab == Tab.Cars) _game.Draw(ui, lab.FromTheGame);
            if (isSearch || _tab == Tab.Shops) DrawShops(ui, app, shops);
            // if (!isSearch && _tab is Tab.Laps or Tab.Shops) return;  // 261226-201731 CLA
            if (!isSearch && _tab is Tab.Laps or Tab.Cars or Tab.Shops) return;  // 261226-201731 CLA
            if (!isSearch) ui.Paragraph("Get into a car once, in practice or in a test session. Its setup appears here, and from then on every clean lap counts.");
            ui.Space();
            DrawBought(ui, app, lab);
            DrawKept(ui, app);
            _car.Draw(ui, app, view.Place?.Sim ?? Sim.None, view.Place?.Car ?? "", view.Place?.CarName ?? "");
            return;
        }
        DrawPlace(ui, lab, view, place);
        DrawTabs(ui, shops, Enum.GetValues<Tab>());
        if (_tab != Tab.Shops && view.GarageNews is var (more, gone) && more.Count + gone.Count > 0) ui.Notice(NewsOf(more, gone), UiTheme.Warn, Shapes.Info);
        if (_tab == Tab.Test && view.Test is not { Phase: not TestPhase.Done } && view.Entry(view.OnCar) is { Origin: SetupOrigin.Unknown } onCar) DrawQuestion(ui, lab, onCar);
        switch (_tab)
        {
            case Tab.Shops: DrawShops(ui, app, shops); break;
            case Tab.Setups: DrawSetups(ui, app, lab, view); break;
            case Tab.Results: DrawResults(ui, app, lab, view); break;
            case Tab.Laps: DrawLaps(ui, app); break;
            case Tab.Cars: _game.Draw(ui, lab.FromTheGame); break;
            case Tab.Car: _car.Draw(ui, app, place.Sim, place.Car, place.CarName); break;
            default:
                // "Start" stands far below the plan, and what is to do then at the top.
                var now = (view.Test?.Phase, view.Trial is not null);
                if (now != _shown) (_shown, ui.ScrollTo) = (now, 0);
                if (view.Test is { } test) DrawTest(ui, app, lab, view, test);
                else if (view.Trial is { } trial) DrawTrial(ui, lab, view, trial);
                else DrawPlan(ui, app, lab, view);
                break;
        }
    }

    private void DrawLaps(Ui ui, IAppModel app)
    {
        if (_laps.Draw(ui, app)) DrawKept(ui, app);
    }

    private static void DrawPlace(Ui ui, SetupLab lab, LabView view, LabPlace place)
    {
        if (view.Places.Count < 2 || view.Test is { Phase: not TestPhase.Done })
        {
            ui.Paragraph(NameOf(place), UiTheme.Soft);
            ui.Space(8);
            return;
        }
        var line = ui.Take(ui.Px(42));
        if (ui.ChoiceAt(new Box(line.X, line.Y, Math.Min(line.Width, ui.Px(520)), ui.Px(32)), "Car and track", ref place, [.. view.Places.Select(known => (known, NameOf(known)))])) Ask(ui, () => lab.Show(place));
    }

    private static string NameOf(LabPlace place) => $"{place.CarName}, {place.TrackName}";

    private void DrawTabs(Ui ui, ShopDesk shops, IReadOnlyList<Tab> tabs)
    {
        // var line = ui.Take(ui.Px(42));  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // var (menu, x) = (ui.Id("parts"), line.X);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // ui.List.Fill(new Box(line.X, line.Bottom - ui.Px(1), line.Width, ui.Px(1)), UiTheme.Border);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // ui.Describe(menu, UiRole.Menu, "Parts of this page", line, focusable: false);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // using (ui.OneStop("parts", follows: true))  // 261226-174142 CLA
        // removed  261226-174142 CLA
            // foreach (var tab in tabs)  // 261226-174142 CLA
            // removed  261226-174142 CLA
            // {  // 261226-174142 CLA
            // removed  261226-174142 CLA
                // var asks = tab == Tab.Shops ? shops.View.Waiting.Count(question => question.Missing.Length == 0) : 0;  // 261226-174142 CLA
        var names = tabs.Select(tab => tab == Tab.Shops && shops.View.Waiting.Count(question => question.Missing.Length == 0) is > 0 and var asks ? $"{tab} ({asks})" : tab.ToString()).ToList();  // 261226-174142 CLA
                // var (name, isOn) = (asks > 0 ? $"{tab} ({asks})" : tab.ToString(), tab == _tab || (tab == tabs[0] && !tabs.Contains(_tab)));  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // var box = new Box(x, line.Y, ui.ButtonWidth(name, -1) + ui.Px(8), ui.Px(34));  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // var touch = ui.Interact(ui.Id(name), box, chosen: isOn);  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // ui.Describe(ui.Id(name), UiRole.Entry, name, box, on: isOn, parent: menu);  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // if (touch.Hover) ui.Cursor = UiCursor.Hand;  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // if (touch.Hover) ui.List.Fill(box, UiTheme.Hover, ui.Px(6));  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // if (touch.Focused) ui.FocusRing(box, ui.Px(6));  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // ui.List.Text(box, name, ui.BodyBold, UiTheme.Strong, TextAlign.Center);  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // if (isOn) ui.List.Fill(new Box(box.X + ui.Px(8), line.Bottom - ui.Px(3), box.Width - ui.Px(16), ui.Px(3)), UiTheme.Accent, ui.Px(1.5f));  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // if (touch.Clicked) (_tab, _) = (tab, ui.Changed());  // 261226-174142 CLA
                // removed  261226-174142 CLA
                // x = box.Right + ui.Px(4);  // 261226-174142 CLA
                // removed  261226-174142 CLA
            // }  // 261226-174142 CLA
            // removed  261226-174142 CLA
        // ui.Space(14);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        if (ui.Tabs("Parts of this page", names, Math.Max(0, tabs.ToList().IndexOf(_tab))) is >= 0 and var clicked) (_tab, _) = (tabs[clicked], ui.Changed());
    }

    private static string NewsOf(IReadOnlyList<string> more, IReadOnlyList<string> gone)
    {
        var what = new[] { more.Count > 0 ? $"new: {Names(more)}" : "", gone.Count > 0 ? $"gone: {Names(gone)}" : "" }.Where(part => part.Length > 0);
        return $"An update has changed the garage of this car ({string.Join("; ", what)}). What older setups have proven is only half believed.";

        static string Names(IReadOnlyList<string> names) => string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");
    }

    /// <summary>The lab works on another thread, so what a click has changed is seen a moment later.</summary>
    internal static void Ask(Ui ui, Action job)
    {
        job();
        ui.Changed();
        ui.WakeIn(0.1);
    }

    // ---- words and numbers ----

    /// <summary>As large as it fits in one line.</summary>
    private static void Headline(Ui ui, string text, float largest = 44)
    {
        var font = ui.Big(20);
        foreach (var size in (ReadOnlySpan<float>)[44, 38, 32, 26, 22])
        {
            if (size > largest || ui.Big(size) is var fitting && fitting.Measure(text) > ui.Width) continue;
            font = fitting;
            break;
        }
        var line = ui.Take((int)(font.Size * 1.45f));
        ui.List.Text(line, text, font, UiTheme.Strong);
        ui.Describe(ui.Id(text), UiRole.Text, text, line, focusable: false);
    }

    private static string WordsOf(Verdict verdict) => verdict switch
    {
        Verdict.TooEarly => "Too early to say",
        Verdict.NotComparable => "Not a fair comparison",
        Verdict.NoRealDifference => "No real difference",
        Verdict.LeaningBetter => "Leaning better",
        Verdict.LikelyBetter => "Likely better",
        Verdict.ProvenBetter => "Proven better",
        Verdict.LeaningWorse => "Leaning worse",
        Verdict.LikelyWorse => "Likely worse",
        _ => "Proven worse",
    };

    /// <summary>"About 0.12 s a lap faster. In 9 of 10 cases it is between 0.05 slower and 0.31 faster."</summary>
    private static string SizeOf(Evidence found, bool isCorner = false)
    {
        if (float.IsNaN(found.Gain)) return "There is no number yet: drive both in the same session.";
        return $"About {Seconds(found.Gain)}{(isCorner ? "" : " a lap")} {(found.Gain > 0 ? "faster" : "slower")}{(isCorner ? " in this corner" : "")}. In 9 of 10 cases it is between {Side(found.Low)} and {Side(found.High)}.";

        static string Side(float seconds) => $"{MathF.Abs(seconds):0.00} {(seconds < 0 ? "slower" : "faster")}";
    }

    private static string Seconds(float seconds) => $"{MathF.Abs(seconds):0.00} s";

    private static string WhyOf(Evidence found) => found.Doubt switch
    {
        Doubt.TooFewSwitches => "Going back and forth once more tells more than extra laps.",
        Doubt.OtherWeather => "The track was much warmer or colder for one of them.",
        Doubt.OtherTyres => "They were driven on different tyres.",
        Doubt.OtherFuel => "One of them had over ten litres more fuel. Start every run with the same amount.",
        Doubt.Traffic => "Most laps were lost behind other cars.",
        Doubt.StillLearning => $"You were still getting faster yourself, and that hides it. {Missing(found)}",
        Doubt.LapsVaryTooMuch => $"Your laps vary too much today to see small differences. {Missing(found)}",
        Doubt.OlderGame => "Most of these laps are from before the last large update of the game, so they count only half.",
        Doubt.TooFewLaps => Missing(found),
        _ => "",
    };

    private static string Missing(Evidence found) => found.LapsMissing > 0 ? $"About {Format.Count(found.LapsMissing, "more lap")} to be sure." : "It is too small to be worth more laps.";

    // ---- pictures ----

    /// <summary>Half the width of the scale. One for all ranges below each other, so that they can be compared.</summary>
    private static float MostOf(IEnumerable<Evidence> found) => Math.Max(0.3f, found.SelectMany(one => new[] { MathF.Abs(one.Low), MathF.Abs(one.High) }).Where(float.IsFinite).DefaultIfEmpty(0).Max() * 1.05f);

    /// <summary>
    /// Where the truth probably lies, on a line from slower to faster, with the best guess as a dot. Grey as long as it could
    /// be either. The side says better or worse, the colour only repeats it.
    /// </summary>
    private static void DrawRange(Ui ui, Box line, Evidence found, float most)
    {
        var middle = line.Y + (line.Height / 2);
        ui.List.Fill(new Box(line.X, middle - ui.Px(1), line.Width, ui.Px(2)), UiTheme.Border);
        ui.List.Fill(new Box(X(0) - ui.Px(1), middle - ui.Px(9), ui.Px(2), ui.Px(18)), UiTheme.InputBorder);
        if (float.IsNaN(found.Gain)) return;
        var color = found.Verdict switch
        {
            Verdict.LeaningBetter or Verdict.LikelyBetter or Verdict.ProvenBetter => UiTheme.Accent,
            Verdict.LeaningWorse or Verdict.LikelyWorse or Verdict.ProvenWorse => UiTheme.Bad,
            _ => UiTheme.Soft,
        };
        ui.List.Fill(Box.FromEdges(X(found.Low), middle - ui.Px(4), X(found.High), middle + ui.Px(4)), color.WithAlpha(0.45f), ui.Px(4));
        var dot = new Box(X(found.Gain) - ui.Px(6), middle - ui.Px(6), ui.Px(12), ui.Px(12));
        ui.List.Fill(dot.Inset(-ui.Px(2)), UiTheme.Card, ui.Px(8));
        ui.List.Fill(dot, color, ui.Px(6));

        int X(float seconds) => line.X + ui.Px(8) + (int)((line.Width - ui.Px(16)) * (Math.Clamp(seconds / most, -1, 1) + 1) / 2);
    }

    /// <summary>What the two ends of the ranges mean.</summary>
    private static void DrawScale(Ui ui, Box line, float most)
    {
        ui.List.Text(line, $"{most:0.0} s slower", ui.Small, UiTheme.Soft);
        ui.List.Text(line, "the same", ui.Small, UiTheme.Soft, TextAlign.Center);
        ui.List.Text(line, $"{most:0.0} s faster", ui.Small, UiTheme.Soft, TextAlign.Right);
    }

    /// <summary>The evening from top to bottom: what is done, what is on, what comes.</summary>
    /// <param name="at">The run that is on, -1 before the first.</param>
    private static void DrawRuns(Ui ui, IReadOnlyList<Contender> runs, Contender first, int at)
    {
        for (var i = 0; i < runs.Count; i++)
        {
            var line = ui.Take(ui.Px(30));
            if (i == at) ui.List.Fill(line.Inset(-ui.Px(8), 0), UiTheme.Selection, ui.Px(5));
            var mark = line with { Width = ui.Px(20) };
            if (i < at) ui.List.Shape(mark.Inset(ui.Px(2), (line.Height - ui.Px(16)) / 2), Shapes.Check, UiTheme.Accent);
            else ui.List.Text(mark, $"{i + 1}", ui.Small, i == at ? UiTheme.Strong : UiTheme.Soft, TextAlign.Center);
            ui.List.Text(Box.FromEdges(mark.Right + ui.Px(10), line.Y, line.Right, line.Bottom), runs[i].Name, i == at ? ui.BodyBold : ui.Body, i == at ? UiTheme.Strong : i < at || runs[i] == first ? UiTheme.Soft : UiTheme.Text);
        }
    }
}
