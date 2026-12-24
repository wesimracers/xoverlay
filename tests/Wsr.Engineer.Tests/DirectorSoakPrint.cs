using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

public sealed class DirectorSoakPrint(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DemoWeather[] Showers = [new(0, 1, 0), new(9000, 2, 0.1f), new(9600, 4, 0.4f), new(14000, 3, 0), new(16000, 1, 0), new(30000, 3, 0.3f), new(33000, 1, 0), new(60000, 4, 0.4f), new(66000, 2, 0), new(68000, 1, 0)];

    [Theory]
    [InlineData("day", Sim.IRacing, 86400, 0)]
    [InlineData("day", Sim.LeMansUltimate, 86400, 0)]
    [InlineData("six", Sim.RFactor2, 21600, 0)]
    [InlineData("late", Sim.IRacing, 7200, 3000)]
    [InlineData("late", Sim.LeMansUltimate, 7200, 3000)]
    [InlineData("full", Sim.IRacing, 3600, 0)]
    [InlineData("full", Sim.LeMansUltimate, 3600, 0)]
    public void K_soak(string name, Sim sim, int seconds, int from)
    {
        var script = DemoScript.Busy with { Sim = sim, RaceSeconds = seconds, Seed = 77, Weather = seconds > 20000 ? Showers : [new(0, 1, 0)], Player = 6 };
        script = name switch
        {
            "full" => script with { Field = [(DemoScript.Gtp, 40), (DemoScript.Lmp2, 40), (DemoScript.Gt3, 48)], Player = 90 },
            "day" or "six" => script with { Field = [(DemoScript.Gtp, 6), (DemoScript.Lmp2, 5), (DemoScript.Gt3, 7)] },
            _ => script,
        };
        var race = new DirectorRace(script, settings => settings.Engineer.LeaveFlagsToGame = false, new TestShelf()) { Alone = false };
        race.Modules = Planted.Strategy;
        if (from > 0) race.Truth.RunUntil(from, 0.25, new Frame(), _ => { });
        var (watch, looks, slowest, all) = (new Stopwatch(), 0, 0.0, 0.0);
        var old = race.Modules;
        race.Then = _ => looks++;
        var time = Stopwatch.StartNew();
        race.Run(seconds + 400 - from, name == "full" ? 0.1 : 0.25);
        var laps = race.Race.Frame.PlayerCar.LapsCompleted;
        var said = race.Line.Heard.Where(heard => !heard.Call.Name.StartsWith("stop.count", StringComparison.Ordinal)).ToList();
        output.WriteLine($"== {name} {sim}: {laps} laps, {said.Count} sentences, {(double)said.Count / Math.Max(1, laps):0.00} a lap, log {race.Director.Calls.All.Count}, open {((System.Collections.ICollection)Planted.Inside(race.Director.Calls, "_open")).Count}, {time.Elapsed.TotalSeconds:0} s");
        output.WriteLine("   " + string.Join(", ", said.GroupBy(heard => heard.Call.Name).OrderByDescending(group => group.Count()).Select(group => $"{group.Key} {group.Count()}")));
        // How many calls that can wait fall into one lap?
        var own = said.Where(heard => Wsr.Engineer.Words.Phrases.Find(heard.Call.Name).Urgency > 1 && !heard.Call.Name.StartsWith("flag.", StringComparison.Ordinal)).Select(heard => heard.From).ToList();
        var most = own.Select((at, i) => own.Skip(i).Count(other => other - at < 95)).DefaultIfEmpty(0).Max();
        output.WriteLine($"   most in 95 s: {most}; same sentence twice within 10 min: " + string.Join(" / ", said.Where((heard, i) => said.Take(i).Any(before => before.Text == heard.Text && heard.From - before.Until < 600 && heard.Call.Name is not ("box.empty" or "box.now" or "stop.go" or "goal.push" or "goal.hold" or "rival.pits"))).Select(heard => $"{heard.From:0} {heard.Text}").Take(12)));
        foreach (var heard in name == "late" ? said.Take(16) : said.Take(0)) output.WriteLine($"   {heard.From:0} {heard.Call.Name,-20} {heard.Text}");
        var judged = race.Director.Calls.All.Where(remark => remark.Right is not null).ToList();
        output.WriteLine($"   forecasts {judged.Count}, right {judged.Count(remark => remark.Right == true)}: " + string.Join(", ", judged.GroupBy(remark => remark.Call).Select(group => $"{group.Key} {group.Count(one => one.Right == true)}/{group.Count()}")));
    }
}
