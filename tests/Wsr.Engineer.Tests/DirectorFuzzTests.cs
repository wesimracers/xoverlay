using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A driver who presses everything at the worst moment, a voice that comes and goes, and a game that plays a replay in between, as LMU and rFactor 2
/// show it, with nobody in it: nothing breaks, and he still answers afterwards.
/// </summary>
public sealed class DirectorFuzzTests
{
    private static readonly string[] Topics = [.. Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..])];
    private static readonly HeardKind[] Kinds = [HeardKind.Question, HeardKind.SayAgain, HeardKind.Quiet, HeardKind.Talk, HeardKind.RadioCheck, HeardKind.Noted, HeardKind.Order, HeardKind.StopOrder, HeardKind.Coming];
    private static readonly string[] Languages = ["en", "pt-BR", "pt-PT", "es-ES", "es-419"];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Whatever_the_driver_and_the_voice_do_he_stays_sane(int seed)
    {
        var random = new Random(seed);
        var race = new DirectorRace(Planted.Trouble with { Sim = (Sim)(1 + (seed % 3)), Seed = 40 + seed, FuelAtStart = 0.2f, RaceSeconds = 900 }, settings =>
        {
            (settings.Engineer.TalkLevel, settings.Engineer.Character) = ((TalkLevel)random.Next(3), (Character)random.Next(3));
            (settings.Engineer.Language, settings.Engineer.LeaveFlagsToGame) = (Languages[random.Next(5)], random.Next(2) == 0);
        }) { Alone = false, Modules = Planted.Strategy };
        var (listens, broken, replay) = (0.0, 0.0, 0.0);
        race.Game = frame =>
        {
            if (frame.SessionTime < replay) ShowNobody(frame);
        };
        race.Then = state =>
        {
            if (random.Next(2000) == 0) replay = state.Now + random.Next(60);
            if (race.Line.Listening && state.Now > listens)
            {
                race.Line.Listening = false;
                race.Director.Handle(Words(random), state);
            }
            if (random.Next(400) == 0) broken = state.Now + random.Next(20);
            race.Line.Broken = state.Now < broken;
            if (random.Next(40) != 0) return;
            if (random.Next(5) == 0)
            {
                race.Line.Stop();
                (race.Line.Listening, listens) = (true, state.Now + (random.NextDouble() * 6));
            }
            else Press(random, race, state);
        };
        race.Run(1100, 0.1);
        Assert.All((Notice[])Planted.Inside(race.Director, "_notices"), notice => Assert.True(notice.Faults == 0, notice.Kind));

        (race.Game, race.Then, race.Line.Listening, race.Line.Broken) = (null, null, false, false);
        race.Run(12);
        var before = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race));
        race.Run(12);
        Assert.True(race.Line.Heard.Count > before, "he does not answer any more");
    }

    private static void ShowNobody(Frame frame)
    {
        var (sim, tick, clock, time, session) = (frame.Sim, frame.Tick, frame.Clock, frame.SessionTime, frame.SessionId);
        frame.Clear();
        (frame.Sim, frame.Tick, frame.Clock, frame.SessionTime, frame.SessionId, frame.Player.InReplay) = (sim, tick, clock, time, session, true);
    }

    private static void Press(Random random, DirectorRace race, RaceState state)
    {
        CommandKind[] buttons = [CommandKind.Talk, CommandKind.Talk, CommandKind.QuickAsk, CommandKind.RepeatLast, CommandKind.ProveIt, CommandKind.Confirm, CommandKind.Dismiss, CommandKind.Mark, CommandKind.QuietEngineer];
        var button = buttons[random.Next(buttons.Length)];
        // The press itself silences him.
        if (button == CommandKind.Talk) race.Line.Stop();
        race.Director.Handle(new AppCommand(button, Argument: Topics[random.Next(Topics.Length)]), state, tapped: button == CommandKind.Talk);
    }

    private static Heard Words(Random random)
    {
        var (kind, topic) = (Kinds[random.Next(Kinds.Length)], Topics[random.Next(Topics.Length)]);
        var order = new Order((OrderWhen)random.Next(12), random.Next(1, 30), random.Next(3) == 0 ? "" : topic, (Side)random.Next(4), random.Next(5), random.Next(5) == 0 ? "Check the mirrors" : "");
        return new Heard(kind, kind is HeardKind.Question or HeardKind.StopOrder ? topic : "", kind == HeardKind.Order ? order : null);
    }
}
