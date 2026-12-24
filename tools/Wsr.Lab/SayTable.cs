using System.Text;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>Prints every sentence the engineer says without an AI, and every kind of value, in all languages side by side: for reading aloud.</summary>
internal static class SayTable
{
    private static readonly Language[] Everybody = Enum.GetValues<Language>();

    /// <param name="call">All calls whose name starts with this, "" for all, "values" for how numbers and places are said.</param>
    /// <param name="only">One language, "pt-BR", or "" for all.</param>
    /// <param name="set">Which of the made-up sets of values, 1 to 6.</param>
    public static int Run(string call, string only, int set)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var languages = Everybody.Where(language => only.Length == 0 || language.Code() == only).ToArray();
        if (call == "values") Values(languages);
        else foreach (var name in Phrases.Calls.Where(name => name.StartsWith(call, StringComparison.Ordinal))) Call(name, languages, set);
        return 0;
    }

    private static void Call(string call, Language[] languages, int set)
    {
        foreach (var sheet in SampleFacts.For(call, set - 1, new Units(true, true)))
        {
            Console.WriteLine($"\n## {call}  {string.Join(", ", sheet.Facts.Select(fact => $"{fact.Path} {(float.IsNaN(fact.Value) ? fact.Text : fact.Value)}"))}");
            foreach (var language in languages)
                foreach (var character in Enum.GetValues<Character>())
                {
                    // The wordings take turns, so ask until the first comes again; no room gives the short form.
                    var time = new SpeakingTime(language);
                    var (shorter, longer) = (new Phrases(language, character, time), new Phrases(language, character, time));
                    var seen = new HashSet<string>();
                    while (shorter.Say(call, sheet, 0) is { } brief && longer.Say(call, sheet) is { } full && seen.Add(brief.Text + full.Text))
                        Console.WriteLine($"{language.Code(),-6} {character,-10} {brief.Text} ({brief.Seconds:0.0} s)" + (full.Text == brief.Text ? "" : $"  |  {full.Text} ({full.Seconds:0.0} s)"));
                }
        }
    }

    private static void Values(Language[] languages)
    {
        var facts = new FactSheet(new Units(true, true), true)
            .Block("gap").Add("a", 0.04f, FactKind.Seconds, 2).Add("b", 0.1f, FactKind.Seconds, 1).Add("c", 0.5f, FactKind.Seconds, 1).Add("d", 1, FactKind.Seconds, 1)
                .Add("e", 1.8f, FactKind.Seconds, 1).Add("f", 12.4f, FactKind.Seconds, 1).Add("g", 68, FactKind.Seconds, 1)
            .Block("lap").Add("a", 103.2f, FactKind.LapTime).Add("b", 80.1f, FactKind.LapTime).Add("c", 65, FactKind.LapTime).Add("d", 120, FactKind.LapTime)
            .Block("fuel").Add("left", 11.6f, FactKind.Laps, 1).Add("left_2", 0.6f, FactKind.Laps, 1).Add("left_3", 1.5f, FactKind.Laps, 1).Add("left_4", 21.2f, FactKind.Laps, 1)
                .Add("left", 31.4f, FactKind.Litres).Add("use", 2.71f, FactKind.LitresPerLap, 2)
            .Block("rate").Add("a", 0.3f, FactKind.SecondsPerLap, 1).Add("b", 1.2f, FactKind.SecondsPerLap, 1)
            .Block("place").Add("a", 1, FactKind.Place).Add("b", 4, FactKind.Place).Add("c", 21, FactKind.Place).Add("d", 2, FactKind.Places).Add("lap", 71, FactKind.LapNumber)
                .Add("stops", 1, FactKind.Count).Add("stops_2", 2, FactKind.Count)
            .Block("car").Word("car", "63").Word("b.car", "827").Word("c.car", "007")
            .Block("more").Add("a", 71, FactKind.Percent).Add("b", 1, FactKind.Points).Add("c", 16, FactKind.Points).Add("d", 27, FactKind.Celsius).Add("e", -3, FactKind.Celsius)
                .Add("f", 67.5f, FactKind.Speed).Add("g", 80, FactKind.Metres).Add("h", 53 * 60, FactKind.Minutes).Add("i", 80 * 60, FactKind.Minutes).Add("j", 90, FactKind.Minutes, 1)
                .Add("k", 7200, FactKind.Minutes).Add("gear", 3, FactKind.Gear)
            .Block("where").Where("a", new Place(PlaceKind.Turn, 5, "", 0.3f)).Where("b", new Place(PlaceKind.Turn, 3, "Eau Rouge", 0.2f))
                .Where("c", new Place(PlaceKind.Turn, 1, "Curva do S", 0.1f)).Where("d", new Place(PlaceKind.StraightAfterTurn, 7, "", 0.5f))
                .Where("e", new Place(PlaceKind.Share, 0, "", 0.34f)).Facts;
        foreach (var fact in facts)
        {
            Console.WriteLine($"\n{fact.Kind} {(fact.Kind == FactKind.Where ? fact.Where.ToString() : float.IsNaN(fact.Value) ? fact.Text : fact.Value.ToString("0.###"))}");
            foreach (var language in languages) Console.WriteLine($"  {language.Code(),-6} {Speaker.For(language).Say(fact)}  |  {Speaker.For(language).SayAbout(fact)}");
        }
    }
}
