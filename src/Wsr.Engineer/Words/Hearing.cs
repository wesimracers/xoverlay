using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

public enum HeardKind : byte
{
    /// <summary>Not sure enough: a question for the AI.</summary>
    Unsure,
    /// <summary>Answered from data at once: the call "answer." and <see cref="Heard.Topic"/>.</summary>
    Question,
    SayAgain, Quiet, Talk, RadioCheck,
    /// <summary>"Copy", "thanks": nothing to answer.</summary>
    Noted,
    /// <summary>Tell me when, every, on lap: <see cref="Heard.Order"/>.</summary>
    Order,
    /// <summary>Stop telling me: whatever starts with <see cref="Heard.Topic"/>, "gap" is both gaps; the last thing said when it is empty.</summary>
    StopOrder,
}

public enum OrderWhen : byte
{
    /// <summary>Values in laps, a lap number, laps or minutes.</summary>
    EveryLaps, OnLap, InLaps, InMinutes,
    /// <summary>The gap to the car on <see cref="Order.Side"/> falls below or grows above so many seconds.</summary>
    GapUnder, GapOver,
    /// <summary>Fuel for fewer laps than this.</summary>
    FuelUnder,
    RainStarts, RivalPits, LastLap,
    /// <summary>At this corner; in the next quiet stretch.</summary>
    AtTurn, CanDrink,
}

/// <summary>Which car the driver spoke of. Unsaid: ask back, or take the one the engineer spoke of last.</summary>
public enum Side : byte { Unsaid, Ahead, Behind, Leader }

/// <summary>Something to say later, checked on this PC.</summary>
/// <param name="Topic">What to say then, as in <see cref="Heard.Topic"/>; empty = only the reminder itself.</param>
/// <param name="ForLaps">Ends after so many laps, 0 = until the driver stops it.</param>
public sealed record Order(OrderWhen When, double Value = 0, string Topic = "", Side Side = Side.Unsaid, int ForLaps = 0);

public sealed record Heard(HeardKind Kind, string Topic = "", Order? Order = null)
{
    public static readonly Heard Unsure = new(HeardKind.Unsure);
}

/// <summary>
/// Understands the short things a driver says over and over, without an AI. Every word must make sense: one that does not, and the
/// question goes to the AI. A wrong answer is worse than a slow one.
/// </summary>
public static class Hearing
{
    /// <summary>What words are about. The lists in Data are called "hear." and the name.</summary>
    [Flags]
    private enum Word : ulong
    {
        None = 0, Gap = 1, Who = 2, Ahead = 4, Behind = 8, Leader = 0x10, Fuel = 0x20, Energy = 0x40, Laps = 0x80, Tyres = 0x100, Position = 0x200, Last = 0x400, Best = 0x800, Weather = 0x1000, Rain = 0x2000,
        Damage = 0x4000, Pit = 0x8000, Rejoin = 0x1_0000, Incidents = 0x2_0000, Again = 0x4_0000, Quiet = 0x8_0000, Talk = 0x10_0000, Check = 0x20_0000, Noted = 0x40_0000, Tell = 0x80_0000, When = 0x100_0000,
        Every = 0x200_0000, Stop = 0x400_0000, That = 0x800_0000, Me = 0x1000_0000, He = 0x2000_0000, Final = 0x4000_0000,
        Filler = 0x8000_0000, Happened = 0x1_0000_0000, Missed = 0x2_0000_0000, Drink = 0x4_0000_0000,
    }

    private static readonly (Word Words, string Topic)[] Topics =
    [
        (Word.Gap | Word.Ahead, "gap-ahead"), (Word.Ahead, "gap-ahead"), (Word.Gap | Word.Behind, "gap-behind"), (Word.Behind, "gap-behind"),
        (Word.Gap | Word.Leader, "gap-leader"), (Word.Leader, "gap-leader"), (Word.Gap | Word.Ahead | Word.Leader, "gap-leader"),
        (Word.Who | Word.Ahead, "who-ahead"), (Word.Who | Word.Behind, "who-behind"), (Word.Fuel, "fuel"), (Word.Fuel | Word.Laps, "fuel"),
        (Word.Energy, "energy"), (Word.Energy | Word.Laps, "energy"), (Word.Laps, "laps"),
        (Word.Tyres, "tyres"), (Word.Position, "position"), (Word.Last, "last-lap"), (Word.Best, "best-lap"), (Word.Weather, "weather"),
        (Word.Rain, "forecast"), (Word.Rain | Word.Weather, "forecast"), (Word.Damage, "damage"),
        (Word.Pit, "pit"), (Word.Rejoin, "rejoin"), (Word.Rejoin | Word.Pit, "rejoin"), (Word.Incidents, "incidents"), (Word.Happened, "what-was-that"), (Word.Missed, "what-did-i-miss"),
    ];

    /// <param name="language">The engineer's. English is tried too: many drivers mix it in.</param>
    public static Heard Understand(string said, Language language)
    {
        var heard = Read(said, Lexicon.For(language));
        return heard.Kind == HeardKind.Unsure && language != Language.English ? Read(said, Lexicon.For(Language.English)) : heard;
    }

    /// <summary>Racing words a recogniser should expect, besides the names, classes and corners of the race.</summary>
    public static IReadOnlyList<string> RacingWords(Language language) => [.. Lexicon.For(language)["racing-words"].Select(word => Lexicon.Variant(word, language))];

    private static Heard Read(string said, Lexicon lexicon)
    {
        var items = new Sentence(Correct(said, lexicon), lexicon, whole: true).Clauses.SelectMany(clause => clause.Items).ToList();
        if (Meanings(items, lexicon) is not { } words) return Heard.Unsure;
        var numbers = items.Where(item => item.Number is not null).Select(item => item.Number!).ToList();
        var core = words & ~(Word.Filler | Word.Me | Word.He | Word.That);
        if (core != Word.Noted) core &= ~Word.Noted; // "Okay, how much fuel?"
        // "Stop talking" is quiet, "stop talking about the gap" ends an order. Never the opposite: "don't tell me when it rains" is no order to tell.
        if ((core & Word.Stop) != 0 || ((core & Word.Quiet) != 0 && (core != Word.Quiet || (words & Word.That) != 0)))
        {
            var every = (core & Word.Every) != 0;
            var topic = (core & ~(Word.Stop | Word.Quiet | Word.Tell | Word.Every | (every ? Word.Laps : Word.None))) switch { Word.None => "", Word.Gap => "gap", var about => TopicOf(about) };
            return topic is null || (numbers.Count > 0 && !every) ? Heard.Unsure : new Heard(HeardKind.StopOrder, topic);
        }
        // "When is the rain coming?" asks, "tell me when it rains" orders.
        if ((core & (Word.Every | Word.Tell)) == 0) core &= ~Word.When;
        if ((core & Word.Every) != 0 || ((core & Word.Tell) != 0 && ((core & Word.When) != 0 || numbers.Count > 0)))
            return OrderOf(words, core, numbers, items, lexicon) is { } order ? new Heard(HeardKind.Order, order.Topic, order) : Heard.Unsure;
        // Nobody knows the fuel of another car: "how much fuel does he have" is no question about ours.
        if ((numbers.Count > 0 && core != Word.Check) || ((words & Word.He) != 0 && (core & (Word.Ahead | Word.Behind | Word.Leader)) == 0)) return Heard.Unsure;
        if ((core & Word.Final) != 0)
        {
            if ((core & Word.Tell) != 0) return new Heard(HeardKind.Order, "", new Order(OrderWhen.LastLap));
            core = (core & ~Word.Final) | Word.Last;
        }
        return (core & ~Word.Tell) switch
        {
            Word.Again => new Heard(HeardKind.SayAgain),
            Word.Quiet => new Heard(HeardKind.Quiet),
            Word.Talk => new Heard(HeardKind.Talk),
            Word.Check => new Heard(HeardKind.RadioCheck),
            Word.Noted => new Heard(HeardKind.Noted),
            var asked => TopicOf(asked) is { } topic ? new Heard(HeardKind.Question, topic) : Heard.Unsure,
        };
    }

    private static string? TopicOf(Word words) => Array.Find(Topics, topic => topic.Words == words).Topic;

    /// <summary>"Tell me when the gap is under two seconds", "every five laps the gap behind", "remind me on lap 20".</summary>
    private static Order? OrderOf(Word words, Word core, List<FoundNumber> numbers, List<Item> items, Lexicon lexicon)
    {
        var side = (core & Word.Ahead) != 0 ? Side.Ahead : (core & Word.Behind) != 0 ? Side.Behind : (core & Word.Leader) != 0 ? Side.Leader : Side.Unsaid;
        var about = core & ~(Word.Tell | Word.When | Word.Every);
        if ((core & Word.Every) != 0)
        {
            var laps = numbers.Where(number => number.Can(FactKind.Laps)).Select(number => ValueOf(number, FactKind.Laps)).ToList();
            var topic = TopicOf(about & ~Word.Laps);
            if (topic is null || numbers.Count > 2 || laps.Count != numbers.Count) return null;
            // "Every lap for five laps": the number after "for" is the end.
            var last = items.FindLastIndex(item => item.Number is not null);
            var ends = last > 0 && lexicon["hear.for"].Contains(items[last - 1].Word);
            return new Order(OrderWhen.EveryLaps, laps.Count == 0 || (ends && laps.Count == 1) ? 1 : laps[0], topic, SideOf(topic), ends ? (int)laps[^1] : 0);
        }
        if ((core & Word.When) != 0)
        {
            var conditions = about & ~(Word.Laps | Word.Gap);
            if (numbers is [var seconds] && Seconds(seconds) is { } limit && (conditions & ~(Word.Ahead | Word.Behind | Word.Leader)) == Word.None)
            {
                // "He is within a second" is about the car behind, "I'm within a second" about the one ahead.
                if (side == Side.Unsaid && (words & Word.Gap) == 0) side = (words & Word.He) != 0 ? Side.Behind : (words & Word.Me) != 0 ? Side.Ahead : Side.Unsaid;
                var gap = side switch { Side.Ahead => "gap-ahead", Side.Behind => "gap-behind", Side.Leader => "gap-leader", _ => "" };
                return new Order(seconds.Limit == Limit.AtLeast ? OrderWhen.GapOver : OrderWhen.GapUnder, limit, gap, side);
            }
            if (numbers is [var laps] && laps.Can(FactKind.Laps) && conditions == Word.Fuel) return new Order(OrderWhen.FuelUnder, ValueOf(laps, FactKind.Laps), "fuel");
            if (numbers.Count > 0) return null;
            return conditions switch
            {
                Word.Rain or Word.Rain | Word.Weather => new Order(OrderWhen.RainStarts, Topic: "weather"),
                Word.Final => new Order(OrderWhen.LastLap),
                Word.Drink => new Order(OrderWhen.CanDrink),
                _ => (conditions & ~(Word.Ahead | Word.Behind | Word.Leader)) == Word.Pit && (side != Side.Unsaid || (words & Word.He) != 0) ? new Order(OrderWhen.RivalPits, Side: side) : null,
            };
        }
        if (numbers is not [var one] || (about != Word.None && TopicOf(about & ~Word.Laps) is null && about != Word.Laps)) return null;
        var say = TopicOf(about & ~Word.Laps) ?? "";
        return one.Can(FactKind.LapNumber) ? new Order(OrderWhen.OnLap, ValueOf(one, FactKind.LapNumber), say, SideOf(say))
            : one.Can(FactKind.Laps) ? new Order(OrderWhen.InLaps, ValueOf(one, FactKind.Laps), say, SideOf(say))
            : one.Can(FactKind.Minutes) ? new Order(OrderWhen.InMinutes, ValueOf(one, FactKind.Minutes), say, SideOf(say))
            : one.Can(FactKind.Corner) ? new Order(OrderWhen.AtTurn, ValueOf(one, FactKind.Corner), say, SideOf(say)) : null;
    }

    private static Side SideOf(string topic) => topic[(topic.LastIndexOf('-') + 1)..] switch { "ahead" => Side.Ahead, "behind" => Side.Behind, "leader" => Side.Leader, _ => Side.Unsaid };

    private static double ValueOf(FoundNumber number, FactKind kind) => number.Meanings.First(meaning => meaning.Kind == kind).Value;

    /// <summary>"Two" alone is seconds too: the gap was the subject.</summary>
    private static double? Seconds(FoundNumber number) => number.Can(FactKind.Seconds) ? ValueOf(number, FactKind.Seconds) : number.Bare ? number.Meanings[0].Value : null;

    /// <summary>What all words together mean, or null when one of them means nothing to us.</summary>
    private static Word? Meanings(List<Item> items, Lexicon lexicon)
    {
        var found = Word.None;
        for (var at = 0; at < items.Count;)
        {
            var (best, length) = (Word.None, 0);
            foreach (var word in Enum.GetValues<Word>())
            {
                if (word == Word.None) continue;
                foreach (var pattern in lexicon.Patterns("hear." + word.ToString().ToLowerInvariant()))
                    if (pattern.Match(items, at, []) - at is var matched && matched > length) (best, length) = (word, matched);
            }
            if ((length == 0 && items[at].Number is null) || lexicon.Patterns("hear.other").Any(pattern => pattern.Match(items, at, []) - at > length)) return null;
            found |= best;
            at += Math.Max(1, length);
        }
        return found == Word.None ? null : found;
    }

    /// <summary>Repairs what recognisers get wrong: known slips first, then words one or two letters away from one we know.</summary>
    private static string Correct(string said, Lexicon lexicon)
    {
        var words = Token.Split(said, lexicon).Where(token => token.Kind != TokenKind.Mark || token.Text is "%" or "#").Select(token => token.Text).ToList();
        var text = $" {string.Join(' ', words)} ";
        foreach (var slip in lexicon["hear.slips"])
        {
            var pair = slip.Split('=');
            text = text.Replace($" {pair[0]} ", $" {pair[1]} ", StringComparison.Ordinal);
        }
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word =>
        {
            if (word.Length < 5 || !word.All(char.IsLetter) || lexicon.Knows(word)) return word;
            var near = lexicon.HeardWords.Where(known => known.Length > 4).Select(known => (Word: known, Distance: Fuzzy.Distance(known, word))).MinBy(match => match.Distance);
            return near.Distance <= (word.Length > 7 ? 2 : 1) ? near.Word : word;
        }));
    }
}
