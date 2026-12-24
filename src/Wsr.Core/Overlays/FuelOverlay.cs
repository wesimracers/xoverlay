using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Do I make it, and what do I put in? The laps in the tank are the largest number of all overlays. LMU cars with virtual
/// energy have a second line of the same shape: the one that ends first is large and has an arrow, the other one is dimmed.
/// Below, one sentence says what follows from the numbers.
/// </summary>
public sealed class FuelOverlay : Overlay
{
    public override OverlaySpec Spec { get; } = new()
    {
        Id = "fuel", Title = "Fuel", Purpose = "Do you make it to the finish, and what do you put in?", Rate = 1, OnByDefault = true, Audience = Audience.NotRivals,
        Columns =
        [
            new("resource", "", "Fuel or energy, with an arrow at what ends first", 5, Align: TextAlign.Left, Only: Sim.LeMansUltimate),
            new("left", "LAPS", "Laps you can still drive", 6.4f),
            new("to-go", "TO GO", "Laps to the finish", 5.6f),
            new("add", "ADD", "What to add at the next stop", 6),
            new("last", "LAST", "Used on the last lap", 5.2f),
            new("average", "AVG", "Used per lap, the number every plan is made with", 5.2f),
            new("level", "TANK", "What is in the tank", 6, OnByDefault: false),
            new("used", "USED", "Used in this session", 6, OnByDefault: false),
        ],
        Options =
        [
            new SwitchOption("outlook", "Outlook", "One sentence below: how much is missing or to spare, and the last lap for a stop.", true),
            new SwitchOption("headers", "Column headers", "", true),
        ],
    };

    private static int NumberHeight(OverlayStyle style) => (style.Hero.CapHeight + (3 * style.Unit)) / 2 * 2;

    /// <summary>Two lines wherever a car can have virtual energy. It shows its first value only when it is on track, and then the window must not grow.</summary>
    private static int Lines(RaceState race) =>
        race.Energy.Available || (race.Info.Sim == Sim.LeMansUltimate && (race.Info.Driver(race.Me) is not { } driver || ClassPlates.For(driver, PlateStyle.RealPlates, 1).Code is "HY" or "GT3")) ? 2 : 1;

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.TableWidth, (style.Switch("headers") ? style.HeaderHeight : 0) + (Lines(context.Race) * NumberHeight(style)) + (style.Switch("outlook") ? style.RowHeight : 0));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var y = 0;
        var limiting = race.Energy.Limiting ? race.Energy : race.Fuel;
        if (style.Switch("headers"))
        {
            Headers(style, list, race.Finish, limiting);
            y = style.HeaderHeight;
        }
        var room = (list.Height - y - (style.Switch("outlook") ? style.RowHeight : 0)) / NumberHeight(style);
        if (room >= 2)
        {
            Numbers(style, list, y, race.Fuel, isFirst: limiting == race.Fuel, isPair: race.Energy.Available);
            y += NumberHeight(style);
            Numbers(style, list, y, race.Energy, isFirst: limiting == race.Energy, isPair: race.Energy.Available);
        }
        else Numbers(style, list, y, limiting, isFirst: true, isPair: race.Energy.Available);
        if (style.Switch("outlook")) Outlook(style, list, race, limiting);
    }

    /// <summary>"TO GO +1": planned for one lap more than is likely, because the extra lap costs a second and running dry the race.</summary>
    private static void Headers(OverlayStyle style, DisplayList list, RaceFinish finish, ResourcePlan limiting)
    {
        Span<char> buffer = stackalloc char[24], number = stackalloc char[12];
        var more = finish.LapsTotal > 0 && !float.IsNaN(limiting.Margin) ? finish.LapsTotalSafe - finish.LapsTotal : 0;
        foreach (var column in style.Columns)
            TableParts.Header(list, style, column, 0, column.Spec.Id switch
            {
                "to-go" when more > 0 => TableParts.Join(buffer, "TO GO +", Format.Whole(number, more)),
                "add" when limiting.ToAddIsFullTank => "FILL UP",
                _ => column.Header,
            });
    }

    /// <param name="isPair">There are two of them, so it is worth saying which one ends first.</param>
    private static void Numbers(OverlayStyle style, DisplayList list, int y, ResourcePlan plan, bool isFirst, bool isPair)
    {
        var (theme, isFuel) = (style.Theme, plan.Kind == ResourceKind.Fuel);
        var bright = isFirst ? theme.Key : theme.Label;
        var quiet = isFirst ? theme.Text : theme.Label;
        var trust = plan.LapsKnown == 0 ? Trust.Estimated : Trust.Measured;
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, NumberHeight(style));
            switch (column.Spec.Id)
            {
                case "resource":
                    list.Text(cell, isFuel ? "FUEL" : "NRG", style.Label, plan.Available && isFirst ? theme.Key : theme.Label);
                    var size = style.Label.CapHeight + 2;
                    if (isPair && isFirst) list.Shape(new Box(cell.Right - size, cell.Y + ((cell.Height - size) / 2), size, size), Shapes.ChevronRight, theme.Key);
                    break;
                case "left": Laps(style, list, cell, plan.LapsLeft, trust, bright, isFirst ? style.Hero : style.Key); break;
                case "to-go": Laps(style, list, cell, plan.LapsLeft - plan.Margin, Trust.Measured, bright, style.Key); break;
                case "add": Add(style, list, cell, plan, bright); break;
                case "last": Use(plan.LastLap, Trust.Measured); break;
                case "average": Use(plan.PerLap, trust); break;
                case "level": Amount(plan.Level); break;
                case "used": Amount(plan.Used); break;
            }

            void Use(float amount, Trust known)
            {
                Span<char> text = stackalloc char[16];
                TableParts.Value(list, style, cell, Format.Number(text, InUnits(style, plan, amount), isFuel && !style.Units.Metric ? 3 : 2), float.IsNaN(amount) ? Trust.Unknown : known, quiet);
            }

            void Amount(float amount) => WithUnit(style, list, cell, InUnits(style, plan, amount), 1, Unit(style, plan), quiet, style.Value);
        }
    }

    private static string Unit(OverlayStyle style, ResourcePlan plan) => plan.Kind == ResourceKind.Fuel ? style.Units.VolumeUnit : "%";

    private static void Laps(OverlayStyle style, DisplayList list, Box cell, float laps, Trust trust, Rgba color, SizedFont font)
    {
        Span<char> buffer = stackalloc char[16];
        TableParts.Value(list, style, cell, Format.Number(buffer, laps, 1), float.IsNaN(laps) ? Trust.Unknown : trust, color, font);
    }

    /// <summary>Rounded up. A game that counts in gallons takes tenths of them.</summary>
    private static void Add(OverlayStyle style, DisplayList list, Box cell, ResourcePlan plan, Rgba color)
    {
        if (float.IsNaN(plan.ToAdd)) return;
        var isGallons = plan.Kind == ResourceKind.Fuel && !style.Units.Metric;
        var amount = isGallons ? MathF.Ceiling((style.Units.Volume(plan.ToAdd) * 10) - 0.01f) / 10 : plan.ToAdd;
        WithUnit(style, list, cell, amount, isGallons ? 1 : 0, Unit(style, plan), plan.ToAdd > 0 ? color : style.Theme.Label, style.Key);
    }

    /// <summary>The unit is small and quiet, at the right edge, so that numbers stand below each other.</summary>
    private static void WithUnit(OverlayStyle style, DisplayList list, Box cell, float amount, int decimals, string unit, Rgba color, SizedFont font)
    {
        Span<char> buffer = stackalloc char[16];
        var width = (int)MathF.Ceiling(style.Label.Measure(unit));
        if (!float.IsNaN(amount)) list.Text(cell, unit, style.Label, style.Theme.Label, TextAlign.Right);
        TableParts.Value(list, style, cell with { Width = cell.Width - width - (style.Unit / 2) }, Format.Number(buffer, amount, decimals), float.IsNaN(amount) ? Trust.Unknown : Trust.Measured, color, font);
    }

    // ---- the sentence ----

    /// <summary>
    /// Exactly one thing: what saving costs while the driver saves; else what is missing or to spare at the finish; else the
    /// last lap on which he can stop. At the right a sign when tyres cost no time.
    /// </summary>
    private static void Outlook(OverlayStyle style, DisplayList list, RaceState race, ResourcePlan plan)
    {
        var line = new Line(style, list);
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[24], number = stackalloc char[16], other = stackalloc char[16];
        if (race.Strategy.FreeTyres > 0)
        {
            var size = style.Label.CapHeight + style.Unit;
            var text = TableParts.Join(buffer, Format.Whole(number, race.Strategy.FreeTyres), " FREE");
            line.End(text, theme.Text);
            line.EndSign(Shapes.Tyre, size, theme.Text);
        }
        if (race.Strategy.Saving is { } bill)
        {
            line.Word("SAVING");
            line.Number(TableParts.Join(buffer, Format.Signed(number, bill.SoFar, 0), " s"), bill.Trust, bill.SoFar > bill.ExtraStop ? theme.Loss : theme.Key);
            line.Word("STOP");
            line.Number(TableParts.Join(buffer, Format.Number(number, bill.ExtraStop), " s"), bill.Trust, theme.Key);
            return;
        }
        var trust = plan.LapsKnown == 0 ? Trust.Estimated : Trust.Measured;
        if (float.IsNaN(plan.Margin))
        {
            // Outside of a race the only plan is the next one.
            var laps = plan.Capacity / plan.PerLap;
            if (race.Session.IsRace || float.IsNaN(laps)) return;
            line.Word("FULL TANK");
            line.Number(Format.Number(number, MathF.Floor(laps)), trust, theme.Key, "LAPS");
            return;
        }
        if (race.Finish.Finished) return;
        if (plan.Margin >= 0)
        {
            if (plan.Margin < 1) line.Tag("TIGHT", theme.Caution, theme.Panel);
            line.Number(Format.Number(number, plan.Margin, 1), trust, theme.Key, "LAPS TO SPARE");
            return;
        }
        // The last lap that he can finish with what he has. While the crew fills up it moves on by itself.
        var lap = (int)(race.Frame.Cars[race.Me].RaceDistance + plan.LapsLeft);
        var isGallons = plan.Kind == ResourceKind.Fuel && !style.Units.Metric;
        if (!float.IsNaN(plan.SaveTarget))
        {
            var missing = Format.Number(number, InUnits(style, plan, -plan.Margin * plan.PerLap), 1);
            line.Tag(TableParts.Join(buffer, "SHORT ", TableParts.Join(other, missing, isGallons ? " gal" : plan.Kind == ResourceKind.Fuel ? " L" : " %")), theme.Critical, Rgba.White);
            line.Word("TARGET");
            line.Number(Format.Number(number, InUnits(style, plan, plan.SaveTarget), isGallons ? 3 : 2), trust, theme.Key);
        }
        else if (lap > race.Frame.Cars[race.Me].Lap)
        {
            line.Word("STOP BY");
            line.Number(Format.With(buffer, 'L', Format.Whole(number, lap)), trust, theme.Key);
        }
        else if (!race.Pits[race.Me].InLane) line.Tag("STOP THIS LAP", theme.Critical, Rgba.White);
        // Tyres that are gone before the tank is empty decide the stop.
        if (race.Tyres.LapsLeft is not { IsKnown: true, Value: var worn } || !(worn < plan.LapsLeft)) return;
        line.Word("TYRES");
        line.Number(Format.With(buffer, 'L', Format.Whole(number, (int)(race.Frame.Cars[race.Me].RaceDistance + worn))), race.Tyres.LapsLeft.Trust, theme.Key);
        line.Sign(Shapes.ChevronRight, theme.Key);
    }

    private static float InUnits(OverlayStyle style, ResourcePlan plan, float amount) => plan.Kind == ResourceKind.Fuel ? style.Units.Volume(amount) : amount;

    /// <summary>Writes from the left, and signs from the right.</summary>
    private ref struct Line(OverlayStyle style, DisplayList list)
    {
        private readonly int _y = list.Height - style.RowHeight;
        private int _x = style.BarWidth + style.Unit, _right = list.Width - (2 * style.Unit);

        public void Word(string text) => Write(text, style.Label, style.Theme.Label, style.Unit);

        public void Number(scoped ReadOnlySpan<char> text, Trust trust, Rgba color, string unit = "")
        {
            if (trust == Trust.Estimated) Write("~", style.Value, style.Theme.Label, 0);
            Write(text, style.ValueBold, style.Theme.ForTrust(trust, color), unit.Length > 0 ? style.Unit : 3 * style.Unit);
            if (unit.Length > 0) Write(unit, style.Label, style.Theme.Label, 3 * style.Unit);
        }

        public void Tag(scoped ReadOnlySpan<char> text, Rgba fill, Rgba ink)
        {
            var width = (int)MathF.Ceiling(style.Label.Measure(text)) + (3 * style.Unit);
            TableParts.Tag(list, style, new Box(_x, _y, width, style.RowHeight), text, fill, ink);
            _x += width + (2 * style.Unit);
        }

        public void Sign(int shape, Rgba color)
        {
            var size = style.Label.CapHeight + 2;
            list.Shape(new Box(_x - (2 * style.Unit), _y + ((style.RowHeight - size) / 2), size, size), shape, color);
        }

        public void End(scoped ReadOnlySpan<char> text, Rgba color)
        {
            list.Text(new Box(_x, _y, _right - _x, style.RowHeight), text, style.Label, color, TextAlign.Right);
            _right -= (int)MathF.Ceiling(style.Label.Measure(text)) + style.Unit;
        }

        public void EndSign(int shape, int size, Rgba color)
        {
            list.Shape(new Box(_right - size, _y + ((style.RowHeight - size) / 2), size, size), shape, color);
            _right -= size + (2 * style.Unit);
        }

        private void Write(scoped ReadOnlySpan<char> text, SizedFont font, Rgba color, int space)
        {
            var width = (int)MathF.Ceiling(font.Measure(text));
            if (_x + width > _right) return;
            list.Text(new Box(_x, _y, width + 1, style.RowHeight), text, font, color);
            _x += width + space;
        }
    }
}
