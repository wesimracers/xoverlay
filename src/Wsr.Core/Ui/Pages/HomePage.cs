using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Is everything all right, and if not, what to do. From here it is one click to everything else.</summary>
public sealed class HomePage : Page
{
    /// <summary>Shops whose page he has opened from here in this race week.</summary>
    private readonly HashSet<string> _visited = [];

    public override string Title => "Home";
    public override int Icon => Shapes.Gauge;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        if (ui.Filter.Length > 0) return;
        var status = app.Status;
        var on = app.Overlays.Count(overlay => app.Settings.Overlay(overlay.Spec, null, status.Sim).On);
        ui.PageTitle("Home");
        using (ui.Card())
        {
            Headline(ui, status, app.Service<IHelpDesk>().CheckUp ?? CheckUp.Fine, on > 0);
            ui.Space();
            switch (ui.Buttons((OverlaysPage.MoveText(status), status.Hidden ? ButtonLook.Normal : ButtonLook.Primary), (status.Hidden ? "Show all overlays" : "Hide all overlays", status.Hidden ? ButtonLook.Primary : ButtonLook.Normal), ("Change this app", ButtonLook.Normal)))
            {
                case 0: OverlaysPage.Move(ui, app); break;
                case 1: app.Do(new AppCommand(CommandKind.ToggleAllOverlays)); break;
                // Something is wrong in it, or he has an idea.
                case 2: ui.GoTo = WorkshopPage.Name; break;
            }
        }
        if (app.Service<IHelpDesk>() is { TellsOfStart: true } desk)
            using (ui.Card("wesimracers starts with Windows now", "It sleeps beside the clock until a game runs, and it makes your backup when the PC shuts down."))
                switch (ui.Buttons(("Fine", ButtonLook.Primary), ("No, I start it myself", ButtonLook.Normal)))
                {
                    case 0: desk.TakeStart(true); break;
                    case 1: desk.TakeStart(false); break;
                }
        if (status.Debug.Length > 0)
            using (ui.Card())
                if (ui.RowButton(status.Debug, app.Service<IDebugDesk>().State.Problem is { Length: > 0 } why ? why : "Everything is kept on this PC for finding a fault.", "Show")) ui.GoTo = "General";
        var shops = app.Service<ShopDesk>();
        DrawSetups(ui, app, shops);
        Tiles(ui, [new PartStatus("Overlays", on > 0 ? Health.Good : Health.Off, on > 0 ? $"{on} of {app.Overlays.Count} are on" : "All are off", "Overlays"), .. status.Parts.Select(part => part with { Text = OnTile(part.Text) })]);
        if (ui.GoTo == "Setup" && shops.State is var (_, text) && status.Parts.Any(part => part.Text == text)) shops.OpensPage = true;
        // Without a game the number says little: opening this window costs more than a whole race.
        // if (status.Connected) ui.Paragraph($"This app uses {status.CpuPercent:F1} % of the processor{(status.MemoryMb > 0 ? $" and {status.MemoryMb:F0} MB of memory" : "")}{(status.EarsMb > 0 ? $", {status.EarsMb:F0} MB of it for the free ears of your engineer" : "")}.", UiTheme.Soft, ui.Small);  // 261226-110601 CLA
        if (status.Connected) ui.Paragraph($"This app uses {status.CpuPercent:F1} % of the processor{(status.MemoryMb > 0 ? $" and {status.MemoryMb:F0} MB of memory" : "")}{(status.EarsMb > 0 ? $", {status.EarsMb:F0} MB of it for the free ears of your engineer" : "")}{(status.ClipMb > 0 ? $", {status.ClipMb:F0} MB of it for the film of the last seconds" : "")}.", UiTheme.Soft, ui.Small);  // 261226-110601 CLA
    }

    /// <summary>What has become of downloaded setups, a question about them, and the first look in a new race week. On most days nothing.</summary>
    private void DrawSetups(Ui ui, IAppModel app, ShopDesk shops)
    {
        const int mostPlaced = 3;
        var view = shops.View;
        var mine = SetupShops.All.Where(shop => app.Settings.Shops.Mine.Contains(shop.Id)).ToList();
        var asks = view.Waiting.Where(question => question.Missing.Length == 0).Sum(question => question.Files.Count);
        var fresh = view.Placed.Where(shops.IsFresh).Take(mostPlaced).ToList();
        var isNewWeek = mine.Count > 0 && shops.IsNewWeek;
        if (view.Offered == 0 && asks == 0 && fresh.Count == 0 && !isNewWeek) return;
        using var card = ui.Card("Setups");
        if (view.Offered > 0) SetupPage.DrawOffer(ui, shops, view);
        if (asks > 0 && ui.RowButton(asks == 1 ? "One new file does not say where it belongs" : $"{asks} new files do not say where they belong", "One answer is enough for all that came together.", "Answer", ButtonLook.Primary)) (shops.OpensPage, ui.GoTo) = (true, "Setup");
        foreach (var placed in fresh) SetupPage.DrawBatch(ui, shops, placed, placed.Sentence);
        if (!isNewWeek) return;
        ui.Paragraph("New race week. Your shops:", UiTheme.Strong);
        ui.Space(4);
        var answer = ui.Buttons([.. mine.Select(shop => (shop.Name, ButtonLook.Normal)), (_visited.Count > 0 ? "Done" : "Not this week", ButtonLook.Quiet)]);
        if (answer < 0) return;
        if (answer < mine.Count)
        {
            ui.Host.OpenLink(mine[answer].Page);
            _visited.Add(mine[answer].Id);
            if (!mine.TrueForAll(shop => _visited.Contains(shop.Id))) return;
        }
        _visited.Clear();
        SetupPage.Ask(ui, shops.WeekIsDone);
    }

    private static void Headline(Ui ui, AppStatus status, CheckUp check, bool anyOverlay)
    {
        var trouble = status.Problem.Length > 0 ? status.Problem : status.Parts.FirstOrDefault(part => part.Health == Health.Broken)?.Text ?? "";
        var (icon, color, title, text) = status.Arranging ? (Shapes.Eye, UiTheme.Accent, "Move your overlays", $"{OverlaysPage.MoveHelp(status, anyOverlay)}{(anyOverlay && status.ArrangedFor.Length > 0 ? " For another game or layout choose it on the page Overlays." : "")}")
            : trouble.Length > 0 ? (Shapes.Warning, UiTheme.Warn, "One thing needs you", trouble)
            : status.Hidden ? (Shapes.Eye, UiTheme.Warn, "All overlays are hidden", "Somebody pressed the button for it, here or on the wheel. They stay away until you show them again.")
            : !check.Ready ? (Shapes.Warning, UiTheme.Warn, "Before you race", check.Line)
            : status.Connected ? (Shapes.Check, UiTheme.Good, $"{status.Game} is connected", string.Join("  \u00B7  ", new[] { status.Session, status.Track, status.Car }.Where(part => part.Length > 0)))
            // : (Shapes.Flag, UiTheme.Accent, "Ready when you are", status.Game.Length > 0 ? $"{status.Game} is running. The overlays come as soon as you are in a session." : "Start iRacing, Le Mans Ultimate or rFactor 2. The overlays come by themselves. A saved replay in iRacing is enough to try them.");  // 261226-153942 CLA
            : (Shapes.Flag, UiTheme.Accent, "Ready when you are", status.Game.Length > 0 ? $"{status.Game} is running. The overlays come as soon as you are in a session." : "Start iRacing, Le Mans Ultimate or rFactor 2. The overlays come by themselves. Beside a saved replay of iRacing you see those with \"Show in the garage\".");  // 261226-153942 CLA
        var past = trouble.Length > 0 ? "" : status.Note.Length > 0 ? status.Note : status.PastProblem.Length > 0 ? $"Earlier: {status.PastProblem}" : "";
        var side = ui.Px(76);
        var width = ui.Width - side;
        var height = (ui.CountLines(title, ui.Title, width) * ui.Px(36)) + (ui.CountLines(text, ui.Body, width) * ui.Px(21)) + (past.Length > 0 ? ui.Px(8) + (ui.CountLines(past, ui.Small, width) * ui.Px(18)) : 0);
        var box = ui.Take(Math.Max(ui.Px(60), height));
        ui.Sign(box, icon, color);
        using (ui.Column(new Box(box.X + side, box.Y, width, box.Height)))
        {
            ui.Paragraph(title, UiTheme.Strong, ui.Title);
            ui.Paragraph(text);
            if (past.Length == 0) return;
            ui.Space(8);
            ui.Paragraph(past, UiTheme.Soft, ui.Small);
        }
    }

    /// <summary>Every part writes its state itself, some with a full stop and some without. A single sentence on a tile has none.</summary>
    private static string OnTile(string text) => text.EndsWith('.') && !text.Contains(". ", StringComparison.Ordinal) ? text[..^1] : text;

    private static void Tiles(Ui ui, IReadOnlyList<PartStatus> parts)
    {
        using var stop = ui.OneStop("parts");
        var across = ui.Width >= ui.Px(720) ? 3 : 2;
        var gap = ui.Px(12);
        var inner = ((ui.Width + gap) / across) - gap - ui.Px(46);
        foreach (var row in parts.Chunk(across))
        {
            // Room for two lines; a longer text makes its whole row higher.
            var lines = Math.Max(2, row.Max(part => ui.CountLines(part.Text, ui.Small, inner)));
            var line = ui.Take(ui.Px(46) + (lines * ui.Px(18)) + gap);
            for (var i = 0; i < row.Length; i++)
            {
                var part = row[i];
                var box = Box.FromEdges(line.X + (i * (line.Width + gap) / across), line.Y, line.X + ((i + 1) * (line.Width + gap) / across) - gap, line.Bottom - gap);
                if (part.Page.Length == 0) ui.List.Fill(box, UiTheme.Card, ui.Px(6));
                else if (ui.SurfaceAt(box, part.Name, chosen: false, UiTheme.Card)) ui.GoTo = part.Page;
                ui.List.Fill(new Box(box.X + ui.Px(16), box.Y + ui.Px(20), ui.Px(8), ui.Px(8)), ColorOf(part.Health), ui.Px(4));
                using (ui.Column(new Box(box.X + ui.Px(34), box.Y + ui.Px(14), inner, box.Height)))
                {
                    ui.Paragraph(part.Name, UiTheme.Strong, ui.BodyBold);
                    ui.Space(2);
                    ui.Paragraph(part.Text, UiTheme.Soft, ui.Small);
                }
            }
        }
    }

    private static Rgba ColorOf(Health health) => health switch
    {
        Health.Good => UiTheme.Good,
        Health.Waiting => UiTheme.Soft,
        Health.Attention => UiTheme.Warn,
        Health.Broken => UiTheme.Bad,
        _ => UiTheme.Off,
    };
}
