namespace Wsr.Engineer.Tests.FactTests;
public sealed class FactsSeek
{
    [Fact]
    public void Seek()
    {
        var found = new List<string>();
        for (var me = 8; me < 18; me++)
            for (var seed = 13; seed < 16; seed++)
            {
                var play = new FactsRace(Wsr.Core.Demo.DemoScript.Dry with { Field = [(Wsr.Core.Demo.DemoScript.Gtp, 8), (Wsr.Core.Demo.DemoScript.Gt3, 10)], Player = me, RaceSeconds = 1800, FuelAtStart = 0.59f, Seed = seed });
                play.To(700);
                if (play.Until(() => play.Race.Relative.Behind is [{ Interval: > -2.2f and < -0.7f } near, ..] && !play.Race.SameClass(near.Car, play.Race.Me) && play.Whole().Has("behind.gap_s"), 900, 0.5))
                    found.Add($"player {me} seed {seed} at {play.Truth.Time:0}: {play.Whole().ToJson()[..100]} behind {play.Whole().Value("behind.gap_s")} {play.Whole().Text("behind.faster")} ahead {play.Whole().Find("ahead.gap_s")?.Value}");
            }
        File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("WSR_OUT")!, "seek.txt"), found);
    }
}
