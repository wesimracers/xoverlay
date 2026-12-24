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
    /// <summary>At most a second old. Null until somebody has looked for the first time.</summary>
    Preparation? Now { get; }
}

/// <summary>
/// The minutes before a race: is everything all right, what does the app still have to learn, which plans are there, and the
/// rules the driver makes for himself. Whoever skips it loses nothing.
/// </summary>
public sealed class BeforeRacePage : Page
{
    private const int MostRules = 4;

    public override string Title => "Before the race";
    public override int Icon => Shapes.Check;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var now = app.Status.Connected ? app.Service<IPreparation>().Now ?? Preparation.Empty : Preparation.Empty;
        if (ui.Filter.Length == 0)
        {
            ui.PageTitle(Title);
            DrawHeadline(ui, app.Service<IHelpDesk>().CheckUp, now);
            if (now.Needs.Count > 0) DrawNeeds(ui, now);
            if (now.Stage != RaceStage.NoCar) DrawPlans(ui, app, now);
        }
        DrawRules(ui, app, now);
    }

    // ---- the one thing to know ----

    private void DrawHeadline(Ui ui, CheckUp checkUp, Preparation now)
    {
        using var card = ui.Card();
        var (icon, color, title, text) = Headline(checkUp, now);
        var side = ui.Px(76);
        var top = ui.Rest;
        var circle = new Box(top.X, top.Y + ui.Px(2), ui.Px(56), ui.Px(56));
        ui.List.Fill(circle, color.WithAlpha(0.14f), circle.Width / 2f);
        ui.List.Shape(circle.Inset(ui.Px(14)), icon, color);
        var columns = ui.Split(side, Math.Max(1, ui.Width - ui.Px(16) - side));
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
        }
        columns.Done();
        if (checkUp.Findings is not [{ Serious: true } first, ..]) return;
        ui.Space(8);
        var line = ui.Take(ui.Px(36));
        var x = line.X + side;
        if (first.Help.Length > 0 && ui.ButtonAt(new Box(x, line.Y, ui.ButtonWidth("Put it right", -1), ui.Px(34)), "Put it right", ButtonLook.Primary))
        {
            if (first.Help.Contains(':')) ui.Host.OpenLink(first.Help);
            else ui.GoTo = first.Help;
        }
        if (first.Help.Length > 0) x += ui.ButtonWidth("Put it right", -1) + ui.Px(16);
        ui.LinkAt(x, line.Y, line.Height, "Everything that was looked at", out var all);
        if (all) ui.GoTo = UpdatesPage.Name;
    }

    private static (int Icon, Rgba Color, string Title, string Text) Headline(CheckUp checkUp, Preparation now)
    {
        if (checkUp.Findings is [{ Serious: true } first, ..])
        {
            var more = checkUp.Findings.Count(finding => finding.Serious) - 1;
            return (Shapes.Warning, UiTheme.Warn, $"{first.Title}.", $"{first.Text}{(more > 0 ? $" And {more} more." : "")}");
        }
        var open = now.Needs.Where(need => need.IsOpen).ToList();
        return now.Stage switch
        {
            RaceStage.NoCar => (Shapes.Flag, UiTheme.Accent, "This PC is ready.", "Get into the car, and it stands here what I still have to learn about it on this track."),
            RaceStage.Practice when open.Count > 0 => (Shapes.Flag, UiTheme.Accent, open.Count == 1 ? "One thing would help me." : $"{Numbers[Math.Min(open.Count, Numbers.Length - 1)]} things would help me.",
                $"{(open.Count == 1 ? "" : "First: ")}{(open.Count == 1 ? HowTo(open[0].Kind) : char.ToLowerInvariant(HowTo(open[0].Kind)[0]) + HowTo(open[0].Kind)[1..])} {(open.Count == 1 ? "That takes" : "All of it takes")} about {MathF.Ceiling(Readiness.MinutesFor(open, now.LapSeconds)):F0} minutes."),
            RaceStage.Practice => (Shapes.Check, UiTheme.Good, "Ready for the race.", "I know this car on this track: what a lap needs, what a stop costs and how fast you are."),
            RaceStage.BeforeStart => (Shapes.Check, UiTheme.Good, "Ready.", now.Plans is [var plan, ..] ? $"Plan {plan.Letter}: {char.ToLowerInvariant(StopsIn(plan.Plan)[0])}{StopsIn(plan.Plan)[1..]}." : "Have a good race."),
            RaceStage.Racing => (Shapes.Flag, UiTheme.Accent, "The race is on.", "Everything here can wait until afterwards."),
            _ => (Shapes.Flag, UiTheme.Accent, "The race is over.", "Where the time went stands under After the race."),
        };
    }

    private static readonly string[] Numbers = ["No", "One", "Two", "Three", "Four", "Five"];

    // ---- what is missing ----

    private static void DrawNeeds(Ui ui, Preparation now)
    {
        using var card = ui.Card(now.Stage == RaceStage.Practice ? "What I still need from you" : "What I know about this car on this track");
        foreach (var need in now.Needs)
        {
            var row = ui.Take(ui.Px(46));
            var (known, estimated) = (!need.IsOpen, need.Known.Trust == Trust.Estimated);
            var mark = new Box(row.X, row.Y + ui.Px(12), ui.Px(22), ui.Px(22));
            if (known) ui.List.Shape(mark, Shapes.Check, UiTheme.Good);
            else ui.List.Stroke(mark.Inset(ui.Px(2)), estimated ? UiTheme.Accent : UiTheme.InputBorder, ui.Px(2), mark.Width / 2f);
            var state = StateOf(need);
            var right = Math.Max((int)ui.Body.Measure(state) + 2, ui.Px(96));
            var dots = Dots(ui, need, row.Right - right - ui.Px(16), row);
            var text = Box.FromEdges(mark.Right + ui.Px(14), row.Y, dots - ui.Px(12), row.Bottom);
            var asks = need.IsOpen && now.Stage == RaceStage.Practice;
            ui.List.Text(text with { Y = row.Y + (asks ? ui.Px(4) : 0), Height = asks ? ui.Px(20) : row.Height }, NameOf(need.Kind), ui.BodyBold, known ? UiTheme.Text : UiTheme.Strong);
            if (asks) ui.List.Text(text with { Y = row.Y + ui.Px(24), Height = ui.Px(18) }, HowTo(need.Kind), ui.Small, UiTheme.Soft);
            ui.List.Text(new Box(row.Right - right, row.Y, right, row.Height), state, ui.Body, known ? UiTheme.Soft : UiTheme.Text, TextAlign.Right);
            ui.Describe(ui.Id(need.Kind.ToString()), UiRole.Text, $"{NameOf(need.Kind)}: {state}.{(asks ? $" {HowTo(need.Kind)}" : "")}", row, focusable: false);
        }
    }

    /// <summary>One dot for every lap it takes, filled for those that are done. Returns where they begin.</summary>
    private static int Dots(Ui ui, Need need, int right, Box row)
    {
        if (!need.IsOpen || need.Wanted < 2) return right;
        var (size, step) = (ui.Px(8), ui.Px(14));
        var left = right - (need.Wanted * step);
        for (var lap = 0; lap < need.Wanted; lap++)
            ui.List.Fill(new Box(left + (lap * step), row.Y + ((row.Height - size) / 2), size, size), lap < need.Wanted - need.ToDrive ? UiTheme.Accent : UiTheme.Border, size / 2f);
        return left;
    }

    private static string StateOf(Need need)
    {
        var when = need.Known.Learned is { } at ? at.LocalDateTime.ToString(at.LocalDateTime.Year == DateTime.Now.Year ? "d MMMM" : "d MMM yyyy") : "";
        return (need.Known.Trust, when) switch
        {
            (Trust.Measured, "") => "measured",
            (Trust.Measured, _) => $"measured, {when}",
            (Trust.Unknown, _) => "missing",
            (_, "") when need.Known.Laps > 0 => $"{need.Known.Laps} of {need.Wanted} laps",
            (_, "") => "estimated",
            _ => $"estimated, {when}",
        };
    }

    private static string NameOf(NeedKind kind) => kind switch
    {
        NeedKind.PitLane => "Pit lane", NeedKind.Fuel => "Fuel for a lap", NeedKind.Pace => "Your pace", NeedKind.FullTank => "Tyres and a full tank", NeedKind.Map => "The corners", _ => "Steering straight ahead",
    };

    private static string HowTo(NeedKind kind) => kind switch
    {
        NeedKind.PitLane => "Drive through the pit lane once.",
        NeedKind.Fuel => "Drive five laps, they need not be fast.",
        NeedKind.Pace => "Drive five clean laps like in the race.",
        NeedKind.FullTank => "Fill the tank, keep your tyres and drive three laps.",
        NeedKind.Map => "Drive two clean laps.",
        _ => "Roll slowly through the pit lane once.",
    };

    // ---- plans ----

    private static void DrawPlans(Ui ui, IAppModel app, Preparation now)
    {
        using var card = ui.Card("Your plans");
        if (now.Plans.Count == 0)
        {
            ui.Paragraph(now.Stage == RaceStage.Racing ? "There is no plan: either no stop is needed, or I know too little." : "They stand here as soon as I know what a lap needs and how long the race is.");
            return;
        }
        var units = new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius);
        foreach (var (letter, plan) in now.Plans)
        {
            var row = ui.Take(ui.Px(52));
            var tile = new Box(row.X, row.Y + ui.Px(6), ui.Px(38), ui.Px(38));
            ui.List.Fill(tile, UiTheme.Pressed, ui.Px(6));
            ui.List.Text(tile, letter.ToString(), ui.Heading, UiTheme.Strong, TextAlign.Center);
            var right = ui.Px(120);
            var text = Box.FromEdges(tile.Right + ui.Px(14), row.Y, row.Right - right, row.Bottom);
            ui.List.Text(text with { Y = row.Y + ui.Px(6), Height = ui.Px(20) }, StopsIn(plan), ui.BodyBold, UiTheme.Strong);
            ui.List.Text(text with { Y = row.Y + ui.Px(27), Height = ui.Px(18) }, DetailsOf(plan, units), ui.Small, UiTheme.Soft);
            var cost = plan.Cost < 0.5f ? "the quickest" : $"{plan.Cost:F0} s slower";
            ui.List.Text(new Box(row.Right - right, row.Y, right, row.Height), cost, ui.Body, UiTheme.Text, TextAlign.Right);
            ui.Describe(ui.Id($"plan {letter}"), UiRole.Text, $"Plan {letter}: {StopsIn(plan)}. {DetailsOf(plan, units)}, {cost}", row, focusable: false);
        }
        ui.Space(4);
        ui.Paragraph("A letter keeps its idea for the whole race while the laps move. \"Plan B\" is all it takes.", UiTheme.Soft, ui.Small);
    }

    /// <summary>"No stop", "One stop, on lap 24", "Two stops, on laps 16 and 32".</summary>
    private static string StopsIn(StopOption plan) => plan.Stops.Count == 0 ? "No stop"
        : $"{(plan.Stops.Count < Numbers.Length ? Numbers[plan.Stops.Count] : $"{plan.Stops.Count}")} {(plan.Stops.Count == 1 ? "stop, on lap" : "stops, on laps")} {Format.List([.. plan.Stops.Select(stop => $"{stop.Lap}")])}";

    /// <summary>What happens at the stops, and what would have to happen for this plan.</summary>
    private static string DetailsOf(StopOption plan, Units units)
    {
        var stops = plan.Stops.Select(stop => string.Join(" and ", new[]
        {
            stop.Fuel > 0 ? $"{units.Volume(stop.Fuel):F0} {units.VolumeUnit}" : "", stop.Energy > 0 ? $"{stop.Energy:F0} % energy" : "",
            TyreMark.KindOf(stop.Tyres) switch { TyreKind.Wet => "wet tyres", TyreKind.Dry => "new tyres", _ => "" },
        }.Where(part => part.Length > 0)));
        var hinge = plan.Hinge switch
        {
            { Kind: HingeKind.CautionWithinLaps, Value: var laps } => $"better with a full-course yellow within {laps:F0} laps",
            { Kind: HingeKind.RainWithinMinutes, Value: var minutes } => $"better when it rains within {minutes:F0} minutes",
            { Kind: HingeKind.DryWithinMinutes, Value: var minutes } => $"better when it dries within {minutes:F0} minutes",
            { Kind: HingeKind.SaveLitresPerLap, Value: var litres } => $"asks for {units.Volume(litres):F1} {units.VolumeUnit} less a lap",
            { Kind: HingeKind.SlowerThanSecondsPerLap, Value: var seconds } => $"as long as you lose less than {seconds:F1} s a lap",
            _ => "",
        };
        return string.Join("  \u00B7  ", stops.Append(hinge).Where(part => part.Length > 0));
    }

    // ---- own rules ----

    private static void DrawRules(Ui ui, IAppModel app, Preparation now)
    {
        var rules = app.Settings.Race.OwnRules;
        using var card = ui.Card("Your own rules", "Made now, with a cool head. When you are about to break one you hear it, at most twice in a race.");
        var changed = false;
        for (var i = 0; i < rules.Count; i++)
        {
            using var number = ui.Scope($"rule {i}");
            var rule = rules[i];
            var (least, most) = RangeOf(rule.Kind, now);
            var top = ui.Rest;
            var columns = ui.Split(Math.Max(1, ui.Width - ui.Px(56)), ui.Px(40));
            using (columns.Next()) changed |= ui.Slider(TitleOf(rule.Kind), ref rule.Value, Math.Min(least, rule.Value), Math.Max(most, rule.Value), help: PlaceOf(app, rule, now));
            using (columns.Next())
            {
                if (ui.Filter.Length == 0 && ui.IconAt(new Box(top.Right - ui.Px(36), top.Y + ui.Px(6), ui.Px(32), ui.Px(32)), $"Remove {TitleOf(rule.Kind)}", Shapes.Trash))
                {
                    rules.RemoveAt(i);
                    app.Save();
                    ui.Toast("The rule is gone", "Undo", app.Undo);
                    return;
                }
            }
            columns.Done();
        }
        if (changed) app.Save(ui.SameStep);
        if (rules.Count >= MostRules || ui.Filter.Length > 0) return;
        ui.Space(rules.Count > 0 ? 8 : 2);
        foreach (var kind in Enum.GetValues<OwnRuleKind>())
        {
            // Two corners can need room; of everything else one is enough.
            if (kind != OwnRuleKind.LeaveRoomAtTurn && rules.Exists(rule => rule.Kind == kind)) continue;
            if (!ui.Button(TitleOf(kind), icon: Shapes.Plus)) continue;
            var ownTrack = kind is OwnRuleKind.LeaveRoomAtTurn or OwnRuleKind.StopNoLaterThanLap;
            rules.Add(new OwnRule { Kind = kind, Value = StartOf(kind, now), Track = ownTrack ? now.TrackKey : "" });
            app.Save();
            ui.Changed();
        }
    }

    private static string TitleOf(OwnRuleKind kind) => kind switch
    {
        OwnRuleKind.CalmUntilLap => "Calm until lap", OwnRuleKind.CarefulFromPoints => "Careful from this many incident points", OwnRuleKind.LeaveRoomAtTurn => "Leave room at turn", _ => "Stop no later than lap",
    };

    private static (int Least, int Most) RangeOf(OwnRuleKind kind, Preparation now) => kind switch
    {
        OwnRuleKind.CalmUntilLap => (2, 40), OwnRuleKind.CarefulFromPoints => (1, now.PointsLimit > 1 ? now.PointsLimit : 40), OwnRuleKind.LeaveRoomAtTurn => (1, now.Turns > 0 ? now.Turns : 25), _ => (2, 120),
    };

    private static int StartOf(OwnRuleKind kind, Preparation now) => kind switch
    {
        OwnRuleKind.CalmUntilLap => 10, OwnRuleKind.CarefulFromPoints => now.PointsLimit > 8 ? now.PointsLimit - 8 : 8, OwnRuleKind.LeaveRoomAtTurn => 1, _ => 25,
    };

    /// <summary>A rule for a corner or a lap holds only on the track it was made for, and says so when that is another one.</summary>
    private static string PlaceOf(IAppModel app, OwnRule rule, Preparation now)
    {
        if (rule.Track.Length == 0 || rule.Track == now.TrackKey) return "";
        var track = app.Service<IPastRaces>().Sessions.FirstOrDefault(session => session.TrackKey == rule.Track)?.Track;
        return track is null ? "Only on the track where you made it." : $"Only at {track}.";
    }
}
