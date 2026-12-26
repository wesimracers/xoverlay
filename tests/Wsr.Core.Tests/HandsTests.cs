using System.Text.Json;
using Wsr.Core.Model;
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
        // With a key and a second Windows user the pages show everything they have.
        _app.Write("anthropic", "sk-ant-api03-this-is-no-real-key-0123456789");
        _app.OtherUsers = [new("S-1-5-21-7", "Annabel")];
        _app.Save();
        _hands = new Hands(Hands.Pages(), _app);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Settings => JsonSerializer.Serialize(_app.Settings, SettingsJson.Default.AppSettings);

    private PageSetting One(string id) => _hands.All().Single(setting => setting.Id == id);

    /// <summary>In words that an AI has for it: his own come in five languages, these are always English. It gets to read the first fourteen, and then it is too late to look again.</summary>
    [Fact]
    public void His_wish_finds_the_setting()
    {
        (string Words, string Id)[] wishes =
        [
            ("relative cars ahead", "Overlays / Relative / Cars ahead"),
            ("wind overlay", "Overlays / Wind / Wind"),
            ("standings rows for other classes", "Overlays / Standings / Rows for each other class"),
            ("how much the engineer talks", "Engineer / How he talks / How much"),
            ("engineer language portuguese", "Engineer / How he talks / Language"),
            ("engineer volume louder", "Engineer / How he talks / Volume"),
            ("text size of all overlays", "Look / Size / Size of all overlays"),
            ("temperature fahrenheit", "Look / Units / Temperature"),
            ("standings gaps update at the line", "Race / Standings / Places and gaps change"),
            ("fuel reserve left over at the finish", "Race / Fuel / Left over at the finish"),
            ("map size", "Overlays / Map / Size"),
            ("relative rows", "Overlays / Relative / Cars ahead"),
            ("relative rows", "Overlays / Relative / Cars behind"),
            ("standings number of rows", "Overlays / Standings / Places ahead of you"),
            ("hide map", "Overlays / Map / Map"),
            ("enable tire overlay", "Overlays / Tyres / Tyres"),
            ("engineer card overlay", "Overlays / Engineer / Engineer"),
            ("proximity radar", "Overlays / Side bars / Side bars"),
            ("make everything bigger", "Look / Size / Size of all overlays"),
            ("relative bigger", "Overlays / Relative / Size"),
            ("make standings smaller", "Overlays / Standings / Size"),
            ("transparent background relative", "Overlays / Relative / See-through"),
            ("less talking", "Engineer / How he talks / How much"),
            ("engineer verbosity", "Engineer / How he talks / How much"),
            ("speak portuguese", "Engineer / How he talks / Language"),
            ("louder", "Engineer / How he talks / Volume"),
            ("engineer personality", "Engineer / How he talks / Character"),
            ("imperial units", "Look / Units / Speed and fuel"),
            ("stop flashing", "Look / Calm / Alerts may blink"),
            // ("brake point audio cue", "Target lap / While you drive / Ticks before the braking point"),  // 261226-174142 CLA
            ("brake point audio cue", "Overlays / While you drive / Ticks before the braking point"),  // 261226-174142 CLA
            ("autostart", "General / Start with Windows"),
            // Where only he may do it, an AI still has to find the place, or it would say that there is no such thing.
            ("spending limit", "Engineer / Cost"),
            ("microphone", "Engineer / Talk with him"),
            ("share settings with another user", "General / Other Windows users of this PC"),
        ];
        Assert.All(wishes, wish => Assert.Contains(wish.Id, _hands.Find(wish.Words, 6).Select(setting => setting.Id)));
    }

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
        var before = Settings;
        Assert.All(Hands.HisAlone, rule =>
        {
            Assert.StartsWith("only what he sets himself", One(rule).Allowed, StringComparison.Ordinal);
            foreach (var value in (string[])["on", "off", "0", "No limit", "ChatGPT (needs a key)"]) Assert.NotEmpty(_hands.Set(rule, value).Complaint);
        });
        Assert.Equal(before, Settings);
    }

    /// <summary>Names of people, a lap that belongs to somebody else, his pulse: an AI only learns that there is something, and where he sets it himself.</summary>
    [Fact]
    public void What_is_his_alone_is_named_and_nothing_of_it_is_told()
    {
        WholeApp.SwitchChatOn(_app.Settings);
        _app.Extras.Insert(0, new StandInChat(WholeApp.ChatInUse()) { Beats = 173 });
        _app.Microphones = [("m1", "Headset of Annabel")];
        _app.Speakers = [("s1", "Headset of Annabel")];
        _app.Save();
        var told = string.Join('\n', _hands.All());
        Assert.All(["Annabel", "Coach Example", "1:37.752", "173 beats", "Spa 24 hours", "Helio"], secret => Assert.DoesNotContain(secret, told, StringComparison.Ordinal));
        // Assert.All(["General / Other Windows users of this PC", "Target lap / The lap", "Engineer / Cost"], place => Assert.Equal(("", ""), (One(place).Value, One(place).Help)));  // 261226-174142 CLA
        Assert.All(["General / Other Windows users of this PC", "Overlays / The lap", "Engineer / Cost"], place => Assert.Equal(("", ""), (One(place).Value, One(place).Help)));  // 261226-174142 CLA
        // Whoever guesses the whole name gets no further.
        Assert.Contains("on the page General", _hands.Set("General / Other Windows users of this PC / Share with Annabel", "on").Complaint, StringComparison.Ordinal);
        Assert.Empty(_app.Now.With);
    }

    /// <summary>He could not even say "put it back": nobody would hear him, or he would hear nobody.</summary>
    [Theory]
    [InlineData("Engineer / Engineer", "off")]
    [InlineData("Engineer / Talk with him / Microphone", "Line in")]
    [InlineData("Engineer / Headphones or speakers", "Television")]
    [InlineData("Buttons / Buttons on", "off")]
    [InlineData("Buttons / Works everywhere / Button 7 on", "off")]
    [InlineData("General / Limits / Memory", "512 MB")]
    [InlineData("Engineer / How he talks / Voice", "None, only text")]
    public void Nobody_talks_himself_out_of_his_engineer(string id, string value)
    {
        (_app.Microphones, _app.Speakers) = ([("m1", "Line in")], [("s1", "Television")]);
        var before = Settings;
        Assert.StartsWith("Only he sets this himself, on the page ", _hands.Set(id, value).Complaint, StringComparison.Ordinal);
        Assert.Equal(before, Settings);
        // The overlay with the same name is an overlay like all others.
        Assert.Equal("on", _hands.Set("Overlays / Engineer / Engineer", "on").Now);
    }

    /// <summary>A layout that is on the screen may have its own Relative. Then this one is what he sees and means.</summary>
    [Fact]
    public void In_a_layout_he_changes_what_he_sees()
    {
        const string cars = "Overlays / Relative / Cars ahead";
        var night = new LayoutSettings { Name = "Night" };
        _app.Settings.Layouts.Add(night);
        var relative = _app.Overlays.First(overlay => overlay.Spec.Id == "relative").Spec;
        _app.Settings.Change(relative, Sim.IRacing, own => own.Options["ahead"] = "4", night);
        _app.Save();
        Assert.Equal("2", One(cars).Value);
        _app.Status = _app.Status with { Layout = "Night" };
        Assert.Equal(new PageChange("4", "6"), _hands.Set(cars, "6"));
        Assert.Equal(("6", false), (_app.Settings.Overlay(relative, night).Options["ahead"], _app.Settings.Overlay(relative).Options.ContainsKey("ahead")));
        // Wind has no version of its own there: what is changed is the one for all.
        Assert.Equal("on", _hands.Set("Overlays / Wind / Wind", "on").Now);
        Assert.Single(night.Overlays);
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
