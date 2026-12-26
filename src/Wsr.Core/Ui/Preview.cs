using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui;

/// <summary>
/// Shows overlays inside the settings: the real drawing code with an invented race, so the picture cannot lie. Get it with
/// <see cref="Ui.Kept"/>; the race goes away with the window.
/// </summary>
public sealed class Preview
{
    /// <summary>A moment in the middle class with cars of all three classes and of other laps close by. Tests take a shorter race.</summary>
    internal static (DemoScript Script, double Seconds) Scene { get; set; } = (DemoScript.Busy with { Player = 30 }, 1622);

    /// <summary>What to show in place of the picture while <see cref="Race"/> gives null.</summary>
    public const string Preparing = "The cars are on their way";

    private readonly Dictionary<Sim, Task<OverlayContext>> _races = [];
    private readonly Dictionary<Sim, OverlayContext> _starts = [];

    /// <summary>The invented race of this game. Null for a second or two, while it is being driven.</summary>
    public OverlayContext? Race(Ui ui, Sim game)
    {
        if (!_races.TryGetValue(game, out var race)) _races[game] = race = Drive(game);
        if (race.IsCompletedSuccessfully) return race.Result;
        if (!race.IsCompleted) ui.WakeIn(0.1);
        return null;
    }

    /// <summary>The start of that race, at once: to measure an overlay with, whether anybody sees its picture or not.</summary>
    public OverlayContext Start(Sim game) => _starts.GetValueOrDefault(game) ?? (_starts[game] = SampleRace.Begin(Scene.Script with { Sim = game }));

    private static Task<OverlayContext> Drive(Sim game)
    {
        var made = new TaskCompletionSource<OverlayContext>();
        new Thread(() =>
        {
            try
            {
                made.SetResult(SampleRace.Make(Scene.Script with { Sim = game }, Scene.Seconds));
            }
            catch (Exception error)
            {
                Log.Error("race for the preview", error);
                made.SetException(error);
            }
        }) { IsBackground = true, Name = "preview" }.Start();
        return made.Task;
    }

    /// <param name="valuePixels">See <see cref="Screen.ValuePixels"/>.</param>
    /// <param name="others">See <see cref="OverlayStyle"/>.</param>
    // public static OverlayPicture Compose(Ui ui, OverlayContext race, Overlay overlay, OverlaySettings settings, LookSettings look, float valuePixels)  // 261226-160929 CLA
    public static OverlayPicture Compose(Ui ui, OverlayContext race, Overlay overlay, OverlaySettings settings, LookSettings look, float valuePixels, Func<OverlaySpec, OverlaySettings>? others = null)  // 261226-160929 CLA
    {
        // var style = new OverlayStyle(overlay.Spec, settings, look, race.Race.Info, ui.Fonts, valuePixels);  // 261226-160929 CLA
        var style = new OverlayStyle(overlay.Spec, settings, look, race.Race.Info, ui.Fonts, valuePixels, others);  // 261226-160929 CLA
        var list = new DisplayList();
        try
        {
            var (width, height) = overlay.Measure(race, style);
            list.Begin(Math.Max(8, width), Math.Max(4, height), style.Background);
            overlay.Compose(race, style, list);
        }
        catch (Exception error)
        {
            Log.Error($"preview of {overlay.Spec.Id}", error);
        }
        return new OverlayPicture(style, list);
    }

    /// <summary>
    /// As above, made smaller when it is wider or higher than the room: as the overlay itself in a smaller size, as long as its letters get smaller too, and what is still too large then as a smaller copy of that. So
    /// it never needs more than the room.
    /// </summary>
    // public static OverlayPicture ComposeToFit(Ui ui, OverlayContext race, Overlay overlay, OverlaySettings settings, LookSettings look, float valuePixels, int width, int height)  // 261226-160929 CLA
    public static OverlayPicture ComposeToFit(Ui ui, OverlayContext race, Overlay overlay, OverlaySettings settings, LookSettings look, float valuePixels, int width, int height, Func<OverlaySpec, OverlaySettings>? others = null)  // 261226-160929 CLA
    {
        // var picture = Compose(ui, race, overlay, settings, look, valuePixels);  // 261226-134130 CLA
        var real = Compose(ui, race, overlay, settings, look, valuePixels, others);  // 261226-160929 CLA
        // var scale = 1f;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // for (var pass = 0; pass < 3 && (picture.List.Width > width || picture.List.Height > height); pass++)  // 261226-134130 CLA
        // removed  261226-134130 CLA
        var (picture, scale, least) = (real, 1f, (float)OverlayStyle.SmallestText / OverlayStyle.SizeOf(valuePixels, settings.TextSize));
        for (var pass = 0; pass < 3 && scale > least && Fits(picture) is < 1 and var fits; pass++)
        {
            // scale *= Math.Min((float)width / picture.List.Width, (float)height / picture.List.Height) * 0.995f;  // 261226-134130 CLA
            // removed  261226-134130 CLA
            scale = Math.Max(least, scale * fits * 0.995f);
            var smaller = settings.Copy();
            (smaller.Width, smaller.Height) = ((int)(settings.Width * scale), (int)(settings.Height * scale));
            // picture = Compose(ui, race, overlay, smaller, look, valuePixels * scale) with { Scale = scale };  // 261226-134130 CLA
            picture = Compose(ui, race, overlay, smaller, look, valuePixels * scale, others);  // 261226-160929 CLA
        }
        // return picture;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        if (Fits(picture) is < 1 and var rest)
        {
            var copy = new DisplayList();
            copy.Begin(Math.Max(1, (int)(picture.List.Width * rest)), Math.Max(1, (int)(picture.List.Height * rest)), Rgba.Transparent);
            Shrink(ui, picture.List, copy, 0, 0, rest);
            picture = picture with { List = copy, Shrunk = rest };
        }
        return picture with { Scale = (float)picture.List.Width / real.List.Width };

        float Fits(OverlayPicture picture) => Math.Min((float)width / picture.List.Width, (float)height / picture.List.Height);
    }

    /// <summary>Puts a much smaller copy into a list. Text that would be too small to read becomes a bar of the same length.</summary>
    public static void Shrink(Ui ui, DisplayList from, DisplayList to, int x, int y, float scale)
    {
        const int readable = 8;
        var before = to.Clip;
        to.Fill(Small(new Box(0, 0, from.Width, from.Height)), from.Background);
        foreach (ref readonly var command in from.Commands)
        {
            to.Clip = before.Intersect(Small(command.Clip));
            var box = Small(command.Box);
            switch (command.Kind)
            {
                case DrawKind.Fill: to.Fill(box, command.Color, command.Size * scale); break;
                case DrawKind.Stroke: to.Stroke(box, command.Color, 1, command.Size * scale); break;
                case DrawKind.Shape: to.Shape(box, command.Resource, command.Color, command.Size); break;
                case DrawKind.Trace:
                    // var values = from.ValuesOf(command);  // 261226-153942 CLA
                    var closer = from.CurveOf(command).ToArray();  // 261226-153942 CLA
                    // var fewer = new byte[box.Width];  // 261226-134130 CLA
                    // removed  261226-153942 CLA
                    // for (var i = 0; i < fewer.Length; i++) fewer[i] = values[i * values.Length / fewer.Length];  // 261226-134130 CLA
                    for (var i = 0; i < closer.Length; i++) closer[i] = new CurvePoint(closer[i].X * scale, closer[i].Y);  // 261226-153942 CLA
                    // to.Trace(box, fewer, command.Size > 0 ? Math.Max(1, command.Size * scale) : 0, command.Color);  // 261226-153942 CLA
                    to.Trace(box, closer, command.Size > 0 ? Math.Max(1, command.Size * scale) : 0, command.Color);  // 261226-153942 CLA
                    break;
                case DrawKind.Line: to.Line(x + (command.X0 * scale), y + (command.Y0 * scale), x + (command.X1 * scale), y + (command.Y1 * scale), Math.Max(0.7f, command.Size * scale), command.Color); break;
                case DrawKind.Path:
                    var points = from.PointsOf(command).ToArray();
                    for (var i = 0; i < points.Length; i++) points[i] = (points[i] + (i % 2 == 0 ? command.X0 : command.Y0)) * scale;
                    to.Path(points, Math.Max(0.7f, command.Size * scale), command.Color, x, y);
                    break;
                case DrawKind.Text:
                    var font = ui.Fonts.ById(command.Resource);
                    var text = from.TextOf(command);
                    if (font.Size * scale >= readable) to.Text(box, text, ui.Fonts.Get(font.Family, font.Weight, (int)(font.Size * scale)), command.Color, command.Align);
                    else to.Fill(Bar(box, (int)MathF.Round(font.Measure(text) * scale), Math.Max(1, (int)MathF.Round(font.CapHeight * scale * 0.8f)), command.Align), command.Color.WithAlpha(0.65f));
                    break;
            }
        }
        to.Clip = before;

        Box Small(Box box)
        {
            var left = x + (int)MathF.Round(box.X * scale);
            var top = y + (int)MathF.Round(box.Y * scale);
            return new Box(left, top, Math.Max(1, x + (int)MathF.Round(box.Right * scale) - left), Math.Max(1, y + (int)MathF.Round(box.Bottom * scale) - top));
        }
    }

    private static Box Bar(Box box, int width, int height, TextAlign align)
    {
        width = Math.Clamp(width, 1, box.Width);
        var x = align switch { TextAlign.Right => box.Right - width, TextAlign.Center => box.X + ((box.Width - width) / 2), _ => box.X };
        return new Box(x, box.Y + ((box.Height - height) / 2), width, height);
    }

    private static readonly int Road = Shapes.Add("M10 0 L14 0 L64 24 L-40 24 Z"), Edges = Shapes.Add("M9.8 0 L10 0 L-37 24 L-41 24 Z M14 0 L14.2 0 L65 24 L61 24 Z");

    /// <summary>A quiet picture of a road, because that is where overlays live: they must be readable on sky and asphalt.</summary>
    public static void Scenery(DisplayList list, Box box)
    {
        var before = list.Clip;
        list.Clip = before.Intersect(box);
        var horizon = box.Height * 42 / 100;
        var steps = Math.Max(8, horizon / 3);
        for (var i = 0; i < steps; i++)
        {
            var top = horizon * i / steps;
            list.Fill(new Box(box.X, box.Y + top, box.Width, (horizon * (i + 1) / steps) - top), Rgba.Rgb(0x3A4B5E).Mix(Rgba.Rgb(0x7C8B99), i / (float)(steps - 1)));
        }
        var ground = Box.FromEdges(box.X, box.Y + horizon, box.Right, box.Bottom);
        list.Fill(ground, Rgba.Rgb(0x35453A));
        list.Shape(ground, Road, Rgba.Rgb(0x3C4047));
        list.Shape(ground, Edges, Rgba.Rgb(0xA9AFB7));
        list.Clip = before;
    }

    /// <summary>A sentence in the middle of the scenery.</summary>
    public static void Say(Ui ui, Box stage, string text)
    {
        var width = Math.Min(stage.Width, (int)ui.Body.Measure(text) + ui.Px(32));
        var box = new Box(stage.X + ((stage.Width - width) / 2), stage.Y + ((stage.Height - ui.Px(36)) / 2), width, ui.Px(36));
        ui.List.Fill(box, UiTheme.Window.WithAlpha(0.8f), ui.Px(6));
        ui.List.Text(box, text, ui.Body, UiTheme.Text, TextAlign.Center);
    }
}

/// <param name="Style">Where the columns are.</param>
/// <param name="Scale">1 = as on the driver's screen.</param>
public sealed record OverlayPicture(OverlayStyle Style, DisplayList List, float Scale = 1)
{
    /// <summary>It is a smaller copy: a pixel of the style is so many pixels of the picture.</summary>
    public float Shrunk { get; init; } = 1;

    /// <summary>It draws nothing at this moment, for example an alert.</summary>
    public bool Empty => List.Count == 0;
}
