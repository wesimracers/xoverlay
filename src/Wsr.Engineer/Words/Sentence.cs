namespace Wsr.Engineer.Words;

/// <summary>A place in a text where a fact was put in.</summary>
internal readonly record struct Filled(int Start, int End, FactEntry Fact);

/// <param name="Starts">The first of a sentence.</param>
internal sealed record Clause(List<Item> Items, bool Starts);

/// <summary>A text cut into clauses of words, numbers and facts.</summary>
internal sealed class Sentence
{
    public List<Token> Tokens { get; }
    public List<Clause> Clauses { get; } = [];
    public string Text { get; }

    /// <param name="facts">The sheet the sentence is about, null for what the driver says.</param>
    /// <param name="filled">In order.</param>
    /// <param name="whole">One clause with every word, for the short things a driver says.</param>
    public Sentence(string text, Lexicon lexicon, FactIndex? facts = null, IReadOnlyList<Filled>? filled = null, bool whole = false)
    {
        Text = text;
        Tokens = Token.Split(text, lexicon);
        Join(lexicon["together"]);
        // Words that came out of a fact are no words of the sentence any more.
        foreach (var part in filled ?? [])
        {
            var first = Tokens.FindIndex(token => token.Start >= part.Start);
            if (first < 0 || Tokens[first].Start >= part.End) continue;
            var count = Tokens.Skip(first).TakeWhile(token => token.Start < part.End).Count();
            Tokens.RemoveRange(first, count);
            Tokens.Insert(first, new Token(TokenKind.None, "", part.Start, part.End));
        }
        var numbers = new NumberFinder(lexicon, Tokens).Find();
        var clause = new List<Item>();
        var starts = true;
        var between = lexicon["between"].Select(item => item.Split('=')[0]).ToArray();
        for (var at = 0; at < Tokens.Count; at++)
        {
            var token = Tokens[at];
            if (token.Kind == TokenKind.None)
            {
                var fact = filled!.First(part => part.Start == token.Start).Fact;
                clause.Add(new Item("", token.Start, token.End, Fact: fact, Cars: facts?.CarsCalled(fact) ?? Subject.None));
            }
            else if (numbers.Find(number => number.From == at) is { } number)
            {
                var cars = number.Can(Facts.FactKind.Name) ? facts?.CarsNumbered(number.Digits) ?? Subject.None : Subject.None;
                clause.Add(new Item("", token.Start, Tokens[number.To - 1].End, number, Cars: cars));
                at = number.To - 1;
            }
            else if (facts?.ClassAt(Tokens, at) is { } known)
            {
                clause.Add(new Item(known.Cars == Subject.None ? "my-class" : token.Text, token.Start, Tokens[at + known.Length - 1].End, Cars: known.Cars));
                at += known.Length - 1;
            }
            // Costa costs nothing: a name is no word. And of "pro" at the end the second word begins behind the text.
            else if (token.Kind == TokenKind.Word && token.Start < text.Length && char.IsUpper(text[token.Start]) && facts?.CarsNamed(token.Text) is { } named && named != Subject.None)
                clause.Add(new Item("", token.Start, token.End, Cars: named));
            else if (token.Kind == TokenKind.Word && (whole || !lexicon["split"].Contains(token.Text) || IsBetween()))
                clause.Add(new Item(token.Text, token.Start, token.End, Hangs: token.Hangs));
            else if (!whole && (token.Kind == TokenKind.Word || (token.Kind == TokenKind.Mark && !"%°#+".Contains(token.Text, StringComparison.Ordinal))))
            {
                // "Otherwise, we stop again": the condition holds for what follows.
                if (token.Text == "," && lexicon.Patterns("if").Any(condition => condition.Match(clause, 0, []) == clause.Count)) continue;
                EndClause();
                starts |= token.Text is "." or "!" or "?" or "\u2026";
            }
        }
        EndClause();

        void EndClause()
        {
            if (clause.Count == 0) return;
            if (facts is not null) NameCars(clause, lexicon, facts);
            // "Six laps in the tank with thirty to go" says two things.
            var with = whole ? -1 : clause.FindIndex(item => lexicon["with"].Contains(item.Word));
            if (with > 0 && clause[..with].Exists(IsAmount) && clause[with..].Exists(IsAmount))
            {
                Clauses.Add(new Clause(clause[..with], starts));
                (clause, starts) = (clause[(with + 1)..], false);
            }
            Clauses.Add(new Clause(clause, starts));
            (clause, starts) = ([], false);
        }

        // "Between lap 62 and lap 79" is one thing.
        bool IsBetween() => clause.FindLastIndex(item => between.Contains(item.Word)) is >= 0 and var from && clause.Skip(from).Count(item => item.Number is not null || item.Fact is not null) == 1;

        static bool IsAmount(Item item) => item.Number?.Can(Facts.FactKind.Name) == false || item.Fact?.Fact.Value is >= 0 or < 0;
    }

    /// <summary>In English nothing but the article says that "the 41" is a car, and only when somebody has that number.</summary>
    private void NameCars(List<Item> clause, Lexicon lexicon, FactIndex facts)
    {
        for (var at = 1; at < clause.Count; at++)
        {
            if (clause[at].Number is not { Bare: true, Meanings: [var said, ..] } number || !lexicon["by-number"].Contains(clause[at - 1].Word) || Tokens[number.From].Kind != TokenKind.Whole) continue;
            if (facts.CarsNumbered(number.Digits) is not { } cars || cars == Subject.None || lexicon.Patterns("counts-some").Any(some => some.Match(clause, at, []) > at)) continue;
            clause[at] = clause[at] with { Number = number with { Meanings = [.. number.Meanings, said with { Kind = Facts.FactKind.Name }] }, Cars = cars };
        }
    }

    /// <summary>"Stop and go" becomes "stop-and-go", or the "and" would end the clause.</summary>
    private void Join(string[] phrases)
    {
        foreach (var phrase in phrases)
        {
            var words = phrase.Split(' ');
            for (var at = 0; at + words.Length <= Tokens.Count; at++)
            {
                if (!words.Index().All(word => Tokens[at + word.Index].Text == word.Item)) continue;
                Tokens[at] = Tokens[at] with { Text = phrase.Replace(' ', '-'), End = Tokens[at + words.Length - 1].End };
                Tokens.RemoveRange(at + 1, words.Length - 1);
            }
        }
    }
}
