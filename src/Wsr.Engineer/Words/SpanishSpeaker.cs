using Wsr.Core.Race;

namespace Wsr.Engineer.Words;

internal sealed class SpanishSpeaker : Speaker
{
    private static readonly string[] Low = ("cero uno dos tres cuatro cinco seis siete ocho nueve diez once doce trece catorce quince dieciséis diecisiete dieciocho diecinueve "
        + "veinte veintiuno veintidós veintitrés veinticuatro veinticinco veintiséis veintisiete veintiocho veintinueve").Split(' ');
    private static readonly string[] Tens = "treinta cuarenta cincuenta sesenta setenta ochenta noventa".Split(' ');
    private static readonly string[] Hundreds = "ciento doscientos trescientos cuatrocientos quinientos seiscientos setecientos ochocientos novecientos".Split(' ');
    private static readonly string[] Gears = "primera segunda tercera cuarta quinta sexta séptima octava".Split(' ');
    private readonly bool _spain;

    public SpanishSpeaker(Language language) : base(language) => _spain = language == Language.Spain;

    private protected override Noun Lap => new("vuelta", "vueltas", true);
    private protected override Noun Second => new("segundo", "segundos");
    private protected override Noun Tenth => new("décima", "décimas", true);
    private protected override Noun Hundredth => new("centésima", "centésimas", true);
    private protected override Noun Thousandth => new("milésima", "milésimas", true);
    private protected override Noun Minute => new("minuto", "minutos");
    private protected override Noun Hour => new("hora", "horas", true);
    private protected override Noun Litre => new("litro", "litros");
    private protected override Noun Gallon => new("galón", "galones");
    private protected override Noun Degree => new("grado", "grados");
    private protected override Noun Metre => new("metro", "metros");
    private protected override Noun Kilometre => new("kilómetro", "kilómetros");
    private protected override Noun Millimetre => new("milímetro", "milímetros");
    private protected override Noun Point => new("punto", "puntos");
    private protected override Noun Position => new("posición", "posiciones", true);
    private protected override Noun Stop => new("parada", "paradas", true);
    private protected override Noun Car => _spain ? new("coche", "coches") : new("auto", "autos");
    private protected override Noun MetricSpeed => new("kilómetro por hora", "kilómetros por hora");
    private protected override Noun ImperialSpeed => new("milla por hora", "millas por hora", true);

    private protected override string PerLap => "por vuelta";
    private protected override string Percent => "por ciento";
    private protected override string Zero => "cero";
    private protected override string Comma => _spain ? "coma" : "punto";
    private protected override string LessThan => "menos de";
    private protected override string And => " y ";
    public override string IThink => ", creo";

    private protected override string Half(Noun noun) => (noun.Feminine ? "media " : "medio ") + noun.One;

    private protected override string AndHalf(long whole, Noun noun) => Count(whole, noun) + (noun.Feminine ? " y media" : " y medio");

    private protected override string Flat(bool afterMinutes, bool many) => _spain ? many ? "clavados" : "clavado" : !afterMinutes ? "cero" : many ? "exactos" : "exacto";

    private protected override string Number(long value, Form form)
    {
        if (value < 0) return "menos " + Number(-value, form);
        if (value % 10 == 1 && value < 100 && value != 11 && form != Form.Alone)
        {
            var one = form == Form.Feminine ? "una" : "un";
            return value == 1 ? one : value == 21 ? form == Form.Feminine ? "veintiuna" : "veintiún" : $"{Tens[(value / 10) - 3]} y {one}";
        }
        if (value < 30) return Low[value];
        if (value < 100) return Tens[(value / 10) - 3] + (value % 10 == 0 ? "" : " y " + Low[value % 10]);
        if (value == 100) return "cien";
        if (value < 1000)
        {
            var hundreds = Hundreds[(value / 100) - 1];
            return (form == Form.Feminine && value >= 200 ? hundreds[..^2] + "as" : hundreds) + (value % 100 == 0 ? "" : " " + Number(value % 100, form));
        }
        return (value < 2000 ? "mil" : Number(value / 1000, Form.Masculine) + " mil") + (value % 1000 == 0 ? "" : " " + Number(value % 1000, form));
    }

    private protected override string Fraction(string digits)
    {
        var rest = digits.TrimStart('0');
        return string.Concat(Enumerable.Repeat("cero ", digits.Length - rest.Length)) + Number(long.Parse(rest));
    }

    public override string Gear(int gear) => gear switch
    {
        < 0 => _spain ? "marcha atrás" : "reversa",
        0 => "punto muerto",
        <= 8 => Gears[gear - 1] + " marcha",
        _ => "marcha " + Number(gear),
    };

    public override string Sector(int sector) => "sector " + Number(sector);

    public override string CarDigits(string number) => IsReadAsOne(number) ? Number(int.Parse(number)) : DigitByDigit(number, "seis");

    public override string At(Place place) => place switch
    {
        { Kind: PlaceKind.Turn, Name.Length: > 0 } => Meaning.GenderOf(place.Name, Language) switch { 'f' => "en la ", 'm' => "en el ", 'p' => "en las ", _ => "en " } + place.Name,
        { Kind: PlaceKind.Turn, Turn: > 0 } => "en la " + Named(place),
        { Kind: PlaceKind.StraightAfterTurn } => "en " + Named(place),
        _ => $"al {Number(Round(place.Fraction * 100))} por ciento de la vuelta",
    };

    public override string Named(Place place) => place switch
    {
        { Kind: PlaceKind.StraightAfterTurn, Name.Length: > 0 } => "la recta después de " + place.Name,
        { Kind: PlaceKind.StraightAfterTurn } => "la recta después de la " + Named(place with { Kind = PlaceKind.Turn }),
        { Name.Length: > 0 } => place.Name,
        { Turn: > 0 } => "curva " + Number(place.Turn),
        _ => $"{Number(Round(place.Fraction * 100))} por ciento de la vuelta",
    };

    private protected override string About(string words, double value, bool feminine, bool countable) => (countable ? feminine ? "unas " : "unos " : "cerca de ") + words;

    private protected override string Ago(string words) => "hace " + words;

    public override string MeasuredAgo(string ago) => ", medido " + ago;
}
