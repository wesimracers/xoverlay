using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Ui.Pages;

/// <summary>Where the time is: the sum, the corners by what they are worth, and one of them as a graph of both laps.</summary>
public sealed partial class TargetPage
{
    /// <summary>One colour for each of the two in every graph. Checked for colour-blind eyes on the surface of a card. Purple is the fastest, as on every timing screen.</summary>
    private static readonly Rgba You = Rgba.Rgb(0x1FA892), Target = Rgba.Rgb(0x9085E9);

    private void DrawCorners(Ui ui, IAppModel app, ITargetLaps laps, TargetView view)
    {
        if (ui.Filter.Length > 0 || laps.Now is null || view.Lap is not { } lap) return;
        var (units, wish) = (new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius), ui.Kept<Wish>());
        if (view.Rows.FirstOrDefault(row => LapPlace.Ahead(row.From, wish.Place) < LapPlace.Ahead(row.From, row.Until)) is { } wished) _open = _asked = wished.From;
        var isWished = !float.IsNaN(wish.Place);
        wish.Place = float.NaN;
        using var card = ui.Card(view.IsCompared ? "Where the time is" : IsOwn(lap) ? "Your best lap, corner by corner" : "What the target does");
        if (!view.IsCompared)
        {
            ui.Paragraph("Drive three clean laps, then you see here how much time is in every corner, and why.", UiTheme.Soft);
            ui.Space(6);
            using var alone = ui.OneStop("corners");
            foreach (var row in view.Rows) Draw(row, 0);
            return;
        }
        var isBehind = DrawSum(ui, view, IsOwn(lap));
        ui.Space();
        var rows = view.Rows.OrderByDescending(row => row.Compared!.Worth).ToList();
        var most = Math.Max(0.1f, rows[0].Compared!.Worth);
        var worth = rows.Where((row, i) => (i < 5 && row.Compared!.Worth >= Little) || row.From == _asked).ToList();
        if (worth.Count == 0 && isBehind) ui.Paragraph("No single corner stands out. What is missing is missing everywhere alike.");
        using (ui.OneStop("corners"))
            foreach (var row in worth) Draw(row, most);
        if (rows.Count == worth.Count || !ui.More(worth.Count == 0 ? "All corners" : "The other corners")) return;
        using (ui.OneStop("other corners"))
            foreach (var row in view.Rows.Except(worth)) Draw(row, most);

        void Draw(TargetRow row, float most)
        {
            // The two halves of one turn are called the same.
            using var own = ui.Scope($"{row.From}");
            if (!DrawRow(ui, view, row, lap, units, most)) return;
            if (view.HasCorners) DrawName(ui, app.Service<TargetWatch>(), row, isWished);
            DrawGraph(ui, row, lap, units);
        }
    }

    /// <summary>For the other pages that name places: the way to the box where he can call a corner as he likes. Nothing when this page shows another track.</summary>
    internal static void DrawWayToName(Ui ui, IAppModel app, string track, float place)
    {
        var view = app.Service<TargetWatch>().Now;
        if (view.Track != track || view.Rows.Count == 0 || !view.HasCorners || !ui.Link("Call a corner by your own name")) return;
        (ui.Kept<Wish>().Place, ui.GoTo) = (place, Name);
    }

    // ---- the sum ----

    /// <summary>All of it, taken apart so that the parts add up to it: nobody shall look for a mistake that is only a full tank. False when there is nothing to find.</summary>
    private static bool DrawSum(Ui ui, TargetView view, bool isOwn)
    {
        var corners = view.Rows.Select(row => row.Compared!).ToList();
        var worst = view.Worst.Count > 0 ? view.Worst : [];
        var (all, here) = (Hundredths(corners.Sum(corner => corner.Lost)), Hundredths(worst.Sum(corner => corner.Worth)));
        var everywhere = Hundredths(corners.Sum(corner => corner.Lost - corner.Worth));
        ui.Paragraph(all > 0 ? $"{(isOwn ? "Your best lap" : "The target")} is {all:0.00} s faster than your usual lap." : all < 0 ? $"You are {-all:0.00} s faster than the target. It has nothing to teach you any more: choose a faster one." : "You are as fast as the target.", UiTheme.Strong, ui.Heading);
        if (all <= 0) return false;
        ui.Space(6);
        var parts = new List<(float Seconds, string Text)>();
        if (worst.Count > 0) parts.Add((here, worst.Count == 1 ? $"in one corner: {NameOf(view, worst[0])}" : $"in {worst.Count} corners: {Util.Format.List([.. worst.Select(corner => NameOf(view, corner))])}"));
        parts.Add((Hundredths(all - here - everywhere), worst.Count > 0 ? "in all the others together" : "in single corners"));
        parts.Add((everywhere, "everywhere alike: fuel, tyres, the car or the setup"));
        var columns = ui.Split([.. parts.Select(_ => 1f)]);
        foreach (var (seconds, text) in parts)
            using (columns.Next())
            {
                var place = ui.Take(ui.Px(34));
                ui.List.Text(place, Signed(seconds), ui.Big(24), UiTheme.Strong);
                ui.Describe(ui.Id(text), UiRole.Text, Signed(seconds), place, focusable: false);
                ui.Paragraph(text, UiTheme.Soft, ui.Small);
            }
        columns.Done();
        return true;
    }

    private static float Hundredths(float seconds) => MathF.Round(seconds, 2, MidpointRounding.AwayFromZero);

    private static string Signed(float seconds) => seconds < 0 ? $"\u2212{-seconds:0.00} s" : $"{seconds:0.00} s";

    private static string NameOf(TargetView view, TargetCorner corner) => view.Rows.FirstOrDefault(row => row.Compared == corner)?.Words ?? "";

    // ---- one corner ----

    /// <param name="most">What the most expensive corner costs: the full length of a bar.</param>
    /// <returns>True = it is open.</returns>
    private bool DrawRow(Ui ui, TargetView view, TargetRow row, TargetLap lap, Units units, float most)
    {
        if (view.Rows.All(one => one.From != _open)) _open = row.From;
        var isOpen = _open == row.From;
        var line = ui.Take(ui.Px(50));
        if (ui.SurfaceAt(line.Inset(-ui.Px(8), ui.Px(1)), row.Name, isOpen)) (_open, isOpen) = (row.From, true);
        ui.List.Text(new Box(line.X, line.Y + ui.Px(5), line.Width / 2, ui.Px(20)), row.Name, ui.BodyBold, UiTheme.Strong);
        var (sentence, worth) = (Sentence(row, lap, units), "");
        ui.List.Text(new Box(line.X, line.Y + ui.Px(25), line.Width - ui.Px(80), ui.Px(18)), sentence, ui.Small, UiTheme.Text);
        if (row.Compared is { } corner)
        {
            var number = new Box(line.Right - ui.Px(72), line.Y, ui.Px(72), line.Height);
            worth = Signed(Hundredths(corner.Worth < 0.005f && corner.Lost < -0.005f ? corner.Lost : corner.Worth));
            ui.List.Text(number, worth, ui.BodyBold, UiTheme.Strong, TextAlign.Right);
            // Thin, from one line on the left for all of them, so that the eye compares them by itself.
            var bar = new Box(line.X + (line.Width / 2), line.Y + ui.Px(11), (int)((number.X - ui.Px(12) - line.X - (line.Width / 2)) * Math.Clamp(corner.Worth / most, 0, 1)), ui.Px(8));
            ui.List.Fill(bar, Target, Math.Min(ui.Px(4), bar.Width / 2f));
        }
        ui.Describe(ui.Id($"about {row.Name}"), UiRole.Text, worth.Length > 0 ? $"{worth}. {sentence}" : sentence, line, focusable: false);
        return isOpen;
    }

    /// <summary>What he calls the corner himself. Every letter is kept at once: a click on another corner would take the box away with what stands in it.</summary>
    private void DrawName(Ui ui, TargetWatch watch, TargetRow row, bool isWished)
    {
        const string title = "Your own name for it";
        // It can also come from what he has said to the engineer.
        if (_named != (row.From, row.Own) && (_named.From != row.From || !ui.Typing)) (_named, _name) = ((row.From, row.Own), row.Own);
        if (isWished) ui.Act(new UiAction(ui.Id(title), UiActionKind.Focus));
        if (!ui.TextBox(title, ref _name, "none", "For the engineer and for all pages. Leave it empty, and it is called as before.", most: Util.OwnText.Longest, live: true)) return;
        watch.Call(row, _name);
        ui.WakeIn(0.1);
    }

    private static bool IsOwn(TargetLap lap) => lap.Source == TargetSource.OwnBest;

    /// <summary>What the target does differently, in plain words. Its own numbers as long as there is nothing to compare. His own best lap is no "it".</summary>
    private static string Sentence(TargetRow row, TargetLap lap, Units units)
    {
        var own = IsOwn(lap);
        if (row.Compared is not { } corner)
        {
            if (row.Target is not { } braking) return own ? "You only lifted here." : "It only lifts here.";
            var (from, slowest) = (Speed(lap.SpeedAt(braking.From)), Speed(lap.SpeedAt(braking.Slowest)));
            return own ? $"You braked at {from}, were at {slowest} at the slowest point, and took the corner in gear {braking.Gear}."
                : $"It brakes at {from}, is {slowest} at the slowest point, and takes the corner in gear {braking.Gear}.";
        }
        if (corner.Lost < -0.005f && corner.Worth < Little) return $"You are {-Hundredths(corner.Lost):0.00} s faster here.";
        var faster = $"{units.Speed(corner.SlowestFaster):F0} {units.SpeedUnit}";
        return corner.Cause switch
        {
            TargetCause.BrakesLater => own ? $"On your best lap you braked {corner.BrakesLater:F0} m later." : $"The target brakes {corner.BrakesLater:F0} m later.",
            TargetCause.LiftsLater => own ? $"On your best lap you kept your foot down {corner.LiftsLater:F0} m longer." : $"The target keeps its foot down {corner.LiftsLater:F0} m longer.",
            TargetCause.BrakesLess => own ? "On your best lap you took off less speed." : "The target takes off less speed.",
            TargetCause.CarriesSpeed => own ? $"On your best lap you were {faster} faster at the slowest point." : $"The target is {faster} faster at the slowest point.",
            TargetCause.ThrottleEarlier => own ? $"On your best lap your foot was down {corner.ThrottleEarlier:F0} m earlier." : $"The target has its foot down {corner.ThrottleEarlier:F0} m earlier.",
            TargetCause.OtherGear => own ? $"On your best lap you took it in gear {corner.HisGear}, usually in gear {corner.Gear}." : $"The target takes it in gear {corner.HisGear}, you in gear {corner.Gear}.",
            TargetCause.SpeedOnTheStraight => own ? "On your best lap you were faster on the straight behind this corner." : "The target gains it on the straight behind this corner.",
            _ => corner.Worth < Little ? "Nothing to find here." : "Many small things together.",
        };

        string Speed(float metresPerSecond) => $"{units.Speed(metresPerSecond):F0} {units.SpeedUnit}";
    }

    // ---- the graph ----

    /// <summary>Speed, throttle and brake over the metres of the road, one below the other and both laps in each. The line at the top says who is who, and the numbers under the pointer.</summary>
    private static void DrawGraph(Ui ui, TargetRow row, TargetLap lap, Units units)
    {
        var mine = row.Compared?.Mine;
        var (from, metres) = Stretch(row, lap, mine);
        var slowest = row.Target?.Slowest ?? LapPlace.Within(from + (metres / 2 / lap.Length));
        ui.Space(6);
        var head = ui.Take(ui.Px(26));
        var left = ui.Px(66);
        var area = ui.Take(ui.Px(150 + 12 + 40 + 12 + 40 + 24));
        var plot = Box.FromEdges(area.X + left, area.Y, area.Right, area.Bottom - ui.Px(24));
        var speed = plot with { Height = ui.Px(150) };
        var throttle = new Box(plot.X, speed.Bottom + ui.Px(12), plot.Width, ui.Px(40));
        var brake = throttle.Offset(0, throttle.Height + ui.Px(12));

        // The speeds, from a round number to a round number.
        var (low, high) = (float.PositiveInfinity, 0f);
        for (var x = 0; x < plot.Width; x += 2)
            foreach (var one in (ReadOnlySpan<TargetLap?>)[lap, mine])
                if (one is not null) (low, high) = (Math.Min(low, one.SpeedAt(PlaceOf(x))), Math.Max(high, one.SpeedAt(PlaceOf(x))));
        (low, high) = (units.Speed(low), units.Speed(high));
        var step = high - low > 160 ? 100 : high - low > 70 ? 50 : 20;
        (low, high) = (MathF.Floor(low / 10) * 10, MathF.Ceiling(high / 10) * 10);
        for (var at = MathF.Ceiling(low / step) * step; at <= high; at += step)
        {
            var y = speed.Bottom - (int)(speed.Height * (at - low) / (high - low));
            ui.List.Fill(new Box(speed.X, y, speed.Width, Math.Max(1, ui.Px(1))), UiTheme.Border);
            ui.List.Text(new Box(area.X, y - ui.Px(9), left - ui.Px(10), ui.Px(18)), at >= high - (step / 2f) ? $"{at:F0} {units.SpeedUnit}" : $"{at:F0}", ui.Small, UiTheme.Soft, TextAlign.Right);
        }
        foreach (var (box, name) in (ReadOnlySpan<(Box, string)>)[(throttle, "Throttle"), (brake, "Brake")])
        {
            ui.List.Fill(new Box(box.X, box.Bottom, box.Width, Math.Max(1, ui.Px(1))), UiTheme.Border);
            ui.List.Text(new Box(area.X, box.Y, left - ui.Px(10), box.Height), name, ui.Small, UiTheme.Soft, TextAlign.Right);
        }

        // Metres to the slowest point, as a driver counts them.
        var every = metres > 900 ? 200 : metres > 350 ? 100 : 50;
        var before = LapPlace.Ahead(from, slowest) * lap.Length;
        for (var at = -MathF.Floor(before / every) * every; at <= metres - before; at += every)
        {
            var x = plot.X + (int)((before + at) / metres * plot.Width);
            var words = at == 0 ? "slowest point" : at < 0 && at - every < -before ? $"{-at:F0} m before" : $"{MathF.Abs(at):F0}";
            var wide = (int)ui.Small.Measure(words) + 2;
            if (at == 0) ui.List.Fill(new Box(x, plot.Y, Math.Max(1, ui.Px(1)), plot.Height), UiTheme.Border);
            ui.List.Text(new Box(Math.Clamp(x - (wide / 2), plot.X, plot.Right - wide), plot.Bottom + ui.Px(4), wide, ui.Px(18)), words, ui.Small, UiTheme.Soft);
        }

        // Span<byte> values = stackalloc byte[Math.Min(plot.Width, 4096)];  // 261226-134130 CLA
        Span<CurvePoint> points = stackalloc CurvePoint[Math.Min(plot.Width, CurvePoint.Widest) + 1];  // 261226-153942 CLA
        foreach (var (one, color) in (ReadOnlySpan<(TargetLap?, Rgba)>)[(lap, Target), (mine, You)])
        {
            if (one is null) continue;
            // for (var x = 0; x < values.Length; x++) values[x] = (byte)Math.Clamp((units.Speed(one.SpeedAt(PlaceOf(x))) - low) / (high - low) * 255, 0, 255);  // 261226-134130 CLA
            for (var x = 0; x < points.Length; x++) points[x] = new CurvePoint(x, (units.Speed(one.SpeedAt(PlaceOf(x))) - low) / (high - low));  // 261226-153942 CLA
            // ui.List.Trace(speed with { Width = values.Length }, values, ui.Px(2), color);  // 261226-153942 CLA
            ui.List.Trace(speed, points, ui.Px(2), color);  // 261226-153942 CLA
            // for (var x = 0; x < values.Length; x++) values[x] = one.PedalsAt(PlaceOf(x)).Throttle;  // 261226-134130 CLA
            for (var x = 0; x < points.Length; x++) points[x] = new CurvePoint(x, one.PedalsAt(PlaceOf(x)).Throttle / 255f);  // 261226-153942 CLA
            // ui.List.Trace(throttle with { Width = values.Length }, values, ui.Px(2), color);  // 261226-153942 CLA
            ui.List.Trace(throttle, points, ui.Px(2), color);  // 261226-153942 CLA
            // for (var x = 0; x < values.Length; x++) values[x] = one.PedalsAt(PlaceOf(x)).Brake;  // 261226-134130 CLA
            for (var x = 0; x < points.Length; x++) points[x] = new CurvePoint(x, one.PedalsAt(PlaceOf(x)).Brake / 255f);  // 261226-153942 CLA
            // ui.List.Trace(brake with { Width = values.Length }, values, ui.Px(2), color);  // 261226-153942 CLA
            ui.List.Trace(brake, points, ui.Px(2), color);  // 261226-153942 CLA
        }

        // Without the mouse the numbers are those of the slowest point.
        var pointed = plot.Contains(ui.Pointer.X, ui.Pointer.Y) && plot.Intersect(ui.List.Clip).Contains(ui.Pointer.X, ui.Pointer.Y) ? ui.Pointer.X : -1;
        if (pointed >= 0) ui.List.Fill(new Box(pointed, plot.Y, Math.Max(1, ui.Px(1)), plot.Height), UiTheme.Soft);
        var place = pointed >= 0 ? PlaceOf(pointed - plot.X) : slowest;
        var away = before - ((pointed - plot.X) * metres / plot.Width);
        var where = pointed < 0 ? "At the slowest point" : MathF.Abs(away) < 0.5f ? "At the slowest point" : $"{MathF.Abs(away):F0} m {(away > 0 ? "before" : "after")}";
        var right = head.X;
        var (you, target) = IsOwn(lap) ? ("Usual lap", "Best lap") : ("You", "Target");
        if (mine is not null) right = Key(ui, head with { X = right }, You, you, mine, place, units);
        right = Key(ui, head with { X = right }, Target, target, lap, place, units);
        ui.List.Text(Box.FromEdges(right, head.Y, head.Right, head.Bottom), where, ui.Small, UiTheme.Soft, TextAlign.Right);
        ui.Describe(ui.Id($"graph {row.Name}"), UiRole.Text, $"{row.Name}: {where.ToLowerInvariant()} {(mine is null ? "" : $"{you.ToLowerInvariant()} {Numbers(mine, place, units)}, ")}{target.ToLowerInvariant()} {Numbers(lap, place, units)}.", area, focusable: false);
        ui.Space(10);

        float PlaceOf(int x) => LapPlace.Within(from + (x * metres / plot.Width / lap.Length));
    }

    /// <summary>Who has this colour, and what he does at the place. Returns where the next one begins.</summary>
    private static int Key(Ui ui, Box line, Rgba color, string name, TargetLap lap, float place, Units units)
    {
        ui.List.Fill(new Box(line.X, line.Y + (line.Height / 2) - ui.Px(1), ui.Px(18), ui.Px(2)), color, ui.Px(1));
        var x = line.X + ui.Px(26);
        ui.List.Text(new Box(x, line.Y, line.Width, line.Height), name, ui.Small, UiTheme.Soft);
        x += (int)ui.Small.Measure(name) + ui.Px(8);
        var numbers = Numbers(lap, place, units);
        ui.List.Text(new Box(x, line.Y, line.Width, line.Height), numbers, ui.BodyBold, UiTheme.Strong);
        return x + (int)ui.BodyBold.Measure(numbers) + ui.Px(26);
    }

    private static string Numbers(TargetLap lap, float place, Units units) => $"{units.Speed(lap.SpeedAt(place)):F0} {units.SpeedUnit}, gear {lap.PedalsAt(place).Gear}";

    /// <summary>The road worth looking at: a little before the first of both brakes, until both have their foot down and a little further.</summary>
    private static (float From, float Metres) Stretch(TargetRow row, TargetLap lap, TargetLap? mine)
    {
        const float lead = 40, after = 120, least = 200;
        const byte down = TargetBraking.FootDown;
        var whole = LapPlace.Ahead(row.From, row.Until) * lap.Length;
        if (whole <= 0) whole = lap.Length;
        var end = LapPlace.Ahead(row.From, row.Target?.Slowest ?? row.From) * lap.Length;
        while (end < whole && (lap.PedalsAt(At(end)).Throttle < down || (mine is not null && mine.PedalsAt(At(end)).Throttle < down))) end += TargetLap.Step;
        return (LapPlace.Within(row.From - (lead / lap.Length)), lead + Math.Min(whole, Math.Max(least, end + after)));

        float At(float metres) => LapPlace.Within(row.From + (metres / lap.Length));
    }
}
