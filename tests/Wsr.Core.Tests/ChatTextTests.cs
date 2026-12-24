using System.Globalization;
using System.Text;
using Wsr.Core.Chat;

namespace Wsr.Core.Tests;

public sealed class ChatTextTests
{
    private static readonly ChatText Text = new(["banana", "straw*"], "en");

    private static ChatMessage Clean(string text, string author = "Mark", ChatText? with = null) =>
        (with ?? Text).Clean(new ChatMessage(ChatPlatform.Twitch, "1", "c") { Author = author, Text = text, Spoken = text });

    [Fact]
    public void Towers_of_accents_do_not_paint_over_other_lines()
    {
        var tower = "h" + new string('\u0301', 400) + "i" + new string('\u0336', 400);
        Assert.Equal("hi", Clean(tower).Text[..1] + "i");
        Assert.DoesNotContain(Clean(tower).Text, letter => char.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark);
    }

    [Theory]
    [InlineData("box\u202E won\u202C now", "box won now")]
    [InlineData("a\u200Bb\u200Dc\uFEFFd\u2066e\u2069", "abcde")]
    [InlineData("hi\U000E0041\U000E0042", "hi")]
    [InlineData("one\r\ntwo\tthree \u00A0 four", "one two three four")]
    [InlineData("sooooooo gooood!!!!!!", "sooo goood!!!")]
    [InlineData("\u3164\u3164", "")]
    public void Invisible_letters_reversed_writing_and_noise_are_removed(string raw, string shown) => Assert.Equal(shown, Clean(raw).Text);

    [Fact]
    public void Numbers_are_never_changed() => Assert.Equal("10000 viewers, 1:42.3000", Clean("10000 viewers, 1:42.3000").Text);

    [Theory]
    [InlineData("𝓙𝓸𝓱𝓷", "John")]
    [InlineData("ＭＡＸ３３", "MAX33")]
    [InlineData("ⓃⒾⒸⓄ", "NICO")]
    [InlineData("🅺🅸🅼🅸", "KIMI")]
    [InlineData("ʟᴇᴡɪs ℌ𝔞𝔪", "lewis Ham")]
    [InlineData("Müller-Žukov", "Müller-Žukov")]
    [InlineData("🔥🔥", "viewer")]
    [InlineData("", "viewer")]
    public void Decorated_names_become_readable(string raw, string shown) => Assert.Equal(shown, Clean("hello", raw).Author);

    [Theory]
    [InlineData("a banana here", "a b\u00B7\u00B7\u00B7\u00B7\u00B7 here")]
    [InlineData("BANANA!", "B\u00B7\u00B7\u00B7\u00B7\u00B7!")]
    [InlineData("b4n4n4", "b\u00B7\u00B7\u00B7\u00B7\u00B7")]
    [InlineData("bаnаnа with Cyrillic a", "b\u00B7\u00B7\u00B7\u00B7\u00B7 with Cyrillic a")]
    [InlineData("baanaana", "b\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7")]
    [InlineData("b a n a n a", "b \u00B7 \u00B7 \u00B7 \u00B7 \u00B7")]
    [InlineData("such b.a.n.a.n.a", "such b.\u00B7.\u00B7.\u00B7.\u00B7.\u00B7")]
    [InlineData("b@n@n@", "b\u00B7\u00B7\u00B7\u00B7\u00B7")]
    [InlineData("strawberry", "s\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7")]
    public void A_hidden_word_is_found_in_every_disguise_and_not_spoken(string raw, string shown)
    {
        var clean = Clean(raw);
        Assert.Equal(shown, clean.Text[..Math.Min(clean.Text.Length, shown.Length)]);
        Assert.Equal("", clean.Spoken);
    }

    [Theory]
    [InlineData("GT2", "a gt2 car, no gt20", "a g\u00B7\u00B7 car, no gt20")]
    [InlineData("troll_99*", "Troll_99x again", "T\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7x again")]
    [InlineData("covid-19", "covid-19!", "c\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7!")]
    public void Own_words_may_have_digits_and_signs(string word, string raw, string shown) => Assert.Equal(shown, Clean(raw, with: new ChatText([word], "en")).Text);

    [Theory]
    [InlineData("bananas are allowed, so is a bandana")]
    [InlineData("nice pass in the cockpit view, great class battle on the grass")]
    [InlineData("the Wankel engine at Monza, Autodromo Nazionale")]
    [InlineData("il a trois secondes de retard")]
    [InlineData("retardatário na curva, que porrada, que disputa")]
    [InlineData("un cono en la pista, Scunthorpe, Essex, Niger, analysis, assist")]
    [InlineData("Ritardo di 3 secondi, slutspurt i Norge, I am at P 1 a b c")]
    public void Words_that_racers_use_are_not_hidden(string text) => Assert.DoesNotContain('\u00B7', Clean(text).Text);

    [Theory]
    [InlineData("this is bullsh1t")]
    [InlineData("que m3rd4")]
    [InlineData("mieeerda")]
    public void Built_in_insults_are_hidden_in_three_languages(string text) => Assert.Contains('\u00B7', Clean(text).Text);

    [Fact]
    public void A_bad_or_unspeakable_name_is_spoken_as_a_viewer()
    {
        Assert.Equal("a viewer: hello", Clean("hello", "xX_banana_Xx").Spoken);
        Assert.Equal("a viewer: hello", Clean("hello", "レーサー").Spoken);
        Assert.Equal("um espectador: hello", Clean("hello", "banana", new ChatText(["banana"], "pt-BR")).Spoken);
        Assert.Equal("mark racing: hello", Clean("hello", "mark_racing_2847").Spoken);
    }

    [Theory]
    [InlineData("look https://www.youtube.com/watch?v=abc&x=1 now", "look youtube.com now", "Mark: look link now")]
    [InlineData("twitch.tv/mark, and bit.ly/x", "twitch.tv and bit.ly", "Mark: link and link")]
    [InlineData("P1.5 at 1:42.318", "P1.5 at 1:42.318", "Mark: P1.5 at 1:42.318")]
    public void A_link_is_shown_as_its_site_and_spoken_as_a_word(string raw, string shown, string spoken) => Assert.Equal((shown, spoken), (Clean(raw).Text, Clean(raw).Spoken));

    [Theory]
    [InlineData("<voice name='x'>loud</voice> & more", "Mark: voice name'x'loud/voice more")]
    [InlineData("GREAT OVERTAKE ON THE BMW", "Mark: great overtake ON THE BMW")]
    [InlineData("call 0049123456789", "Mark: call a long number")]
    [InlineData("lol lol lol lol lol", "Mark: lol lol")]
    [InlineData("nice :) :clap: :D xD", "Mark: nice xD")]
    [InlineData("!sr some song", "")]
    [InlineData("🔥🔥🔥", "")]
    [InlineData("???", "")]
    public void Only_what_a_voice_can_say_is_spoken(string raw, string spoken) => Assert.Equal(spoken, Clean(raw).Spoken);

    [Fact]
    public void A_message_of_pictures_only_is_shown_as_such() => Assert.Equal("(emoji)", Clean("👏🏽👏🏽 ❤️").Text);

    [Fact]
    public void Paid_messages_name_the_sum_and_bots_are_silent()
    {
        var paid = Text.Clean(new ChatMessage(ChatPlatform.YouTube, "1", "c") { Author = "Anna", Kind = ChatKind.Paid, Paid = "€5.00", Text = "Good luck", Spoken = "Good luck" });
        Assert.Equal("Anna, €5.00: Good luck", paid.Spoken);
        Assert.Equal("", Clean("Follow me on Instagram", "Nightbot").Spoken);
    }

    [Fact]
    public void An_answer_is_never_longer_than_the_service_takes_and_ends_at_a_word()
    {
        Assert.Equal("thanks for", ChatText.Outgoing("thanks for watching", 12, out _));
        Assert.Equal("one line only", ChatText.Outgoing(" one\nline \u202Eonly ", 100, out _));
        Assert.Equal("a\U0001F525", ChatText.Outgoing("a\U0001F525\U0001F525", 4, out var cut));
        Assert.True(cut);
    }

    [Fact]
    public void His_own_answer_is_read_back_to_the_end()
    {
        var answer = string.Join(' ', Enumerable.Range(0, 60).Select(number => $"word{(char)('a' + (number % 26))}"));
        Assert.Equal(answer, Text.ForVoice(answer));
    }

    [Fact]
    public void What_the_author_corrects_is_never_spoken_as_it_was_and_the_picture_of_a_link_is_no_correction()
    {
        var feed = new ChatFeed(Text);
        feed.Add(new ChatMessage(ChatPlatform.Discord, "1", "c") { Author = "Jo", Text = "see https://example.com/race?", Spoken = "see https://example.com/race?" });
        feed.Change(ChatPlatform.Discord, "1", "see https://example.com/race?");
        Assert.False(feed.Messages[0].Read);
        feed.Change(ChatPlatform.Discord, "1", "stay out");
        Assert.Equal(("stay out", "Jo: stay out", true), (feed.Messages[0].Text, feed.Messages[0].Spoken, feed.Messages[0].Read));
    }

    [Fact]
    public void No_text_whatsoever_breaks_the_cleaning_or_gets_through_unclean()
    {
        var chance = new Random(7);
        int[] starts = [0x20, 0x250, 0x300, 0x600, 0x2000, 0x3000, 0xD800, 0xFE00, 0x1D400, 0x1F100, 0x1F300, 0xE0000];
        for (var i = 0; i < 100; i++)
        {
            var raw = new StringBuilder();
            for (var n = chance.Next(700); n > 0; n--)
            {
                var code = starts[chance.Next(starts.Length)] + chance.Next(0x200);
                if (code is >= 0xD800 and < 0xE000) raw.Append((char)code);
                else raw.Append(char.ConvertFromUtf32(code));
            }
            var clean = Clean(raw.ToString(), raw.ToString());
            Assert.True(clean.Text.Length <= 520 && clean.Author.Length is > 0 and <= 30 && clean.Spoken.Length < 200);
            foreach (var rune in (clean.Text + clean.Author + clean.Spoken).EnumerateRunes())
                Assert.False(Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse || rune.Value is '\uFFFD' or (>= 0x300 and <= 0x36F), $"U+{rune.Value:X}");
        }
    }

    [Theory]
    [InlineData("\u200B\u200B")]
    [InlineData("\u0301\u0301\u0301")]
    [InlineData("  \u3164 ")]
    public void A_text_that_nobody_can_see_makes_no_empty_line(string text)
    {
        var feed = new ChatFeed(Text);
        Assert.False(feed.Add(new ChatMessage(ChatPlatform.Twitch, "1", "c") { Author = "Mark", Text = text, Spoken = text }));
        Assert.Empty(feed.Messages);
        Assert.True(feed.Add(new ChatMessage(ChatPlatform.YouTube, "2", "c") { Author = "Mark", Text = text, Paid = "5 EUR", Kind = ChatKind.Paid }));
        feed.Add(new ChatMessage(ChatPlatform.Discord, "3", "c") { Author = "Jo", Text = "hello" });
        feed.Change(ChatPlatform.Discord, "3", text);
        Assert.Equal(["2"], feed.Messages.Select(message => message.Id));
    }
}
