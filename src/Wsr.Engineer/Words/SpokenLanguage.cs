namespace Wsr.Engineer.Words;

/// <summary>
/// In which of the engineer's languages somebody has spoken. Drivers mix: "qual o gap pro da frente?" is Portuguese. The small words decide, because nobody borrows
/// those, and only words that the two other languages do not have. A wrong guess would let him answer in a language that nobody speaks, so a doubt is no answer.
/// </summary>
public static class SpokenLanguage
{
    /// <summary>One word alone, "combustível?", says too little: the ears may have misheard it.</summary>
    private const int Least = 2;

    /// <summary>
    /// English, Portuguese, Spanish. None stands in two of them, and those of racing are not English: "box", "gap" and "fuel" are said everywhere. Without accents, except where the
    /// accent is what tells them apart: "la" is Spanish, "lá" Portuguese.
    /// </summary>
    private static readonly HashSet<string>[] Own =
    [
        [.. "the is are was were am i im my we you your youre it its this that these those he his him hes shes they them there here how hows what whats when whens where wheres who whos why which much many does did dont doesnt didnt have has had got need should could would will can cant and but or not of for in on at with from by be been until make going think now give show tell losing lose best next enough before after let up again anything something remind stop talk talking about any please front time more one say said happened wheel feels heavy left right take save our out so shut stay keep".Split(' ')],
        [.. "o os um uma uns umas meu minha meus minhas nao voce voces eu ele ela eles elas gente tem temos tenho estou sao foi do da das na nas pelo pela pelos pelas num numa ao aos qual quais quanto quanta quantos quantas quando quem onde pneu pneus combustivel volta voltas freio frear freada freando travar travagem diferenca tras mais agora ainda ate fim preciso precisa falta fala falar isso isto esse essa aquele aquela muito muita bem bom boa faz fazer vou vai posso pode podes podem consigo tempo chuva chover pra pro com sem seu sua dele dela ta acho quero ficar chega melhor ultimo proxima tanque posicao previsao danos estragos paragem devo ja dez dois lembra avisa disse disseste repete deixa paz cara outra outro tao longe nessa nesta neste nesse pouco aconteceu vem direcao direita esquerda tudo é lá tô só à às".Split(' ')],
        [.. "el los las la es un unas unos mi mis tengo tiene tienes tenemos estoy son fue del al en y cual cuales cuanto cuanta cuantos cuantas cuando quien quienes donde neumatico neumaticos ruedas gomas llantas combustible vuelta vueltas freno frenar frenada frenando diferencia delante adelante detras ahora todavia hasta hay necesito necesita dime habla hablar eso esto ese esa aquel muy mucho mucha bueno buena hace hacer hecho hice voy puedo puede puedes tiempo lluvia llover llueve llueva con sin su sus lo coche auto quiero llego llegamos mejor deposito dano debo ya alla diez dos recuerdame avisame avises dijiste repite dejame otra otro queda quedan alcanza alcanzar lejos entro salgo tan nuevo sancion ningun algun izquierda derecha qué cómo más él sí".Split(' ')],
    ];

    /// <summary>Empty when it is not clear. With another language than <paramref name="now"/> nobody knows which country he is from: the likelier one comes first.</summary>
    /// <param name="now">His language until now: it says which Portuguese and which Spanish is his.</param>
    public static IReadOnlyList<Language> Of(string said, Language now)
    {
        Span<int> votes = stackalloc int[Own.Length];
        if (said.AsSpan().ContainsAny('¿', '¡')) votes[2] += Least;
        foreach (var word in Words(said))
        {
            var known = Array.FindIndex(Own, own => own.Contains(word));
            if (known < 0) known = Array.FindIndex(Own, own => own.Contains(Token.Fold(word)));
            // "Lá" would be "la" without its accent, and "tô" would be "to".
            if (known >= 0) votes[known]++;
        }
        var best = 0;
        for (var language = 1; language < votes.Length; language++) if (votes[language] > votes[best]) best = language;
        for (var language = 0; language < votes.Length; language++) if (language != best && votes[language] * 2 >= votes[best]) return [];
        if (votes[best] < Least) return [];
        return best switch
        {
            0 => [Language.English],
            1 => now.IsPortuguese() ? [now] : [Language.Brazil, Language.Portugal],
            _ => now.IsSpanish() ? [now] : [Language.LatinAmerica, Language.Spain],
        };
    }

    /// <summary>"What's" is one word.</summary>
    private static IEnumerable<string> Words(string said)
    {
        for (var (from, at) = (0, 0); at <= said.Length; at++)
        {
            if (at < said.Length && (char.IsLetter(said[at]) || said[at] is '\'' or '\u2019')) continue;
            if (at > from) yield return said[from..at].ToLowerInvariant().Replace("'", "", StringComparison.Ordinal).Replace("\u2019", "", StringComparison.Ordinal);
            from = at + 1;
        }
    }
}
