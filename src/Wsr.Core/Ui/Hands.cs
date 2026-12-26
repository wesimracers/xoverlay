using System.Globalization;
using Wsr.Core.Drawing;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Ui;

/// <summary>A setting as it stands on its page.</summary>
/// <param name="Id">"Overlays / Relative / Cars ahead": the page, the card and its name there.</param>
/// <param name="Value">Empty for what is his alone.</param>
/// <param name="Allowed">"on, off", "1 to 15", or everything that can be chosen, with | between them.</param>
public sealed record PageSetting(string Id, string Value, string Allowed, string Help);

/// <param name="Complaint">Why it is still as it was. Empty = it is done.</param>
public sealed record PageChange(string Was, string Now, string Complaint = "");

/// <summary>
/// The settings for somebody who talks instead of clicking. The pages are drawn where nobody sees them, and a switch is thrown as his mouse would do it: with the same limits,
/// saved the same way, and with the same step back. Only switches, sliders and lists: nothing here deletes, sends, buys or signs in. Belongs to the window's thread.
/// </summary>
/// <param name="pages">Their own copies: what the driver has opened or typed on his stays there.</param>
public sealed class Hands(IReadOnlyList<Page> pages, IAppModel app)
{
    private const int Width = 1000, Height = 200_000, MostDrawings = 4;
    /// <summary>
    /// A whole page, a card or one setting that takes his own hand, because it costs money, goes to somebody else, deletes, keeps his voice, or leaves him with an engineer who does not hear him
    /// or whom he does not hear: then he could not even say "put it back". An AI learns that there is such a thing and no more, because names of people or a lap that belongs to
    /// somebody else may stand in it.
    /// </summary>
    internal static readonly string[] HisAlone =
    [
        // "Setup / Bought setups", "Target lap / The lap", "Engineer / Engineer", "Engineer / Talk with him", "Engineer / His brain", "Engineer / How he talks / Voice", "Engineer / Voice name", "Engineer / Cost",  // 261226-174142 CLA
        "Setup / Bought setups", "Overlays / The lap", "Overlays / Inputs / Which lap", "Engineer / Engineer", "Engineer / Talk with him", "Engineer / His brain", "Engineer / How he talks / Voice", "Engineer / Voice name", "Engineer / Cost",  // 261226-174142 CLA
        "Engineer / Listens", "Engineer / Headphones or speakers", "Engineer / Stay connected", "Buttons",
        "Chat / Twitch", "Chat / YouTube", "Chat / Discord", "Chat / Heart rate", "Chat / Marks in your stream", "General / Debug", "General / Limits / Memory", "General / Recording", "General / Other Windows users of this PC",
    ];
    /// <summary>In a question about settings they say nothing about which one is meant.</summary>
    private static readonly string[] Fillers =
        ["show", "hide", "turn", "switch", "make", "set", "change", "put", "enable", "disable", "visible", "display", "the", "and", "for", "with", "all", "every", "everything", "more", "less", "fewer", "setting", "option", "overlay"];
    private readonly DisplayList _list = new();
    private readonly Ui _ui = new(new FontSet([new BuiltInFonts()], BuiltInFonts.Family), new NoWindow(), 1) { Nodes = [] };

    /// <summary>The pages that hold settings of his own screen and his own ears. What others see, and what updates the app, is not among them.</summary>
    public static IReadOnlyList<Page> Pages() =>
    [
        // new BeforeRacePage(), new SetupPage(), new TargetPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new ButtonsPage(), new ChatPage(), new QuietPage(), new GeneralPage(),  // 261226-174142 CLA
        new BeforeRacePage(), new SetupPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new AiPage(), new ButtonsPage(), new ChatPage(), new QuietPage(), new GeneralPage(),  // 261226-201731 CLA
    ];

    /// <summary>Everything that can be set, in the order of the pages.</summary>
    public IReadOnlyList<PageSetting> All() => [.. pages.SelectMany(Look).Select(static found => found.Setting)];

    /// <summary>
    /// Those that the words are about, the best first. A word in the name of a setting says more than one in the name of its card, and that one more than one in its help. What stands
    /// in few of them says more than what stands in many.
    /// </summary>
    public IReadOnlyList<PageSetting> Find(string words, int most)
    {
        var all = pages.SelectMany(Look).ToList();
        var texts = all.ConvertAll(static one => (Name: Plain(one.Names), Place: Plain(PlaceOf(one.Setting.Id)), Text: Plain($"{one.Setting.Allowed} {one.Setting.Help}")));
        var scores = new float[all.Count];
        foreach (var word in Plain(words).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length > 2).Distinct())
        {
            var meanings = MeaningsOf(word);
            var fits = texts.ConvertAll(text => (3 * Best(text.Name, meanings)) + (1.5f * Best(text.Place, meanings)) + Best(text.Text, meanings));
            var count = fits.Count(static fit => fit > 0);
            if (count == 0) continue;
            var weight = MathF.Log2(1 + ((float)all.Count / count)) * (meanings.Any(Fillers.Contains) ? 0.2f : 1);
            for (var i = 0; i < scores.Length; i++) scores[i] += fits[i] * weight;
        }
        return [.. all.Zip(scores).Where(static pair => pair.Second > 0).OrderByDescending(static pair => pair.Second).Take(most).Select(static pair => pair.First.Setting)];

        static float Best(string text, IReadOnlyList<string> meanings) => meanings.Max(meaning =>
            text.Contains($" {meaning} ", StringComparison.Ordinal) ? 1 : text.Contains($" {meaning}", StringComparison.Ordinal) ? 0.7f : meaning.Length > 3 && text.Contains(meaning, StringComparison.Ordinal) ? 0.3f : 0);
    }

    /// <summary>The word, what this program calls it, and the word without its ending: "bigger" is about the size, "talking" about how he talks.</summary>
    private static IReadOnlyList<string> MeaningsOf(string word)
    {
        List<string> meanings = [.. Ui.Meanings(word, isWhole: true).Select(static meaning => Plain(meaning).Trim())];
        if (((string[])["ing", "ers", "er", "ed", "es", "s"]).FirstOrDefault(end => word.Length >= end.Length + (end == "s" ? 3 : 4) && word.EndsWith(end, StringComparison.Ordinal) && !word.EndsWith("ss", StringComparison.Ordinal)) is { } ending)
            meanings.Add(word[..^ending.Length]);
        // In the tables a row is a car, and in the standings a place.
        if (word is "row" or "rows" or "drivers" or "rivals") meanings.Add("cars");
        if (word is "row" or "rows" or "cars") meanings.Add("places");
        return [.. meanings.Distinct()];
    }

    /// <summary>Small letters and spaces, with one at both ends: "See-through" becomes " seethrough ".</summary>
    private static string Plain(string text) =>
        $" {string.Join(' ', string.Concat(text.Replace("-", "", StringComparison.Ordinal).Select(static letter => char.IsLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries))} ";

    /// <summary>Where settings are: "Overlays / Relative, Race / Fuel".</summary>
    public string Places() => string.Join(", ", All().Select(static one => PlaceOf(one.Id)).Distinct());

    private static string PlaceOf(string id) => id.LastIndexOf(" / ", StringComparison.Ordinal) is > 0 and var end ? id[..end] : id;

    /// <param name="value">As it stands on the page: "on", a number, or the title of a choice.</param>
    public PageChange Set(string id, string value)
    {
        if (RuleFor(id) is { } rule) return new("", "", $"Only he sets this himself, on the page {rule.Split(" / ")[0]}.");
        var page = pages.FirstOrDefault(page => id.StartsWith(page.Title + " / ", StringComparison.OrdinalIgnoreCase));
        if (page is null || Find(page, id) is not { } found) return new("", "", "There is no such setting. Look for it again.");
        var (setting, node) = (found.Setting, found.Node);
        value = value.Trim();
        switch (node.Role)
        {
            case UiRole.Switch:
                if (value.ToUpperInvariant() is not ("ON" or "OFF") and not ("TRUE" or "FALSE" or "YES" or "NO")) return Not();
                if (value.ToUpperInvariant() is "ON" or "TRUE" or "YES" == node.On) return new(setting.Value, setting.Value);
                _ui.Act(new UiAction(node.Id, UiActionKind.Press));
                break;
            case UiRole.Slider when found.Switch is { } off && value.Equals("off", StringComparison.OrdinalIgnoreCase): _ui.Act(new UiAction(off.Id, UiActionKind.Press)); break;
            case UiRole.Slider:
                var number = value.Replace(',', '.').AsSpan().TrimEnd("%abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ$/ ");
                if (!float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var wanted) || wanted < node.Number.Min || wanted > node.Number.Max) return Not();
                if (wanted == node.Number.Now) return new(setting.Value, setting.Value);
                _ui.Act(new UiAction(node.Id, UiActionKind.Set, wanted));
                break;
            default:
                if (found.Choices.FirstOrDefault(choice => Bare(choice.Title).Equals(Bare(value), StringComparison.OrdinalIgnoreCase)) is not { Title: { } title } chosen) return Not();
                if (title == setting.Value) return new(title, title);
                _ui.Act(node.Role == UiRole.Radio ? new UiAction(chosen.Id, UiActionKind.Press) : new UiAction(node.Id, UiActionKind.Set, Text: title));
                break;
        }
        Draw(page);
        // A switch may take the rest of its card with it, and itself too. And Windows may refuse one of its own.
        return (Find(page, id)?.Setting.Value ?? value) is var now && now == setting.Value ? new(now, now, "It stays as it is. Its page may say why.") : new(setting.Value, now);

        PageChange Not() => new(setting.Value, setting.Value, $"It can be: {setting.Allowed}.");

        // An AI may have lost the marks around a word.
        static string Bare(string title) => title.Replace("\"", "", StringComparison.Ordinal);
    }

    private static string? RuleFor(string id) => Array.Find(HisAlone, rule => id.Equals(rule, StringComparison.OrdinalIgnoreCase) || id.StartsWith($"{rule} / ", StringComparison.OrdinalIgnoreCase));

    /// <param name="Names">What it is found by. For what is his alone the names of all that belongs to it, which nobody gets to read.</param>
    /// <param name="Switch">Of a row that has a number as long as it is on.</param>
    private readonly record struct Found(PageSetting Setting, string Names, UiNode Node, IReadOnlyList<(int Id, string Title)> Choices, UiNode? Switch = null);

    private Found? Find(Page page, string id)
    {
        foreach (var found in Look(page))
            if (found.Setting.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return found;
        return null;
    }

    private List<Found> Look(Page page)
    {
        Draw(page);
        List<Found> all = [];
        var nodes = _ui.Nodes!;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (!node.Enabled) continue;
            var card = nodes.Find(group => group.Id == node.Parent && group.Role == UiRole.Group)?.Name.Trim() ?? page.Title;
            var place = card == page.Title ? page.Title : $"{page.Title} / {(card.StartsWith(page.Title + " ", StringComparison.Ordinal) ? card[(page.Title.Length + 1)..] : card)}";
            switch (node.Role)
            {
                case UiRole.Switch: Add(node, node.Name, node.On ? "on" : "off", "on, off", node.Help, []); break;
                case UiRole.Slider:
                    var unit = node.Value.LastIndexOf(' ') is > 0 and var end ? node.Value[end..] : "";
                    Add(node, node.Name, node.Value, string.Create(CultureInfo.InvariantCulture, $"{node.Number.Min:0.##} to {node.Number.Max:0.##}{unit}"), node.Help, []);
                    break;
                case UiRole.Choice: Add(node, node.Name, node.Value, string.Join(" | ", node.Choices), node.Help, [.. node.Choices.Select(static title => (0, title))]); break;
                // Side by side under the name of their row.
                case UiRole.Radio when i > 0 && nodes[i - 1].Role == UiRole.Text:
                    var row = nodes[i - 1];
                    List<UiNode> parts = [];
                    for (var at = i; at < nodes.Count && nodes[at].Role == UiRole.Radio; at++) parts.Add(nodes[at]);
                    Add(node, row.Name, parts.Find(static part => part.On)?.Name ?? "", string.Join(" | ", parts.Select(static part => part.Name)), row.Help, [.. parts.Select(static part => (part.Id, part.Name))]);
                    break;
            }

            void Add(UiNode control, string name, string value, string allowed, string help, IReadOnlyList<(int, string)> choices)
            {
                var rule = RuleFor($"{place} / {name}");
                var id = rule ?? $"{place} / {name}";
                var at = all.FindIndex(known => known.Setting.Id == id);
                if (at < 0) all.Add(new(rule is null ? new(id, value, allowed, help) : new(id, "", $"only what he sets himself, on the page {page.Title}", ""), name, control, choices));
                else if (rule is not null) all[at] = all[at] with { Names = $"{all[at].Names} {name}" };
                else if ((all[at].Node.Role, control.Role) is (UiRole.Slider, UiRole.Switch)) all[at] = all[at] with { Setting = all[at].Setting with { Allowed = $"off, {all[at].Setting.Allowed}" }, Switch = control };
                else if ((all[at].Node.Role, control.Role) is (UiRole.Switch, UiRole.Slider)) all[at] = new(new(id, value, $"off, {allowed}", help), name, control, choices, all[at].Node);
            }
        }
        return all;
    }

    /// <summary>As the search draws it, with a word that fits everything. A fault in one page must not take the others with it.</summary>
    private void Draw(Page page)
    {
        for (var i = 0; i < MostDrawings; i++)
        {
            _ui.Begin(_list, Width, Height, default);
            (_ui.Path, _ui.Filter) = (page.Title, " ");
            try
            {
                using (_ui.Scope(page.Title)) page.Draw(_ui, app);
            }
            catch (Exception error)
            {
                Log.Error($"page {page.Title}", error);
            }
            _ui.Filter = "";
            _ui.End();
            if (!_ui.Again) return;
        }
    }

    private sealed class NoWindow : IUiHost
    {
        public string ReadClipboard() => "";
        public void WriteClipboard(string text)
        {
        }
        public void OpenLink(string address)
        {
        }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
        public double Clock => 0;
    }
}
