using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;

namespace Wsr.Engineer.Words;

public enum HeardKind : byte
{
    /// <summary>Not sure enough: a question for the AI.</summary>
    Unsure,
    /// <summary>Answered from data at once: the call "answer." and <see cref="Heard.Topic"/>.</summary>
    Question,
    SayAgain, Quiet, Talk, RadioCheck,
    /// <summary>"Copy", "thanks": nothing to answer. With the topic "pit" it was "okay, this lap", see <c>Director</c>.</summary>
    Noted,
    /// <summary>Tell me when, every, on lap: <see cref="Heard.Order"/>.</summary>
    Order,
    /// <summary>Stop telling me: whatever starts with <see cref="Heard.Topic"/>, "gap" is both gaps; the last thing said when it is empty.</summary>
    StopOrder,
    /// <summary>"I'm coming in."</summary>
    Coming,
    /// <summary>What he says back when he was told to box or asked to confirm. <see cref="Heard.Topic"/>: "stay" = he stays out, "later", "no" or "confirm".</summary>
    Reply,
    /// <summary>"Call this corner Karussell": the name is <see cref="Heard.Topic"/>.</summary>
    NameCorner,
    /// <summary>"Twenty litres, no tyres": <see cref="Heard.Wish"/>.</summary>
    PitOrder,
}

public sealed record Heard(HeardKind Kind, string Topic = "", Order? Order = null)
{
    public static readonly Heard Unsure = new(HeardKind.Unsure);

    /// <summary>His own words.</summary>
    public string Said { get; init; } = "";

    /// <summary>False when the ears were not certain of it. That is no yes to anything.</summary>
    public bool IsSure { get; init; } = true;

    /// <summary>Official number of the corner it is about, 0 = none.</summary>
    public int Corner { get; init; }

    /// <summary>Where on the lap this corner is, when he has called it by a name. Else NaN.</summary>
    public float At { get; init; } = float.NaN;

    /// <summary>No brain can be asked, so a plain answer is better than none.</summary>
    public bool IsLast { get; init; }

    /// <summary>What it may mean in the garage: about the car, a setup test or the race that is over. Null when nothing.</summary>
    public GarageWords? Car { get; init; }

    /// <summary>What it may mean for the next stop, also when it is something else by itself: "yes", "thirty". Null when nothing.</summary>
    public StopWish? Wish { get; init; }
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
        Filler = 0x8000_0000, Happened = 0x1_0000_0000, Missed = 0x2_0000_0000, Drink = 0x4_0000_0000, Losing = 0x8_0000_0000, Target = 0x10_0000_0000, Takes = 0x20_0000_0000,
        /// <summary>"No more", "I do not need": an order only with what he is to stop doing. "No more fuel" is none.</summary>
        NoMore = 0x40_0000_0000,
        /// <summary>"Box this lap", and "I'm boxing this lap".</summary>
        Now = 0x80_0000_0000, Coming = 0x100_0000_0000,
        /// <summary>His answers to that: "one more lap", "not now", "no".</summary>
        Staying = 0x200_0000_0000, Later = 0x400_0000_0000, No = 0x800_0000_0000, Confirm = 0x1000_0000_0000,
        /// <summary>"What's the gap?" and "both", when he was asked which car he means.</summary>
        Both = 0x2000_0000_0000,
        /// <summary>"Do I make it to the end?" That may be the fuel or the energy.</summary>
        Home = 0x4000_0000_0000,
        /// <summary>"Where did I start?", "what lap are we on?", "who's leading?"</summary>
        Start = 0x8000_0000_0000, LapNow = 0x1_0000_0000_0000, WhoLeads = 0x2_0000_0000_0000, FastRepair = 0x4_0000_0000_0000,
        /// <summary>"How much do I add?", "what do I set for the stop?"</summary>
        Refill = 0x8_0000_0000_0000,
        /// <summary>Of a hybrid car. The virtual energy of LMU is something else.</summary>
        Battery = 0x10_0000_0000_0000,
        /// <summary>"Who is on slicks?"</summary>
        TheirTyres = 0x20_0000_0000_0000,
        /// <summary>"This lap": with nothing else it is about the stop, and beside other words it is a lap like any.</summary>
        ThisLap = 0x40_0000_0000_0000,
        /// <summary>"How hot is the track?" Dry or wet is no answer to that.</summary>
        Heat = 0x80_0000_0000_0000,
    }

    private static readonly (Word Words, string Topic)[] Topics =
    [
        (Word.Gap | Word.Ahead, "gap-ahead"), (Word.Ahead, "gap-ahead"), (Word.Gap | Word.Behind, "gap-behind"), (Word.Behind, "gap-behind"),
        (Word.Gap | Word.Leader, "gap-leader"), (Word.Leader, "gap-leader"), (Word.Ahead | Word.Leader, "gap-leader"), (Word.Gap | Word.Ahead | Word.Leader, "gap-leader"),
        (Word.Both, "gaps"), (Word.Gap | Word.Both, "gaps"), (Word.Ahead | Word.Behind, "gaps"), (Word.Gap | Word.Ahead | Word.Behind, "gaps"),
        (Word.Who | Word.Ahead, "who-ahead"), (Word.Who | Word.Behind, "who-behind"), (Word.Fuel, "fuel"), (Word.Fuel | Word.Laps, "fuel"),
        (Word.Energy, "energy"), (Word.Energy | Word.Laps, "energy"), (Word.Laps, "laps"), (Word.Home, "to-the-end"), (Word.Home | Word.Laps, "to-the-end"), (Word.Home | Word.Fuel, "fuel"), (Word.Home | Word.Energy, "energy"),
        (Word.Tyres, "tyres"), (Word.Tyres | Word.Laps, "tyres"), (Word.TheirTyres, "their-tyres"), (Word.TheirTyres | Word.Tyres, "their-tyres"), (Word.Position, "position"), (Word.Start, "start"), (Word.Start | Word.Position, "start"), (Word.LapNow, "lap-now"), (Word.WhoLeads, "who-leads"), (Word.FastRepair, "fast-repair"), (Word.Last, "last-lap"), (Word.Best, "best-lap"), (Word.Weather, "weather"), (Word.Heat, "temperature"), (Word.Heat | Word.Weather, "temperature"),
        (Word.Rain, "forecast"), (Word.Rain | Word.Weather, "forecast"), (Word.Damage, "damage"), (Word.Battery, "battery"),
        (Word.Pit, "pit"), (Word.Refill, "refill"), (Word.Refill | Word.Pit, "refill"), (Word.Refill | Word.Fuel, "refill"), (Word.Refill | Word.Energy, "refill"), (Word.Rejoin, "rejoin"), (Word.Rejoin | Word.Pit, "rejoin"), (Word.Incidents, "incidents"), (Word.Happened, "what-was-that"), (Word.Missed, "what-did-i-miss"),
        (Word.Losing, "losing-time"), (Word.Losing | Word.Target, "losing-time"), (Word.Target, "target"), (Word.Target | Word.Gap, "target"),
    ];

    /// <summary>All that can be understood without a brain and without the race: a name for a corner, a question or an order, and what he says about his car.</summary>
    /// <param name="own">What his own words for the car mean.</param>
    public static Heard Understand(string said, Language language, IReadOnlyList<OwnWord> own)
    {
        if (CornerWords.Naming(said, language) is var (turn, name)) return new Heard(HeardKind.NameCorner, name) { Corner = turn, Said = said };
        var (heard, words) = (Understand(said, language), GarageWords.Read(said, language, own));
        // "It's slow to turn in" is no question about lap times.
        if (heard.Kind == HeardKind.Question && words is { HasComplaint: true } && !words.Any(Says.Question)) heard = Heard.Unsure;
        // "Copy" and "quiet" stand alone too, but nobody has to ask what they mean.
        if (heard.Kind != HeardKind.Unsure && words is { Puzzle.Length: > 0 }) words = words.Has is Says.None or Says.Question ? null : words with { Puzzle = "" };
        return heard with { Said = said, Car = words };
    }

    /// <param name="language">The engineer's. English is tried too: many drivers mix it in.</param>
    public static Heard Understand(string said, Language language)
    {
        var wish = StopWords.Read(said, language);
        if (wish is { IsOrder: true }) return new Heard(HeardKind.PitOrder) { Wish = wish };
        var heard = Read(said, Lexicon.For(language));
        // "Coger" is a Spanish word and no "roger" that somebody has misheard.
        if (heard.Kind == HeardKind.Unsure && language != Language.English) heard = Read(said, Lexicon.For(Language.English), repair: false);
        return wish is null ? heard : heard with { Wish = wish };
    }

    /// <summary>
    /// For when no AI can be asked: the thing that he names, whatever else he wants to know about it, or what comes next to a question in other words, see
    /// <see cref="InOtherWords"/>. Null when there is none or more than one, when it was about another car, or when only vague words speak for it: "the car
    /// slides at the back" is not about the one behind.
    /// </summary>
    /// <param name="language">The engineer's. A question that is all in English is understood too.</param>
    public static string? Nearest(string said, Language language)
    {
        var (own, english) = (Lexicon.For(language), Lexicon.For(Language.English));
        return Nearest(said, IsAllIn(english) && !IsAllIn(own) ? english : own);

        bool IsAllIn(Lexicon lexicon) => !new Sentence(said, lexicon, whole: true).Clauses.Exists(clause => clause.Items.Exists(item => IsStrange(item, lexicon)));
    }

    /// <summary>A word that nobody knows. It may be the name of a driver.</summary>
    private static bool IsStrange(Item item, Lexicon lexicon) => item.Word.Length > 1 && !lexicon.Knows(item.Word);

    private static string? Nearest(string said, Lexicon lexicon)
    {
        const Word aside = Word.Filler | Word.Me | Word.That | Word.Tell | Word.When | Word.Every | Word.Noted | Word.Check | Word.Talk | Word.Takes | Word.NoMore | Word.Later | Word.No | Word.Confirm | Word.ThisLap, driving = Word.Losing | Word.Target;
        List<Item> items = [.. new Sentence(Correct(said, lexicon), lexicon, whole: true).Clauses.SelectMany(clause => clause.Items)];
        var words = Meanings(items, lexicon, lenient: true) ?? Word.None;
        // A number asks for something particular: "what if I stop three laps later". "One more lap" does not.
        if (((words & Word.Staying) == 0 && items.Exists(item => item.Number is not null)) || Finds("near.unknown", items, lexicon)) return null;
        // "Is Tanaka faster than me?" is about somebody else than the one who was spoken of last.
        var hasStranger = items.Exists(item => IsStrange(item, lexicon));
        // "¿Es más rápido que yo?" In Spanish and Portuguese nobody says "he".
        var whom = (words & Word.Ahead) != 0 ? "ahead" : (words & Word.Behind) != 0 ? "behind" : (words & Word.Leader) != 0 ? "leader" : (words & Word.He) != 0 || (!hasStranger && Finds("near.him", items, lexicon)) ? Him : "";
        // What he wants to know about a thing comes before the thing: "how fast in the pits?" is not about his stop, and "should I change tyres?" not about their age.
        // if (IsOwn(whom, items, lexicon) && Array.Find(["penalty", "pit-lane", "pit-cost", "which-tyre", "refill", "fuel-use"], name => Finds("near." + name, items, lexicon)) is { } particular) return particular;  // 261226-201731 CLA
        if (IsOwn(whom, items, lexicon) && Array.Find(["sectors", "penalty", "pit-lane", "pit-cost", "which-tyre", "refill", "fuel-use"], name => Finds("near." + name, items, lexicon)) is { } particular) return particular;  // 261226-201731 CLA
        if (whom == Him) return (words & Word.Gap) != 0 ? "gap-" + Him : InOtherWords(said, items, whom, hasStranger, lexicon);
        words &= ~(aside | Word.He);
        if ((words & Word.Now) != 0) words = (words & ~Word.Now) | Word.Pit;
        // "Can I stay out one more lap?" is about the stop, "one more lap on this fuel?" about the fuel.
        if ((words & Word.Staying) != 0) words = words == Word.Staying ? Word.Pit : words & ~Word.Staying;
        // "Am I losing time with this fuel?"
        var topic = TopicOf((words & ~driving) == Word.None ? words : words & ~driving);
        // "The front is sliding" is about his car, and "has the leader stopped?" about no gap.
        var isGap = (words & (Word.Gap | Word.Both)) != 0;
        // "Are the others still on wet tyres?", "is there anybody in the pits?": his own would be the answer to another question.
        if (topic is "tyres" or "pit" && items.Exists(item => lexicon["hear.others"].Contains(item.Word))) topic = topic == "tyres" ? "their-tyres" : null;
        return topic is "fuel" or "energy" or "to-the-end" or "tyres" or "their-tyres" or "forecast" or "temperature" or "damage" or "incidents" or "pit" or "refill" or "losing-time" or "target" || (isGap && topic?.StartsWith("gap", StringComparison.Ordinal) == true)
            ? topic : InOtherWords(said, items, whom, hasStranger, lexicon);
    }

    /// <summary>The car that was spoken of last, behind "gap-", "faster-", "catch-" and "stops-".</summary>
    public const string Him = "him";

    /// <summary>
    /// "How am I doing?", "should I push?", "has the leader stopped?": what drivers ask in ordinary words, and an AI would answer from everything it knows. The
    /// lists "near." and these names, of which the first one counts.
    /// </summary>
    /// <param name="whom">The other car that he names, empty when he names none.</param>
    /// <param name="hasStranger">There is a word in it that nobody knows.</param>
    /// <returns>A topic, or null when he asks nothing or something else.</returns>
    private static string? InOtherWords(string said, List<Item> items, string whom, bool hasStranger, Lexicon lexicon)
    {
        if (said.AsSpan().TrimEnd() is not [.., '?'] && !(items.Count > 0 && lexicon["near.asks"].Contains(items[0].Word))) return null;
        foreach (var name in (ReadOnlySpan<string>)["rejoin", "stopped", "goal", "update", "pace", "traffic", "pit", "chaser", "catch", "faster", "gap", "laps"])
        {
            if (!Finds("near." + name, items, lexicon)) continue;
            switch (name)
            {
                case "stopped" or "faster" when whom.Length > 0: return (name == "stopped" ? "stops-" : "faster-") + whom;
                // "Shall I let him pass?" is never the one ahead, and "can I pass him?" never the one behind.
                case "chaser" when whom is Him or "behind" || (whom.Length == 0 && !hasStranger): return "catch-behind";
                case "catch" or "gap" when whom.Length > 0 || !hasStranger: return $"{name}-{(whom.Length > 0 ? whom : Him)}";
                case "stopped" or "chaser" or "catch" or "faster" or "gap": break;
                default:
                    if (IsOwn(whom, items, lexicon)) return name;
                    break;
            }
        }
        return null;
    }

    /// <summary>"What's the pace of the leader?" is not about the driver, "is my pace better than his?" is.</summary>
    private static bool IsOwn(string whom, List<Item> items, Lexicon lexicon) => whom.Length == 0 || Finds("near.mine", items, lexicon);

    private static bool Finds(string list, List<Item> items, Lexicon lexicon) => lexicon.Patterns(list).Any(pattern => Enumerable.Range(0, items.Count).Any(at => pattern.Match(items, at, []) >= 0));

    /// <summary>Racing words a recogniser should expect, besides the names, classes and corners of the race.</summary>
    public static IReadOnlyList<string> RacingWords(Language language) => [.. Lexicon.For(language)["racing-words"].Select(word => Lexicon.Variant(word, language))];

    private static Heard Read(string said, Lexicon lexicon, bool repair = true)
    {
        var items = new Sentence(Correct(said, lexicon, repair), lexicon, whole: true).Clauses.SelectMany(clause => clause.Items).ToList();
        if (Meanings(items, lexicon) is not { } words) return Heard.Unsure;
        var numbers = items.Where(item => item.Number is not null).Select(item => item.Number!).ToList();
        var core = words & ~(Word.Filler | Word.Me | Word.He | Word.That);
        // "Okay, do we box this lap": recognisers may leave out the question mark.
        var asks = said.AsSpan().TrimEnd() is [.., '?'] || items.SkipWhile(item => lexicon["hear.noted"].Contains(item.Word)).Take(1).Any(item => lexicon["hear.asks"].Contains(item.Word));
        // "Gap?" To whom he has not said.
        if (items is [{ Word: "gap" }]) core = Word.Both;
        // "So, this lap?"
        if ((core & Word.ThisLap) != 0) core = (core & ~Word.ThisLap) | ((core & ~(Word.ThisLap | Word.Noted)) == Word.None ? Word.Now : Word.Laps);
        // "Is that okay?" waits for an answer, "okay" does not.
        if (core == Word.Noted && asks) return Heard.Unsure;
        // "Remind me in one more lap" is no answer to the call to the box.
        if ((core & Word.Tell) != 0) core &= ~Word.Staying;
        // "One more lap", "no, not yet", "okay, next lap": he stays out. "That's no good" is no "no".
        const Word staying = Word.Staying | Word.Later | Word.No | Word.Noted | Word.Pit | Word.Now | Word.Coming;
        if ((core & (Word.Staying | Word.Later | Word.No | Word.Confirm)) != 0)
        {
            var reply = (core & Word.Staying) != 0 && (core & ~staying) == 0 ? "stay" : (core & ~Word.Noted) switch { Word.Later => "later", Word.Confirm => "confirm", Word.No when core == Word.No => "no", _ => "" };
            if (reply.Length == 0 || (words & Word.He) != 0 || (numbers.Count > 0 && reply != "stay") || (asks && reply != "stay")) return Heard.Unsure;
            // "Next lap?" The plan knows.
            return asks ? new Heard(HeardKind.Question, "pit") : new Heard(HeardKind.Reply, reply);
        }
        if ((core & (Word.Now | Word.Coming)) != 0)
        {
            if ((core & ~(Word.Now | Word.Coming | Word.Noted | Word.Pit)) != 0 || (words & Word.He) != 0 || numbers.Count > 0) return Heard.Unsure;
            // "Copy, box this lap" is our own call said back. Without a "copy" it may be a question that has lost its question mark: the plan answers both.
            return asks ? new Heard(HeardKind.Question, "pit") : (core & Word.Noted) != 0 ? new Heard(HeardKind.Noted, (core & Word.Now) != 0 ? "pit" : "") : (core & Word.Coming) != 0 ? new Heard(HeardKind.Coming) : new Heard(HeardKind.Question, "pit");
        }
        if (core != Word.Noted) core &= ~Word.Noted; // "Okay, how much fuel?"
        if ((core & Word.NoMore) != 0)
        {
            if ((words & (Word.That | Word.Tell | Word.Gap)) == 0) return Heard.Unsure;
            core = (core & ~Word.NoMore) | Word.Stop;
        }
        // "Stop talking" is quiet, "stop talking about the gap" ends an order. Never the opposite: "don't tell me when it rains" is no order to tell.
        if ((core & Word.Stop) != 0 || ((core & Word.Quiet) != 0 && (core != Word.Quiet || (words & Word.That) != 0)))
        {
            var every = (core & Word.Every) != 0;
            var topic = (core & ~(Word.Stop | Word.Quiet | Word.Tell | Word.Every | (every ? Word.Laps : Word.None))) switch { Word.None => "", Word.Gap => "gap", var about => TopicOf(about) };
            // "Cancel the pit stop" is about the stop, "cancel the reminder to pit" about what he says.
            var isStop = topic == "pit" && (words & (Word.That | Word.Tell | Word.Quiet)) == 0;
            return topic is null || isStop || (numbers.Count > 0 && !every) ? Heard.Unsure : new Heard(HeardKind.StopOrder, topic);
        }
        // "When is the rain coming?" asks, "tell me when it rains" orders.
        if ((core & (Word.Every | Word.Tell)) == 0) core &= ~Word.When;
        if ((core & Word.Every) != 0 || ((core & Word.Tell) != 0 && ((core & Word.When) != 0 || numbers.Count > 0)))
            return OrderOf(words, core, numbers, items, lexicon) is { } order ? new Heard(HeardKind.Order, order.Topic, order) : Heard.Unsure;
        // "How does he take turn five": the target lap, whoever he is. "How do I take it" wants to know the same, and "what about turn five?" too.
        var isAbout = core == Word.None ? said.AsSpan().TrimEnd() is [.., '?'] : (core & (Word.Takes | Word.Losing)) != 0 && (core & ~(Word.Takes | Word.Losing | Word.Target)) == 0;
        if (numbers is [var turn] && turn.Can(FactKind.Corner) && isAbout) return new Heard(HeardKind.Question, "target-corner") { Corner = (int)ValueOf(turn, FactKind.Corner) };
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
            // "The gap every lap": to whom, he is asked.
            var topic = (about & ~Word.Laps) == Word.Gap ? "gap" : TopicOf(about & ~Word.Laps);
            if (topic is null || numbers.Count > 2 || laps.Count != numbers.Count) return null;
            // "Every lap for five laps": the number after "for" is the end.
            var last = items.FindLastIndex(item => item.Number is not null);
            var ends = last > 0 && lexicon["hear.for"].Contains(items[last - 1].Word);
            return new Order(OrderWhen.EveryLaps, laps.Count == 0 || (ends && laps.Count == 1) ? 1 : laps[0], topic, SideOf(topic), ends ? (int)laps[^1] : 0);
        }
        // "When five laps are left", "with five laps to go": not five laps from now.
        if ((about & ~Word.Laps) == Word.None && (words & Word.He) == 0 && numbers is [var left] && items.Exists(item => lexicon["hear.to-go"].Contains(item.Word)))
        {
            if (left.Can(FactKind.Minutes)) return new Order(OrderWhen.MinutesLeft, ValueOf(left, FactKind.Minutes), "laps");
            if (left.Can(FactKind.Laps)) return new Order(OrderWhen.LapsLeft, ValueOf(left, FactKind.Laps), "laps");
            if (left.Bare && (core & Word.When) != 0) return new Order(OrderWhen.LapsLeft, (float)left.Meanings[0].Value, "laps");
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

    private static float ValueOf(FoundNumber number, FactKind kind) => (float)number.Meanings.First(meaning => meaning.Kind == kind).Value;

    /// <summary>"Two" alone is seconds too: the gap was the subject.</summary>
    private static float? Seconds(FoundNumber number) => number.Can(FactKind.Seconds) ? ValueOf(number, FactKind.Seconds) : number.Bare ? (float)number.Meanings[0].Value : null;

    /// <summary>What all words together mean, or null when one of them means nothing to us.</summary>
    /// <param name="lenient">Passes over words that mean nothing to us.</param>
    private static Word? Meanings(List<Item> items, Lexicon lexicon, bool lenient = false)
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
            if (!lenient && ((length == 0 && items[at].Number is null) || lexicon.Patterns("hear.other").Any(pattern => pattern.Match(items, at, []) - at > length))) return null;
            found |= best;
            at += Math.Max(1, length);
        }
        return found == Word.None ? null : found;
    }

    /// <summary>Repairs what recognisers get wrong: known slips first, then words one or two letters away from one we know.</summary>
    private static string Correct(string said, Lexicon lexicon, bool repair = true)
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
            if (!repair || word.Length < 5 || !word.All(char.IsLetter) || lexicon.Knows(word)) return word;
            var near = lexicon.HeardWords.Where(known => known.Length > 4).Select(known => (Word: known, Distance: Fuzzy.Distance(known, word))).MinBy(match => match.Distance);
            return near.Distance <= (word.Length > 7 ? 2 : 1) ? near.Word : word;
        }));
    }
}
