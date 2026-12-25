using System.Diagnostics;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class ZzLoadCost
{
    private sealed class Counting(IKnowledge inner) : IKnowledge
    {
        public int Loads;
        public double Worst, All;
        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
            var began = Stopwatch.GetTimestamp();
            var found = inner.Load(key, type);
            var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            Loads++;
            All += took;
            Worst = Math.Max(Worst, took);
            return found;
        }
        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => inner.Save(key, document, type);
    }

    [Fact]
    public void Measure()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");
        for (var round = 0; round < 3; round++)
        {
            var known = new Counting(new KnowledgeStore(folder, RunAtOnce.Instance));
            var (race, frame, simulator) = (new RaceState(known), new Frame(), new RaceSimulator(DemoScript.Busy));
            var (at, steps) = (0, new List<string>());
            simulator.RunUntil(900, 0.1, frame, _ =>
            {
                var before = known.Loads;
                var all = known.All;
                race.Update(frame, simulator.Info);
                if (known.Loads > before) steps.Add($"{simulator.Time:F1} s: {known.Loads - before} loads {known.All - all:F2} ms");
                at++;
            });
            race.End();
            Console.WriteLine($"round {round}: {known.Loads} loads, {known.All:F2} ms in all, worst {known.Worst:F2} ms; {string.Join("; ", steps.Take(14))}");
        }
        Directory.Delete(folder, true);
    }
}
