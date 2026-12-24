using Wsr.Core.Manuals;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// "What does the manual say about the third spring?" The page, and the passage itself on the screen: enough for whoever has no brain at
/// hand. With one the answer comes in its words, and the passage stands beside it.
/// </summary>
internal sealed class ManualTalk(Func<CarOfManual, string> manual, Func<AppSettings> settings) : GarageNotice("manual")
{
    /// <summary>Seconds in which the passage stays on the screen, and in which the answer is worth something.</summary>
    private const double StaysFor = 120, AnswersWithin = 30;
    private volatile GarageCard? _found;
    private GarageCard? _shown;
    private double _since;

    /// <summary>The passage, null when there is none or he has had time to read it.</summary>
    public GarageCard? Card => _shown;

    public override bool MayBeSilenced(Remark remark) => false;

    public override void Reset() => (_found, _shown) = (null, null);

    public override void Look(RaceState race)
    {
        if (_found is { } found) (_shown, _since, _found) = (found, race.Now, null);
        else if (_shown is not null && race.Now - _since > StaysFor) _shown = null;
    }

    /// <summary>A brain has looked it up. Any thread.</summary>
    public void Show(ManualSection section) => _found = CardOf(section);

    /// <summary>Without a brain. The manual is a file: on the worker.</summary>
    public void Answer(string said, RaceState race)
    {
        var (language, player, sim) = (Languages.Parse(settings().Engineer.Language), race.Info.PlayerCar, race.Info.Sim);
        if (language != Language.English && !NamedIn(said, language).Any())
        {
            // The manual may well say something about it, but we do not know what he means.
            Say(race, "radio.unknown", new FactSheet(default, sendNames: false), AnswersWithin);
            return;
        }
        race.InBackground(() =>
        {
            var text = manual(new CarOfManual(sim, player.Path, player.Name));
            return (HasOne: text.Length > 0, Passage: Passages(text, said, language) is [{ IsNamed: true } best, ..] ? best.Section : null);
        }, answer =>
        {
            if (answer.Passage is { } passage && !IsAboutPressure(passage)) Show(passage);
            var facts = new FactSheet(default, sendNames: false).Block("manual");
            if (answer.Passage is { Page: > 0 and var page }) facts.Add("page", page, FactKind.Count);
            Say(race, !answer.HasOne ? "manual.none" : answer.Passage is null ? "manual.silent" : "manual.found", facts, AnswersWithin);
        });
    }

    /// <summary>Nobody here gives advice on tyre pressures, not even with the words of the manual: then he only names the page.</summary>
    public static bool IsAboutPressure(ManualSection section) => section.Title.Contains("PRESSURE", StringComparison.OrdinalIgnoreCase);

    private static GarageCard CardOf(ManualSection section) => GarageCard.Empty with { Title = $"MANUAL, PAGE {section.Page}: {section.Title}", Passage = section.Text };

    // ---- finding it ----

    /// <summary>The parts of a name that say which end of the car is meant.</summary>
    private static readonly string[] Sides = ["front", "rear", "diant", "tras", "delant"];

    /// <summary>
    /// What the manual says about the thing he has named, the best first. The manuals are written in English: in the other languages the names
    /// of the settings lead there. With each: whether its heading really names it, or whether it is only near.
    /// </summary>
    public static IReadOnlyList<(ManualSection Section, bool IsNamed)> Passages(string text, string said, Language language)
    {
        IReadOnlyList<(ManualSection, bool)> best = [];
        foreach (var name in language == Language.English ? [said, string.Join(' ', PartsOf(said))] : NamedIn(said, language))
        {
            var found = ManualText.Find(text, name);
            if (found is [{ IsNamed: true }, ..]) return found;
            if (best.Count == 0) best = found;
        }
        return best;
    }

    /// <summary>The English names of the setting that stands in his sentence. Front or rear is left out: he seldom says it, and the manual describes both alike.</summary>
    private static IEnumerable<string> NamedIn(string said, Language language)
    {
        var words = PartsOf(said).Select(word => word.TrimEnd('s')).ToHashSet();
        var named = Named(language).Select(name => (name.Id, Parts: PartsOf(name.Words))).Where(name => name.Parts.Count > 0 && name.Parts.All(part => words.Contains(part.TrimEnd('s')))).ToList();
        var most = named.Count == 0 ? 0 : named.Max(name => name.Parts.Count);
        return named.Where(name => name.Parts.Count == most).SelectMany(name => new[] { Named(Language.English).First(english => english.Id == name.Id).Words, name.Id.Replace('-', ' ') })
            .Select(name => string.Join(' ', PartsOf(name))).Distinct();
    }

    private static IEnumerable<(string Id, string Words)> Named(Language language) =>
        Lexicon.For(language)["setting"].Select(item => item.Split('=')).Select(pair => (pair[0], Lexicon.Variant(pair[1], language)));

    /// <summary>The words that count in a name.</summary>
    private static List<string> PartsOf(string name) => [.. Token.Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => word.Trim('.', ',', '?', '!', '\u00BF'))
        .Where(word => word.Length > 2 && word is not ("the" or "los" or "las" or "del" or "dos" or "das") && !Sides.Any(side => word.StartsWith(side, StringComparison.Ordinal)))];
}
