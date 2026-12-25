using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

/// <summary>One property of one learned file is missing or odd: which part of the app is dead for the whole session?</summary>
public sealed class ZzMissing(ITestOutputHelper output) : WithFolder
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.25f, RaceSeconds = 420 };

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Dead_parts(Sim sim)
    {
        var whole = Path.Combine(_folder, "whole");
        Drive(whole, new RunningGame(Small with { Sim = sim }, sim == Sim.IRacing ? "iracing-71-0" : ""), 560);
        var knowledge = Path.Combine(whole, "knowledge");
        foreach (var file in Directory.EnumerateFiles(knowledge, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var good = File.ReadAllText(file);
            var root = JsonNode.Parse(good)!.AsObject();
            foreach (var name in root.Select(pair => pair.Key).ToList())
                foreach (var how in (string[])["missing", "null", "empty"])
                {
                    if (how == "empty" && root[name] is not JsonArray) continue;
                    var odd = JsonNode.Parse(good)!.AsObject();
                    if (how == "missing") odd.Remove(name);
                    else if (how == "null") odd[name] = null;
                    else odd[name] = new JsonArray();
                    File.WriteAllText(file, odd.ToJsonString());
                    File.Delete(file + ".bak");
                    var errors = new List<string>();
                    void Hear(Exception error) => errors.Add($"{error.GetType().Name} {(error.StackTrace ?? "").Split('\n').FirstOrDefault(line => line.Contains("Wsr.", StringComparison.Ordinal))?.Trim().Split(" in ")[0]}");
                    Log.Failed += Hear;
                    var dead = Drive(Path.Combine(_folder, "whole"), new RunningGame(Small with { Sim = sim, Seed = 3 }, sim == Sim.IRacing ? "iracing-73-0" : ""), 60, store: false);
                    Log.Failed -= Hear;
                    if (dead.Length > 0 || errors.Count > 0) output.WriteLine($"{Path.GetRelativePath(knowledge, file)} {name} {how}: {(dead.Length > 0 ? "DEAD " + dead : "")} {string.Join(" | ", errors.Distinct())}");
                    File.WriteAllText(file, good);
                }
        }
    }

    private static string Drive(string folder, RunningGame game, double until, bool store = true)
    {
        var app = new AppRun(folder, game, null, new WallClock(game));
        var cars = new CarLibrary(Path.Combine(folder, "my-cars.json"));
        var lab = new SetupLab(app.Memory.Knowledge, cars, RunAtOnce.Instance);
        app.Watcher = lab.Follow;
        game.Run(until, 0.1, app);
        var failures = (int[])typeof(RaceState).GetField("_failures", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app.Race)!;
        var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app.Race)!;
        var dead = new StringBuilder();
        for (var i = 0; i < modules.Length; i++)
            if (failures[i] > 0) dead.Append(modules[i].GetType().Name).Append(' ').Append(failures[i]).Append(' ');
        if (store) app.Dispose();
        else app.Crash();
        return dead.ToString();
    }
}
