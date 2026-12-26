using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <param name="Urgency">0 cannot wait, 1 answers the driver, 2 is over soon, 3 is useful, 4 is nice.</param>
/// <param name="Facts">What it rests on, for "Prove it".</param>
/// <param name="Seconds">Estimated speaking time.</param>
public sealed record Line(string Call, int Urgency, string Text, IReadOnlyList<Fact> Facts, float Seconds)
{
    /// <summary>What has to be so for these words and is not said in them: "fight.he_is=behind".</summary>
    internal IReadOnlyList<string> When { get; init; } = [];

    /// <summary>Only the part that counts was said: with more room there would be more.</summary>
    internal bool IsCut { get; init; }

    /// <summary>These words would still be chosen. Whether the numbers in them have changed is another question.</summary>
    internal bool Fits(FactSheet now) => When.All(condition => Phrases.Holds(condition, now));
}

/// <summary>
/// The fixed calls: everything the engineer says without an AI. The texts are in Data/calls.txt, advice.txt, answers.txt, radio.txt and garage.txt,
/// one block per call with all languages below each other; how to read them stands at the top of calls.txt. A call is said only when the
/// facts it speaks of are in the sheet, so it can never claim more than they do.
/// </summary>
public sealed class Phrases(Language language, Character character, SpeakingTime time)
{
    private static readonly string[] Characters = ["calm", "warm", "tough"], Files = ["calls.txt", "advice.txt", "answers.txt", "radio.txt", "garage.txt"];
    private static readonly Lazy<Dictionary<string, Call>> All = new(Read);
    private readonly Dictionary<string, int> _said = [];
    /// <summary>The words he used last for each call. Where only some of the wordings have room it could be the turn of the same ones again.</summary>
    private readonly Dictionary<string, string> _last = [];

    /// <summary>One way to say a call, short for the short straights and long where there is room.</summary>
    internal readonly record struct Wording(string Language, string Character, string Short, string Long);

    /// <summary>The wordings that are right while the conditions hold: "path=text", "path" = is known, "!path" = is not.</summary>
    internal sealed record Case(string[] Conditions, List<Wording> Wordings);

    /// <param name="Parts">Other calls that are said one after the other in place of words of its own. The last one is what counts.</param>
    internal sealed record Call(string Name, int Urgency, List<Case> Cases, List<string> Parts);

    public static IReadOnlyCollection<string> Calls => All.Value.Keys;

    internal static Call Find(string call) => All.Value[call];

    /// <summary>One of the wordings of this call has a place for this fact.</summary>
    internal static bool Speaks(string call, string path) =>
        All.Value.TryGetValue(call, out var found) && found.Cases.Exists(part => part.Wordings.Exists(wording => wording.Long.Contains($"{{{path}}}", StringComparison.Ordinal) || wording.Short.Contains($"{{{path}}}", StringComparison.Ordinal)));

    /// <summary>
    /// The call for this moment, or null when the sheet lacks the facts for it. Wordings take turns, so what comes often does not
    /// always sound the same.
    /// </summary>
    /// <param name="room">Seconds there are to speak: the long form when it fits, else the short one. 0 = the short one, however long that is.</param>
    public Line? Say(string call, FactSheet sheet, float room = float.PositiveInfinity)
    {
        var found = All.Value[call];
        if (found.Parts is not [var first, var last]) return Done(call, Find(found, sheet, room));
        // What stands before it gets the room that is left. Without room for both only what counts is said.
        var (opening, main) = (Find(All.Value[first], sheet, 0), Find(All.Value[last], sheet, 0));
        if (main is null) return Done(first, Find(All.Value[first], sheet, room)) is { } alone ? alone with { Call = call, Urgency = found.Urgency } : null;
        if (opening is not null && opening.Seconds + main.Seconds <= room)
        {
            main = Find(All.Value[last], sheet, room - opening.Seconds)!;
            opening = Done(first, Find(All.Value[first], sheet, room - main.Seconds))!;
            main = Done(last, main)!;
            return new Line(call, found.Urgency, $"{opening.Text} {main.Text}", [.. opening.Facts.Union(main.Facts)], opening.Seconds + main.Seconds) { When = [.. opening.When, .. main.When] };
        }
        return Done(last, Find(All.Value[last], sheet, room))! with { Call = call, Urgency = found.Urgency, IsCut = opening is not null };
    }

    /// <summary>The next time it is the turn of other words.</summary>
    private Line? Done(string call, Line? line)
    {
        if (line is not null) (_said[call], _last[call]) = (_said.GetValueOrDefault(call) + 1, line.Text);
        return line;
    }

    private Line? Find(Call found, FactSheet sheet, float room)
    {
        var check = new SentenceCheck(language, sheet, isOurs: true);
        foreach (var part in found.Cases)
        {
            if (!part.Conditions.All(condition => Holds(condition, sheet))) continue;
            var wordings = part.Wordings.Where(IsMine).ToList();
            var (turn, last) = (_said.GetValueOrDefault(found.Name), _last.GetValueOrDefault(found.Name));
            Line? shortest = null, again = null;
            for (var i = 0; i < wordings.Count; i++)
            {
                var wording = wordings[(turn + i) % wordings.Count];
                if (Finish(wording.Long, false) is { } full && full.Seconds <= room)
                {
                    if (full.Text != last) return full;
                    again ??= full;
                    continue;
                }
                if (Finish(wording.Short, true) is not { } brief) continue;
                // Where its short form is too long as well, another one may fit.
                if (brief.Seconds <= room || room <= 0)
                {
                    if (brief.Text != last) return brief;
                    again ??= brief;
                }
                if (!(brief.Seconds >= shortest?.Seconds)) shortest = brief;
            }
            if ((again ?? shortest) is { } left) return left;

            Line? Finish(string text, bool brief) => check.Say(Agree(text, sheet), brief) is var (words, facts) ? new Line(found.Name, found.Urgency, words, facts, time.Seconds(words)) { When = part.Conditions } : null;
        }
        return null;
    }

    /// <summary>Several short things in one row, "twenty litres, no tyres": each of these calls that the sheet has facts for.</summary>
    internal string Row(IEnumerable<string> calls, FactSheet sheet) => string.Join(", ", calls.Select(call => Say(call, sheet)?.Text.TrimEnd('.')).OfType<string>().Select(Format.Small));

    /// <summary>Everything urgent that needs no number, in the words of this character: a voice can make that long before.</summary>
    public IEnumerable<string> CannotWait()
    {
        var check = new SentenceCheck(language, new FactSheet(default, sendNames: false));
        return All.Value.Values.Where(call => call.Urgency == 0).SelectMany(call => call.Cases).SelectMany(part => part.Wordings).Where(IsMine)
            .SelectMany(wording => (string[])[wording.Short, wording.Long]).Where(text => !text.Contains('{')).Select(text => check.Say(text, brief: true)!.Value.Text).Distinct();
    }

    private bool IsMine(Wording wording) => IsFor(wording, language, character);

    internal static bool IsFor(Wording wording, Language language, Character character) =>
        (wording.Character == "any" || wording.Character == Characters[(int)character])
        && (wording.Language == language.Code() || (wording.Language.Length == 2 && language.Code().StartsWith(wording.Language, StringComparison.Ordinal)));

    internal static bool Holds(string condition, FactSheet sheet)
    {
        var split = condition.Split('=');
        var path = split[0].TrimStart('!');
        var known = sheet.Facts.Any(fact => (fact.Path == path || Slots.IsTwin(fact.Path, path)) && fact.Kind != FactKind.NotReported
            && (split.Length < 2 || fact.Text == split[1] || (float.TryParse(split[1], out var value) && fact.Value == value)));
        return known != (condition[0] == '!');
    }

    /// <summary>"[Falta/Faltam] {session.to_go_laps}": the verb agrees with the number that follows.</summary>
    internal string Agree(string text, FactSheet sheet)
    {
        for (var open = text.IndexOf('['); open >= 0; open = text.IndexOf('['))
        {
            var close = text.IndexOf(']', open);
            var forms = text[(open + 1)..close].Split('/');
            var path = text[(text.IndexOf('{', close) + 1)..text.IndexOf('}', close)];
            var fact = sheet.Facts.FirstOrDefault(fact => fact.Path == path || Slots.IsTwin(fact.Path, path));
            var one = Lexicon.For(language)["is-one"].Contains(Speaker.For(language).Say(fact)?.Split(' ')[0]);
            text = text[..open] + forms[one ? 0 : 1] + text[(close + 1)..];
        }
        return text;
    }

    private static Dictionary<string, Call> Read()
    {
        var calls = new Dictionary<string, Call>();
        Call? call = null;
        foreach (var line in Files.SelectMany(Lexicon.Lines))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (line[0] == '[')
            {
                call = new Call(words[0][1..^1], int.Parse(words[1]), [], []);
                calls.Add(call.Name, call);
                if (words.Length > 2) call.Cases.Add(new Case(words[2..], []));
            }
            else if (line[0] == '?') call!.Cases.Add(new Case(words[1..], []));
            else if (line[0] == '=') call!.Cases.AddRange(calls[words[1]].Cases);
            else if (line[0] == '+') call!.Parts.AddRange(words[1..]);
            else
            {
                if (call!.Cases.Count == 0) call.Cases.Add(new Case([], []));
                var forms = line[(line.IndexOf(words[1], words[0].Length, StringComparison.Ordinal) + words[1].Length)..].Split('|', StringSplitOptions.TrimEntries);
                call.Cases[^1].Wordings.Add(new Wording(words[0], words[1], forms[0], forms[^1]));
            }
        }
        return calls;
    }
}
