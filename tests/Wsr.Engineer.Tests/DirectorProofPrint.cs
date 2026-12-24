using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

public sealed class DirectorProofPrint(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void P_proofs_of_everything_he_says()
    {
        var race = new DirectorRace(Planted.Trouble, settings => settings.Engineer.TalkLevel = TalkLevel.Talkative) { Alone = false };
        race.Modules = Planted.Strategy;
        var seen = 0;
        race.Then = state =>
        {
            if (race.Line.Heard.Count == seen) return;
            seen = race.Line.Heard.Count;
            race.Director.Handle(new AppCommand(CommandKind.ProveIt), state);
            output.WriteLine($"{race.Line.Heard[^1].Call.Name,-18} \"{race.Line.Heard[^1].Text}\"  ->  {string.Join(" | ", race.Director.Proof)}");
        };
        race.Run(2350, 0.1);
        foreach (var topic in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..]))
        {
            race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topic), race.Race);
            race.Run(9);
        }
    }

    [Fact]
    public void P_answers_in_the_middle_of_a_race()
    {
        var race = new DirectorRace(Planted.Trouble) { Alone = false };
        race.Modules = Planted.Strategy;
        race.To(16, 0.3f);
        foreach (var topic in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..]))
        {
            var before = race.Line.Heard.Count;
            race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topic), race.Race);
            race.Run(9);
            race.Director.Handle(new AppCommand(CommandKind.ProveIt), race.Race);
            output.WriteLine($"{topic,-18} {string.Join(" // ", race.Line.Heard.Skip(before).Select(heard => heard.Text))}  ->  {string.Join(" | ", race.Director.Proof)}");
        }
    }
}
