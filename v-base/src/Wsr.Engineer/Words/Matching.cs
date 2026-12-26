using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>Can a spoken number mean this fact? The same kind of thing, and no further off than the way it was said allows.</summary>
internal static class Matching
{
    /// <param name="off">How far the number is from the fact, to choose between several.</param>
    public static bool Fits(NumberMeaning said, in Fact fact, Limit limit, out double off)
    {
        off = double.MaxValue;
        if (!SameKind(said, fact)) return false;
        if (fact.Kind == FactKind.Setting) return Contains(fact.Text, said.Value);
        var (value, step) = (said.Value, said.Step);
        double real = fact.Kind != FactKind.Where ? fact.Value : said.Kind == FactKind.Corner ? fact.Where.Turn : fact.Where.Fraction * 100;
        if (said.Kind == FactKind.Minutes && fact.Kind == FactKind.Seconds) (value, step) = (value * 60, step * 60);
        if (said.Kind == FactKind.LapTime && fact.Kind == FactKind.Minutes) (value, step) = (value / 60, step / 60);
        if (fact.Kind == FactKind.LapTime && said.Kind != FactKind.Seconds && value is >= 10 and < 60 && real >= 60) real %= 60; // the minute is not always said
        off = Math.Abs(value - real);
        if (fact.Kind is FactKind.LapNumber or FactKind.Place or FactKind.Corner && limit != Limit.About) limit = Limit.Exactly; // "until lap 73" is lap 73
        return limit switch
        {
            Limit.AtMost => real <= value + (value < 10 ? 0.001 : step / 2) && (value <= 1 || real >= value / 2), // 13.4 is "thirteen seconds"
            Limit.AtLeast => real >= value - 0.001 && real <= value * 1.5,
            Limit.About when fact.Kind == FactKind.LapTime => off <= Math.Max(step, 0.5),
            Limit.About when fact.Kind == FactKind.LapNumber => off <= 1,
            Limit.About => off <= Math.Max(Slack(value, step, fact.Kind) * (fact.Kind is FactKind.Seconds or FactKind.SecondsPerLap ? 1.5 : 1.002),
                real / (IsHopeful(value, real, fact) ? 25 : 10)) || Near(value, real, step, fact),
            _ => Near(value, real, step, fact),
        };
    }

    /// <summary>More fuel than there is, or less missing than there is: "about" excuses less of that.</summary>
    private static bool IsHopeful(double said, double real, in Fact fact) => Meaning.RoundingOf(fact.Path) switch { Rounding.Down => said > real, Rounding.Up => said < real, _ => false };

    private static bool Near(double said, double real, double step, in Fact fact)
    {
        const double Hair = 0.001;
        switch (fact.Kind)
        {
            case FactKind.Place or FactKind.Places or FactKind.LapNumber or FactKind.Corner or FactKind.Sector or FactKind.Gear or FactKind.Points or FactKind.Count:
                return Math.Abs(said - real) < Hair;
            case FactKind.Laps or FactKind.Litres:
                // Never more fuel than there is, never less than is missing; a tenth of a lap does not matter.
                var harmless = fact.Kind == FactKind.Laps ? 0.1 + Hair : (step * 0.5) + Hair;
                return Meaning.RoundingOf(fact.Path) switch
                {
                    Rounding.Down => said <= real + harmless && said > real - step - Hair,
                    Rounding.Nearest when fact.Kind == FactKind.Litres => Math.Abs(said - real) <= harmless,
                    Rounding.Nearest or Rounding.WholeUp => Math.Abs(said - real) < step,
                    _ => said >= real - harmless && said < real + step + Hair,
                };
            case FactKind.LapTime when step == 1:
                return said <= real + 0.5 && said > real - 1; // "a forty-three" is anything from 43.0 to 43.9
            default:
                return Math.Abs(said - real) <= Slack(said, step, fact.Kind) + Hair;
        }
    }

    /// <summary>What rounding excuses. Of short times less: "half a second" is not 0.3, "one second" not 0.7.</summary>
    private static double Slack(double said, double step, FactKind kind) => kind is FactKind.Seconds or FactKind.SecondsPerLap ? Math.Min(step / 2, Math.Max(0.05, said / 5)) : step / 2;

    /// <summary>The unit that was said, or none, can belong to this fact.</summary>
    public static bool SameKind(NumberMeaning said, in Fact fact)
    {
        if (said.Measure != Measure.Any && said.Measure == Measure.Imperial != Meaning.IsImperial(fact.Path)) return false;
        return fact.Kind switch
        {
            FactKind.Seconds => said.Kind is null or FactKind.Seconds or FactKind.LapTime or FactKind.Minutes || (said.Kind == FactKind.SecondsPerLap && Meaning.Of(fact.Path).HasFlag(Subject.Lost)),
            FactKind.SecondsPerLap => said.Kind is null or FactKind.SecondsPerLap or FactKind.Seconds,
            FactKind.LapTime => said.Kind is null or FactKind.LapTime or FactKind.Seconds,
            FactKind.LitresPerLap => said.Kind is null or FactKind.LitresPerLap or FactKind.Litres,
            FactKind.Percent or FactKind.Share => said.Kind is null or FactKind.Percent,
            FactKind.Celsius or FactKind.Angle => said.Kind is null or FactKind.Celsius,
            FactKind.Minutes => said.Kind is null or FactKind.Minutes or FactKind.LapTime,
            FactKind.Count => said.Kind is null or FactKind.Count || (said.Kind == FactKind.Laps && Meaning.CountedBy(fact.Path) == Counted.Laps),
            FactKind.Where => said.Kind == FactKind.Corner ? fact.Where.Turn > 0 : said.Kind == FactKind.Percent && fact.Where.Kind == Core.Race.PlaceKind.Share,
            FactKind.Place or FactKind.LapNumber or FactKind.Corner or FactKind.Sector or FactKind.Gear => said.Kind == fact.Kind,
            FactKind.Setting => said.Kind is null or FactKind.Setting or FactKind.Millimetres or FactKind.Celsius,
            FactKind.Word or FactKind.Name or FactKind.Change or FactKind.NotReported => false,
            _ => said.Kind is null || said.Kind == fact.Kind,
        };
    }

    private static bool Contains(string setting, double value)
    {
        foreach (var token in Token.Split(setting, Lexicon.For(Language.English)))
            if (token.Kind is TokenKind.Whole or TokenKind.Decimal && Math.Abs(token.Value - value) < 0.0001) return true;
        return false;
    }
}
