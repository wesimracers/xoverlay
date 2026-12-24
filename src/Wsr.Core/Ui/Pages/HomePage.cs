using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Is everything all right, and if not, what to do. From here it is one click to everything else.</summary>
public sealed class HomePage : Page
{
    public override string Title => "Home";
    public override int Icon => Shapes.Gauge;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        if (ui.Filter.Length > 0) return;
        var status = app.Status;
        ui.PageTitle("Home");
        using (ui.Card())
        {
            Headline(ui, status, app.Service<IHelpDesk>().CheckUp);
            ui.Space();
            switch (ui.Buttons((OverlaysPage.MoveText(status), status.Hidden ? ButtonLook.Normal : ButtonLook.Primary), (status.Hidden ? "Show all overlays" : "Hide all overlays", status.Hidden ? ButtonLook.Primary : ButtonLook.Normal)))
            {
                case 0: app.Do(new AppCommand(CommandKind.EditLayout)); break;
                case 1: app.Do(new AppCommand(CommandKind.ToggleAllOverlays)); break;
            }
        }
        var on = app.Overlays.Count(overlay => app.Settings.Overlay(overlay.Spec, null, status.Sim).On);
        Tiles(ui, [new PartStatus("Overlays", on > 0 ? Health.Good : Health.Off, on > 0 ? $"{on} of {app.Overlays.Count} are on" : "All are off", "Overlays"), .. status.Parts.Select(part => part with { Text = OnTile(part.Text) })]);
        ui.Paragraph($"This app uses {status.CpuPercent:F1} % of the processor{(status.MemoryMb > 0 ? $" and {status.MemoryMb:F0} MB of memory" : "")}.", UiTheme.Soft, ui.Small);
    }

    private static void Headline(Ui ui, AppStatus status, CheckUp check)
    {
        var trouble = status.Problem.Length > 0 ? status.Problem : status.Parts.FirstOrDefault(part => part.Health == Health.Broken)?.Text ?? "";
        var (icon, color, title, text) = trouble.Length > 0 ? (Shapes.Warning, UiTheme.Warn, "One thing needs you", trouble)
            : status.Hidden ? (Shapes.Eye, UiTheme.Warn, "All overlays are hidden", "Somebody pressed the button for it, here or on the wheel. They stay away until you show them again.")
            : !check.Ready ? (Shapes.Warning, UiTheme.Warn, "Before you race", check.Line)
            : status.Connected ? (Shapes.Check, UiTheme.Good, $"{status.Game} is connected", string.Join("  \u00B7  ", new[] { status.Session, status.Track, status.Car }.Where(part => part.Length > 0)))
            : (Shapes.Flag, UiTheme.Accent, "Ready when you are", status.Game.Length > 0 ? $"{status.Game} is running. The overlays come as soon as you are in a session." : "Start iRacing, Le Mans Ultimate or rFactor 2. The overlays come by themselves.");
        var past = trouble.Length > 0 ? "" : status.Note.Length > 0 ? status.Note : status.PastProblem.Length > 0 ? $"Earlier: {status.PastProblem}" : "";
        var side = ui.Px(76);
        var width = ui.Width - side;
        var height = (ui.CountLines(title, ui.Title, width) * ui.Px(36)) + (ui.CountLines(text, ui.Body, width) * ui.Px(21)) + (past.Length > 0 ? ui.Px(8) + (ui.CountLines(past, ui.Small, width) * ui.Px(18)) : 0);
        var box = ui.Take(Math.Max(ui.Px(60), height));
        var circle = new Box(box.X, box.Y + ui.Px(2), ui.Px(56), ui.Px(56));
        ui.List.Fill(circle, color.WithAlpha(0.14f), circle.Width / 2f);
        ui.List.Shape(circle.Inset(ui.Px(14)), icon, color);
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
