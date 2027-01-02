using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Do I make it, and what do I put in? All numbers have one size. LMU cars with virtual energy have a second line of the same
/// shape: the one that ends first is bright and has an arrow, the other one is dimmed.
/// Below, one sentence says what follows from the numbers.
/// </summary>
public sealed class FuelOverlay : Overlay
{
    /// <summary>Laps by which the other one must be shorter before the arrow changes, and by which the last lap for a stop must be safe before it moves on. Fuel burns unevenly round the lap.</summary>
    private const float Play = 0.1f;
    /// <summary>Seconds for which another sentence must be right before it takes over.</summary>
    private const double Calm = 3;
    /// <summary>Litres, or percent of energy: less than this is 0.0 on the screen.</summary>
    private const float Drop = 0.05f;

    private enum Sentence : byte { Nothing, FullTank, Spare, Tight, ShortForOneMore, Short, StopBy, StopThisLap }

    private RaceState? _race;
    private int _epoch, _stopBy;
    private bool _energyFirst;
    private float _play;
    private Steady<byte> _sentence;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "fuel", Title = "Fuel", Purpose = "Do you make it to the finish, and what do you put in?", Rate = 1, OnByDefault = true, Audience = Audience.NotRivals,
        Columns =
        [
            new("resource", "", "Fuel or energy (an arrow: this one ends first)", 4.4f, Align: TextAlign.Left, Only: Sim.LeMansUltimate),
            // new("left", "LAPS LEFT", "Laps you can still drive", 7.4f),  // 261227-120102 CLA
            new("left", "LAPS LEFT", "Laps you can still drive", 5.9f),  // 261227-120102 CLA
            new("to-go", "TO GO", "Laps to the finish (+1: planned for one more than is likely)", 5.9f) { More = static info => TableParts.IsLong(info) ? 0.7f : 0 },
            new("add", "ADD", "What to add at the next stop (LMU: what to set in its pit menu)", 5.6f),
            // new("last", "LAST", "Used on the last lap", 4.6f),  // 261227-120102 CLA
            new("last", "LAST", "Used on the last lap", 5.6f),  // 261227-120102 CLA
            // new("average", "AVG", "Used per lap (every plan is made with it)", 4.6f),  // 261227-120102 CLA
            new("average", "AVG", "Used per lap (every plan is made with it)", 5.6f),  // 261227-120102 CLA
            // new("level", "TANK", "What is in the tank", 5.6f, OnByDefault: false),  // 261227-120102 CLA
            new("level", "TANK", "What is in the tank", 6.8f, OnByDefault: false),  // 261227-120102 CLA
            // new("used", "USED", "Used in this session", 6, OnByDefault: false),  // 261227-120102 CLA
            new("used", "USED", "Used in this session", 7.3f, OnByDefault: false),  // 261227-120102 CLA
        ],
        Options =
        [
            // Whoever drives watches the laps in the tank and makes his own plan. What follows from it the engineer says when he is asked.
            new SwitchOption("outlook", "Outlook", "One more line below: how much is missing or to spare, and the last lap for a stop.", false),
            new SwitchOption("headers", "Column headers", "", true),
        ],
    };

    /// <summary>A line of numbers without the air that the driver has given it.</summary>
    // private static int Lowest(OverlayStyle style) => (style.Hero.CapHeight + (3 * style.Unit)) / 2 * 2;  // 261227-120102 CLA
    private static int Lowest(OverlayStyle style) => style.ValueHeight;  // 261227-120102 CLA

    private static int NumberHeight(OverlayStyle style) => style.Raised(Lowest(style));

    /// <summary>Two lines wherever a car can have virtual energy. It shows its first value only when it is on track, and then the window must not grow.</summary>
    private static int Lines(RaceState race) =>
        race.Energy.Available || (race.Info.Sim == Sim.LeMansUltimate && (race.Info.Driver(race.Me) is not { } driver || ClassPlates.For(driver, PlateStyle.RealPlates, 1).Code is "HY" or "GT3")) ? 2 : 1;

    public override bool HasData(OverlayContext context) => !context.Race.IsFilm;

    /// <summary>However few columns the driver keeps, the warnings below them have room.</summary>
    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (Math.Max(style.TableWidth, style.Switch("outlook") ? (int)style.Label.Measure("SHORT ~99.9 gal") + (7 * style.Unit) : 0),
            style.Raised((style.Switch("headers") ? style.LabelHeight : 0) + (Lines(context.Race) * Lowest(style)) + (style.Switch("outlook") ? style.ValueHeight : 0)));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var y = 0;
        var limiting = race.Scarcer;
        Compare(race);
        if (style.Switch("headers"))
        {
            Headers(style, list, race, limiting);
            y = style.HeaderHeight;
        }
        var room = (list.Height - y - (style.Switch("outlook") ? style.RowHeight : 0)) / NumberHeight(style);
        var isPair = race.Energy.Available && !float.IsNaN(race.Energy.LapsLeft - race.Fuel.LapsLeft);
        if (room >= 2)
        {
            Numbers(style, list, y, race, race.Fuel, isFirst: !_energyFirst, isPair);
            y += NumberHeight(style);
            Numbers(style, list, y, race, race.Energy, isFirst: _energyFirst, isPair);
        }
        else Numbers(style, list, y, race, limiting, isFirst: true, isPair);
        if (style.Switch("outlook")) Outlook(style, list, race, limiting);
    }

    /// <summary>Which one ends first? Many cars have just as much fuel as energy: then the large number must not jump between two lines.</summary>
    private void Compare(RaceState race)
    {
        if (!ReferenceEquals(race, _race) || race.Epoch != _epoch) (_race, _epoch, _stopBy, _energyFirst, _play, _sentence) = (race, race.Epoch, 0, false, 0, default);
        var more = race.Energy.LapsLeft - race.Fuel.LapsLeft;
        _energyFirst = race.Energy.Available && (float.IsNaN(more) ? race.Energy.Limiting : more < (_energyFirst ? _play : -_play));
        if (!float.IsNaN(more)) _play = Play;
    }

    /// <summary>"TO GO +1": planned for one lap more than is likely, because the extra lap costs a second and running dry the race.</summary>
    private static void Headers(OverlayStyle style, DisplayList list, RaceState race, ResourcePlan limiting)
    {
        Span<char> buffer = stackalloc char[24];
        var (finish, isPlanned, isLevel) = (race.Finish, Planned(race, limiting) > 0, race.Info.Sim.FillsUpTo());
        var more = finish.LapsTotal > 0 && !float.IsNaN(limiting.Margin) ? finish.LapsTotalSafe - finish.LapsTotal : 0;
        foreach (var column in style.Columns)
            TableParts.Header(list, style, column, 0, column.Spec.Id switch
            {
                "to-go" when more > 0 => Format.Line(buffer, $"TO GO +{more}"),
                "add" when isLevel => "SET TO",
                "add" when limiting.ToAddIsFullTank && !isPlanned => "FILL UP",
                _ => column.Header,
            });
    }

    /// <summary>What the strategist wants to have set for the next stop, NaN when he has said nothing. In the pits it is what is still missing that counts.</summary>
    private static float Planned(RaceState race, ResourcePlan plan)
    {
        if (race.Me < 0 || race.Pits[race.Me].IsIn || race.Strategy.Plan is not { Stops: [var stop, ..] }) return float.NaN;
        var (litres, percent) = stop.InMenuOf(race.Info.Sim);
        return (plan.Kind == ResourceKind.Fuel ? litres : percent) is > 0 and var amount ? amount : float.NaN;
    }

    /// <param name="isPair">Both are known, so it is worth saying which one ends first.</param>
    private static void Numbers(OverlayStyle style, DisplayList list, int y, RaceState race, ResourcePlan plan, bool isFirst, bool isPair)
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
                // case "left": Laps(style, list, cell, plan.LapsLeft, trust, bright, isFirst ? style.Hero : style.Key); break;  // 261227-120102 CLA
                case "left": Laps(style, list, cell, plan.LapsLeft, trust, bright, style.Key); break;  // 261227-120102 CLA
                case "to-go": Laps(style, list, cell, plan.LapsLeft - plan.Margin, Trust.Measured, bright, style.Key); break;
                case "add" when isFuel && race.FuelRatio is > 0 and var ratio: Ratio(ratio); break;
                case "add": Add(style, list, cell, plan, Planned(race, plan) is > 0 and var wanted ? wanted : plan.ToSet, trust, bright); break;
                case "last": Use(plan.LastLap, Trust.Measured); break;
                case "average": Use(plan.PerLap, trust); break;
                case "level": Amount(plan.Level); break;
                case "used": Amount(plan.Used); break;
            }

            // The menu takes no litres for a car with virtual energy.
            void Ratio(float litresPerPercent)
            {
                Span<char> text = stackalloc char[16];
                TableParts.Value(list, style, cell, Format.Number(text, litresPerPercent, 2), trust, quiet, style.Key);
            }

            void Use(float amount, Trust known)
            {
                Span<char> text = stackalloc char[16];
                // TableParts.Value(list, style, cell, Format.Number(text, InUnits(style, plan, amount), isFuel && !style.Units.Metric ? 3 : 2), float.IsNaN(amount) ? Trust.Unknown : known, quiet);  // 261227-120102 CLA
                TableParts.Value(list, style, cell, Format.Number(text, InUnits(style, plan, amount), isFuel && !style.Units.Metric ? 3 : 2), float.IsNaN(amount) ? Trust.Unknown : known, quiet, style.Key);  // 261227-120102 CLA
            }

            // void Amount(float amount) => WithUnit(style, list, cell, InUnits(style, plan, amount), 1, Unit(style, plan), Trust.Measured, quiet, style.Value);  // 261227-120102 CLA
            void Amount(float amount) => WithUnit(style, list, cell, InUnits(style, plan, amount), 1, Unit(style, plan), Trust.Measured, quiet, style.Key);  // 261227-120102 CLA
        }
    }

    private static string Unit(OverlayStyle style, ResourcePlan plan) => plan.Kind == ResourceKind.Fuel ? style.Units.VolumeUnit : "%";

    private static void Laps(OverlayStyle style, DisplayList list, Box cell, float laps, Trust trust, Rgba color, SizedFont font)
    {
        Span<char> buffer = stackalloc char[16];
        TableParts.Value(list, style, cell, Format.Number(buffer, laps, 1), float.IsNaN(laps) ? Trust.Unknown : trust, color, font);
    }

    private static void Add(OverlayStyle style, DisplayList list, Box cell, ResourcePlan plan, float amount, Trust trust, Rgba color)
    {
        var isFuel = plan.Kind == ResourceKind.Fuel;
        WithUnit(style, list, cell, isFuel ? style.Units.Refill(amount) : amount, isFuel ? style.Units.RefillDecimals : 0, Unit(style, plan), trust, amount > 0 ? color : style.Theme.Label, style.Key);
    }

    /// <summary>The unit is small and quiet, at the right edge, so that numbers stand below each other.</summary>
    private static void WithUnit(OverlayStyle style, DisplayList list, Box cell, float amount, int decimals, string unit, Trust trust, Rgba color, SizedFont font)
    {
        Span<char> buffer = stackalloc char[16];
        var width = (int)MathF.Ceiling(style.Label.Measure(unit));
        if (!float.IsNaN(amount)) list.Text(cell, unit, style.Label, style.Theme.Label, TextAlign.Right);
        TableParts.Value(list, style, cell with { Width = cell.Width - width - (style.Unit / 2) }, Format.Number(buffer, amount, decimals), float.IsNaN(amount) ? Trust.Unknown : trust, color, font);
    }

    // ---- the sentence ----

    /// <summary>The sentence, and at the right a sign when tyres cost no time.</summary>
    private void Outlook(OverlayStyle style, DisplayList list, RaceState race, ResourcePlan plan)
    {
        var line = new Line(style, list);
        Say(ref line, style, race, plan);
        Span<char> buffer = stackalloc char[16];
        if (race.Strategy.FreeTyres > 0) line.End(Shapes.Tyre, Format.Line(buffer, $"{race.Strategy.FreeTyres} FREE"));
    }

    /// <summary>
    /// Exactly one thing: what saving costs while the driver saves; else what is missing or to spare at the finish; else the
    /// last lap on which he can stop.
    /// </summary>
    private void Say(ref Line line, OverlayStyle style, RaceState race, ResourcePlan plan)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[24], number = stackalloc char[16];
        // While nobody knows what it costs, what is missing matters more.
        if (race.Strategy.Saving is { SoFar: not float.NaN } bill)
        {
            line.Word("SAVING");
            line.Number(Format.Line(buffer, $"{Format.Signed(number, bill.SoFar, 0)} s"), bill.Trust, bill.SoFar > bill.ExtraStop ? theme.Loss : theme.Key);
            line.Word("STOP");
            line.Number(Format.Line(buffer, $"{Format.Number(number, bill.ExtraStop)} s"), bill.Trust, theme.Key);
            return;
        }
        var trust = plan.LapsKnown == 0 ? Trust.Estimated : Trust.Measured;
        var stopBy = LastLapForAStop(race, plan);
        var right = Choose(race, plan, stopBy);
        // The last call does not wait, nothing is said about a car that is gone, and nobody is short of 0.0 litres.
        var isOver = (Sentence)_sentence.Value is Sentence.Short or Sentence.ShortForOneMore && right is Sentence.Tight or Sentence.Spare;
        _sentence.Take((byte)right, race.Now, isOver || right is Sentence.StopThisLap or Sentence.Nothing || _sentence.Value <= (byte)Sentence.FullTank ? 0 : Calm, out _);
        var unit = plan.Kind == ResourceKind.Energy ? " %" : style.Units.Metric ? " L" : " gal";
        var litres = _sentence.Value == (byte)Sentence.Short && race.Strategy.Plan is { Stops.Count: 0 } ? ToSave(race, plan) : Math.Max(0, -plan.Margin * plan.PerLap);
        var missing = Format.Line(buffer, $"SHORT {(trust == Trust.Estimated ? "~" : "")}{Format.Number(number, InUnits(style, plan, litres), 1)}{unit}");
        switch ((Sentence)_sentence.Value)
        {
            case Sentence.FullTank:
                line.Word("FULL TANK");
                line.Number(Format.Number(number, MathF.Floor(plan.Capacity / plan.PerLap)), trust, theme.Key, "LAPS");
                return;
            case Sentence.Spare or Sentence.Tight:
                if (_sentence.Value == (byte)Sentence.Tight) line.Tag("TIGHT", theme.Caution, theme.Panel);
                // As the driver would work it out from the numbers above.
                line.Number(Format.Number(number, Math.Max(0, Tenths(plan.LapsLeft) - Tenths(plan.LapsLeft - plan.Margin)), 1), trust, theme.Key, "LAPS TO SPARE");
                return;
            case Sentence.ShortForOneMore:
                line.Tag(missing, theme.Caution, theme.Panel);
                line.Word("FOR ONE MORE LAP");
                return;
            case Sentence.Short:
                line.Tag(missing, theme.Critical, Rgba.White);
                var target = plan.PerLap - race.Strategy.SavePerLap(plan);
                if (float.IsNaN(target)) return;
                line.Word("TARGET");
                line.Number(Format.Number(number, InUnits(style, plan, target), plan.Kind == ResourceKind.Fuel && !style.Units.Metric ? 3 : 2), trust, theme.Key);
                return;
            case Sentence.StopThisLap: line.Tag("STOP THIS LAP", theme.Critical, Rgba.White); break;
            case Sentence.StopBy:
                line.Word("STOP BY");
                line.Number(Format.Line(buffer, $"L{stopBy}"), trust, theme.Key);
                break;
            default: return;
        }
        // Tyres that are gone before the tank is empty decide the stop.
        if (race.Tyres.LapsLeft is not { IsKnown: true, Value: var worn } || !(worn < plan.LapsLeft)) return;
        line.Word("TYRES");
        line.First();
        line.Number(Format.Line(buffer, $"L{(int)(race.Frame.Cars[race.Me].RaceDistance + worn)}"), race.Tyres.LapsLeft.Trust, theme.Key);
    }

    private static Sentence Choose(RaceState race, ResourcePlan plan, int stopBy)
    {
        // Outside of a race the only plan is the next one.
        if (float.IsNaN(plan.Margin)) return race.Session.IsRace || float.IsNaN(plan.Capacity / plan.PerLap) ? Sentence.Nothing : Sentence.FullTank;
        if (race.Finish.Finished || race.Me < 0) return Sentence.Nothing;
        if (plan.Margin * plan.PerLap > -Drop) return plan.Margin < 1 ? Sentence.Tight : Sentence.Spare;
        var more = Math.Max(0, race.Finish.LapsTotalSafe - race.Finish.LapsTotal);
        // The numbers above are for the longest race that may still come, and leave the reserve alone. Whether that brings him in once more the strategist decides.
        if (race.Strategy.Plan is { Stops.Count: 0 }) return ToSave(race, plan) > Drop ? Sentence.Short : more > 0 ? Sentence.ShortForOneMore : Sentence.Tight;
        if (!float.IsNaN(plan.SaveTarget)) return plan.Margin + more >= 0 ? Sentence.ShortForOneMore : Sentence.Short;
        ref readonly var car = ref race.Frame.Cars[race.Me];
        // On the last lap nobody comes in any more.
        if (race.Finish.EndsWithThisLap) return Sentence.Short;
        // While the crew fills up the last lap moves on by itself.
        return stopBy > car.Lap ? Sentence.StopBy : race.Pits[race.Me].IsIn ? Sentence.Nothing : Sentence.StopThisLap;
    }

    /// <summary>All that has to be saved up to the flag: the amount that the engineer says.</summary>
    private static float ToSave(RaceState race, ResourcePlan plan) => race.Strategy.SavePerLap(plan) * race.Finish.LapsToGo;

    /// <summary>The last lap that he can drive to its end with what he has. It comes earlier at once, but later only when that is safe. The strategist may count on a drop of the reserve or on what is saved until then.</summary>
    private int LastLapForAStop(RaceState race, ResourcePlan plan)
    {
        if (race.Me < 0 || float.IsNaN(plan.LapsLeft)) return 0;
        var end = race.Frame.Cars[race.Me].RaceDistance + plan.LapsLeft;
        if (end < _stopBy || end >= _stopBy + 1 + Play) _stopBy = (int)end;
        return race.Strategy.Plan is { Stops: [var next, ..] } ? Math.Max(_stopBy, next.Lap) : _stopBy;
    }

    private static float InUnits(OverlayStyle style, ResourcePlan plan, float amount) => plan.Kind == ResourceKind.Fuel ? style.Units.Volume(amount) : amount;

    private static float Tenths(float value) => MathF.Round(value * 10, MidpointRounding.AwayFromZero) / 10;

    /// <summary>Writes from the left. What does not fit any more is left out.</summary>
    private ref struct Line(OverlayStyle style, DisplayList list)
    {
        private readonly int _y = list.Height - style.RowHeight, _right = list.Width - (2 * style.Unit);
        private int _x = style.BarWidth + style.Unit;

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

        /// <summary>The arrow for what ends first.</summary>
        public void First()
        {
            var size = style.Label.CapHeight + 2;
            list.Shape(new Box(_x, _y + ((style.RowHeight - size) / 2), size, size), Shapes.ChevronRight, style.Theme.Key);
            _x += size + style.Unit;
        }

        /// <summary>A sign with its word at the right end.</summary>
        public void End(int shape, scoped ReadOnlySpan<char> text)
        {
            var (size, width) = (style.Label.CapHeight + style.Unit, (int)MathF.Ceiling(style.Label.Measure(text)));
            var left = _right - width - style.Unit - size;
            if (left < _x) return;
            list.Shape(new Box(left, _y + ((style.RowHeight - size) / 2), size, size), shape, style.Theme.Text);
            list.Text(Box.FromEdges(left + size, _y, _right, _y + style.RowHeight), text, style.Label, style.Theme.Text, TextAlign.Right);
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
