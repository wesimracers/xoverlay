using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>
/// Plays recordings of Overlay Manager as if this app had been there, and keeps what comes out of it in a data folder: the list of past races
/// with everything the page after a race shows, the use of fuel and tyres, the pit lanes, and where incident points were lost.
/// </summary>
internal static class OldRaces
{
    /// <summary>What two readings per second can teach. Corners, braking points and best laps need more of them.</summary>
    private static readonly string[] Teachable = ["fuel", "energy", "tyres", "incidents", "pace", "traps", "dry-lap", "traffic-price", "wet-tyres", "pit-loss", "pit-crew", "gap-ranges"];

    public static int Run(string folder, string[] files)
    {
        foreach (var (file, began) in files.Select(file => (File: file, Began: BeganAt(file))).OrderBy(each => each.Began))
        {
            var (clock, started) = (new Clock { Now = began }, DateTime.UtcNow);
            using (var memory = new RaceMemory(folder, RunAtOnce.Instance, clock))
            {
                memory.Apply(new AppSettings());
                var (race, first, track, car) = (new RaceState(new Careful(memory.Knowledge)), double.NaN, "", "");
                foreach (var (frame, info) in new OldRecording(file).Read())
                {
                    if (double.IsNaN(first)) (first, track, car) = (frame.SessionTime, info.Track.Key, info.PlayerCar.Path);
                    // The last block of a recording can already name the next event.
                    if (info.Track.Key != track || info.PlayerCar.Path != car) break;
                    clock.Now = began.AddSeconds(Math.Max(0, frame.SessionTime - first));
                    memory.Before(race, frame, info);
                    race.Update(frame, info);
                    memory.After(race);
                }
                race.End();
            }
            SetDate(Path.Combine(folder, "knowledge"), started, clock.Now);
        }
        foreach (var older in Directory.EnumerateFiles(folder, "*.bak", SearchOption.AllDirectories).ToList()) File.Delete(older);
        using var all = new RaceMemory(folder, RunAtOnce.Instance);
        foreach (var session in all.History.All) Console.WriteLine($"{session.At:yyyy-MM-dd HH:mm}  {session.Kind,-10} {session.Track}, {session.Car}");
        return 0;
    }

    /// <summary>The recording says on its first line when it began.</summary>
    private static DateTimeOffset BeganAt(string file)
    {
        using var line = JsonDocument.Parse(File.ReadLines(file).First(line => line.Length > 10));
        return DateTimeOffset.FromUnixTimeMilliseconds((long)(line.RootElement.GetProperty("start").GetDouble() * 1000)).ToLocalTime();
    }

    /// <summary>What was learned that evening is as old as the evening.</summary>
    private static void SetDate(string folder, DateTime since, DateTimeOffset date)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Where(file => File.GetLastWriteTimeUtc(file) >= since))
        {
            var document = JsonNode.Parse(File.ReadAllText(file))!;
            Date(document);
            File.WriteAllText(file, document.ToJsonString());
            File.SetLastWriteTimeUtc(file, date.UtcDateTime);
        }

        void Date(JsonNode node)
        {
            foreach (var (name, value) in node is JsonObject fields ? fields.ToList() : node is JsonArray items ? [.. items.Select(item => new KeyValuePair<string, JsonNode?>("", item))] : [])
                if (value is JsonValue text && text.TryGetValue(out DateTimeOffset at) && at.UtcDateTime >= since) node[name] = date;
                else if (value is not null and not JsonValue) Date(value);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }

    private sealed class Careful(IKnowledge known) : IKnowledge
    {
        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => Teachable.Contains(key.Topic) ? known.Load(key, type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
            if (Teachable.Contains(key.Topic)) known.Save(key, document, type);
        }
    }
}
