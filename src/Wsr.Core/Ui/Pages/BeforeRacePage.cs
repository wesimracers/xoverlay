using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What this page needs from the running session.</summary>
public interface IPreparation
{
    /// <summary>At most a second or two old. Null when nobody has asked for a while: a moment later it is there.</summary>
    Preparation? Now { get; }
}

/// <summary>
/// The minutes before a race: is everything all right, what does the app still have to learn, which plans are there, and the
/// rules the driver makes for himself. Whoever skips it loses nothing.
/// </summary>
public sealed class BeforeRacePage : Page
{
    private static readonly string[] Numbers = ["No", "One", "Two", "Three", "Four", "Five"];
    private bool _waiting;

    public override string Title => "Before the race";
    public override string Family => "Race";
    public override string TabName => "Before";
    public override int Icon => Shapes.Check;
    // public override bool StartsGroup => true;  // 261226-174142 CLA
    // removed  261226-174142 CLA
    public override double RefreshEvery => _waiting ? 0.05 : 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var known = app.Status.Connected ? app.Service<IPreparation>().Now : Preparation.Empty;
        _waiting = known is null;
        var now = known ?? Preparation.Empty;
        if (ui.Filter.Length > 0)
        {
            DrawRules(ui, app, now);
            DrawTellMe(ui, app);
            return;
        }
        ui.PageTitle(Title);
        // Nothing for a moment is better than something wrong.
        if (_waiting) return;
        DrawHeadline(ui, app.Service<IHelpDesk>().CheckUp ?? CheckUp.Fine, now);
        var asks = now.Stage == RaceStage.Practice && now.Needs.Any(need => need.IsOpen);
        if (asks) DrawNeeds(ui, now, asks);
        if (now.Stage is not (RaceStage.NoCar or RaceStage.Over)) DrawPlans(ui, app, now);
        if (now.Trouble.Count > 0) DrawTrouble(ui, app, now);
        DrawRules(ui, app, now);
        DrawTellMe(ui, app);
        if (!asks && now.Needs.Count > 0) DrawNeeds(ui, now, asks);
    }

    // ---- the one thing to know ----

    private static void DrawHeadline(Ui ui, CheckUp checkUp, Preparation now)
    {
        using var card = ui.Card();
        var trouble = checkUp.Findings is [{ Serious: true } first, ..] ? first : null;
        var (icon, color, title, text) = trouble is null ? Headline(now) : (Shapes.Warning, UiTheme.Warn, $"{trouble.Title}.", trouble.Text);
        var side = ui.Px(76);
        var top = ui.Rest;
        ui.Sign(top, icon, color);
        var columns = ui.Split(side - ui.Px(16), Math.Max(1, ui.Width - side));
        using (columns.Next()) ui.Take(ui.Px(60));
        using (columns.Next())
        {
            ui.Paragraph(title, UiTheme.Strong, ui.Title);
            ui.Paragraph(text, UiTheme.Text, ui.Heading);
            if (now.Track.Length > 0)
            {
                ui.Space(6);
                ui.Paragraph($"{now.Track}  \u00B7  {now.Car}", UiTheme.Soft);
            }
            if (trouble is not null) DrawWayOut(ui, trouble, checkUp.Findings.Count(finding => finding.Serious) - 1);
            else if (now.Stage == RaceStage.Over) Link(ui, ui.Take(ui.Px(34)), "Where every second went", AfterRacePage.Name);
        }
        columns.Done();
    }

    private static void DrawWayOut(Ui ui, Finding trouble, int more)
    {
        ui.Space(10);
        var line = ui.Take(ui.Px(36));
        var x = line.X;
        if (trouble.Help.Length > 0)
        {
            var width = ui.ButtonWidth("Show", -1);
            if (ui.ButtonAt(new Box(x, line.Y, width, ui.Px(34)), "Show", ButtonLook.Primary))
            {
                if (trouble.Help.Contains(':')) ui.Host.OpenLink(trouble.Help);
                else ui.GoTo = trouble.Help;
            }
            x += width + ui.Px(16);
        }
        Link(ui, new Box(x, line.Y, line.Right - x, ui.Px(34)), more == 0 ? "Everything that was looked at" : $"{Numbers[Math.Min(more, Numbers.Length - 1)]} more to look at", UpdatesPage.Name);
    }

    private static void Link(Ui ui, Box line, string text, string page)
    {
        ui.LinkAt(line.X, line.Y, line.Height, text, out var clicked);
        if (clicked) ui.GoTo = page;
    }

    private static (int Icon, Rgba Color, string Title, string Text) Headline(Preparation now)
    {
        var open = now.Needs.Where(need => need.IsOpen).ToList();
        var plan = now.Plans is [var best, ..] ? $"Plan {best.Letter}: {Format.Small(StopsIn(best.Plan))}." : "";
        return now.Stage switch
        {
            RaceStage.NoCar => (Shapes.Flag, UiTheme.Accent, "This PC is ready.", "Get into the car, and you see here what the app still has to learn about it on this track."),
            RaceStage.Practice when open.Count > 0 => (Shapes.Flag, UiTheme.Accent, open.Count == 1 ? "One thing is still missing." : $"{Numbers[open.Count]} things are still missing.", WhatToDo(open, now.LapSeconds)),
            RaceStage.Practice => (Shapes.Check, UiTheme.Good, "Ready for the race.", plan.Length > 0 ? plan : "The app knows what this car needs on this track, and how fast you are."),
            RaceStage.BeforeStart => (Shapes.Check, UiTheme.Good, "Ready.", plan.Length > 0 ? plan : open.Count > 0 ? "The app does not know this car on this track well yet. It learns while you drive." : "Have a good race."),
            RaceStage.Racing => (Shapes.Flag, UiTheme.Accent, "The race is on.", plan.Length > 0 ? plan : "Everything here can wait until afterwards."),
            _ => (Shapes.Flag, UiTheme.Accent, "The race is over.", "What the app has learned here today stays for the next time."),
        };

        static string WhatToDo(List<Need> open, float lapSeconds)
        {
            var minutes = $"about {MathF.Ceiling(Readiness.MinutesFor(open, lapSeconds)):F0} minutes.";
            return open.Count == 1 ? $"{HowTo(open[0])} That takes {minutes}" : $"First: {Format.Small(HowTo(open[0]))} In all {minutes}";
        }
    }

    // ---- what is missing ----

    private static void DrawNeeds(Ui ui, Preparation now, bool asks)
    {
        using var card = ui.Card(asks ? "What is still missing" : "What the app knows about this car on this track");
        foreach (var need in now.Needs)
        {
            var help = asks && need.IsOpen ? HowTo(need) : "";
            var row = ui.Take(ui.Px(help.Length > 0 ? 48 : 34));
            var mark = new Box(row.X, row.Y + ((row.Height - ui.Px(22)) / 2), ui.Px(22), ui.Px(22));
            if (!need.IsOpen) ui.List.Shape(mark, Shapes.Check, UiTheme.Good);
            else ui.List.Stroke(mark.Inset(ui.Px(2)), need.Known.Trust == Trust.Unknown ? UiTheme.InputBorder : UiTheme.Accent, ui.Px(2), mark.Width / 2f);
            var state = StateOf(need);
            var right = Math.Max((int)ui.Body.Measure(state) + 2, ui.Px(96));
            var text = Box.FromEdges(mark.Right + ui.Px(14), row.Y, DrawLaps(ui, need, row with { Width = row.Width - right - ui.Px(16) }) - ui.Px(12), row.Bottom);
            ui.List.Text(help.Length > 0 ? text with { Y = row.Y + ui.Px(5), Height = ui.Px(20) } : text, NameOf(need.Kind), ui.BodyBold, need.IsOpen ? UiTheme.Strong : UiTheme.Text);
            if (help.Length > 0) ui.List.Text(text with { Y = row.Y + ui.Px(25), Height = ui.Px(18) }, help, ui.Small, UiTheme.Soft);
            ui.List.Text(new Box(row.Right - right, row.Y, right, row.Height), state, ui.Body, need.IsOpen ? UiTheme.Text : UiTheme.Soft, TextAlign.Right);
            ui.Describe(ui.Id(need.Kind.ToString()), UiRole.Text, $"{NameOf(need.Kind)}: {state}.{(help.Length > 0 ? $" {help}" : "")}", row, focusable: false);
        }
    }

    /// <summary>One dot for every lap it takes at the right end of the box, filled for those that are done. Returns where they begin.</summary>
    private static int DrawLaps(Ui ui, Need need, Box box)
    {
        if (!need.IsOpen || need.Wanted < 2) return box.Right;
        var (size, step) = (ui.Px(8), ui.Px(14));
        var left = box.Right - (need.Wanted * step);
        for (var lap = 0; lap < need.Wanted; lap++)
            ui.List.Fill(new Box(left + (lap * step), box.Y + ((box.Height - size) / 2), size, size), lap < need.Wanted - need.ToDrive ? UiTheme.Accent : UiTheme.Border, size / 2f);
        return left;
    }

    private static string StateOf(Need need)
    {
        var when = need.Known.Learned is not { } at ? "" : at.LocalDateTime.Date == DateTime.Now.Date ? ", today" : $", {at.LocalDateTime.ToString(at.LocalDateTime.Year == DateTime.Now.Year ? "d MMMM" : "d MMM yyyy")}";
        return need.Known.Trust switch
        {
            Trust.Measured => $"measured{(need.Known.Laps > 0 ? $" on {Format.Count(need.Known.Laps, "lap")}" : "")}{when}",
            Trust.Unknown => "missing",
            _ => when.Length == 0 && need.Known.Laps > 0 ? $"{need.Known.Laps} of {need.Wanted} laps" : $"estimated{when}",
        };
    }

    private static string NameOf(NeedKind kind) => kind switch
    {
        NeedKind.PitLane => "The pit lane", NeedKind.Fuel => "Fuel per lap", NeedKind.Pace => "Your pace", NeedKind.Map => "The corners", _ => "Slides and understeer",
    };

    private static string HowTo(Need need)
    {
        var (more, one) = (need.ToDrive < need.Wanted ? " more" : "", need.ToDrive == 1);
        var laps = $"{Numbers[need.ToDrive].ToLowerInvariant()}{more}";
        return need.Kind switch
        {
            NeedKind.PitLane => "Drive through the pit lane once.",
            NeedKind.Fuel => $"Drive {laps} {(one ? "lap, it need" : "laps, they need")} not be fast.",
            NeedKind.Pace => $"Drive {laps} clean {(one ? "lap" : "laps")} at race pace.",
            NeedKind.Map => $"Drive {laps} clean {(one ? "lap" : "laps")}.",
            _ => "Stop at your box once and leave it again.",
        };
    }

    // ---- where it went wrong before ----

    private static void DrawTrouble(Ui ui, IAppModel app, Preparation now)
    {
        var reminds = app.Settings.Engineer is { On: true, TalkLevel: not TalkLevel.Quiet };
        using var card = ui.Card("Where it keeps going wrong", $"From your earlier drives here.{(reminds ? " The engineer reminds you before you get there." : "")}");
        foreach (var (where, spot) in now.Trouble)
        {
            var times = $"{spot.Count} times in {spot.Sessions} sessions{(spot.Points > 0 ? $", {Format.Count(spot.Points, "incident point")}" : "")}";
            var together = InWords(spot.Condition) is { Length: > 0 } condition ? $"{(spot.Strong ? "Much more often" : "Perhaps more often")} {condition}." : "";
            var title = Format.Capital(where);
            var row = ui.Take(ui.Px(together.Length > 0 ? 48 : 34));
            var text = row with { Y = row.Y + ui.Px(together.Length > 0 ? 5 : 0), Height = ui.Px(together.Length > 0 ? 20 : 34) };
            var right = (int)ui.Body.Measure(times) + 2;
            ui.List.Text(text with { Width = row.Width - right - ui.Px(16) }, title, ui.BodyBold, UiTheme.Strong);
            if (together.Length > 0) ui.List.Text(row with { Y = row.Y + ui.Px(25), Height = ui.Px(18) }, together, ui.Small, UiTheme.Soft);
            ui.List.Text(new Box(row.Right - right, text.Y, right, text.Height), times, ui.Body, UiTheme.Text, TextAlign.Right);
            ui.Describe(ui.Id($"trouble {where}"), UiRole.Text, $"{title}: {times}. {together}", row, focusable: false);
        }
        // TargetPage.DrawWayToName(ui, app, now.Track, now.Trouble[0].Spot.Fraction);  // 261226-174142 CLA
        LapCards.DrawWayToName(ui, app, now.Track, now.Trouble[0].Spot.Fraction);  // 261226-174142 CLA
    }

    /// <summary>What these moments have in common.</summary>
    private static string InWords(Condition condition) => condition switch
    {
        Condition.Wet => "in the wet", Condition.Damp => "on a damp track", Condition.ColdTrack => "on a cold track", Condition.HotTrack => "on a hot track", Condition.HeadWind => "with a headwind",
        Condition.TailWind => "with a tailwind", Condition.SideWind => "with a wind from the side", Condition.WornTyres => "on worn tyres", Condition.ColdTyres => "on cold tyres", Condition.HeavyFuel => "with a full tank",
        Condition.CloseTraffic => "with another car close", Condition.LateInStint => "late in a stint", Condition.Kerb => "over a kerb", Condition.FloorContact => "when the floor touches the road", _ => "",
    };

    // ---- plans ----

    private static void DrawPlans(Ui ui, IAppModel app, Preparation now)
    {
        using var card = ui.Card("Your plans");
        if (now.Plans.Count == 0)
        {
            ui.Paragraph(now.Stage == RaceStage.Racing ? "None: no stop is needed, or too little is known yet."
                : now.Sim is Sim.LeMansUltimate or Sim.RFactor2 ? $"They appear here when the race begins. Before that {now.Sim.Name()} does not say how long it is."
                : "They appear here as soon as it is known what a lap needs and how long the race is.");
            return;
        }
        var units = new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius);
        foreach (var (letter, plan) in now.Plans)
        {
            var (left, right) = (ui.Px(52), ui.Px(112));
            var (stops, details, cost) = (StopsIn(plan), DetailsOf(plan, now, units), plan.Cost < 0.5f ? "the quickest" : $"{plan.Cost:F0} s slower");
            var width = ui.Width - left - right;
            var lines = details.Length == 0 ? 0 : ui.CountLines(details, ui.Small, width);
            var row = ui.Take(Math.Max(ui.Px(50), ui.Px(30) + (lines * ui.Px(18)) + ui.Px(6)));
            var tile = new Box(row.X, row.Y + ui.Px(5), ui.Px(38), ui.Px(38));
            ui.List.Fill(tile, UiTheme.Pressed, ui.Px(6));
            ui.List.Text(tile, letter.ToString(), ui.Heading, UiTheme.Strong, TextAlign.Center);
            using (ui.Column(new Box(row.X + left, row.Y + (lines == 0 ? ui.Px(14) : ui.Px(5)), width, row.Height)))
            {
                ui.Paragraph(stops, UiTheme.Strong, ui.BodyBold);
                if (lines > 0) ui.Paragraph(details, UiTheme.Soft, ui.Small);
            }
            ui.List.Text(new Box(row.Right - right, tile.Y, right, tile.Height), cost, ui.Body, UiTheme.Text, TextAlign.Right);
            ui.Describe(ui.Id($"plan {letter}"), UiRole.Text, $"Plan {letter}: {stops}, {cost}. {details}", row, focusable: false);
        }
        if (now.Plans.Count < 2) return;
        ui.Space(4);
        ui.Paragraph("The letters stay for the whole race, only the laps move. So the engineer only has to say \"Plan B\".", UiTheme.Soft, ui.Small);
    }

    /// <summary>"No stop", "One stop, on lap 24", "Two stops, on laps 16 and 32".</summary>
    private static string StopsIn(StopOption plan) => plan.Stops.Count == 0 ? "No stop"
        : $"{(plan.Stops.Count < Numbers.Length ? Numbers[plan.Stops.Count] : $"{plan.Stops.Count}")} {(plan.Stops.Count == 1 ? "stop, on lap" : "stops, on laps")} {Format.List([.. plan.Stops.Select(stop => $"{stop.Lap}")])}";

    /// <summary>What happens at the stops, and what would have to happen for this plan.</summary>
    private static string DetailsOf(StopOption plan, Preparation now, Units units)
    {
        var stops = plan.Stops.Select(stop =>
        {
            var (litres, percent) = stop.InMenuOf(now.Sim);
            return Format.List([.. new[]
            {
                percent > 0 ? $"energy to {percent:F0} %" : "", percent > 0 && now.FuelRatio > 0 ? $"fuel ratio {now.FuelRatio:F2}" : "",
                litres > 0 ? $"{(now.Sim.FillsUpTo() ? "fuel to " : "")}{units.Refill(litres).ToString(units.Metric ? "0" : "0.0")} {units.VolumeUnit}" : "",
                TyreMark.KindOf(stop.Tyres) switch { TyreKind.Wet => "wet tyres", TyreKind.Dry => "new tyres", _ => "" },
            }.Where(part => part.Length > 0)]);
        });
        var hinge = plan.Hinge switch
        {
            { Kind: HingeKind.CautionWithinLaps, Value: var laps } => $"better with a full-course yellow within {laps:F0} laps",
            { Kind: HingeKind.RainWithinMinutes, Value: var minutes } => $"better when it rains within {minutes:F0} min",
            { Kind: HingeKind.DryWithinMinutes, Value: var minutes } => $"better when it dries within {minutes:F0} min",
            { Kind: HingeKind.SaveLitresPerLap, Value: var litres } => $"asks for {units.Volume(litres):F2} {units.VolumeUnit} less a lap",
            { Kind: HingeKind.SlowerThanSecondsPerLap, Value: var seconds } => $"as long as you lose less than {seconds:F1} s a lap",
            _ => "",
        };
        return string.Join("  \u00B7  ", stops.Append(hinge).Where(part => part.Length > 0));
    }

    // ---- own rules ----

    /// <summary>One of every kind, so at most four hold at a time. A corner and a lap mean something on one track only: on another one the switch is off.</summary>
    private static void DrawRules(Ui ui, IAppModel app, Preparation now)
    {
        var rules = app.Settings.Race.OwnRules;
        using var card = ui.Card("Your own rules", app.Settings.Engineer.On ? "Made now, with a cool head. When you are about to break one you hear it, at most twice in a race."
            : "Made now, with a cool head. The engineer would remind you of them, but he is switched off.");
        foreach (var kind in Enum.GetValues<OwnRuleKind>())
        {
            var here = kind is OwnRuleKind.LeaveRoomAtTurn or OwnRuleKind.StopNoLaterThanLap;
            if ((here && now.TrackKey.Length == 0) || (kind == OwnRuleKind.CarefulFromPoints && now.PointsLimit < 0)) continue;
            var rule = rules.Find(rule => rule.Kind == kind && rule.HoldsAt(now.TrackKey));
            var (title, start, most) = AboutRule(kind, now);
            float? value = rule?.Value;
            if (!DrawWish(ui, title, ref value, start, 1, Math.Max(most, value ?? 0), 1, "")) continue;
            if (value is not { } number) rules.Remove(rule!);
            else if (rule is null) rules.Add(new OwnRule { Kind = kind, Value = start, Track = here ? now.TrackKey : "" });
            else rule.Value = (int)number;
            app.Save(ui.SameStep);
        }
        if (now.TrackKey.Length == 0) ui.Paragraph("Rules for a turn or for your stop belong to a track. They can be made when you sit in the car.", UiTheme.Soft, ui.Small);
    }

    private static (string Title, int Start, int Most) AboutRule(OwnRuleKind kind, Preparation now) => kind switch
    {
        OwnRuleKind.CalmUntilLap => ("Calm until lap", now.Laps > 0 ? Math.Clamp((now.Laps + 5) / 8, 2, 10) : 10, 40),
        OwnRuleKind.CarefulFromPoints => ("Careful from incident point", now.PointsLimit > 1 ? now.PointsLimit * 2 / 3 : 8, now.PointsLimit > 1 ? now.PointsLimit : 40),
        OwnRuleKind.LeaveRoomAtTurn => ("Leave room at turn", 1, now.Turns > 0 ? now.Turns : 25),
        _ => ("Stop no later than lap", now.Plans is [var plan, ..] && plan.Plan.Stops is [var stop, ..] ? stop.Lap + 2 : now.Laps > 0 ? Math.Max(1, now.Laps * 2 / 3) : 25, 120),
    };

    // ---- what he wants to hear ----

    private static void DrawTellMe(Ui ui, IAppModel app)
    {
        var wishes = app.Settings.Race.TellMe;
        using var card = ui.Card("Tell me in every race", app.Settings.Engineer.On ? "Your PC watches for it, also without an AI. Press \"No, leave it\" after one of them, and it stops for this race."
            : "The engineer would tell you this, but he is switched off.");
        foreach (var kind in Enum.GetValues<TellMeKind>())
        {
            var wish = wishes.Find(wish => wish.Kind == kind);
            var (title, unit, start, most) = kind switch
            {
                TellMeKind.AheadWithin => ("When the car ahead is within", "s", 2, 10), TellMeKind.BehindWithin => ("When the car behind is within", "s", 2, 10),
                TellMeKind.AheadEvery => ("The gap ahead every", "laps", 5, 30), TellMeKind.BehindEvery => ("The gap behind every", "laps", 5, 30), _ => ("When the fuel is down to", "laps", 4, 20),
            };
            float? value = wish?.Value;
            if (!DrawWish(ui, title, ref value, start, unit == "s" ? 0.5f : 1, most, unit == "s" ? 0.5f : 1, unit)) continue;
            if (value is not { } number) wishes.Remove(wish!);
            else if (wish is null) wishes.Add(new TellMe { Kind = kind, Value = number });
            else wish.Value = number;
            app.Save(ui.SameStep);
        }
    }

    /// <summary>A line with a switch, and with a number as long as it is on. Switched off, the whole wish is its title. True when something has changed.</summary>
    /// <param name="value">Null = switched off.</param>
    private static bool DrawWish(Ui ui, string title, ref float? value, float start, float least, float most, float step, string unit)
    {
        if (!ui.Matches(title)) return false;
        var (changed, on, top) = (false, value is not null, ui.Rest);
        var columns = ui.Split(Math.Max(1, ui.Width - ui.Px(16 + 48)), ui.Px(48));
        using (columns.Next())
        {
            if (value is not { } number) ui.Row($"{title} {start:0.#} {unit}".TrimEnd(), "", 0, out _);
            else if (ui.Slider(title, ref number, least, most, step, unit)) (value, changed) = (number, true);
        }
        using (columns.Next())
        using (ui.Scope("on"))
            if (ui.ToggleAt(ui.Take(ui.Px(44)) with { X = top.Right - ui.Px(42) }, title, ref on)) (value, changed) = (on ? start : null, true);
        columns.Done();
        return changed;
    }
}
