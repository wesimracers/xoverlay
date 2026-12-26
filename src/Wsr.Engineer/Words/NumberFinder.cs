using System.Globalization;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>"about eleven", "under two seconds", "more than thirty".</summary>
public enum Limit : byte { Exactly, About, AtMost, AtLeast }

/// <summary>One thing a number can mean.</summary>
/// <param name="Kind">Null when no unit was said. Count = stops or cars, Name = the number of a car.</param>
/// <param name="Step">How finely it was said: 0.1 for "three tenths", 1 for "twelve".</param>
internal readonly record struct NumberMeaning(double Value, FactKind? Kind, double Step, Measure Measure = Measure.Any);

/// <summary>
/// A number found in a sentence. "Um e oito" is 1.8 and 1:08, so it has several meanings: it is true when one of them fits, or
/// when it is a row of numbers ("lap twelve two stops") and each part fits.
/// </summary>
/// <param name="From">First token.</param>
/// <param name="To">The token after the last.</param>
/// <param name="Digits">As written digit by digit, "007".</param>
/// <param name="Scale">What the unit multiplies: 0.1 for tenths.</param>
/// <param name="Vague">May only be an article: "uma volta" is one lap or a lap.</param>
/// <param name="More">"Two more stops".</param>
internal sealed record FoundNumber(int From, int To, string Digits, IReadOnlyList<NumberMeaning> Meanings, IReadOnlyList<FoundNumber> Parts, double Scale = 1, Limit Limit = Limit.Exactly,
    bool Vague = false, Counted Counts = Counted.Something, bool More = false)
{
    /// <summary>Said without a unit. One that is too large to mean anything, "fifty thousand laps", is not.</summary>
    public bool Bare => Meanings.Count > 0 && Meanings.All(meaning => meaning.Kind is null);

    public bool Can(FactKind kind) => Meanings.Any(meaning => meaning.Kind == kind);
}

/// <summary>Finds the numbers of a sentence, in digits or in words, with everything each of them can mean.</summary>
internal sealed class NumberFinder(Lexicon lexicon, List<Token> tokens)
{
    /// <summary>A whole number as it was said: "thirty-two", "six", "oh".</summary>
    /// <param name="Digit">A single digit said alone.</param>
    /// <param name="Article">May be the article "a" or "um".</param>
    /// <param name="TensAndDigit">"Twenty one" without "and": can be 20.1 too.</param>
    private readonly record struct Whole(long Value, string Digits, int Next, bool Digit = false, bool Article = false, bool TensAndDigit = false);

    private readonly NumberWords _words = lexicon.Numbers;

    public List<FoundNumber> Find()
    {
        var found = new List<FoundNumber>();
        for (var at = 0; at < tokens.Count;)
        {
            var next = at + 1;
            if (Read(at, ref next) is { } number)
            {
                if (PerLapAt(number.To) is { } perLap) number = PerLap(number, perLap);
                next = number.To;
                found.Add(number with { Limit = LimitOf(number) });
            }
            at = next;
        }
        ShareUnits(found);
        return found;
    }

    private Token T(int at) => (uint)at < (uint)tokens.Count ? tokens[at] : Token.None;

    private bool Match(int at, string[] phrase)
    {
        for (var i = 0; i < phrase.Length; i++) if (T(at + i).Text != phrase[i]) return false;
        return true;
    }

    private FoundNumber? Read(int at, ref int next)
    {
        foreach (var phrase in _words.NoNumbers)
            if (Match(at, phrase) && LabelBefore(at) is null && WholeAt(at + phrase.Length) is null && UnitAt(at + phrase.Length) is null) // "one of these", but not "lap one of ten" and "the one forty-two"
            {
                next = at + phrase.Length;
                return null;
            }
        if (_words.Models.Contains(T(at).Text) && WholeAt(at + 1) is { } model)
        {
            next = model.Next;
            return null;
        }
        if (_words.Minus.Contains(T(at).Text) && Row(at + 1, ref next) is { } below && below.Can(FactKind.Celsius))
            return below with { From = at, Meanings = [.. below.Meanings.Select(meaning => meaning with { Value = -meaning.Value })] };
        // Whatever it belongs to, it is no amount: "usa 2ª na curva 1".
        if (IsWrittenOrdinal(at))
        {
            next = at + 2;
            return Ordinal(at);
        }
        return WholePhrase(at) ?? HalfOf(at) ?? PlaceNumber(at) ?? Ordinal(at) ?? UnitAndHalf(at) ?? Share(at) ?? Row(at, ref next);
    }

    /// <summary>"Half a dozen", "a couple of laps".</summary>
    private FoundNumber? WholePhrase(int at)
    {
        foreach (var (phrase, value, isShare) in _words.Whole)
            if (Match(at, phrase))
            {
                var next = at + phrase.Length;
                if (isShare) return One(at, next, value, FactKind.Percent, "", 10);
                var unit = UnitAt(next) ?? (_words.Fillers.Contains(T(next).Text) ? UnitAt(next + 1) : null);
                return One(at, unit?.Next ?? next, value * (unit?.Unit.Scale ?? 1), unit?.Unit, unit?.Unit.Scale ?? 1);
            }
        return null;
    }

    /// <summary>"Half a second", "meia volta".</summary>
    private FoundNumber? HalfOf(int at) =>
        _words.Half.Contains(T(at).Text) && UnitAt(_words.Articles.Contains(T(at + 1).Text) ? at + 2 : at + 1) is { Unit.Kind: not (FactKind.Points or FactKind.Count or FactKind.Places) } unit
            ? One(at, unit.Next, 0.5 * unit.Unit.Scale, unit.Unit, 0.5 * unit.Unit.Scale) : null;

    /// <summary>"P4".</summary>
    private FoundNumber? PlaceNumber(int at) => T(at).Text == "p" && WholeAt(at + 1) is { } place ? One(at, place.Next, place.Value, FactKind.Place, place.Digits) : null;

    /// <summary>"3rd", "3ª".</summary>
    private bool IsWrittenOrdinal(int at) => T(at).Kind == TokenKind.Whole && T(at + 1).Start == T(at).End && _words.OrdinalEndings.Contains(T(at + 1).Text);

    /// <summary>"Third gear", "in second", "décimo primeiro" and "3rd", but not "one second".</summary>
    private FoundNumber? Ordinal(int at)
    {
        var (value, to) = ((int)T(at).Value, at + 2);
        if (!IsWrittenOrdinal(at))
        {
            if (!_words.Ordinals.TryGetValue(T(at).Text, out value)) return null;
            to = at + 1;
            if (value is 10 or 20 && _words.Ordinals.TryGetValue(T(to).Text, out var ones) && ones < 10) (value, to) = (value + ones, to + 1);
        }
        var before = T(at - 1).Text;
        if (_words.OrdinalNouns.TryGetValue(T(to).Text, out var noun)) return noun is { } kind ? One(at, to + 1, value, kind, "") : null;
        var isAll = T(at - 1).Kind is TokenKind.None or TokenKind.Mark && T(to) is { Kind: TokenKind.None } or { Text: "." }; // "Primeiro."
        // "In second through turn one" is a gear.
        var isGear = value <= 8 && _words.Labels.Any(label => label.Value == FactKind.Corner && tokens.Exists(token => token.Text == label.Key));
        var isPlace = isAll || (_words.InPlace.Contains(before) && !isGear) || _words.PlaceAfter.Any(phrase => Match(to, phrase))
            // "You're tenth." and "a tenth"
            || (!_words.MayBeOrdinary.Contains(T(at).Text) && (!_words.Units.ContainsKey(T(at).Text) || T(to).Kind is TokenKind.None or TokenKind.Mark) && _words.BeforePlace.Contains(before) && !isGear);
        return isPlace ? One(at, to, value, FactKind.Place, "") : null;
    }

    /// <summary>"Segundo e meio" is 1.5: the one is not said.</summary>
    private FoundNumber? UnitAndHalf(int at) =>
        _words.TensNeedAnd && UnitAt(at) is { } unit && AndHalf(unit.Next) is { } next ? One(at, next, 1.5 * unit.Unit.Scale, unit.Unit, 0.5 * unit.Unit.Scale) : null;

    /// <summary>"Three quarters of a lap", "a quarter of an hour", "a third of the tank".</summary>
    private FoundNumber? Share(int at)
    {
        // "Quarter of an hour": the one is not said.
        var isBare = _words.Quarters.Contains(T(at).Text);
        if ((isBare ? new Whole(1, "", at) : WholeAt(at)) is not { Value: > 0 and < 4 } count) return null;
        var word = T(count.Next).Text;
        double parts = _words.Quarters.Contains(word) ? 4 : _words.Thirds.Contains(word) ? 3 : 0;
        if (parts == 0 || count.Value >= parts || (count.Value == 1 && !_words.Fillers.Contains(T(count.Next + 1).Text))) return null;
        var next = count.Next + 1;
        var after = next;
        while (after < next + 2 && (_words.Fillers.Contains(T(after).Text) || _words.Articles.Contains(T(after).Text))) after++;
        return UnitAt(after) is { Unit.Kind: FactKind.Laps or FactKind.Seconds or FactKind.Minutes } unit
            ? One(at, unit.Next, count.Value / parts * unit.Unit.Scale, unit.Unit, unit.Unit.Scale / parts)
            : isBare ? null : new FoundNumber(at, next, "", [new(count.Value / parts, null, 0.25), new(count.Value * 100 / parts, FactKind.Percent, 10)], []);
    }

    /// <summary>What was said in a row, before anybody asks what it means.</summary>
    /// <param name="Fraction">"Point two", or the seconds of "1 32.4".</param>
    /// <param name="Written">A number in digits with a point: then there are no others.</param>
    /// <param name="AnyJoined">There is an "and" between two of the numbers.</param>
    /// <param name="LateJoin">And not only between the first two.</param>
    private readonly record struct Said(List<Whole> Numbers, double? Fraction, double? Written, double Step, int To, bool AnyJoined = false, bool LateJoin = false);

    private Said? SaidAt(int at, FactKind? label)
    {
        var first = T(at);
        if (first.Kind == TokenKind.Decimal) return new([], null, first.Value, first.Step, at + 1);
        // "was a one thirty-two": the article is not part of the number
        if (first.Text.Length <= 2 && _words.Hundred.Count > 0 && _words.Articles.Contains(first.Text) && !_words.Hundred.Contains(T(at + 1).Text) && WholeAt(at + 1) is not null) return null;
        if (first.Text == "un" && WholeAt(at + 1) is not null) return null; // "un noventa por ciento", "un uno cincuenta y ocho"
        var (numbers, to, anyJoined, lateJoin) = (new List<Whole>(), at, false, false);
        if (_words.Double.Contains(first.Text) && WholeAt(at + 1) is { Digit: true } twice)
        {
            numbers.Add(new Whole(twice.Value * 11, twice.Digits + twice.Digits, twice.Next));
            to = twice.Next;
        }
        var isName = first.Kind == TokenKind.Whole && (label is not null || NamedByArticle(T(at - 1).Text) is not null); // "car 77 seven point two behind"
        while (numbers.Count < (isName ? 1 : 6))
        {
            var joined = numbers.Count > 0 && _words.AndJoins && _words.And.Contains(T(to).Text) && AndHalf(to) is null;
            var from = joined ? to + 1 : to;
            if (T(from) is { Kind: TokenKind.Decimal } seconds && !joined && numbers is [{ Value: < 10 }]) return new(numbers, seconds.Value, null, seconds.Step, from + 1); // "1 32.4"
            if (WholeAt(from, IsSix(from, at, numbers)) is not { } number) break;
            if (joined && numbers[^1].Value >= 10 && number.Value >= 10 && UnitAt(number.Next) is not null) break; // "10 e 12 voltas" are two
            anyJoined |= joined;
            lateJoin |= joined && numbers.Count > 1;
            numbers.Add(number);
            to = number.Next;
        }
        if (_words.Point.Contains(T(to).Text) && (numbers.Count > 0 || T(to).Text == "point") && FractionAt(to + 1) is { } digits && !(T(to).Text == "con" && IsWith(digits, label)))
            return new(numbers, digits.Value, null, digits.Step, digits.Next, anyJoined, lateJoin);
        return numbers.Count == 0 ? null : new(numbers, null, null, 1, to, anyJoined, lateJoin);
    }

    /// <summary>One or more whole numbers in a row with everything that may follow: a fraction, a half, a unit, seconds after minutes.</summary>
    private FoundNumber? Row(int at, ref int next)
    {
        var (first, label) = (T(at), LabelBefore(at));
        if (first.Kind == TokenKind.Clock)
            return new FoundNumber(at, UnitAt(at + 1)?.Next ?? at + 1, first.Text, [new(first.Value, FactKind.LapTime, first.Step), new(first.Value / 60, FactKind.Minutes, 1 / 60.0)], []);
        if (SaidAt(at, label) is not { } said) return null;

        var (numbers, fraction, written, step, to, anyJoined, lateJoin) = said;
        var digitsSaid = string.Concat(numbers.Select(number => number.Digits));
        var single = numbers.Count == 1 && fraction is null;
        if (single && AndHalf(to) is { } half)
        {
            var unit = UnitAt(half);
            return One(at, unit?.Next ?? half, (numbers[0].Value + 0.5) * (unit?.Unit.Scale ?? 1), unit?.Unit, 0.5 * (unit?.Unit.Scale ?? 1));
        }
        var unitAt = to;
        var follows = UnitAt(to);
        if (single && numbers[0].Article)
        {
            if (follows is null && label is null) return null;                                                                 // "a", "um carro"
            if (follows is { Unit.Kind: FactKind.Count or FactKind.Laps } counted && (counted.Unit.Kind == FactKind.Count && !IsStop(to) || _words.Units.ContainsKey(T(at - 1).Text)))
            {
                next = counted.Next;                                                                                           // "a car behind", "three percent a lap"
                return null;
            }
        }
        if (single && follows is { } time && AfterTime(at, to, time, numbers[0]) is { } whole) return whole;

        var kind = follows?.Unit.Kind ?? label;
        var scale = follows?.Unit.Scale ?? 1;
        to = follows?.Next ?? to;
        var measure = follows?.Unit.Measure ?? Measure.Any;
        List<NumberMeaning> meanings = written is { } value ? [new(value * scale, kind, step * scale)] : Meanings(numbers, lateJoin, fraction, step, kind, scale);
        if (single && follows is not null && label is { } also) meanings.Add(new(numbers[0].Value, also, 1));
        if (label is null && follows is null && fraction is null && numbers.Count > 0 && !numbers[0].Article && NamedByArticle(T(at - 1).Text) is { } named) meanings.Add(new(numbers[0].Value, named, 1));
        if (follows is { Unit.Counts: Counted.Cars } && _words.Labels.ContainsKey(T(unitAt).Text) && numbers is [{ Value: > 1 }]) meanings = [new(numbers[0].Value, FactKind.Name, 1)]; // "the 19 car"
        if (measure != Measure.Any) meanings = [.. meanings.Select(meaning => meaning with { Measure = measure })];
        Sharpen(meanings, at, ref to);
        var vague = single && numbers[0].Article && label is null && first.Text != "one" && kind is FactKind.Laps or FactKind.Count or FactKind.Places or FactKind.Points;
        return new FoundNumber(at, to, digitsSaid.Length > 0 ? digitsSaid : first.Text, meanings, Parts(numbers, anyJoined, fraction, label, follows?.Unit), scale,
            Vague: vague, Counts: follows?.Unit.Counts ?? Counted.Something, More: follows is not null && Match(unitAt, ["more"]));
    }

    /// <summary>Everything a row of whole numbers can mean. "Um e oito" is 1.8 and 1:08; "one thirty-two four" is 1:32.4; "six three" is 63.</summary>
    private static List<NumberMeaning> Meanings(List<Whole> numbers, bool lateJoin, double? fraction, double step, FactKind? kind, double scale)
    {
        var all = new List<NumberMeaning>(4);
        var rest = fraction ?? 0;
        var canBeTime = kind is null or FactKind.Seconds or FactKind.LapTime or FactKind.Laps or FactKind.LapNumber && scale == 1;
        void Plain(double value, double size) => all.Add(new(value * scale, kind, size * scale));
        void Time(double seconds, double size) => all.Add(new(seconds, FactKind.LapTime, size));

        if (numbers.Count == 0) Plain(rest, step);
        if (numbers is [var only])
        {
            Plain(only.Value + rest, step);
            if (only.TensAndDigit && fraction is null && kind is null or FactKind.LapTime) Time((only.Value / 10 * 10) + (only.Value % 10 / 10.0), 0.1);
            if (only.Value < 10 && rest >= 10) Time((only.Value * 60) + rest, step);
        }
        if (numbers is [var a, var b])
        {
            if (fraction is null && b.Digit) Plain(a.Value + (b.Value / 10.0), 0.1);
            if (fraction is null && b.Value is >= 10 and < 100) Plain(a.Value + (b.Value / 100.0), 0.01);
            if (canBeTime && a.Value < 10 && b.Value < 60)
            {
                Time((a.Value * 60) + b.Value + rest, step);
                if (b.TensAndDigit && fraction is null) Time((a.Value * 60) + (b.Value / 10 * 10) + (b.Value % 10 / 10.0), 0.1); // "one twenty one"
            }
        }
        if (numbers is [var minutes, var tens, var last])
        {
            if (tens is { Digit: true, Value: 0 } && last.Digit)
            {
                Time((minutes.Value * 60) + last.Value + rest, step);
                if (fraction is null) Plain(minutes.Value + (last.Value / 100.0), 0.01);
            }
            else if (canBeTime && minutes.Value < 10 && tens.Value < 60 && fraction is null) Time((minutes.Value * 60) + tens.Value + Fraction(last), Size(last));
            if (tens.Digit && last.Digit && fraction is null) Plain(minutes.Value + (tens.Value / 10.0) + (last.Value / 100.0), 0.01);
        }
        if (numbers is [{ Value: < 10 } minute, { Digit: true, Value: 0 }, var second, var tenth] && fraction is null) Time((minute.Value * 60) + second.Value + Fraction(tenth), Size(tenth));
        var digits = string.Concat(numbers.Select(number => number.Digits));
        // "27 -3" is no number together.
        if (numbers.Count > 1 && fraction is null && !lateJoin && digits.Length <= 4 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var joined)) Plain(joined, 1);
        return all;

        static double Fraction(Whole number) => number.Value * Size(number);
        static double Size(Whole number) => Math.Pow(10, -number.Digits.Length);
    }

    /// <summary>The same row read as separate numbers: "lap 12, 2 stops", "between 10 and 12".</summary>
    private static List<FoundNumber> Parts(List<Whole> numbers, bool joined, double? fraction, FactKind? label, Unit? unit)
    {
        var parts = new List<FoundNumber>();
        var isTime = label is null && numbers.Count > 1 && numbers[0].Value < 10 && (numbers.Count > 2 || fraction is not null || (numbers[1].Value is >= 10 and < 60 && unit is null));
        if (numbers.Count < 2 || (label is null && unit is null && !joined) || isTime) return parts;
        for (var i = 0; i < numbers.Count; i++)
        {
            var last = i == numbers.Count - 1;
            var ofUnit = unit is not null && (last || i > 0 || label is null);
            var kind = ofUnit ? unit!.Value.Kind : i == 0 ? label : null;
            if (numbers[i].Article && kind is null && !(last && fraction is not null)) continue; // "car nineteen a", but "car nineteen one point four"
            var scale = ofUnit ? unit!.Value.Scale : 1;
            parts.Add(new FoundNumber(0, 0, numbers[i].Digits, [new((numbers[i].Value + (last ? fraction ?? 0 : 0)) * scale, kind, scale)], [], Counts: ofUnit ? unit!.Value.Counts : Counted.Something));
        }
        return parts;
    }

    /// <summary>What comes after "one minute", "one hour" or "one second": the rest of the time, or "and a half".</summary>
    private FoundNumber? AfterTime(int at, int unitAt, (Unit Unit, int Next) unit, Whole number)
    {
        var next = unit.Next;
        var rest = _words.And.Contains(T(next).Text) ? next + 1 : next;
        if (unit.Unit is { Kind: FactKind.Minutes, Scale: 1 })
        {
            double seconds = 0, step = 1;
            var to = next;
            if (TenthsAfter(ref to, ref seconds, ref step)) { }
            else if (T(rest) is { Kind: TokenKind.Decimal } written) (seconds, step, to) = (written.Value, written.Step, rest + 1);
            else if (WholeAt(rest) is { Value: < 60 } whole && (!whole.Article || _words.Point.Contains(T(whole.Next).Text) || UnitAt(whole.Next)?.Unit.Kind == FactKind.Seconds))
            {
                (seconds, to) = (whole.Value, whole.Next);
                if (_words.Point.Contains(T(to).Text) && FractionAt(to + 1) is { } digits) (seconds, step, to) = (seconds + digits.Value, digits.Step, digits.Next);
                else if (WholeAt(to) is { Digit: true } tenth) (seconds, step, to) = (seconds + (tenth.Value / 10.0), 0.1, tenth.Next);
            }
            if (to > next)
            {
                if (UnitAt(to) is { Unit: { Kind: FactKind.Seconds, Scale: 1 } } said)
                {
                    to = said.Next;
                    TenthsAfter(ref to, ref seconds, ref step);
                }
                if (number.Value < 10 || step < 1)
                {
                    List<NumberMeaning> time = [new((number.Value * 60) + seconds, FactKind.LapTime, step), new(number.Value + (seconds / 60), FactKind.Minutes, 1 / 60.0)];
                    Sharpen(time, at, ref to);
                    return new FoundNumber(at, to, "", time, []);
                }
            }
            if (_words.Flat.Contains(T(next).Text)) return One(at, next + 1, number.Value * 60, FactKind.LapTime, "", 0.1);
        }
        if (AndHalf(next) is { } half) return One(at, half, (number.Value + 0.5) * unit.Unit.Scale, unit.Unit, 0.5 * unit.Unit.Scale);
        if (unit.Unit is { Kind: FactKind.Minutes, Scale: 60 } && WholeAt(rest) is { Value: < 60 } minutes && (!minutes.Article || UnitAt(minutes.Next)?.Unit.Kind == FactKind.Minutes))
            return One(at, UnitAt(minutes.Next) is { Unit: { Kind: FactKind.Minutes, Scale: 1 } } word ? word.Next : minutes.Next, (number.Value * 60) + minutes.Value, FactKind.Minutes, "");
        if (unit.Unit is { Kind: FactKind.Seconds, Scale: 1 } && _words.Units.ContainsKey(T(unitAt).Text))
        {
            double seconds = number.Value, step = 1;
            if (TenthsAfter(ref next, ref seconds, ref step))
                return One(at, next, seconds, FactKind.Seconds, "", step);
        }
        return null;
    }

    /// <summary>"... and three tenths", and in Portuguese and Spanish "um segundo e oito".</summary>
    private bool TenthsAfter(ref int at, ref double seconds, ref double step)
    {
        var and = _words.And.Contains(T(at).Text);
        if (WholeAt(and ? at + 1 : at) is not { } number) return false;
        if (UnitAt(number.Next) is { Unit: { Kind: FactKind.Seconds, Scale: < 1 } } unit) (seconds, step, at) = (seconds + (number.Value * unit.Unit.Scale), unit.Unit.Scale, unit.Next);
        // "Onze segundos e seis vírgula cinco" are two numbers.
        else if (and && _words.TensNeedAnd && number is { Digit: true, Article: false } && UnitAt(number.Next) is null && !_words.Point.Contains(T(number.Next).Text))
            (seconds, step, at) = (seconds + (number.Value / 10.0), 0.1, number.Next);
        else return false;
        return true;
    }

    /// <summary>"Flat" makes a time exact to the tenth; "a low thirty-two" and "trinta e dois alto" are halves of that second.</summary>
    private void Sharpen(List<NumberMeaning> meanings, int from, ref int to)
    {
        var before = T(from - 1).Text;
        var after = T(to).Text;
        var flat = _words.Flat.Contains(after);
        var low = _words.Low.Contains(before) || _words.Low.Contains(after);
        var high = _words.High.Contains(before) || _words.High.Contains(after);
        if (!(flat || low || high)) return;
        var used = false;
        for (var i = 0; i < meanings.Count; i++)
            if (meanings[i] is { Step: 1, Kind: null or FactKind.LapTime or FactKind.Seconds, Value: >= 20 } time)
            {
                meanings[i] = flat ? time with { Step = 0.1 } : time with { Value = time.Value + (low ? 0.25 : 0.75), Step = 0.5 };
                used = true;
            }
        if (used && (flat || _words.Low.Contains(after) || _words.High.Contains(after))) to++;
    }

    /// <summary>"About", "under" or "more than" before the number, "or so" after it.</summary>
    private Limit LimitOf(FoundNumber number)
    {
        // In Portuguese and Spanish "dentro de cinco minutos" is not within, but in five minutes.
        if (Join(number.From - 2, 2) == "dentro de" && !number.Can(FactKind.Seconds)) return Limit.Exactly;
        for (var back = 1; back <= 3; back++)
        {
            var at = number.From - back;
            if (at < 0) break;
            for (var length = 3; length > 0; length--)
                if (at - length + 1 >= 0 && _words.Limits.TryGetValue(Join(at - length + 1, length), out var limit)) return limit;
            if (!_words.Fillers.Contains(T(at).Text) && !_words.Labels.ContainsKey(T(at).Text)) break;
        }
        for (var length = 3; length > 1; length--)
            if (T(number.To + length - 1).Text is not ("de" or "que" or "than") && _words.Limits.TryGetValue(Join(number.To, length), out var limit)) return limit; // "or more", but not "eight laps more than you"
            else // "Twelve laps of fuel at most."
                for (var at = number.To + 1; at <= number.To + 3 && T(at - 1).Kind == TokenKind.Word; at++)
                    if (T(at + length).Kind is TokenKind.Mark or TokenKind.None && _words.Limits.TryGetValue(Join(at, length), out limit) && limit is Limit.AtMost or Limit.AtLeast) return limit;
        return Limit.Exactly;
    }

    /// <summary>"Between ten and twelve laps", "two or three tenths", "lap 12 or 13": what is said once counts for both.</summary>
    private void ShareUnits(List<FoundNumber> found)
    {
        for (var i = 0; i + 1 < found.Count; i++)
        {
            var (first, second) = (found[i], found[i + 1]);
            if (second.From - first.To != 1 || !_words.Range.Contains(T(first.To).Text) || first.Meanings.Count == 0 || second.Meanings.Count == 0) continue;
            var canShare = (first.Scale == 1 && first.Meanings[0].Kind is FactKind.Laps or FactKind.Seconds or FactKind.Litres) || second.Meanings.All(meaning => meaning.Step >= 1); // not "car 19 and 3.5"
            var canBorrow = second.Meanings[0].Kind is not (FactKind.Place or FactKind.LapNumber or FactKind.Count or FactKind.Points or FactKind.Corner) || first.Meanings.All(meaning => meaning.Step >= 1); // not "3.8 to P3"
            if (first.Bare && !second.Bare && canBorrow) found[i] = Lend(first, second);
            else if (second.Bare && !first.Bare && canShare) found[i + 1] = Lend(second, first);
        }

        static FoundNumber Lend(FoundNumber to, FoundNumber from) =>
            to with { Meanings = [.. to.Meanings.Select(meaning => new NumberMeaning(meaning.Value * from.Scale, from.Meanings[0].Kind, meaning.Step * from.Scale, from.Meanings[0].Measure))] };
    }

    /// <summary>"O 19" is a car and "na 71" a lap: nothing else is called by its number alone.</summary>
    private FactKind? NamedByArticle(string article) => _words.BeforeCar.Contains(article) ? FactKind.Name : _words.BeforeLap.Contains(article) ? FactKind.LapNumber : null;

    private FactKind? LabelBefore(int at)
    {
        for (var i = at - 1; i >= Math.Max(0, at - 2); i--)
        {
            if (_words.Labels.TryGetValue(T(i).Text, out var kind)) return _words.Limits.ContainsKey(Join(i - 1, 2)) || (kind == FactKind.Name && i < at - 1) ? null : kind; // not "por volta de dez", "a car in 2.3"
            if (!_words.Fillers.Contains(T(i).Text)) return null;
        }
        return null;
    }

    private (Unit Unit, int Next)? UnitAt(int at)
    {
        if (T(at).Kind is TokenKind.None or TokenKind.Whole) return null;
        if (T(at).Text == "more") at++;
        for (var length = 4; length > 0; length--)
            if (_words.Units.TryGetValue(length == 1 ? T(at).Text : Join(at, length), out var unit))
                return length == 1 && _words.Ordinals.ContainsKey(T(at).Text) && _words.OrdinalNouns.ContainsKey(T(at + 1).Text) ? null : (unit, at + length); // "a second stop"
        return null;
    }

    private bool IsStop(int at) => lexicon["unit.stops"].Contains(T(at).Text) || lexicon["unit.stops"].Contains(Join(at, 2));

    /// <summary>"Three tenths a lap" and "two litres a lap" are other facts than three tenths and two litres.</summary>
    private static FoundNumber PerLap(FoundNumber number, int next)
    {
        var meanings = number.Meanings.Where(meaning => meaning.Kind is null or FactKind.Seconds or FactKind.Litres)
            .Select(meaning => meaning with { Kind = meaning.Kind == FactKind.Litres ? FactKind.LitresPerLap : FactKind.SecondsPerLap }).ToList();
        return meanings.Count > 0 ? number with { To = next, Meanings = meanings, Parts = [] } : number;
    }

    private int? PerLapAt(int at)
    {
        foreach (var phrase in _words.PerLap)
        {
            if (!Match(at, phrase)) continue;
            var next = at + phrase.Length;
            if (T(next).Text is not ("de" or "da" or "das") || (T(next + 1).Kind is TokenKind.Word && WholeAt(next + 1) is null)) return next; // not "por volta de dez"
        }
        return null;
    }

    private string Join(int at, int length) => at < 0 || at + length > tokens.Count ? "" : string.Join(' ', Enumerable.Range(at, length).Select(i => tokens[i].Text));

    /// <summary>Spanish "con": "uno con cinco" is 1.5, "vuelta doce con dos paradas" is not.</summary>
    private bool IsWith((double Value, double Step, int Next) digits, FactKind? label) =>
        digits.Step < 0.1 || label is not null || UnitAt(digits.Next) is { Unit.Kind: not (FactKind.Seconds or FactKind.Litres) };

    private (double Value, double Step, int Next)? FractionAt(int at)
    {
        var digits = "";
        while (digits.Length < 4 && T(at).Text is not ("a" or "an" or "uma" or "un" or "una") && WholeAt(at) is { Digits: not ['-', ..] } number) (digits, at) = (digits + number.Digits, number.Next);
        if (digits.Length == 0) return null;
        var step = Math.Pow(10, -digits.Length);
        return (double.Parse(digits, CultureInfo.InvariantCulture) * step, step, at);
    }

    /// <summary>"... and a half", "... e meia". Not "dois e meia três": there it is a six.</summary>
    private int? AndHalf(int at)
    {
        if (!_words.And.Contains(T(at).Text)) return null;
        var half = _words.Articles.Contains(T(at + 1).Text) ? at + 2 : at + 1;
        if (!_words.Half.Contains(T(half).Text) || (T(half).Text == _words.SixOrHalf && WholeAt(half + 1) is { Digit: true, Article: false })) return null;
        return half + 1;
    }

    /// <summary>Brazil says "meia" for 6 when it reads digits one by one: "carro meia três".</summary>
    private bool IsSix(int at, int start, List<Whole> before)
    {
        if (_words.SixOrHalf is null || T(at).Text != _words.SixOrHalf) return false;
        if (before.Count > 0) return before.All(number => number.Digit) && UnitAt(at + 1) is null;
        return LabelBefore(start) == FactKind.Name || WholeAt(at + 1) is { Digit: true, Article: false };
    }

    private Whole? WholeAt(int at, bool six = false)
    {
        var token = T(at);
        if (six) return new Whole(6, "6", at + 1, Digit: true);
        if (token.Kind == TokenKind.Whole) return new Whole((long)token.Value, token.Text, at + 1, token.Text.Length == 1);
        if (token.Kind != TokenKind.Word) return null;
        var number = BelowThousand(at);
        if (_words.Thousand.Contains(T(number?.Next ?? at).Text))
        {
            var value = (number?.Value ?? 1) * 1000;
            var next = (number?.Next ?? at) + 1;
            if (BelowThousand(_words.And.Contains(T(next).Text) ? next + 1 : next) is { } rest) (value, next) = (value + rest.Value, rest.Next);
            number = new Whole(value, "", next);
        }
        return number is { } found ? found with { Digits = found.Value.ToString(CultureInfo.InvariantCulture) } : null;
    }

    private Whole? BelowThousand(int at)
    {
        var word = T(at).Text;
        if (_words.Hundreds.TryGetValue(word, out var hundreds))
        {
            // "duzentos e quarenta", "doscientos cuarenta"; Portuguese always has the "e"
            var and = _words.And.Contains(T(at + 1).Text);
            return (and || !_words.AndJoins) && BelowHundred(and ? at + 2 : at + 1) is { } rest ? new Whole(hundreds + rest.Value, "", rest.Next) : new Whole(hundreds, "", at + 1);
        }
        var alone = _words.Hundred.Contains(word);
        if (alone || (_words.Hundred.Contains(T(at + 1).Text) && _words.Small.GetValueOrDefault(word) is > 0 and < 20))
        {
            var value = alone ? 100 : _words.Small[word] * 100;
            var next = at + (alone ? 1 : 2);
            var and = _words.And.Contains(T(next).Text);
            var last = and ? next + 1 : next;
            return BelowHundred(last) is { } rest && T(last).Text is not ("a" or "an") && (and || T(last).Text != "one") ? new Whole(value + rest.Value, "", rest.Next) : new Whole(value, "", next);
        }
        return BelowHundred(at);
    }

    private Whole? BelowHundred(int at)
    {
        var word = T(at).Text;
        if (_words.Tens.TryGetValue(word, out var tens))
        {
            var and = _words.TensNeedAnd && _words.And.Contains(T(at + 1).Text);
            var unit = and ? at + 2 : at + 1;
            return _words.Small.GetValueOrDefault(T(unit).Text) is > 0 and < 10 and var digit ? new Whole(tens + digit, "", unit + 1, TensAndDigit: !and) : new Whole(tens, "", at + 1);
        }
        return _words.Small.TryGetValue(word, out var small) ? new Whole(small, "", at + 1, small < 10, _words.Articles.Contains(word)) : null;
    }

    private static FoundNumber One(int at, int next, double value, FactKind kind, string digits, double step = 1) => new(at, next, digits, [new(value, kind, step)], []);

    private static FoundNumber One(int at, int next, double value, Unit? unit, double step) =>
        new(at, next, "", [new(value, unit?.Kind, step, unit?.Measure ?? Measure.Any)], [], unit?.Scale ?? 1, Counts: unit?.Counts ?? Counted.Something);
}
