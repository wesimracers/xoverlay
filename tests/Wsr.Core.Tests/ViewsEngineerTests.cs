using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ViewsEngineerTests
{
    private readonly EngineerOverlay _overlay = new();
    private readonly ViewsStage _stage = new(60);
    private readonly EngineerCard _said;

    public ViewsEngineerTests() => _said = new EngineerCard("Stop any time from lap 24 to 29.", "", false, false, "", [], [], _stage.Race.Now);

    private DisplayList Draw(EngineerCard card, bool garage = false, string tap = "")
    {
        (_stage.Context.Card, _stage.Context.Garage, _stage.Context.Tap) = (card, garage, tap);
        return _stage.Draw(_overlay);
    }

    private string[] Rows(EngineerCard card, bool garage = false, string tap = "") => ViewsStage.Rows(Draw(card, garage, tap));

    private Rgba ColorOf(string text, DisplayList list) => list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text && list.TextOf(command).SequenceEqual(text)).Color;

    [Fact]
    public void It_is_larger_in_the_garage_and_keeps_its_size_while_driving()
    {
        Assert.Equal((360, 86), Size(Draw(EngineerCard.Empty)));
        Assert.Equal((360, 86), Size(Draw(_said with { Proposal = "62 L", Proof = ["a", "b", "c"], Steps = [new("Rear wing", "6", "8", null)] })));
        Assert.Equal((360, 284), Size(Draw(EngineerCard.Empty, garage: true)));

        static (int, int) Size(DisplayList list) => (list.Width, list.Height);
    }

    [Fact]
    public void A_sentence_says_how_old_it_is_and_turns_grey()
    {
        (string, Rgba) After(double seconds)
        {
            var list = Draw(_said with { Clock = _stage.Race.Now - seconds });
            return (ViewsStage.Texts(list) is [_, var age, _] ? age : "", ColorOf(_said.Text, list));
        }
        var theme = Theme.Standard;
        Assert.Equal(("now", theme.Key), After(2));
        Assert.Equal(("now", theme.Key), After(14.9));
        Assert.Equal(("15 s ago", theme.Text), After(29));
        Assert.Equal(("30 s ago", theme.Text), After(59));
        Assert.Equal(("1 min ago", theme.Off), After(61));
        Assert.Equal(("4 min ago", theme.Off), After(250));
        // The clock of the race stands still while the game is closed: then nobody knows how old it is.
        Assert.Equal("", After(-30).Item1);
        Assert.Equal("", After(double.NaN).Item1);
        // In the garage an answer stays readable.
        Assert.Equal(theme.Text, ColorOf(_said.Text, Draw(_said with { Clock = _stage.Race.Now - 250 }, garage: true)));
    }

    [Fact]
    public void It_does_not_count_seconds_beside_the_road()
    {
        var pictures = new HashSet<string>();
        for (var second = 0; second < 60; second++) pictures.Add(string.Join("|", Rows(_said with { Clock = _stage.Race.Now - second })));
        Assert.Equal(3, pictures.Count);
    }

    [Fact]
    public void Listening_and_thinking_can_be_told_apart_without_colour()
    {
        Assert.Equal(["LISTENING", _said.Text], Rows(_said with { Listening = true }));
        Assert.Equal(["THINKING", _said.Text], Rows(_said with { Thinking = true }));
        Assert.Equal(["ENGINEER", "Nothing said yet"], Rows(EngineerCard.Empty));
        Assert.Equal("Klaus|now", Rows(_said with { Speaker = "Klaus" })[0]);
        // A long name does not run into the age.
        var list = Draw(_said with { Speaker = string.Join(' ', Enumerable.Repeat("Klaus-Dieter", 9)), Clock = _stage.Race.Now - 40 });
        var (age, name) = (list.Commands.ToArray().Single(command => list.TextOf(command).SequenceEqual("30 s ago")), list.Commands.ToArray().Single(command => list.TextOf(command).StartsWith("Klaus-Dieter")));
        Assert.True(name.Box.Right < age.Box.Right - _stage.Fonts.ById(age.Resource).Measure("30 s ago"));
    }

    [Fact]
    public void A_proposal_waits_with_the_name_of_its_button()
    {
        var asked = _said with { Proposal = "62 L and four new tyres" };
        Assert.Equal(["ENGINEER|now", asked.Proposal, "Press your confirm button"], Rows(asked));
        Assert.Equal("TAP|set it", Rows(asked, tap: "set it")[^1]);
        // What he asked for with his own button comes first.
        Assert.Equal(["BASED ON|now", "Gap 6.4 s", "~Stop on lap 31"], Rows(asked with { Proof = ["Gap 6.4 s", "~Stop on lap 31"] }));
        // In the garage there is room for everything, and every part has its own name.
        Assert.Equal(["ENGINEER|now", _said.Text, "BASED ON", "Gap 6.4 s", asked.Proposal, "Press your confirm button"], Rows(asked with { Proof = ["Gap 6.4 s"] }, garage: true));
    }

    /// <summary>A short press brings the question again, and whoever has no button to confirm looks for one that he does not have.</summary>
    [Fact]
    public void An_order_that_he_has_spoken_waits_for_his_word()
    {
        var ordered = _said with { Proposal = "30 L, no tyres", ByVoice = true };
        Assert.Equal(["ENGINEER|now", ordered.Proposal, "SAY|yes"], Rows(ordered));
        Assert.Equal("SAY|yes", Rows(ordered, tap: "say again")[^1]);
        Assert.Contains("SAY|yes", Rows(ordered, garage: true, tap: "say again"));
        Assert.Equal(("TAP", "stop"), (ordered with { Proposal = "" }).Hint("stop"));
    }

    /// <summary>In the cockpit he turns it, often long after the sentence with the numbers. In the garage the list is there, and what is turned needs no row any more.</summary>
    [Fact]
    public void What_he_has_to_turn_in_the_cockpit_stands_on_the_small_card()
    {
        CardStep bias = new("Brake bias", "52.5", "53.5", null), back = new("Traction control", "5", "4", null);
        var card = _said with { Steps = [bias, back], InCar = true };
        Assert.Equal(["ENGINEER|now", _said.Text, "Brake bias|52.5|53.5", "Traction control|5|4"], Rows(card));
        Assert.Equal((360, 86), Draw(card) is var small ? (small.Width, small.Height) : default);
        Assert.Equal(["ENGINEER|now", _said.Text, "Traction control|5|4"], Rows(card with { Steps = [bias with { Done = true }, back] }));
        Assert.Equal(["ENGINEER|now", _said.Text], Rows(card with { Steps = [bias with { Done = true }] }));
        // A list for the garage has no place on the track.
        Assert.Equal(["ENGINEER|now", _said.Text], Rows(card with { InCar = false }));
    }

    [Fact]
    public void An_old_number_in_the_proof_is_grey_and_says_its_age()
    {
        var list = Draw(_said with { Proof = ["gap ahead 6.4 s", "tyres tread 82% (3 min old)"] });
        Assert.Equal([Theme.Standard.Text, Theme.Standard.Off], list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).TakeLast(2).Select(command => command.Color));
    }

    [Fact]
    public void A_list_shows_what_is_done_and_what_the_game_shows_differently()
    {
        var list = Draw(_said with { Steps = [new("Rear wing", "6", "8", true), new("Front roll bar", "3", "2", false), new("Brake bias", "", "54.0%", null)] }, garage: true);
        Assert.Equal(["TO DO|1 of 3 done", "Rear wing|6|8", "Front roll bar|3|2", "Brake bias|54.0%"], ViewsStage.Rows(list)[^4..]);
        var signs = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Shape).Select(command => command.Resource).ToArray();
        Assert.Contains(Shapes.Check, signs);
        Assert.Contains(Shapes.Warning, signs);
        Assert.Single(list.Commands.ToArray(), command => command.Kind == DrawKind.Stroke);
    }

    [Fact]
    public void In_the_garage_the_buttons_say_what_they_mean_now()
    {
        var asked = _said with { Keys = [("Feels better", "Before"), ("Feels worse", "After"), ("Next test step", "I cannot tell")] };
        Assert.Equal(["ENGINEER|now", _said.Text, "Feels better|Before|Feels worse|After", "Next test step|I cannot tell"], Rows(asked, garage: true));
        // On the track there is no room for them, and he has other things to do.
        Assert.Equal(["ENGINEER|now", _said.Text], Rows(asked));
    }

    [Fact]
    public void What_is_only_an_idea_has_no_box_to_tick()
    {
        var ideas = _said with { Title = "WORTH TRYING", Proposal = "Quick tests, 45 minutes", Keys = [("Feels worse", "One of them, properly")], Steps = [.. Enumerable.Range(1, 5).Select(i => new CardStep($"Setting {i}", "3", "2", null))] };
        var list = Draw(ideas with { Text = "In forty-five minutes we can try three changes quickly, or prove one of them. Quick tests?" }, garage: true);
        Assert.Equal(["WORTH TRYING", "Setting 1|3|2", "Setting 2|3|2", "Setting 3|3|2", "Setting 4|3|2", "Setting 5|3|2"], ViewsStage.Rows(list)[^6..]);
        // One stroke: the plate of the button.
        Assert.Single(list.Commands.ToArray(), command => command.Kind == DrawKind.Stroke);
    }

    /// <summary>What he has to turn, as the setup lab writes it for real cars, in both kinds of units.</summary>
    [Theory]
    [InlineData("Rear ride height", "66.0 mm", "about 69.0 mm")]
    [InlineData("Front spring", "230 N/mm", "about 207 N/mm")]
    [InlineData("Front heave spring", "1050 lbs/in", "about 1155 lbs/in")]
    [InlineData("Front heave perch offset", "-1.250 in", "about -1.065 in")]
    [InlineData("Rear pushrod, until the ride height shows", "", "1.985 in")]
    [InlineData("Differential preload", "100 Nm", "120 Nm")]
    public void The_value_to_set_is_never_cut(string setting, string from, string to)
    {
        var cut = _stage.Faults(Draw(_said with { Steps = [new(setting, from, to, null)] }, garage: true)).ToList();
        Assert.DoesNotContain(cut, fault => fault.StartsWith(to, StringComparison.Ordinal) || (from.Length > 0 && fault.StartsWith(from, StringComparison.Ordinal)));
        // The name may lose its end, but not so much that nobody knows what is meant.
        Assert.DoesNotContain(cut, fault => fault.StartsWith(setting, StringComparison.Ordinal) && setting.Length < 22);
    }

    /// <summary>"Fron... 230 N/... > about 207 N...": what to turn and how far has to be read also when he has pulled the card as narrow as it gets. What is set now he sees in the garage of the game.</summary>
    [Fact]
    public void In_a_narrow_card_the_name_and_the_value_to_set_stay_whole_and_the_value_of_now_goes_in_every_row()
    {
        (string Name, string From, string To)[] steps = [("Rear wing", "7 degrees", "6 degrees"), ("Rear ride height", "66.0 mm", "about 69.0 mm"), ("Differential preload", "100 Nm", "120 Nm"), ("Front spring", "230 N/mm", "about 207 N/mm")];
        (_stage.Context.Card, _stage.Context.Garage) = (_said with { Steps = [.. steps.Select(step => new CardStep(step.Name, step.From, step.To, null))] }, true);
        foreach (var pixels in (float[])[14.11f, 23.42f])
        {
            var sizing = new Sizing(_overlay, _stage.Context, new() { TextSize = _overlay.Spec.HundredPercent }, new(), _stage.Fonts, pixels);
            foreach (var wide in (float[])[0, 0.5f, 0.65f, 1])
            {
                var list = _stage.Draw(_overlay, _stage.Style(_overlay, pixels, settings: sizing.To((int)(sizing.Now.Width * wide), sizing.Now.Height, Edges.Right, out _)));
                var rows = ViewsStage.Rows(list)[^4..];
                Assert.Equal(steps.Select(step => wide == 1 ? $"{step.Name}|{step.From}|{step.To}" : $"{step.Name}|{step.To}"), rows);
                Assert.DoesNotContain(_stage.Faults(list), fault => steps.Any(step => fault.StartsWith(step.Name, StringComparison.Ordinal) || fault.StartsWith(step.To, StringComparison.Ordinal)));
            }
        }
    }

    [Fact]
    public void A_passage_of_the_manual_stands_below_its_page()
    {
        var rows = Rows(_said with { Title = "MANUAL, PAGE 12: HEAVE SPRING", Passage = string.Join(' ', Enumerable.Repeat("A stiffer spring keeps the platform steady.", 20)) }, garage: true);
        Assert.Equal((_said.Text, "MANUAL, PAGE 12: HEAVE SPRING"), (rows[1], rows[2]));
        Assert.StartsWith("A stiffer spring", rows[3]);
        Assert.InRange(rows.Length, 9, 14);
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(20, 3)]
    [InlineData(2, 3)]
    [InlineData(1, 1)]
    [InlineData(0, 3)]
    public void A_list_a_proof_and_a_long_answer_share_the_room(int count, int facts)
    {
        var steps = Enumerable.Range(1, count).Select(i => new CardStep($"Setting {i}", $"{i}", $"{i + 1}", null)).ToArray();
        var proof = Enumerable.Range(1, facts).Select(i => $"fact {i}").ToArray();
        var answer = string.Join(' ', Enumerable.Repeat("The rear is loose because the wing is low.", 12));
        var list = Draw(_said with { Text = answer, Steps = steps, Proof = proof, Proposal = "62 L" }, garage: true);
        var rows = ViewsStage.Rows(list);
        Assert.StartsWith("The rear is loose", rows[1]);
        foreach (var row in (string[])[.. proof, "62 L"]) Assert.Contains(row, rows);
        if (count > 0) Assert.StartsWith("Setting 1|", rows[Array.IndexOf(rows, $"TO DO|0 of {count} done") + 1]);
        if (count > 10) Assert.Matches("^and 1[0-9] more$", rows[^1]);
        Assert.DoesNotContain(_stage.Faults(list), fault => fault.Contains("sticks out"));
    }

    /// <summary>Since he thinks for himself he says two sentences where he used to say one: at the start size the second one ended in dots. In a higher card the letters are larger again.</summary>
    [Fact]
    public void An_answer_that_is_too_long_for_the_card_is_written_smaller()
    {
        const string answer = "The rear is loose in fast corners because the wing is low for this track. Two clicks more wing cost about 3 km/h on the straight and give you the confidence back in turns three and ten.";
        var (usual, longer, higher) = (Letters(_said.Text, 1), Letters(answer, 1), Letters(answer, 1.6f));
        Assert.Equal(_stage.Style(_overlay).Value.Size, usual);
        Assert.InRange(longer, _stage.Style(_overlay).Label.Size, usual - 1);
        Assert.Equal(usual, higher);
        _stage.AssertNoGarbage(_overlay);
        _stage.AssertNoGarbage(new NowOverlay());

        int Letters(string text, float high)
        {
            _stage.Context.Card = _said with { Text = text };
            var list = _stage.Draw(_overlay, _stage.Style(_overlay, settings: new OverlaySettings { Height = (int)(86 * high) }));
            Assert.Empty(_stage.Faults(list));
            var rows = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && text.Contains(list.TextOf(command).ToString())).ToArray();
            Assert.Equal(text, string.Join(' ', rows.Select(row => list.TextOf(row).ToString())));
            return _stage.Fonts.ById(rows[0].Resource).Size;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n\n")]
    [InlineData("Eins\nZwei\nDrei\nVier\nFünf")]
    [InlineData("Donaudampfschifffahrtsgesellschaftskapitänsmützenabzeichenfabrikationsangestelltenversammlung")]
    [InlineData("مرحبا 你好 🏁🏁🏁 e\u0301 \uD83C")]
    public void Any_text_can_come(string text)
    {
        foreach (var garage in new[] { false, true })
        {
            Assert.DoesNotContain(_stage.Faults(Draw(_said with { Text = text, Proposal = text, Proof = garage ? [text] : [], Steps = [new(text, text, text, null)] }, garage, text)), fault => fault.Contains("sticks out"));
            Assert.DoesNotContain(_stage.Faults(Draw(_said with { Text = text, Title = text, Passage = text + text, Keys = [(text, text), (text, "")] }, garage)), fault => fault.Contains("sticks out"));
        }
    }

    [Fact]
    public void While_he_arranges_the_overlays_it_shows_an_example_as_large_as_it_can_get()
    {
        _stage.Context.Example = true;
        var list = Draw(EngineerCard.Empty);
        Assert.Equal(284, list.Height);
        Assert.Contains("62 L and four new tyres", ViewsStage.Texts(list));
        Assert.Contains(_said.Text, ViewsStage.Texts(Draw(_said)));
        Assert.DoesNotContain("62 L and four new tyres", ViewsStage.Texts(Draw(_said)));
    }

    [Fact]
    public void It_leaves_no_garbage()
    {
        (_stage.Context.Card, _stage.Context.Garage) = (_said with { Steps = [new("Rear wing", "6", "8", true), new("Front roll bar", "3", "2", false)], Proposal = "62 L", Proof = ["Gap 6.4 s"], Keys = [("Feels better", "Before")] }, true);
        _stage.AssertNoGarbage(_overlay);
        _stage.Context.Garage = false;
        _stage.AssertNoGarbage(_overlay);
    }
}
