using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the pages want to know about this PC. The app implements it; both answers come at once.</summary>
public interface IDesktop
{
    /// <summary>The monitors as they are now, the one with the game first. Never empty.</summary>
    IReadOnlyList<Screen> Screens { get; }

    /// <summary>The names of all installed fonts in alphabetical order.</summary>
    IReadOnlyList<string> Fonts { get; }
}

/// <summary>How all overlays look: size for this driver's eyes, font, colours, units, calm. One picture shows every choice at once.</summary>
public sealed class LookPage : Page
{
    public const string DistanceHelp = "From your eyes: an outstretched arm is about 65 cm. The size of all numbers follows.";

    private static readonly int[] Inches = [22, 24, 25, 27, 28, 32, 34, 38, 40, 42, 43, 45, 48, 49, 55, 57, 65, 75, 85];

    private readonly ColourCheck _check = new();
    private List<(string, string)>? _fonts;

    public override string Title => "Look";
    public override int Icon => Shapes.Drop;

    public override void Draw(Ui ui, IAppModel app)
    {
        var look = app.Settings.Look;
        if (ui.Filter.Length > 0)
        {
            DrawSettings(ui, app, look);
            return;
        }
        ui.PageTitle("Look");
        var room = ui.Rest;
        DrawPicture(ui, app, look, ui.Take(Math.Min(ui.Px(250), room.Height * 40 / 100)));
        ui.Space();
        var rest = ui.Rest;
        using (ui.Scroll("settings", rest with { Width = rest.Width + ui.Px(12) })) DrawSettings(ui, app, look);
    }

    /// <summary>As many real overlays as fit, in their real size on the driver's monitor.</summary>
    private static void DrawPicture(Ui ui, IAppModel app, LookSettings look, Box stage)
    {
        Preview.Scenery(ui.List, stage);
        if (ui.Kept<Preview>().Race(ui, Sim.IRacing) is not { } race)
        {
            Preview.Say(ui, stage, Preview.Preparing);
            return;
        }
        var pixels = app.Service<IDesktop>().Screens[0].ValuePixels(look);
        var gap = ui.Px(16);
        int x = stage.X + gap, y = stage.Y + gap, widest = 0;
        foreach (var id in (ReadOnlySpan<string>)["relative", "fuel", "weather", "delta", "info", "sectors", "tyres", "rpm"])
        {
            if (app.Overlays.FirstOrDefault(known => known.Spec.Id == id) is not { } overlay) continue;
            var picture = Preview.Compose(ui, race, overlay, new OverlaySettings { Columns = id == "relative" ? Colourful : [], TextSize = app.Settings.Overlay(overlay.Spec).TextSize }, look, pixels);
            if (picture.Empty) continue;
            var (width, height) = (picture.List.Width, picture.List.Height);
            if (y > stage.Y + gap && y + height > stage.Bottom - gap) (x, y, widest) = (x + widest + gap, stage.Y + gap, 0);
            if (x + width > stage.Right - gap && x > stage.X + gap) continue;
            var clip = ui.List.Clip;
            ui.List.Clip = clip.Intersect(stage);
            ui.List.Include(picture.List, x, y);
            ui.List.Clip = clip;
            y += height + gap;
            widest = Math.Max(widest, width);
        }
    }

    /// <summary>The Relative with the columns that show gains, losses and class plates.</summary>
    private static readonly List<ColumnSettings> Colourful = [new() { Id = "pos" }, new() { Id = "number" }, new() { Id = "gained" }, new() { Id = "average" }, new() { Id = "last" }, new() { Id = "car", On = false }, new() { Id = "rating", On = false }];

    private void DrawSettings(Ui ui, IAppModel app, LookSettings look)
    {
        var changed = false;
        using (ui.Card("Size"))
        {
            changed |= ui.Slider("Distance to the screen", ref look.EyeDistance, 40, 250, "cm", DistanceHelp);
            changed |= DrawSizeOfAll(ui, app);
            changed |= ui.Choice("Font", ref look.Font, _fonts ??= FontNames(app));
        }
        using (ui.Card("Colours"))
        {
            changed |= ui.Segments("Gains and losses", ref look.Colors, [(ColorSet.Standard, "Green and red"), (ColorSet.ColorBlind, "Blue and orange")], "One man in twelve is colour-blind and cannot tell red from green well.");
            changed |= _check.Draw(ui, look);
            changed |= ui.Segments("Class colours", ref look.Plates, [(PlateStyle.RealPlates, "Real cars"), (PlateStyle.SameAsGame, "As in the game")], "Like the number plates on the real cars, or the colours of the game.");
        }
        using (ui.Card("Units"))
        {
            changed |= ui.Segments("Speed and fuel", ref look.MetricUnits, [(true, "km/h, litres"), (false, "mph, gallons")]);
            changed |= ui.Segments("Temperature", ref look.Celsius, [(true, "Celsius"), (false, "Fahrenheit")]);
        }
        using (ui.Card("Calm"))
        {
            changed |= ui.Toggle("Keep still while I am busy", ref look.CalmWhenBusy, "Tables wait with new numbers while you brake or turn hard. Alerts, flags, RPM and the map never wait.");
            changed |= ui.Toggle("Alerts may blink", ref look.Blinking, "Twice a second, for one second. Otherwise they are steady from the start.");
            changed |= ui.Toggle("Hide everything in the pit box", ref look.HideInPitBox);
        }
        using (ui.Card())
            if (ui.More()) changed |= DrawMore(ui, app, look);
        if (changed) app.Save(ui.SameStep);
    }

    private static bool DrawMore(Ui ui, IAppModel app, LookSettings look)
    {
        var changed = false;
        var known = !float.IsNaN(app.Service<IDesktop>().Screens[0].Pitch);
        changed |= ui.Choice("Size of the monitor", ref look.ScreenInches, Ui.OrNow([(0, known ? "As Windows says" : "Not known"), .. Inches.Select(inch => ((float)inch, $"{inch} inch"))], look.ScreenInches, "0.# inch"),
            known ? "Give the size of one monitor when several are joined to one." : "Windows does not know this monitor. Measure it from corner to corner.");
        var rows = (int)MathF.Round((look.RowSpacing > 0 ? look.RowSpacing : 1.42f) * 100);
        if (ui.Slider("Height of rows", ref rows, 110, 220, "%", "Compared with the letters. 142 % is read fastest."))
        {
            look.RowSpacing = rows == 142 ? 0 : rows / 100f;
            changed = true;
        }
        var space = (int)MathF.Round(look.Padding * 100);
        if (ui.Slider("Space at the edges", ref space, 50, 300, "%"))
        {
            look.Padding = space / 100f;
            changed = true;
        }
        changed |= ui.Toggle("Clicks go through to the game", ref look.ClickThrough, "Switch it off only when you want to click on overlays.");
        changed |= ui.Toggle("Experiment: change only with the game's picture", ref look.PassiveWindows, "May make some PCs smoother and others not. Try it in a test session.");
        return changed;
    }

    /// <summary>
    /// There is no size of all overlays beside that of each one: the number is what those that are on have in the middle, and moving it changes every single one. So it is always true, and nothing is
    /// hidden behind the 100 % of an overlay.
    /// </summary>
    private static bool DrawSizeOfAll(Ui ui, IAppModel app)
    {
        var settings = app.Settings;
        var sizes = app.Overlays.Select(overlay => (overlay.Spec, Now: settings.Overlay(overlay.Spec, null, app.Status.Sim))).ToList();
        var seen = sizes.Exists(static overlay => overlay.Now.On) ? sizes.FindAll(static overlay => overlay.Now.On) : sizes;
        if (seen.Count == 0) return false;
        var middle = MathF.Exp(seen.Average(static overlay => MathF.Log(Math.Clamp(overlay.Now.TextSize, 0.05f, 50) / overlay.Spec.HundredPercent)));
        var percent = (int)MathF.Round(middle * 100);
        if (ui.Slider("Size of all overlays", ref percent, 50, 200, "%", $"Makes every one larger or smaller. Each has its own size on the page Overlays.{SizeInWords(app, settings.Look)}"))
        {
            settings.MakeLarger(percent / 100f / middle);
            return true;
        }
        if (sizes.TrueForAll(static overlay => overlay.Now.IsStart(overlay.Spec)) || !ui.Link("Every overlay at 100 %")) return false;
        settings.StartAgain(app.Overlays.Select(static overlay => overlay.Spec));
        ui.Toast("Every overlay has its start size", "Undo", app.Undo);
        return true;
    }

    /// <summary>What the size means on this monitor, in millimetres, so that the driver can check it with a ruler.</summary>
    private static string SizeInWords(IAppModel app, LookSettings look)
    {
        var screen = app.Service<IDesktop>().Screens[0];
        var pitch = look.ScreenInches > 0 || float.IsNaN(screen.Pitch) ? float.NaN : screen.Pitch;
        var digits = OverlayStyle.SizeOf(screen.ValuePixels(look), OverlaySpec.Ordinary) * 0.7f * pitch;
        return float.IsNaN(pitch) ? "" : $" With 100 % digits are {digits:F1} mm tall on your {MathF.Sqrt(((float)screen.Area.Width * screen.Area.Width) + ((float)screen.Area.Height * screen.Area.Height)) * pitch / 25.4f:F0} inch monitor.";
    }

    private static List<(string, string)> FontNames(IAppModel app)
    {
        var installed = app.Service<IDesktop>().Fonts;
        // Shown first: fonts of Windows whose digits are easy to read at a glance.
        string[] good = ["Bahnschrift", "Segoe UI", "Tahoma", "Verdana", "Consolas"];
        return [("", $"{BuiltInFonts.Family} (built in)"), .. good.Where(installed.Contains).Select(name => (name, name)), .. installed.Where(name => !good.Contains(name)).Select(name => (name, name))];
    }
}

/// <summary>
/// Finds the right colours from what the driver sees, because many people do not know what kind of eyes they have. Three
/// pairs look alike only to people who mix up red and green; one pair is alike for everybody, so that there is always an answer.
/// </summary>
internal sealed class ColourCheck
{
    private static readonly (int Left, int Right, bool Tells)[] Pairs = [(0x199D78, 0xFB817C, true), (0x5CB3FF, 0x5CB3FF, false), (0x38C789, 0xFA808A, true), (0x47A0B5, 0xC783C4, true)];
    private readonly bool[] _alike = new bool[Pairs.Length];
    private bool _open;
    private string _answer = "";

    /// <summary>True when it has chosen other colours.</summary>
    public bool Draw(Ui ui, LookSettings look)
    {
        if (ui.Filter.Length > 0) return false;
        if (!_open)
        {
            var line = ui.Take(ui.Px(34));
            if (_answer.Length > 0) ui.List.Text(line, _answer, ui.Body, UiTheme.Text);
            else
            {
                ui.LinkAt(line.X, line.Y, line.Height, "Not sure? Take the five-second check", out _open);
                if (_open) Array.Clear(_alike);
            }
            return false;
        }
        ui.Space(4);
        ui.Paragraph("Which of these pairs look the same to you? Tap all of them.");
        ui.Space(8);
        var row = ui.Take(ui.Px(64));
        var width = Math.Min(ui.Px(128), (row.Width - (3 * ui.Px(12))) / Pairs.Length);
        for (var i = 0; i < Pairs.Length; i++)
        {
            var tile = new Box(row.X + (i * (width + ui.Px(12))), row.Y, width, row.Height);
            if (ui.SurfaceAt(tile, $"pair {i + 1}", chosen: false, UiTheme.Input)) _alike[i] = !_alike[i];
            ui.List.Stroke(tile, _alike[i] ? UiTheme.Accent : UiTheme.Border, ui.Px(_alike[i] ? 2 : 1), ui.Px(6));
            var disc = ui.Px(32);
            var left = tile.X + ((tile.Width - (2 * disc) - ui.Px(8)) / 2);
            var top = tile.Y + ((tile.Height - disc) / 2);
            ui.List.Fill(new Box(left, top, disc, disc), Rgba.Rgb(Pairs[i].Left), disc / 2f);
            ui.List.Fill(new Box(left + disc + ui.Px(8), top, disc, disc), Rgba.Rgb(Pairs[i].Right), disc / 2f);
        }
        ui.Space(6);
        if (!ui.Button("Done")) return false;
        _open = false;
        var mixesUp = false;
        for (var i = 0; i < Pairs.Length; i++) mixesUp |= Pairs[i].Tells && _alike[i];
        var fitting = mixesUp ? ColorSet.ColorBlind : ColorSet.Standard;
        _answer = mixesUp ? "Blue and orange are easier for your eyes, so gains are blue now and losses orange." : "Your eyes tell all of them apart: green and red are fine for you.";
        if (look.Colors == fitting) return false;
        look.Colors = fitting;
        return ui.Changed();
    }
}
