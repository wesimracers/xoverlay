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
        race.InBackground(() =>
        {
            var text = manual(new CarOfManual(sim, player.Path, player.Name));
            return (HasOne: text.Length > 0, Passage: Passages(text, said, language).FirstOrDefault());
        }, answer =>
        {
            if (answer.Passage is { } passage && !IsAboutPressure(passage)) Show(passage);
            Say(race, !answer.HasOne ? "manual.none" : answer.Passage is null ? "manual.silent" : "manual.found",
                answer.Passage is { Page: > 0 and var page } ? new FactSheet(default, sendNames: false).Block("manual").Add("page", page, FactKind.Count) : new FactSheet(default, sendNames: false), AnswersWithin);
        });
    }

    /// <summary>Nobody here gives advice on tyre pressures, not even with the words of the manual: then he only names the page.</summary>
    public static bool IsAboutPressure(ManualSection section) => section.Title.Contains("PRESSURE", StringComparison.OrdinalIgnoreCase);

    private static GarageCard CardOf(ManualSection section) => GarageCard.Empty with { Title = $"MANUAL, PAGE {section.Page}: {section.Title}", Passage = section.Text };

    // ---- finding it ----

    /// <summary>The parts of a name that say which end of the car is meant.</summary>
    private static readonly string[] Sides = ["front", "rear", "diant", "tras", "delant"];

    /// <summary>
    /// What the manual says about the thing he has named, the best first. The manuals are written in English, and what one car calls a heave
    /// spring is a third spring for the next: so his own words are tried, and all names we know for the setting he means.
    /// </summary>
    public static IReadOnlyList<ManualSection> Passages(string text, string said, Language language)
    {
        List<string> names = [];
        foreach (var id in NamedIn(said, language))
        {
            names.Add(string.Join(' ', PartsOf(Named(Language.English).First(name => name.Id == id).Words)));
            names.Add(string.Join(' ', PartsOf(id.Replace('-', ' '))));
        }
        if (language == Language.English || names.Count == 0) names.Insert(0, said);
        IReadOnlyList<ManualSection> best = [];
        foreach (var name in names)
        {
            if (ManualText.Find(text, name) is not [var first, ..] found) continue;
            // A heading with the whole name is what he means. Anything else is only near it.
            if (PartsOf(name).All(part => first.Title.Contains(part.TrimEnd('s'), StringComparison.OrdinalIgnoreCase))) return found;
            if (best.Count == 0) best = found;
        }
        return best;
    }

    /// <summary>The settings whose name stands in his sentence, the longest names first. Front or rear is left out: he seldom says it, and the manual describes both alike.</summary>
    private static IEnumerable<string> NamedIn(string said, Language language)
    {
        var words = Token.Fold(said).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => word.Trim('.', ',', '?', '!', '¿').TrimEnd('s')).ToHashSet();
        return Named(language).Select(name => (name.Id, Parts: PartsOf(name.Words))).Where(name => name.Parts.Count > 0 && name.Parts.All(part => words.Contains(part.TrimEnd('s')))).OrderByDescending(name => name.Parts.Count).Select(name => name.Id).Take(2);
    }

    private static IEnumerable<(string Id, string Words)> Named(Language language) => Lexicon.For(language)["setting"].Select(item => item.Split('=')).Select(pair => (pair[0], Lexicon.Variant(pair[1], language)));

    private static List<string> PartsOf(string name) =>
        [.. Token.Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 2 && word is not ("the" or "los" or "las" or "del" or "dos" or "das") && !Sides.Any(side => word.StartsWith(side, StringComparison.Ordinal)))];
}
