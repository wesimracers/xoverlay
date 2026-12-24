using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What the engineer says, on the Now panel of the driver.</summary>
public sealed class PanelTests
{
    /// <summary>"Box this lap" and "Box this lap only if it rains" begin with the same words.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Every_fixed_sentence_can_be_read_to_its_end(Language language)
    {
        var (sentences, metric) = (new HashSet<string>(), new Units(true, true));
        foreach (var call in Phrases.Calls.Where(call => !call.StartsWith("sum.", StringComparison.Ordinal))) // these stand on a page
            for (var set = 0; set < SampleFacts.Sets; set++)
                foreach (var sheet in SampleFacts.For(call, set, metric))
                    foreach (var character in Enum.GetValues<Character>())
                        if (new Phrases(language, character, new SpeakingTime(language)).Say(call, sheet) is { } line) sentences.Add(line.Text);
        Assert.True(sentences.Count > 1000);
        var (stage, panel, cut) = (new CockpitStage().Calm().Topic(NowTopic.None), new NowOverlay(), new List<string>());
        foreach (var size in (float[])[11, 15, 22.5f])
            foreach (var tap in (string[])["", "not this again", "what did I miss"])
            {
                var style = CockpitStage.Dress(panel, stage.Info, size);
                var list = new Core.Drawing.DisplayList();
                foreach (var sentence in sentences)
                    if (CockpitStage.CutOff(stage.Says(sentence, tap: tap).Draw(panel, style, list)).Count > 0) cut.Add($"{size} {tap}: {sentence}");
            }
        Assert.True(cut.Count == 0, string.Join('\n', cut.Take(40)));
    }
}
