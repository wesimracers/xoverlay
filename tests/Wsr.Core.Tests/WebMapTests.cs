using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>The map on a phone and in OBS: what the page is told, letter by letter.</summary>
public sealed class WebMapTests
{
    private const int NewsEvery = 6;

    /// <summary>LMU has news of the cars five times a second. The page gets its pictures between them too, and in each of them every car is a little farther.</summary>
    [Theory]
    [InlineData("/overlay/map")]
    [InlineData("/wall/k7qm2")]
    public async Task Between_two_readings_of_the_game_the_cars_drive_on(string path)
    {
        var (simulator, race, frame) = (new RaceSimulator(DemoScript.Busy with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gtp, 1), (DemoScript.Lmp2, 1), (DemoScript.Gt3, 1)], Player = 2, Formation = 0 }), new RaceState(NoKnowledge.Instance), new Frame());
        // var output = new OutputSettings { On = true, Overlays = { ["map"] = new OverlaySettings { On = true, ShowInGarage = true, Options = { ["shape"] = "strip", ["stop"] = "off" } } } };  // 261231-193552 CLA
        var output = new OutputSettings { On = true, Overlays = { ["map"] = new OverlaySettings { On = true, ShowInGarage = true, Options = { ["shape"] = "strip", ["stop"] = "off", ["cars"] = "class" } } } };  // 261231-193552 CLA
        using var stage = new WebStage(new StreamSettings { Page = output, Phone = output }, new OverlayContext(race), new MapOverlay()) { Still = true };
        simulator.RunUntil(100, 0.2, frame, now => Update(now, stage.Clock - 100 + now.SessionTime));
        var (page, commands, before, passes, last) = (stage.Open(path), new SortedDictionary<int, JsonElement>(), double.NaN, 0, 0);
        var (steps, letters) = (new List<double>(), 0);
        while (passes < 300)
        {
            if (passes++ % NewsEvery == 0)
            {
                simulator.Step(0.2, frame);
                Update(frame, stage.Clock);
            }
            stage.Tick();
            // The threads of the network bring it a moment later.
            for (var i = 0; i < 40 && !page.Letters.TryPeek(out _) && passes % 2 == 0; i++) await Task.Delay(1);
            while (page.Letters.TryRead(out var letter))
            {
                if (!Take(letter)) continue;
                letters++;
                var dot = commands.Values.Single(command => command[6].GetString() == "#6BA6F2FF" && command[4].GetDouble() < 13);
                var x = dot[2].GetDouble();
                if (!double.IsNaN(before)) steps.Add((x - before) / Math.Max(1, passes - last));
                (before, last) = (x, passes);
            }
        }
        // Ten seconds on the first half of the lap: twice as many pictures and more as the game has news, and no step back.
        Assert.True(letters > 300 / NewsEvery * 2, $"{letters} pictures");
        Assert.All(steps, step => Assert.InRange(step, 0, 1.1));
        Assert.InRange(steps.Count(step => step == 0), 0, steps.Count / 4);

        void Update(Frame now, double clock)
        {
            now.Clock = clock;
            race.Update(now, simulator.Info);
        }

        // As the page does: some commands are new, and the list may have become shorter.
        bool Take(string letter)
        {
            if (!JsonDocument.Parse(letter).RootElement.TryGetProperty("now", out var now)) return false;
            var picture = Assert.Single(now.EnumerateArray());
            foreach (var command in picture.GetProperty("c").EnumerateArray()) commands[command[0].GetInt32()] = command.Clone();
            foreach (var gone in commands.Keys.Where(place => place >= picture.GetProperty("n").GetInt32()).ToList()) commands.Remove(gone);
            return commands.Count > 0;
        }
    }

    /// <summary>The road is one line through many points for the page too, and a dot lies on parts of a pixel there.</summary>
    [Fact]
    public async Task The_page_gets_the_road_in_one_piece_and_the_cars_to_a_part_of_a_pixel()
    {
        using var stage = new WebStage(new StreamSettings { Page = { On = true, Overlays = { ["map"] = new OverlaySettings { On = true, ShowInGarage = true } } } }, WebStage.Race(), new MapOverlay()) { Still = true };
        var picture = JsonDocument.Parse(await stage.LetterFor(stage.Open("/overlay/map"))).RootElement.GetProperty("now")[0].GetProperty("c");
        var roads = picture.EnumerateArray().Where(command => command[1].GetInt32() == (int)DrawKind.Path).ToList();
        Assert.Equal(2, roads.Count);
        foreach (var road in roads)
        {
            var points = road[9].EnumerateArray().Select(number => number.GetDouble()).ToArray();
            Assert.True(points.Length > 60 && points.Length % 2 == 0);
            Assert.Equal((points[0], points[1]), (points[^2], points[^1]));
            Assert.True(road[8].GetDouble() > 2);
        }
        var shapes = picture.EnumerateArray().Where(command => command[1].GetInt32() == (int)DrawKind.Shape).ToList();
        Assert.Contains(shapes, shape => shape[2].GetDouble() % 1 is 0.25 or 0.5 or 0.75);
        // A field of sixty has twice as many of them in every letter.
        Assert.All(shapes, shape => Assert.True(shape[10].GetString()!.Length < 40));
    }
}
