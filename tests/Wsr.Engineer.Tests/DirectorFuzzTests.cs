using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

public sealed class DirectorFuzzTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Whatever_the_driver_and_the_voice_do_he_stays_sane(int seed)
    {
        var random = new Random(seed);
        var errors = new List<string>();
        void Note(Exception error) { lock (errors) if (error.StackTrace?.Contains("Wsr.Engineer.Talk", StringComparison.Ordinal) == true && !error.Message.Contains("planted", StringComparison.Ordinal)) errors.Add(error.ToString()); }
        Log.Failed += Note;
        var sim = (Sim)(1 + (seed % 3));
        var race = new DirectorRace(Planted.Trouble with { Sim = sim, Seed = 40 + seed, Player = 6 + (seed * 5 % 20) }, settings =>
        {
            settings.Engineer.TalkLevel = (TalkLevel)random.Next(3);
            settings.Engineer.Language = new[] { "en", "pt-BR", "pt-PT", "es-ES", "es-419" }[random.Next(5)];
            settings.Engineer.Character = (Character)random.Next(3);
            settings.Engineer.LeaveFlagsToGame = random.Next(2) == 0;
        }) { Alone = false };
        race.Modules = Planted.Strategy;
        var topics = Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..]).ToArray();
        var (listenUntil, brokenUntil, silentTooLong, lastHeard) = (0.0, 0.0, 0.0, 0.0);
        race.Then = state =>
        {
            var now = state.Now;
            if (race.Line.Listening && now > listenUntil)
            {
                race.Line.Listening = false;
                if (listenUntil - now > -0.2 && random.Next(3) > 0)
                {
                    HeardKind[] kinds = [HeardKind.Question, HeardKind.SayAgain, HeardKind.Quiet, HeardKind.Talk, HeardKind.RadioCheck, HeardKind.Noted, HeardKind.Order, HeardKind.StopOrder];
                    var kind = kinds[random.Next(kinds.Length)];
                    var order = new Order((OrderWhen)random.Next(12), random.Next(1, 30), random.Next(3) == 0 ? "" : topics[random.Next(topics.Length)], (Side)random.Next(4), random.Next(5), random.Next(5) == 0 ? "Check the mirrors" : "");
                    race.Director.Handle(new Heard(kind, kind is HeardKind.Question or HeardKind.StopOrder ? topics[random.Next(topics.Length)] : "", kind == HeardKind.Order ? order : null), state);
                }
            }
            race.Line.Broken = now < brokenUntil;
            if (random.Next(400) == 0) brokenUntil = now + random.Next(20);
            if (random.Next(120) != 0) return;
            switch (random.Next(9))
            {
                case 0: race.Line.Stop(); (race.Line.Listening, listenUntil) = (true, now + (random.NextDouble() * 6)); break;
                case 1 or 2:
                    race.Line.Stop();
                    race.Director.Handle(new AppCommand(CommandKind.Talk), state, tapped: true);
                    break;
                case 3: race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topics[random.Next(topics.Length)]), state); break;
                case 4: race.Director.Handle(new AppCommand(CommandKind.RepeatLast), state); break;
                case 5: race.Director.Handle(new AppCommand(CommandKind.ProveIt), state); break;
                case 6: race.Director.Handle(new AppCommand(random.Next(2) == 0 ? CommandKind.Confirm : CommandKind.Dismiss), state); break;
                case 7: race.Director.Handle(new AppCommand(CommandKind.Mark), state); break;
                case 8 when random.Next(4) == 0: race.Director.Handle(new AppCommand(CommandKind.QuietEngineer), state); break;
            }
        };
        race.Run(2350, 0.1);
        Log.Failed -= Note;
        output.WriteLine($"{race.Line.Heard.Count} sentences, last at {race.Line.Heard[^1].Until:0}");
        foreach (var heard in race.Line.Heard.Skip(race.Line.Heard.Count - 30)) output.WriteLine($"{heard.From:0.0} {heard.Call.Name} {heard.Text}");
        Assert.Empty(errors);
        // He is not stuck: he still answers.
        race.Line.Listening = false;
        race.Line.Broken = false;
        race.Then = null;
        race.Run(12);
        var before = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race));
        race.Run(12);
        Assert.True(race.Line.Heard.Count > before, "he is stuck");
    }
}
