using Wsr.Core.Race;

namespace Wsr.Engineer.Words;

internal sealed class EnglishSpeaker() : Speaker(Language.English)
{
    private static readonly string[] Low = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".Split(' ');
    private static readonly string[] Tens = "twenty thirty forty fifty sixty seventy eighty ninety".Split(' ');
    private static readonly string[] Gears = "first second third fourth fifth sixth seventh eighth".Split(' ');

    private protected override Noun Lap => new("lap", "laps");
    private protected override Noun Second => new("second", "seconds");
    private protected override Noun Tenth => new("tenth", "tenths");
    private protected override Noun Hundredth => new("hundredth", "hundredths");
    private protected override Noun Thousandth => new("thousandth", "thousandths");
    private protected override Noun Minute => new("minute", "minutes");
    private protected override Noun Hour => new("hour", "hours");
    private protected override Noun Litre => new("litre", "litres");
    private protected override Noun Gallon => new("gallon", "gallons");
    private protected override Noun Degree => new("degree", "degrees");
    private protected override Noun Metre => new("metre", "metres");
    private protected override Noun Kilometre => new("kilometre", "kilometres");
    private protected override Noun Millimetre => new("millimetre", "millimetres");
    private protected override Noun Point => new("point", "points");
    private protected override Noun Position => new("place", "places");
    private protected override Noun Stop => new("stop", "stops");
    private protected override Noun Car => new("car", "cars");
    private protected override Noun Changed => new("change", "changes");
    private protected override Noun MetricSpeed => new("kilometre an hour", "kilometres an hour");
    private protected override Noun ImperialSpeed => new("mile an hour", "miles an hour");

    private protected override string ATenth => "a tenth";
    private protected override string PerLap => "a lap";
    private protected override string Percent => "percent";
    private protected override string Zero => "oh";
    private protected override string Comma => "point";
    private protected override string LessThan => "less than";
    private protected override string And => " and ";
    public override string IThink => ", I think";

    private protected override string Half(Noun noun) => "half a " + noun.One;

    private protected override string AndHalf(long whole, Noun noun) => $"{Number(whole)} and a half {noun.Many}";

    private protected override string HourAnd(string hours, string minutes) => $"{hours} {minutes}";

    private protected override string Flat(bool afterMinutes, bool many) => "flat";

    private protected override string Number(long value, Form form) => value switch
    {
        < 0 => "minus " + Number(-value),
        < 20 => Low[value],
        < 100 => value % 10 == 0 ? Tens[(value / 10) - 2] : $"{Tens[(value / 10) - 2]}-{Low[value % 10]}",
        < 1000 => $"{Low[value / 100]} hundred{(value % 100 == 0 ? "" : " and " + Number(value % 100))}",
        _ => $"{Number(value / 1000)} thousand{(value % 1000 == 0 ? "" : (value % 1000 < 100 ? " and " : " ") + Number(value % 1000))}",
    };

    private protected override string Fraction(string digits) => string.Join(' ', digits.Select(digit => Low[digit - '0']));

    public override string Gear(int gear) => gear switch { < 0 => "reverse", 0 => "neutral", <= 8 => Gears[gear - 1] + " gear", _ => "gear " + Number(gear) };

    public override string Sector(int sector) => "sector " + Number(sector);

    public override string CarDigits(string number) => IsReadAsOne(number) ? Number(int.Parse(number))
        : DigitByDigit(number, "six").Replace("zero", "oh", StringComparison.Ordinal).Replace("oh oh", "double oh", StringComparison.Ordinal);

    public override string Named(Place place) => place switch
    {
        { Kind: PlaceKind.StraightAfterTurn } => "straight after " + Named(place with { Kind = PlaceKind.Turn }),
        { Kind: PlaceKind.FirstCorner } => "the first corner", { Kind: PlaceKind.LastCorner } => "the last corner",
        { Name.Length: > 0 } => WithThe(place.Name),
        { Turn: > 0 } => "turn " + Number(place.Turn),
        _ => $"{Number(Round(place.Fraction * 100))} percent of the lap",
    };

    /// <summary>"The Hairpin", "the Outer Loop", "the ninety", but "Eau Rouge" and "Mulsanne Corner".</summary>
    private static string WithThe(string name)
    {
        var words = name.ToLowerInvariant().Split(' ');
        return words[0] == "the" ? "the" + name[3..] : words[0] is "first" or "second" or "last" || Lexicon.For(Language.English)["plural-place"].Contains(words[^1]) ? "the " + name : name;
    }

    private protected override string About(string words, double value, bool feminine, bool countable) => "about " + words;

    private protected override string Ago(string words) => words + " ago";

    public override string MeasuredAgo(string ago) => ", measured " + ago;
}
