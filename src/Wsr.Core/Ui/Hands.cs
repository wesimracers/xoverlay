using System.Globalization;
using Wsr.Core.Drawing;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Ui;

/// <summary>A setting as it stands on its page.</summary>
/// <param name="Id">"Overlays / Relative / Cars ahead": the page, the card and its name there.</param>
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
    /// <summary>What costs money, goes to somebody else or deletes: for that it takes his own hand. The beginning of an id, or its end.</summary>
    internal static readonly string[] HisAlone =
    [
        "Setup / Bought setups", "Target lap / The lap / An AI may know what it shows", "Engineer / Engineer", "Engineer / How he talks / Voice", "Engineer / Cost", "Engineer / Thinks while you drive",
        "Engineer / Thinks about strategy and setup", "Engineer / Listens", "Engineer / Stay connected", EngineerPage.Names, "Chat / Twitch", "Chat / YouTube", "Chat / Discord", "Chat / Marks in your stream", "General / Recording",
    ];
    private readonly DisplayList _list = new();
    private readonly Ui _ui = new(new FontSet([new BuiltInFonts()], BuiltInFonts.Family), new NoWindow(), 1) { Nodes = [] };

    /// <summary>The pages that hold settings of his own screen and his own ears. What others see, and what updates the app, is not among them.</summary>
    public static IReadOnlyList<Page> Pages() =>
    [
        new BeforeRacePage(), new SetupPage(), new TargetPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new ButtonsPage(), new ChatPage(), new QuietPage(), new GeneralPage(),
    ];

    /// <summary>Everything that can be set, in the order of the pages.</summary>
    public IReadOnlyList<PageSetting> All() => [.. pages.SelectMany(page => Look(page)).Select(static found => found.Setting)];

    /// <summary>Those that the words are about, the best first. A word that stands in few of them says more than one that stands in many.</summary>
    public IReadOnlyList<PageSetting> Find(string words, int most)
    {
        var all = All();
        var scores = new float[all.Count];
        foreach (var word in words.Split([' ', ',', '.', '/', '|', '"', '\'', '-', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length > 2).Select(static word => word.TrimEnd('s')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (inName, inText) = (all.Select(one => one.Id.Contains(word, StringComparison.OrdinalIgnoreCase)).ToArray(), all.Select(one => $"{one.Help} {one.Allowed}".Contains(word, StringComparison.OrdinalIgnoreCase)).ToArray());
            var (names, texts) = (inName.Count(static found => found), inText.Count(static found => found));
            for (var i = 0; i < scores.Length; i++) scores[i] += (inName[i] ? 1 + (4f / names) : 0) + (inText[i] ? 0.2f + (1f / texts) : 0);
        }
        return [.. all.Zip(scores).Where(static pair => pair.Second > 0).OrderByDescending(static pair => pair.Second).Take(most).Select(static pair => pair.First)];
    }

    /// <summary>Where settings are: "Overlays / Relative, Race / Fuel".</summary>
    public string Places() => string.Join(", ", All().Select(static one => one.Id[..one.Id.LastIndexOf(" / ", StringComparison.Ordinal)]).Distinct());

    /// <param name="value">As it stands on the page: "on", a number, or the title of a choice.</param>
    public PageChange Set(string id, string value)
    {
        var page = pages.FirstOrDefault(page => id.StartsWith(page.Title + " / ", StringComparison.OrdinalIgnoreCase));
        if (page is null || Find(page, id) is not { } found) return new("", "", "There is no such setting. Look for it again.");
        var (setting, node) = (found.Setting, found.Node);
        value = value.Trim();
        if (IsHisAlone(setting.Id)) return Not();
        switch (node.Role)
        {
            case UiRole.Switch:
                if (value.ToUpperInvariant() is not ("ON" or "OFF") and not ("TRUE" or "FALSE" or "YES" or "NO")) return Not();
                if (value.ToUpperInvariant() is "ON" or "TRUE" or "YES" != node.On) _ui.Act(new UiAction(node.Id, UiActionKind.Press));
                break;
            case UiRole.Slider when found.Switch is { } off && value.Equals("off", StringComparison.OrdinalIgnoreCase): _ui.Act(new UiAction(off.Id, UiActionKind.Press)); break;
            case UiRole.Slider:
                var number = value.AsSpan().TrimEnd("%abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ$/ ");
                if (!float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var wanted) || wanted < node.Number.Min || wanted > node.Number.Max) return Not();
                _ui.Act(new UiAction(node.Id, UiActionKind.Set, wanted));
                break;
            default:
                if (found.Choices.FirstOrDefault(choice => Plain(choice.Title).Equals(Plain(value), StringComparison.OrdinalIgnoreCase)) is not { Title: { } title } chosen) return Not();
                _ui.Act(node.Role == UiRole.Radio ? new UiAction(chosen.Id, UiActionKind.Press) : new UiAction(node.Id, UiActionKind.Set, Text: title));
                break;
        }
        Draw(page);
        // A switch may take the rest of its card with it, and itself too.
        return new(setting.Value, Find(page, id)?.Setting.Value ?? value);

        PageChange Not() => new(setting.Value, setting.Value, $"It can be: {setting.Allowed}.");

        // An AI may have lost the marks around a word.
        static string Plain(string title) => title.Replace("\"", "", StringComparison.Ordinal);
    }

    private static bool IsHisAlone(string id) => HisAlone.Any(rule => id.StartsWith(rule, StringComparison.Ordinal) || id.EndsWith($" / {rule}", StringComparison.Ordinal));

    /// <param name="Switch">Of a row that has a number as long as it is on.</param>
    private readonly record struct Found(PageSetting Setting, UiNode Node, IReadOnlyList<(int Id, string Title)> Choices, UiNode? Switch = null);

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
                var id = $"{place} / {name}";
                var at = all.FindIndex(known => known.Setting.Id == id);
                if (at < 0) all.Add(new(new(id, value, IsHisAlone(id) ? $"only what he sets himself, on the page {page.Title}" : allowed, help), control, choices));
                else if ((all[at].Node.Role, control.Role) is (UiRole.Slider, UiRole.Switch)) all[at] = all[at] with { Setting = all[at].Setting with { Allowed = $"off, {all[at].Setting.Allowed}" }, Switch = control };
                else if ((all[at].Node.Role, control.Role) is (UiRole.Switch, UiRole.Slider)) all[at] = new(new(id, value, $"off, {allowed}", help), control, choices, all[at].Node);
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
