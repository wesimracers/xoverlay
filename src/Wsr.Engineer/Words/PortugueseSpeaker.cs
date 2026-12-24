using Wsr.Core.Race;

namespace Wsr.Engineer.Words;

internal sealed class PortugueseSpeaker : Speaker
{
    private static readonly string[] Low = "zero um dois três quatro cinco seis sete oito nove dez onze doze treze quatorze quinze dezesseis dezessete dezoito dezenove".Split(' ');
    private static readonly string[] LowPortugal = "zero um dois três quatro cinco seis sete oito nove dez onze doze treze catorze quinze dezasseis dezassete dezoito dezanove".Split(' ');
    private static readonly string[] Tens = "vinte trinta quarenta cinquenta sessenta setenta oitenta noventa".Split(' ');
    private static readonly string[] Hundreds = "cento duzentos trezentos quatrocentos quinhentos seiscentos setecentos oitocentos novecentos".Split(' ');
    private static readonly string[] Gears = "primeira segunda terceira quarta quinta sexta sétima oitava".Split(' ');
    private readonly bool _brazil;

    public PortugueseSpeaker(Language language) : base(language) => _brazil = language == Language.Brazil;

    private protected override Noun Lap => new("volta", "voltas", true);
    private protected override Noun Second => new("segundo", "segundos");
    private protected override Noun Tenth => new("décimo", "décimos");
    private protected override Noun Hundredth => new("centésimo", "centésimos");
    private protected override Noun Thousandth => new("milésimo", "milésimos");
    private protected override Noun Minute => new("minuto", "minutos");
    private protected override Noun Hour => new("hora", "horas", true);
    private protected override Noun Litre => new("litro", "litros");
    private protected override Noun Gallon => new("galão", "galões");
    private protected override Noun Degree => new("grau", "graus");
    private protected override Noun Metre => new("metro", "metros");
    private protected override Noun Kilometre => _brazil ? new("quilômetro", "quilômetros") : new("quilómetro", "quilómetros");
    private protected override Noun Millimetre => new("milímetro", "milímetros");
    private protected override Noun Point => new("ponto", "pontos");
    private protected override Noun Position => new("posição", "posições", true);
    private protected override Noun Stop => _brazil ? new("parada", "paradas", true) : new("paragem", "paragens", true);
    private protected override Noun Car => new("carro", "carros");
    private protected override Noun MetricSpeed => new(Kilometre.One + " por hora", Kilometre.Many + " por hora");
    private protected override Noun ImperialSpeed => new("milha por hora", "milhas por hora", true);

    private protected override string PerLap => "por volta";
    private protected override string Percent => "por cento";
    private protected override string Zero => "zero";
    private protected override string Comma => "vírgula";
    private protected override string LessThan => "menos de";
    private protected override string And => " e ";
    public override string IThink => _brazil ? ", eu acho" : ", acho eu";

    private protected override string Half(Noun noun) => (noun.Feminine ? "meia " : "meio ") + noun.One;

    private protected override string AndHalf(long whole, Noun noun) => Count(whole, noun) + (noun.Feminine ? " e meia" : " e meio");

    /// <summary>"Um trinta e dois cravado" is Brazilian; in Portugal the zero is said.</summary>
    private protected override string Flat(bool afterMinutes, bool many) => _brazil ? many ? "cravados" : "cravado" : !afterMinutes ? "zero" : many ? "exatos" : "exato";

    private protected override string Number(long value, Form form)
    {
        var feminine = form == Form.Feminine;
        if (value < 0) return "menos " + Number(-value, form);
        if (value < 20) return feminine && value is 1 or 2 ? value == 1 ? "uma" : "duas" : (_brazil ? Low : LowPortugal)[value];
        if (value < 100) return Tens[(value / 10) - 2] + (value % 10 == 0 ? "" : " e " + Number(value % 10, form));
        if (value == 100) return "cem";
        if (value < 1000)
        {
            var hundreds = Hundreds[(value / 100) - 1];
            return (feminine && value >= 200 ? hundreds[..^2] + "as" : hundreds) + (value % 100 == 0 ? "" : " e " + Number(value % 100, form));
        }
        var rest = value % 1000;
        return (value < 2000 ? "mil" : Number(value / 1000, form) + " mil") + (rest == 0 ? "" : (rest < 100 || rest % 100 == 0 ? " e " : " ") + Number(rest, form));
    }

    private protected override string Fraction(string digits)
    {
        var rest = digits.TrimStart('0');
        return string.Concat(Enumerable.Repeat("zero ", digits.Length - rest.Length)) + Number(long.Parse(rest));
    }

    public override string Gear(int gear) => gear switch
    {
        < 0 => _brazil ? "ré" : "marcha-atrás",
        0 => _brazil ? "neutro" : "ponto morto",
        <= 8 => Gears[gear - 1] + (_brazil ? " marcha" : " velocidade"),
        _ => "marcha " + Number(gear),
    };

    public override string Sector(int sector) => "setor " + Number(sector);

    /// <summary>Brazil says "meia" for a six between other digits.</summary>
    public override string CarDigits(string number) => IsReadAsOne(number) ? Number(int.Parse(number)) : DigitByDigit(number, _brazil ? "meia" : "seis");

    public override string At(Place place) => place switch
    {
        { Kind: PlaceKind.Turn, Name.Length: > 0 } => Meaning.GenderOf(place.Name, Language) switch { 'f' => "na ", 'm' => "no ", 'p' => "nos ", _ => "em " } + place.Name,
        { Kind: PlaceKind.Turn, Turn: > 0 } => "na " + Named(place),
        { Kind: PlaceKind.StraightAfterTurn } => "n" + Named(place),
        _ => $"a {Number(Round(place.Fraction * 100))} por cento da volta",
    };

    public override string Named(Place place) => place switch
    {
        { Kind: PlaceKind.StraightAfterTurn, Name.Length: > 0 } => "a reta depois " + Meaning.GenderOf(place.Name, Language) switch { 'f' => "da ", 'm' => "do ", 'p' => "dos ", _ => "de " } + place.Name,
        { Kind: PlaceKind.StraightAfterTurn } => "a reta depois da " + Named(place with { Kind = PlaceKind.Turn }),
        { Name.Length: > 0 } => place.Name,
        { Turn: > 0 } => "curva " + Number(place.Turn),
        _ => $"{Number(Round(place.Fraction * 100))} por cento da volta",
    };

    private protected override string About(string words, double value, bool feminine, bool countable) => (countable ? feminine ? "umas " : "uns " : "cerca de ") + words;

    private protected override string Ago(string words) => "há " + words;

    public override string MeasuredAgo(string ago) => ", medido " + ago;
}
