using Wsr.Core.Drawing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>Faster to the left, slower to the right, the number in the middle. Steps of five hundredths: smaller ones only flicker.</summary>
public sealed class DeltaOverlay : Overlay
{
    private const float Step = 0.05f;
    private static readonly string[] Days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    public override OverlaySpec Spec { get; } = new()
    {
        // Id = "delta", Title = "Delta", Purpose = "Are you faster or slower than your best lap?", Rate = 5, FreeSize = (230, 24), Least = (0.5f, 0.85f),  // 261226-201731 CLA
        Id = "delta", Title = "Delta", Purpose = "Are you faster or slower than your best lap?", Rate = 5, HoldsWhenBusy = false, FreeSize = (230, 24), Least = (0.5f, 0.85f), DrawsPanel = true,  // 270101-164026 CLA
        Options =
        [
            // new ChoiceOption("against", "Compare with", "With ~ no lap counts yet, so it is the fastest one that does not.", "session",  // 261226-160929 CLA
            new ChoiceOption("against", "Compare with", "With ~ no lap counts yet, so it is the fastest one that does not, or the one on which you came out of the pits.", "session",  // 261226-160929 CLA
                // [("session", "Your best lap of this session"), ("ever", "Your best lap here in this car"), ("last", "Your last lap"), ("class", "The best lap of your class"), ("target", "The target lap")]),  // 261226-174142 CLA
                [("session", "Your best lap of this session"), ("optimum", "Your optimum of this session"), ("ever", "Your best lap here in this car"), ("last", "Your last lap"), ("class", "The best lap of your class"), ("target", "The target lap")]),  // 261226-174142 CLA
            new NumberOption("range", "Full bar at", "", 1, 0.25f, 5, 0.25f, "s"),
            BarThickness.Own,
            new SwitchOption("number", "The number", "Without it the two sides meet in the middle.", true),
            new SwitchOption("lap", "The lap time it will be", "If you drive the rest like the lap you compare with.", false),
            new SwitchOption("last-race", "You against your last race here", "In races of the same length: how far ahead of it you are at the same lap.", false),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.Size.Width, style.Size.Height + (style.Switch("lap") ? style.RowHeight : 0) + (style.Switch("last-race") ? style.RowHeight : 0));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        // var against = style.Choice("against") switch { "ever" => DeltaAgainst.AllTimeBest, "last" => DeltaAgainst.LastLap, "class" => DeltaAgainst.ClassBest, "target" => DeltaAgainst.Target, _ => DeltaAgainst.SessionBest };  // 261226-174142 CLA
        var against = style.Choice("against") switch { "ever" => DeltaAgainst.AllTimeBest, "last" => DeltaAgainst.LastLap, "optimum" => DeltaAgainst.Optimum, "class" => DeltaAgainst.ClassBest, "target" => DeltaAgainst.Target, _ => DeltaAgainst.SessionBest };  // 261226-174142 CLA
        // Whoever knows how far he is behind it at every place of the road knows the whole lap: a bought one is not for viewers.
        if (against == DeltaAgainst.Target && context.ForViewers && race.Target.Lap is { Bought: true }) against = DeltaAgainst.SessionBest;
        var bar = new Box(0, 0, list.Width, style.Size.Height);
        // if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), style.Theme.Glass);  // 261226-160929 CLA
        var whole = new Box(0, 0, list.Width, list.Height);  // 261226-201731 CLA
        // Without the number and without lines below it nothing needs the rest of the window.
        if (!style.IsGuest) list.Fill(whole == bar && !style.Switch("number") && !race.FeelsFirst ? BarThickness.Ground(BarThickness.Of(style, bar), bar) : whole, style.Panel);
        if (race.FeelsFirst)
        {
            const string first = "FIRST SAY HOW IT FEELS";
            list.Text(bar, style.Label.Measure(first) <= bar.Width ? first : "LATER", style.Label, style.Theme.Label, TextAlign.Center);
            return;
        }
        Bar(style, list, bar, MathF.Round(race.Delta.Against(against) / Step, MidpointRounding.AwayFromZero) * Step, race.Delta.IsStandIn(against));
        var line = new Box(2 * style.Unit, bar.Bottom, list.Width - (4 * style.Unit), style.RowHeight);
        if (style.Switch("lap"))
        {
            Span<char> buffer = stackalloc char[12];
            var lap = race.Delta.Predicted(against);
            list.Text(line, "LAP", style.Label, style.Theme.Label);
            list.Text(line, Format.LapTime(buffer, lap, 1), style.Value, lap > 0 ? style.Theme.Key : style.Theme.Off, TextAlign.Right);
            line = line.Offset(0, line.Height);
        }
        if (style.Switch("last-race")) LastRace(race, style, list, line);
    }

    /// <param name="isAbout">He is compared with another lap than he has asked for.</param>
    private static void Bar(OverlayStyle style, DisplayList list, Box bar, float delta, bool isAbout)
    {
        var theme = style.Theme;
        // The number is as large as its bar allows, and leaves half of the width to the two sides.
        var widest = isAbout ? "~+00.00" : "+00.00";
        var font = style.Sized(Math.Min(bar.Height * 0.76f, bar.Width / 2f * style.Key.Size / style.Key.Measure(widest)), 600);
        var hasNumber = style.Switch("number");
        // var middle = (int)MathF.Ceiling(font.Measure(widest)) + (2 * style.Unit);  // 261226-201731 CLA
        var middle = hasNumber ? (int)MathF.Ceiling(font.Measure(widest)) + (2 * style.Unit) : style.Unit;  // 261226-201731 CLA
        middle = Math.Min(middle + ((bar.Width - middle) % 2), bar.Width);
        var side = (bar.Width - middle) / 2;
        var thin = BarThickness.Of(style, bar);
        var room = thin == bar ? bar.Inset(0, style.IsGuest ? 0 : style.Unit) : thin;
        // Inside of another overlay that one has the air around it.
        // var room = bar.Inset(0, style.Unit);  // 261226-174142 CLA
        var edge = style.IsGuest ? 0 : style.Unit;  // 261226-201731 CLA
        // var (left, right) = (room with { X = style.Unit, Width = side - style.Unit }, room with { X = bar.Width - side, Width = side - style.Unit });  // 261226-160929 CLA
        var (left, right) = (room with { X = edge, Width = side - edge }, room with { X = bar.Width - side, Width = side - edge });  // 261226-160929 CLA
        list.Fill(left, theme.PanelAlt);
        list.Fill(right, theme.PanelAlt);
        var color = theme.ForDelta(delta, Step / 2);
        var length = float.IsNaN(delta) ? 0 : (int)MathF.Round(Math.Min(1, MathF.Abs(delta) / style.Number("range")) * left.Width);
        if (length > 0) list.Fill(delta < 0 ? Box.FromEdges(left.Right - length, left.Y, left.Right, left.Bottom) : right with { Width = length }, color);
        if (!hasNumber)
        {
            // Where neither side begins he would not see that it is even.
            list.Fill(new Box(side, room.Y, middle, room.Height), theme.Label);
            return;
        }
        Span<char> buffer = stackalloc char[14], number = stackalloc char[12];
        var text = Format.Signed(number, delta, 2);
        list.Text(new Box(side, bar.Y, middle, bar.Height), isAbout && !float.IsNaN(delta) ? Format.Line(buffer, $"~{text}") : text, font, float.IsNaN(delta) ? theme.Off : color, TextAlign.Center);
    }

    /// <summary>"14 s ahead of Tuesday" says more than a date.</summary>
    private static void LastRace(RaceState race, OverlayStyle style, DisplayList list, Box line)
    {
        var (theme, ahead) = (style.Theme, race.Delta.AgainstLastRace);
        if (!ahead.IsKnown || race.Delta.LastRaceAt is not { } at)
        {
            list.Text(line, "LAST RACE", style.Label, theme.Label);
            list.Text(line, Format.Missing, style.Value, theme.Off, TextAlign.Right);
            return;
        }
        Span<char> buffer = stackalloc char[48], number = stackalloc char[12];
        var seconds = MathF.Round(ahead.Value);
        var day = (DateTime.Today - at.LocalDateTime.Date).Days switch { 1 => "yesterday", > 1 and < 7 => Days[(int)at.LocalDateTime.DayOfWeek], _ => "your last race" };
        list.Text(line, Format.Line(buffer, $"{Format.Number(number, MathF.Abs(seconds))} s {(seconds < 0 ? "behind" : "ahead of")} {day}"), style.Value, theme.ForDelta(-seconds, 0.5f));
    }
}
