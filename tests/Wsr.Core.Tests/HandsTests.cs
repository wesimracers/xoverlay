using System.Text.Json;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The settings, changed by somebody who talks instead of clicking.</summary>
public sealed class HandsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-hands").FullName;
    private readonly StandInApp _app = new();
    private readonly Hands _hands;

    public HandsTests()
    {
        _app.Settings.General.FirstRunDone = true;
        WholeApp.Furnish(_app, _folder);
        // With a key the page Engineer shows everything it has.
        _app.Write("anthropic", "sk-ant-api03-this-is-no-real-key-0123456789");
        _app.Save();
        _hands = new Hands(Hands.Pages(), _app);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Settings => JsonSerializer.Serialize(_app.Settings, SettingsJson.Default.AppSettings);

    private PageSetting One(string id) => _hands.All().Single(setting => setting.Id == id);

    [Theory]
    [InlineData("relative cars ahead", "Overlays / Relative / Cars ahead")]
    [InlineData("wind overlay", "Overlays / Wind / Wind")]
    [InlineData("standings rows for other classes", "Overlays / Standings / Rows for each other class")]
    [InlineData("how much the engineer talks", "Engineer / How he talks / How much")]
    [InlineData("engineer language portuguese", "Engineer / How he talks / Language")]
    [InlineData("engineer volume louder", "Engineer / How he talks / Volume")]
    [InlineData("text size of all overlays", "Look / Size / Text size")]
    [InlineData("temperature fahrenheit", "Look / Units / Temperature")]
    [InlineData("standings gaps update at the line", "Race / Standings / Places and gaps change")]
    [InlineData("fuel reserve left over at the finish", "Race / Fuel / Left over at the finish")]
    [InlineData("map size", "Overlays / Map / Size")]
    public void His_wish_finds_the_setting(string words, string id) => Assert.Contains(id, _hands.Find(words, 6).Select(setting => setting.Id));

    [Fact]
    public void Words_that_are_nowhere_find_nothing_and_there_is_a_list_of_places()
    {
        Assert.Empty(_hands.Find("zebra", 9));
        Assert.All(["Overlays / Relative", "Race / Fuel", "Engineer / How he talks", "Look / Units"], place => Assert.Contains(place, _hands.Places(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Overlays / Wind / Wind", "on", "off", "on")]
    [InlineData("overlays / wind / wind", "ON", "off", "on")]
    [InlineData("Overlays / Relative / Cars ahead", "5", "2", "5")]
    [InlineData("Race / Fuel / Left over at the finish", "1.5 L", "0.5 L", "1.5 L")]
    [InlineData("Engineer / How he talks / How much", "talkative", "Normal", "Talkative")]
    [InlineData("Engineer / How he talks / Language", "Português (Brasil)", "English", "Português (Brasil)")]
    [InlineData("Setup / Kept after a drive / iRacing's telemetry files", "When I press Start recording", "In testing and practice", "When I press \"Start recording\"")]
    public void It_is_set_as_with_the_mouse_and_taken_back_the_same_way(string id, string value, string was, string now)
    {
        var (before, saves) = (Settings, _app.Saves);
        Assert.Equal(new PageChange(was, now), _hands.Set(id, value));
        Assert.True(_app.Saves > saves);
        Assert.NotEqual(before, Settings);
        _app.Undo();
        Assert.Equal(before, Settings);
    }

    /// <summary>A line with a switch that has a number as long as it is on is one setting for him.</summary>
    [Fact]
    public void A_rule_with_a_number_is_switched_on_changed_and_switched_off_under_one_name()
    {
        const string rule = "Before the race / Your own rules / Calm until lap";
        Assert.Equal(("off", "on, off"), (One(rule).Value, One(rule).Allowed));
        Assert.Equal(new PageChange("off", "10"), _hands.Set(rule, "on"));
        Assert.Equal("off, 1 to 40", One(rule).Allowed);
        Assert.Equal(new PageChange("10", "3"), _hands.Set(rule, "3"));
        Assert.Equal(new PageChange("3", "off"), _hands.Set(rule, "off"));
        Assert.Equal("on, off", One(rule).Allowed);
    }

    [Theory]
    [InlineData("Overlays / Relative / Cars ahead", "21", "1 to 20")]
    [InlineData("Overlays / Relative / Cars ahead", "many", "1 to 20")]
    [InlineData("Overlays / Wind / Wind", "maybe", "on, off")]
    [InlineData("Engineer / How he talks / Language", "Deutsch", "English | Português (Brasil)")]
    [InlineData("Overlays / Relative / Cars above", "3", "no such setting")]
    [InlineData("Everything", "off", "no such setting")]
    public void What_is_not_possible_stays_as_it_was_and_he_learns_what_is(string id, string value, string says)
    {
        var before = Settings;
        Assert.Contains(says, _hands.Set(id, value).Complaint, StringComparison.Ordinal);
        Assert.Equal(before, Settings);
    }

    /// <summary>What costs money, goes to others or deletes. A rule for a setting that has another name by now would protect nothing.</summary>
    [Fact]
    public void For_some_it_takes_his_own_hand()
    {
        var (all, before) = (_hands.All(), Settings);
        foreach (var rule in Hands.HisAlone)
        {
            var meant = all.Where(setting => setting.Id.StartsWith(rule, StringComparison.Ordinal) || setting.Id.EndsWith($" / {rule}", StringComparison.Ordinal)).ToArray();
            Assert.True(meant.Length > 0, $"There is no setting {rule}.");
            Assert.All(meant, setting =>
            {
                Assert.StartsWith("only what he sets himself", setting.Allowed, StringComparison.Ordinal);
                foreach (var value in (string[])["on", "off", "0", "No limit", "ChatGPT (needs a key)"]) Assert.NotEmpty(_hands.Set(setting.Id, value).Complaint);
            });
        }
        Assert.Equal(before, Settings);
    }

    /// <summary>All of them, so that no page draws something that only a mouse can reach.</summary>
    [Fact]
    public void Every_other_setting_takes_another_value_and_its_old_one_back()
    {
        var all = _hands.All();
        Assert.True(all.Count > 300, $"{all.Count}");
        Assert.Equal(all.Count, all.Select(setting => setting.Id).Distinct().Count());
        var tried = 0;
        foreach (var known in all)
        {
            // Some come and go with another one, and what they can be may depend on it.
            if (known.Allowed.StartsWith("only what", StringComparison.Ordinal) || _hands.All().FirstOrDefault(setting => setting.Id == known.Id) is not { } setting) continue;
            if (Other(setting) is not { } other) continue;
            tried++;
            var changed = _hands.Set(setting.Id, other);
            Assert.True(changed.Complaint.Length == 0 && changed.Was == setting.Value && changed.Now != setting.Value, $"{setting.Id} from {setting.Value} to {other}: {changed}");
            var back = _hands.Set(setting.Id, setting.Value);
            // Switching off takes the row away with it in some cards: then nothing is there to set back.
            Assert.True(back.Now == setting.Value || back.Complaint.StartsWith("There is no such", StringComparison.Ordinal), $"{setting.Id} back to {setting.Value}: {back}");
        }
        Assert.True(tried > 280, $"{tried}");
    }

    private static string? Other(PageSetting setting)
    {
        if (setting.Allowed == "on, off") return setting.Value == "on" ? "off" : "on";
        if (setting.Allowed.Split(" to ") is [var least, var most] && float.TryParse(least, out var from)) return float.TryParse(setting.Value.Split(' ')[0], out var now) && now == from ? most : least;
        return setting.Allowed.Split(" | ").FirstOrDefault(title => title != setting.Value);
    }

    /// <summary>What he has opened or typed on his own page stays there, and a page with a fault does not take the others with it.</summary>
    [Fact]
    public void A_page_with_a_fault_is_left_out()
    {
        var hands = new Hands([new Broken(), new LookPage()], _app);
        Assert.Equal("Celsius", hands.All().Single(setting => setting.Id == "Look / Units / Temperature").Value);
        Assert.Equal("Fahrenheit", hands.Set("Look / Units / Temperature", "Fahrenheit").Now);
    }

    private sealed class Broken : Page
    {
        public override string Title => "Broken";
        public override int Icon => 1;
        public override void Draw(Ui.Ui ui, IAppModel app) => throw new InvalidOperationException("a fault");
    }
}
