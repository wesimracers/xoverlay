namespace Wsr.Engineer.Words;

/// <summary>"Save the clip." An order to the app and no question to him, so only the whole sentence counts: whatever else he says stays what it was.</summary>
public static class ClipWords
{
    /// <param name="Polite">Say nothing here, wherever they stand.</param>
    /// <param name="Verbs">Begin it. Those before the bar need a clip behind them, for the others a "that" or the last seconds are enough.</param>
    /// <param name="Small">May stand between them.</param>
    private sealed record List(string Polite, string Verbs, string Small, string Things, string Last, string Time)
    {
        public bool Asks(string[] said)
        {
            var words = Array.FindAll(said, word => !Has(Polite, word));
            var parts = Verbs.Split('|');
            if (words.Length < 2 || !(Has(parts[0], words[0]) || Has(parts[1], words[0]))) return false;
            var rest = Array.FindAll(words[1..], word => !Has(Small, word));
            return rest switch
            {
                [] => Has(parts[1], words[0]),
                [var thing] when Has(Things, thing) => true,
                // "The last thirty seconds", "the last couple of seconds", and no "make it last a minute".
                [var last, .. { Length: <= 2 }, var time] => Has(Last, last) && Has(Time, time) && Has(parts[1], words[0]),
                _ => false,
            };
        }

        private static bool Has(string list, string word) => $" {list} ".Contains($" {word} ", StringComparison.Ordinal);
    }

    private static readonly List[] Lists =
    [
        new("please hey ok okay can could you quick quickly now for", "make get take keep grab | save clip record capture film", "the a that this my me it of", "clip video replay film", "last", "seconds second minute minutes"),
        new("por favor ei oi ai voce pode podes agora pra para mim", "faz faca fazer guarda guarde guardar | salva salve salvar grava grave gravar clipa clipar captura capturar filma filmar", "o a os as um uma esse essa este esta isso isto me do da dos", "clipe clip video replay filme", "ultimos ultimas ultimo ultima", "segundos segundo minuto minutos"),
        new("por favor oye eh puedes puede ahora para mi", "haz haga hacer | guarda guarde guardar guardame graba grabe grabar grabame grabalo salva salvar captura capturar filma filmar", "el la los las un una ese esa este esta eso esto me lo de del", "clip video repeticion replay", "ultimos ultimas ultimo ultima", "segundos segundo minuto minutos"),
    ];

    /// <summary>In any of the three languages: many drivers say it in English whatever they speak else.</summary>
    public static bool Asks(string said)
    {
        var words = Token.Fold(said).Split([' ', ',', '.', '!', '?', '¡', '¿', ';', ':', '-', '"'], StringSplitOptions.RemoveEmptyEntries);
        return Array.Exists(Lists, list => list.Asks(words));
    }
}
