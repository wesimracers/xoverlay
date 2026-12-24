using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>What is different between two setups, in steps and in words, the most important first.</summary>
internal static class SetupDifference
{
    public const string Fuel = "fuel", Tyres = "tyres", RearWing = "rear-wing";

    /// <param name="learned">Smallest step of a setting on this car as seen in its setups, NaN when unknown.</param>
    public static IReadOnlyList<SettingChange> Between(SetupSheet from, SetupSheet to, CarFacts? car, Func<string, float>? learned = null)
    {
        var (before, after) = (SetupReader.Read(from), SetupReader.Read(to));
        var sameFuel = SetupReader.SameFuel(before, after);
        var found = new List<(SetupLine Line, SettingChange Change)>();
        foreach (var path in before.PathsWith(after))
        {
            var (one, two) = (before[path], after[path]);
            var line = two ?? one!;
            if (IsWorthTelling(line) && !SetupReader.Same(one, two, sameFuel)) found.Add((line, ChangeOf(line, one, two, car, learned)));
        }
        return [.. found.Where(pair => !IsRepeated(pair, found)).Select(pair => (pair.Line, Change: Joined(pair, found)))
            .OrderBy(pair => pair.Line.Meaning.Kind switch { LineKind.Reading => 2, LineKind.Drive => 1, _ => 0 }).ThenBy(pair => OrderOf(pair.Line.Meaning, car)).Select(pair => pair.Change)];
    }

    /// <summary>Somebody has changed it: no reading, and no choice for the drive like fuel and tyres.</summary>
    public static bool IsSetting(SettingChange change) => !change.IsReading && change.SettingId is not (Fuel or Tyres);

    /// <summary>Shown to the driver, but never recommended and never told to an AI.</summary>
    public static bool IsPressure(SettingChange change) => change.SettingId.EndsWith("tyre-pressure", StringComparison.Ordinal);

    /// <summary>
    /// How much such a change can do to the lap time, in percent, as a standard deviation. One step of most settings is lost
    /// in the noise, a step of wing is not. Two setups made by different people are not further apart than half a percent.
    /// </summary>
    public static double ExpectedGain(IEnumerable<SettingChange> changes)
    {
        const double step = 0.1, wing = 0.25, least = 0.15, most = 0.5;
        var sum = changes.Where(IsSetting).Sum(change =>
        {
            var size = (change.SettingId == RearWing ? wing : step) * (float.IsNaN(change.Steps) ? 2 : Math.Min(5, Math.Abs(change.Steps)));
            return size * size;
        });
        return Math.Clamp(Math.Sqrt(sum), least, most);
    }

    /// <summary>The smallest step that explains all numbers seen so far. Four different ones are needed, or chance would have too much of a say.</summary>
    public static float StepOf(IEnumerable<SetupLine> lines)
    {
        var known = lines.Where(line => !float.IsNaN(line.Number)).ToList();
        if (known.Count == 0) return float.NaN;
        var unit = Math.Pow(10, known.Max(line => line.Decimals));
        var numbers = known.Select(line => (long)Math.Round(line.Number * unit)).Distinct().ToList();
        if (numbers.Count < 4) return float.NaN;
        var step = numbers.Aggregate(0L, (common, number) => Divisor(common, Math.Abs(number - numbers[0])));
        return (float)(step / unit);
    }

    private static long Divisor(long a, long b) => b == 0 ? a : Divisor(b, a % b);

    /// <summary>Place of a setting in the order that is recommended for the car, then in the general one.</summary>
    public static int OrderOf(LineMeaning meaning, CarFacts? car)
    {
        var order = car?.TestOrder ?? [];
        for (var i = 0; i < order.Count; i++)
            if (order[i] == meaning.Id) return i;
        return 100 + (int)meaning.Area;
    }

    /// <summary>Tyres after the last run and speeds in the gears are different every time and say nothing about the setup.</summary>
    private static bool IsWorthTelling(SetupLine line)
    {
        if (line.Meaning.Kind is LineKind.Looks or LineKind.Drive) return line.Meaning.Id.Length > 0;
        var leaf = line.Path[(line.Path.LastIndexOf('/') + 1)..];
        return line.Meaning.Kind != LineKind.Reading || !(leaf.StartsWith("Last", StringComparison.Ordinal) || leaf.StartsWith("SpeedIn", StringComparison.Ordinal) || leaf.EndsWith("Defl", StringComparison.Ordinal) || leaf is "TreadRemaining" or "CornerWeight" or "FrontRhAtSpeed" or "RearRhAtSpeed");
    }

    private static SettingChange ChangeOf(SetupLine line, SetupLine? one, SetupLine? two, CarFacts? car, Func<string, float>? learned)
    {
        var meaning = line.Meaning;
        var isReading = meaning.Kind == LineKind.Reading;
        var facts = FactsOf(line, car);
        var change = new SettingChange(line.Path, meaning.Name, meaning.Id, one?.Text ?? "", two?.Text ?? "", float.NaN, isReading) { Area = meaning.Area };
        if (isReading || one is null || two is null) return change;
        var difference = one.Unit == two.Unit ? two.Number - one.Number : float.NaN;
        var step = StepOf(line, facts, learned);
        var steps = one.Position >= 0 && two.Position >= 0 ? two.Position - one.Position : facts is not null && PlaceIn(facts.Choices, one.Text) is >= 0 and var from && PlaceIn(facts.Choices, two.Text) is >= 0 and var to ? to - from : difference / step;
        // A step that does not fit into the difference is not the step of this car.
        if (MathF.Abs(steps - MathF.Round(steps)) > 0.05f) steps = float.NaN;
        // Where only clicks can be told, the unit of what is on the car says what they do.
        return change with { Steps = MathF.Round(steps), Words = Words(one.HasRealUnit ? one : line, facts, !float.IsNaN(difference) ? difference : meaning.Id == "brake-bias" ? -steps : steps, MathF.Round(steps)) };
    }

    /// <summary>The smallest step of a setting: what the library says, else what was learned from the setups of this car. Dials and clicks go one by one. NaN when nobody knows.</summary>
    public static float StepOf(SetupLine line, SettingFacts? facts, Func<string, float>? learned) =>
        facts is { Step: > 0 } known ? known.Step : learned?.Invoke(line.Meaning.Id) is > 0 and var seen ? seen : line.Unit.Length == 0 && line.Decimals == 0 ? 1 : float.NaN;

    /// <summary>What the library says about a setting. Its numbers are left out when this garage shows another unit, inches for example.</summary>
    public static SettingFacts? FactsOf(SetupLine line, CarFacts? car)
    {
        if (line.Meaning.Id.Length == 0 || car?.Settings.FirstOrDefault(setting => setting.Id == line.Meaning.Id) is not { } facts) return null;
        var isSame = facts.Unit.Length == 0 || line.Unit.Length == 0 || facts.Unit.Equals(line.Unit, StringComparison.OrdinalIgnoreCase) || (line.Unit == "deg" && facts.Unit.StartsWith("deg", StringComparison.Ordinal));
        return isSame ? facts : facts with { Step = float.NaN, Min = float.NaN, Max = float.NaN, Off = float.NaN, Choices = [] };
    }

    /// <summary>Place of a text of the garage in the list of what it offers, -1 when it is not in there.</summary>
    public static int PlaceIn(IReadOnlyList<string> choices, string text)
    {
        for (var i = 0; i < choices.Count; i++)
            if (text.StartsWith(choices[i], StringComparison.OrdinalIgnoreCase) && (text.Length == choices[i].Length || text[choices[i].Length] == ' ')) return i;
        return -1;
    }

    /// <summary>"2 steps stiffer". When nobody knows what a higher number does, it only says which way the number goes: "2 steps up".</summary>
    /// <param name="up">Above zero when the number goes up.</param>
    public static string Words(SetupLine line, SettingFacts? facts, float up, float steps)
    {
        var way = Way(line, facts, up);
        if (float.IsNaN(steps)) return way;
        return $"{MathF.Abs(steps):0} {(MathF.Abs(steps) == 1 ? "step" : "steps")} {(way.Length > 0 ? way : up > 0 ? "up" : "down")}";
    }

    private static string Way(SetupLine line, SettingFacts? facts, float up)
    {
        if (float.IsNaN(up) || up == 0) return "";
        if (line.HasRealUnit) return up > 0 ? line.Meaning.Up : line.Meaning.Down;
        var amount = facts?.Amount ?? Direction.Unknown;
        if (amount == Direction.Unknown) return "";
        var more = up > 0 == (amount == Direction.HigherIsMore);
        return line.Meaning.Area switch
        {
            Area.Wing => more ? "more wing" : "less wing",
            Area.Bars or Area.Springs or Area.Dampers => more ? "stiffer" : "softer",
            Area.Cockpit => more ? "more help" : "less help",
            _ => more ? "more" : "less",
        };
    }

    /// <summary>The right wheel, when it changed exactly like the left one.</summary>
    private static bool IsRepeated((SetupLine Line, SettingChange Change) pair, List<(SetupLine Line, SettingChange Change)> all) =>
        pair.Line.Meaning.Place is Corner4.RightFront or Corner4.RightRear && all.Exists(other => IsTwin(pair, other) && other.Line.Meaning.Place is Corner4.LeftFront or Corner4.LeftRear);

    private static bool IsTwin((SetupLine Line, SettingChange Change) one, (SetupLine Line, SettingChange Change) two) =>
        two.Line != one.Line && two.Line.Meaning.Place != Corner4.Whole && two.Line.Meaning.Id == one.Line.Meaning.Id && two.Change.From == one.Change.From && two.Change.To == one.Change.To
        && two.Line.Path[(two.Line.Path.LastIndexOf('/') + 1)..] == one.Line.Path[(one.Line.Path.LastIndexOf('/') + 1)..];

    /// <summary>Both wheels of an axle in one line: "Left front spring" becomes "Front spring".</summary>
    private static SettingChange Joined((SetupLine Line, SettingChange Change) pair, List<(SetupLine Line, SettingChange Change)> all) =>
        all.Exists(other => IsTwin(pair, other)) ? pair.Change with { Name = pair.Change.Name.Replace("Left front", "Front", StringComparison.Ordinal).Replace("Left rear", "Rear", StringComparison.Ordinal) } : pair.Change;
}
