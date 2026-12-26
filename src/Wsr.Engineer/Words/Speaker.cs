using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// Says values the way a race engineer does: "one point eight", "um quarenta e três dois", "cuatro décimas". Always in words:
/// voices stumble over digits and signs. The value in the sheet is rounded further only as far as a driver needs, fuel left
/// always down and what is missing always up.
/// </summary>
public abstract class Speaker
{
    private static readonly Lazy<Speaker>[] All = [.. Enum.GetValues<Language>().Select(language => new Lazy<Speaker>(() =>
        language.IsPortuguese() ? new PortugueseSpeaker(language) : language.IsSpanish() ? new SpanishSpeaker(language) : new EnglishSpeaker()))];
    private readonly Dictionary<string, string> _words, _settings, _ways;

    private protected Speaker(Language language)
    {
        Language = language;
        (_words, _settings, _ways) = (Pairs("say"), Pairs("setting"), Pairs("way"));
        Places = new PlaceWords(Lexicon.For(language), [.. Lexicon.For(language)["place-article"].Select(item => Lexicon.Variant(item, language))], Named);

        Dictionary<string, string> Pairs(string list) => Lexicon.For(language)[list].Select(item => item.Split('=')).ToDictionary(pair => pair[0], pair => Lexicon.Variant(pair[1], language));
    }

    public static Speaker For(Language language) => All[(int)language].Value;

    public Language Language { get; }

    private protected enum Form : byte { Alone, Masculine, Feminine }

    private protected readonly record struct Noun(string One, string Many, bool Feminine = false);

    private protected abstract Noun Lap { get; }
    private protected abstract Noun Second { get; }
    private protected abstract Noun Tenth { get; }
    private protected abstract Noun Hundredth { get; }
    private protected abstract Noun Thousandth { get; }
    private protected abstract Noun Minute { get; }
    private protected abstract Noun Hour { get; }
    private protected abstract Noun Litre { get; }
    private protected abstract Noun Gallon { get; }
    private protected abstract Noun Degree { get; }
    private protected abstract Noun Metre { get; }
    private protected abstract Noun Kilometre { get; }
    private protected abstract Noun Millimetre { get; }
    private protected abstract Noun Point { get; }
    private protected abstract Noun Position { get; }
    private protected abstract Noun Stop { get; }
    private protected abstract Noun Car { get; }
    /// <summary>Of a setup.</summary>
    private protected abstract Noun Changed { get; }
    private protected abstract Noun MetricSpeed { get; }
    private protected abstract Noun ImperialSpeed { get; }

    /// <summary>He hears it more often than any other value.</summary>
    private protected virtual string ATenth => Count(1, Tenth);
    private protected abstract string PerLap { get; }
    private protected abstract string Percent { get; }
    private protected abstract string Zero { get; }
    /// <summary>The word between whole and fraction.</summary>
    private protected abstract string Comma { get; }
    private protected abstract string LessThan { get; }
    /// <summary>"Half a" before a noun.</summary>
    private protected abstract string Half(Noun noun);
    private protected abstract string AndHalf(long whole, Noun noun);
    /// <summary>Joins hours with minutes, minutes with tenths.</summary>
    private protected abstract string And { get; }
    /// <summary>Said instead of a zero tenth.</summary>
    private protected abstract string Flat(bool afterMinutes, bool many);

    private protected abstract string Number(long value, Form form);

    /// <summary>Digits after the comma: "seven one" or "setenta e um".</summary>
    private protected virtual string Fraction(string digits)
    {
        var rest = digits.TrimStart('0');
        return string.Concat(Enumerable.Repeat(Zero + " ", digits.Length - rest.Length)) + Number(long.Parse(rest));
    }

    public abstract string Gear(int gear);
    /// <summary>"Car sixty-three".</summary>
    public string CarNumber(string number) => $"{Car.One} {CarDigits(number)}";
    /// <summary>"Sixty-three", "eight two seven", "zero zero sete".</summary>
    public abstract string CarDigits(string number);
    /// <summary>"Turn five", "curva cinco", "reta depois da curva cinco": without the words around it.</summary>
    public abstract string Named(Place place);
    /// <summary>"About eleven laps", "umas onze voltas".</summary>
    private protected abstract string About(string words, double value, bool feminine, bool countable);
    /// <summary>"Two laps ago" from "two laps".</summary>
    private protected abstract string Ago(string words);
    /// <summary>The name of a corner in a language that has another article: "Carousel" for "The Carousel". And "the 90" of the one is "curva 90" to the other.</summary>
    private protected static string WithoutThe(string name)
    {
        var own = name.Length > 4 && name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        return own is [>= '0' and <= '9', ..] ? "curva " + own : own;
    }

    /// <summary>For the end of a sentence with an old value.</summary>
    public abstract string MeasuredAgo(string ago);
    /// <summary>For the end of a sentence that would otherwise sell a forecast as a fact.</summary>
    public abstract string IThink { get; }

    public string Number(long value) => Number(value, Form.Alone);

    /// <summary>"In turn five", "na curva cinco": ready to stand anywhere in a sentence.</summary>
    public string At(Place place) => Places.At(place);

    /// <summary>The words before a place.</summary>
    internal PlaceWords Places { get; }

    /// <summary>The unit in full: "seconds" for "s".</summary>
    internal string UnitName(Unit unit, bool one)
    {
        if (unit.Kind == FactKind.Percent) return Percent;
        var noun = unit switch
        {
            { Kind: FactKind.Seconds } => Second,
            { Kind: FactKind.Litres, Measure: Measure.Imperial } => Gallon,
            { Kind: FactKind.Litres } => Litre,
            { Kind: FactKind.Speed, Measure: Measure.Imperial } => ImperialSpeed,
            { Kind: FactKind.Speed } => MetricSpeed,
            { Kind: FactKind.Metres, Scale: 1 } => Metre,
            { Kind: FactKind.Metres } => Kilometre,
            { Kind: FactKind.Millimetres } => Millimetre,
            { Kind: FactKind.Minutes, Scale: 1 } => Minute,
            { Kind: FactKind.Minutes } => Hour,
            { Kind: FactKind.Points } => Point,
            _ => Degree,
        };
        return one ? noun.One : noun.Many;
    }

    /// <summary>A number as it agrees with the word after it: "duas" voltas, "veintiún" segundos.</summary>
    internal string CountOf(long value, string noun)
    {
        var lexicon = Lexicon.For(Language);
        return Number(value, lexicon["feminine-noun"].Contains(noun) ? Form.Feminine : lexicon.Numbers.Units.ContainsKey(noun) || lexicon["masculine-noun"].Contains(noun) ? Form.Masculine : Form.Alone);
    }

    /// <summary>A fact with its unit. Null when it cannot be said: not reported, or a word of ours that is not meant for the driver.</summary>
    /// <param name="brief">The minute of a lap time is left out: the driver knows it.</param>
    public string? Say(in Fact fact, bool brief = false)
    {
        var value = (double)(decimal)(float.IsNaN(fact.Value) ? 0 : fact.Value);
        return fact.Kind switch
        {
            FactKind.Seconds => Seconds(value),
            FactKind.SecondsPerLap => $"{Seconds(value)} {PerLap}",
            FactKind.LapTime => LapTime(value, brief),
            FactKind.Laps => Laps(value, Meaning.RoundingOf(fact.Path)),
            FactKind.LapNumber => $"{Lap.One} {Number((long)value)}",
            FactKind.Place => Place((int)value),
            FactKind.Places => Count((long)value, Position),
            FactKind.Litres when value < 2 && Meaning.IsToSave(fact.Path) => Halves(value, Litre),
            FactKind.Litres => Amount(value, Meaning.IsImperial(fact.Path) ? Gallon : Litre, Meaning.RoundingOf(fact.Path)),
            FactKind.LitresPerLap => $"{Decimal(value, 2, Meaning.IsImperial(fact.Path) ? Gallon : Litre)} {PerLap}",
            FactKind.Celsius or FactKind.Angle => Decimal(value, 1, Degree),
            FactKind.Metres => value >= 1000 ? Decimal(value / 1000, 1, Kilometre) : Decimal(value, value < 10 ? 1 : 0, Metre),
            FactKind.Millimetres => Decimal(value, 1, Millimetre),
            FactKind.Points => Decimal(value, 2, Point), // LMU gives a quarter of a point for track limits
            FactKind.Count => Meaning.CountedBy(fact.Path) switch
            {
                Counted.Laps => Count((long)value, Lap),
                Counted.Cars => Count((long)value, Car),
                Counted.Stops => Count((long)value, Stop),
                Counted.Changes => Count((long)value, Changed),
                _ => Number((long)value),
            },
            FactKind.Corner => Named(new Place(PlaceKind.Turn, (int)value, "", 0)),
            FactKind.Sector => Sector((int)value),
            FactKind.Gear => Gear((int)value),
            FactKind.Percent or FactKind.Share => $"{Decimal(value, value < 10 ? 1 : 0)} {Percent}",
            FactKind.Speed => Count(Round(value), Meaning.IsImperial(fact.Path) ? ImperialSpeed : MetricSpeed),
            FactKind.Minutes => Minutes(value),
            FactKind.Word or FactKind.Name when Meaning.IsCarNumber(fact) => CarNumber(fact.Text),
            FactKind.Word when !Meaning.IsName(fact) => _words.GetValueOrDefault(Meaning.VocabularyKey(fact)),
            FactKind.Word or FactKind.Name or FactKind.Setting => Outside(fact.Text),
            FactKind.Where => At(fact.Where),
            FactKind.Change => Change(fact.Text),
            _ => null,
        };
    }

    /// <summary>"The front bar" for "front-bar", "soften the front bar" for "front-bar: soften". Null when a setting has no name here: then the list on the card has to do.</summary>
    private string? Change(string text)
    {
        var (setting, way) = text.Split(": ") is [var one, var two] ? (one, two) : (text, "");
        if (!_settings.TryGetValue(setting, out var name)) return null;
        // Some have words of their own: "add some rear wing" and not "raise the rear wing".
        return way.Length == 0 ? name : _ways.GetValueOrDefault(text.Replace(":", "", StringComparison.Ordinal)) ?? _ways.GetValueOrDefault(way)?.Replace("_", name, StringComparison.Ordinal);
    }

    /// <summary>A name or a setting: "Moreau" for "A. Moreau", "fifty-four point five".</summary>
    private string Outside(string text)
    {
        while (text.Length > 3 && char.IsLetter(text[0]) && text[1] == '.') text = text[2..].TrimStart();
        var words = SpeechText.Clean(text, Language).TrimEnd('.');
        return text.Length > 0 && !char.IsLetter(text[0]) ? Format.Small(words) : words;
    }

    /// <summary>The same for a value we only worked out or learned. Null when it cannot be said, or is vague enough: "less than one tenth".</summary>
    public string? SayAbout(in Fact fact, bool brief = false)
    {
        if (Say(fact, brief) is not { } words || words.StartsWith(LessThan, StringComparison.Ordinal)) return null;
        return fact.Kind switch
        {
            FactKind.Minutes when fact.Value >= 59.5 => About(words, fact.Value, feminine: true, countable: fact.Value >= 119.5), // "cerca de uma hora", "umas duas horas"
            FactKind.Laps or FactKind.Litres or FactKind.Minutes or FactKind.Metres or FactKind.Celsius or FactKind.Points => About(words, fact.Value, fact.Kind == FactKind.Laps, countable: fact.Value >= 2),
            FactKind.Seconds or FactKind.SecondsPerLap or FactKind.LapTime or FactKind.LitresPerLap or FactKind.Percent or FactKind.Share or FactKind.Speed or FactKind.Millimetres or FactKind.Angle
                => About(words, fact.Value, false, countable: false),
            _ => words,
        };
    }

    /// <summary>"Two laps ago" when the length of a lap is known, else "twenty minutes ago".</summary>
    public string Age(double seconds, double lapSeconds)
    {
        var laps = Round(seconds / lapSeconds);
        return Ago(laps is > 0 and <= 40 ? Count(laps, Lap) : seconds < 90 ? Count(Round(seconds), Second) : Minutes(seconds / 60));
    }

    public string Seconds(double value)
    {
        if (value == 0) return $"{LessThan} {ATenth}";
        if (Round(value * 1000) is < 100 and var thousandths && thousandths % 10 != 0) return Count(thousandths, Thousandth);
        if (Round(value * 100) is < 10 and var hundredths) return Count(hundredths, Hundredth);
        var tenths = Round(value * 10);
        if (tenths == 5) return Half(Second);
        if (tenths == 1) return ATenth;
        if (tenths < 10) return Count(tenths, Tenth);
        if (tenths < 100 && tenths % 10 != 0) return Decimal(tenths / 10.0, 1);
        var whole = Round(tenths / 10.0);
        if (whole < 60) return Count(whole, Second);
        return whole % 60 == 0 ? Count(whole / 60, Minute) : $"{Count(whole / 60, Minute)}{And}{Count(whole % 60, Second)}";
    }

    /// <summary>"One forty-three two". After a round ten the comma is said: "one twenty one" would also be 1:21.</summary>
    public string LapTime(double value, bool brief = false)
    {
        var tenths = Round(value * 10);
        var (minutes, seconds, tenth) = (tenths / 600, tenths / 10 % 60, tenths % 10);
        if (minutes > 0 && seconds == 0) return Count(minutes, Minute) + (tenth == 0 ? " " + Flat(true, minutes > 1) : And + Count(tenth, Tenth));
        var start = minutes == 0 || (brief && seconds >= 10) ? "" : Number(minutes) + " ";
        var middle = seconds < 10 && minutes > 0 ? $"{Zero} {Number(seconds)}" : Number(seconds);
        return start + middle + " " + (tenth == 0 ? Flat(false, false) : seconds >= 20 && seconds % 10 == 0 ? $"{Comma} {Number(tenth)}" : Number(tenth));
    }

    /// <summary>A time without tenths: of a lap "one forty-two", and what is longer than any lap in minutes and seconds.</summary>
    public string Clock(double value)
    {
        const int longestLap = 600;
        var (minutes, seconds) = ((long)value / 60, (long)value % 60);
        return value >= longestLap || minutes == 0 || seconds == 0 ? Seconds(value) : $"{Number(minutes)} {(seconds < 10 ? Zero + " " : "")}{Number(seconds)}";
    }

    private protected string Laps(double value, Rounding rounding)
    {
        // Half laps matter only when few are left; laps to go count the running one.
        var halves = rounding == Rounding.WholeUp || value >= 20 ? 2 * Round(value, rounding) : Round(value * 2, rounding);
        if (halves == 0) return $"{LessThan} {Half(Lap)}";
        return halves == 1 ? Half(Lap) : halves % 2 == 0 ? Count(halves / 2, Lap) : AndHalf(halves / 2, Lap);
    }

    /// <summary>"P four", "P quatro": as on the timing screen, and right for women and men.</summary>
    public string Place(int place) => $"P {Number(place)}";

    public abstract string Sector(int sector);

    /// <summary>"Fifty-three minutes", "one hour twenty", "a minute and a half".</summary>
    public string Minutes(double value)
    {
        if (value < 0.25) return $"{LessThan} {Count(1, Minute)}";
        if (value < 0.75) return Half(Minute);
        var halves = Round(value * 2);
        if (value < 10 && halves % 2 == 1) return AndHalf(halves / 2, Minute);
        var whole = Round(value);
        if (whole < 60) return Count(whole, Minute);
        var (hours, minutes) = (whole / 60, whole % 60);
        return minutes switch
        {
            0 => Count(hours, Hour),
            30 => AndHalf(hours, Hour),
            < 10 => Count(hours, Hour) + And + Count(minutes, Minute),
            _ => HourAnd(Count(hours, Hour), Number(minutes)),
        };
    }

    private protected virtual string HourAnd(string hours, string minutes) => hours + And + minutes;

    /// <summary>A whole number where it is large, one decimal where it is small.</summary>
    private string Amount(double value, Noun noun, Rounding rounding) => value >= 10 ? Count(Round(value, rounding), noun) : Decimal(value, 1, noun);

    /// <summary>"Half a litre", "a litre and a half", never too little: nobody can save "zero point two litres" with his foot.</summary>
    private string Halves(double value, Noun noun) => Round(value * 2, Rounding.Up) switch
    {
        <= 1 => Half(noun),
        var halves when halves % 2 == 0 => Count(halves / 2, noun),
        var halves => AndHalf(halves / 2, noun),
    };

    private protected string Count(long value, Noun noun) => $"{Number(value, noun.Feminine ? Form.Feminine : Form.Masculine)} {(value == 1 ? noun.One : noun.Many)}";

    private string Decimal(double value, int decimals, Noun noun)
    {
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        return rounded == Math.Truncate(rounded) ? Count((long)rounded, noun) : $"{Decimal(rounded, decimals)} {noun.Many}";
    }

    /// <summary>"Two point seven one": as many decimals as there are, at most this many.</summary>
    public string Decimal(double value, int decimals)
    {
        var rounded = (decimal)Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        var whole = Math.Truncate(rounded);
        var digits = Math.Abs(rounded - whole).ToString("0.####")[1..].TrimStart('.');
        return digits.Length == 0 ? Number((long)whole) : $"{(whole == 0 && rounded < 0 ? Number(-1).Split(' ')[0] + " " : "")}{Number((long)whole)} {Comma} {Fraction(digits)}";
    }

    private protected static long Round(double value, Rounding rounding = Rounding.Nearest) => (long)(rounding switch
    {
        Rounding.Down => Math.Floor(value + 1e-4),
        Rounding.Up or Rounding.WholeUp => Math.Ceiling(value - 1e-4),
        _ => Math.Round(value, MidpointRounding.AwayFromZero),
    });

    /// <summary>Car numbers of three digits and those with a zero in front are read digit by digit.</summary>
    private protected static bool IsReadAsOne(string number) =>
        number.All(char.IsAsciiDigit) && number is not (['0', _, ..] or "") && (number.Length < 3 || (number.Length < 6 && number.EndsWith("00", StringComparison.Ordinal)));

    private protected string DigitByDigit(string number, string six) => string.Join(' ', number.Select(digit => digit == '6' ? six : char.IsAsciiDigit(digit) ? Number(digit - '0') : digit.ToString()));
}
