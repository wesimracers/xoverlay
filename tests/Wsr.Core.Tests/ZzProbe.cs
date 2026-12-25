using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class ZzProbe(ITestOutputHelper say) : WithFolder
{
    private string Root => Path.Combine(_folder, "debug");

    [Theory]
    [InlineData(Sim.IRacing, 24, 1000)]
    [InlineData(Sim.LeMansUltimate, 24, 1000)]
    public void A_whole_day(Sim sim, int hours, int limit)
    {
        var clock = new FakeTime();
        var book = new DebugBook(Root, RunAtOnce.Instance, clock) { Free = _ => 100L << 30 };
        var evening = new IRacingEvening(DemoScript.Busy with { RaceSeconds = hours * 3600 });
        var (game, race, truth, state) = (new FakeGame(Sim.LeMansUltimate) { Track = "Mills Metropark" }, new RaceSimulator(DemoScript.Busy with { Sim = Sim.LeMansUltimate, RaceSeconds = hours * 3600 }), new Frame(), new RaceState(NoKnowledge.Instance));
        book.Set(true, limit);
        var (most, began, step) = (0L, Stopwatch.StartNew(), sim == Sim.IRacing ? 0.05 : 0.1);
        for (var row = 0; row < hours * 3600 / step; row++)
        {
            IGameReader reader;
            bool news;
            RaceState now;
            if (sim == Sim.IRacing) (news, reader, now) = (evening.Step(step) == ReadResult.Fresh, evening.Reader, evening.Race);
            else
            {
                game.Follow(race, step, truth, timing: row % 2 == 0);
                news = game.Reader.Read(game.Frame) == ReadResult.Fresh;
                if (news) { game.Frame.Clock = game.Now; state.Update(game.Frame, game.Reader.Info); }
                (reader, now) = (game.Reader, state);
            }
            clock.Advance(step);
            book.Look(reader, news);
            if (news) book.Follow(now, () => [new ShownText("info", new Box(0, 0, 10, 10), $"{row}")]);
            if (row % (int)(600 / step) == 0) book.Say("HE", $"Ten minutes more, {row * step / 60:0}.");
            if (row % (int)(60 / step) == 0) most = Math.Max(most, Size());
        }
        book.Look(null, false);
        book.Set(false, limit);
        most = Math.Max(most, Size());
        say.WriteLine($"{sim}: {hours} hours in {began.Elapsed.TotalSeconds:0} s, never more than {most / 1048576.0:F0} MB of {limit} MB, at the end {Size() / 1048576.0:F0} MB, per hour {book.State.PerHour / 1048576:F0} MB");
        foreach (var folder in Directory.GetDirectories(Root))
        {
            var looks = Directory.GetFiles(folder, "*.look").Order(StringComparer.Ordinal).ToArray();
            say.WriteLine($"  {Path.GetFileName(folder)}: {looks.Length} looks, from {Path.GetFileName(looks[0])} to {Path.GetFileName(looks[^1])}, talk of {File.ReadAllLines(Path.Combine(folder, "talk.txt")).Length} lines");
            foreach (var file in (string[])[looks[0], looks[^1]])
            {
                using var played = new LookStage(file, NoCars.Instance);
                var (frame, count, first, last) = (new Frame(), 0, 0.0, 0.0);
                while (played.Next()) if (played.Reader.Read(frame) == ReadResult.Fresh) { if (count++ == 0) first = frame.SessionTime; last = frame.SessionTime; }
                say.WriteLine($"    {Path.GetFileName(file)}: {count} with news, session time {first / 3600:F2} h to {last / 3600:F2} h");
            }
        }

        long Size() => Directory.Exists(Root) ? new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length) : 0;
    }
}
