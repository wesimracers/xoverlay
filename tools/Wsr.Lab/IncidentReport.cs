using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>The incident points of the recorded driver as a budget, every ten minutes, and the places where they came together. Races after each other learn from each other.</summary>
internal static class IncidentReport
{
    public static int Run(string[] races, int limit)
    {
        var shelf = new Shelf();
        foreach (var parts in races)
        {
            var (race, next, track) = (new RaceState(shelf), 0.0, "");
            foreach (var (frame, info) in parts.Split('+').SelectMany(path => new OldRecording(path).Read()))
            {
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key != track) break;
                // The recordings do not say what the limit was.
                race.Update(frame, info with { Rules = new EventRules { IncidentPenaltyAt = limit, IncidentPenaltyEvery = 10 } });
                if (race.Session is not { IsRace: true, Phase: SessionPhase.Racing } || race.Session.TimeGone < next) continue;
                Console.WriteLine($"{race.Session.TimeGone / 60,4:F0} min: {race.Incidents.Points,2} points, {race.Incidents.Left,2} left, chance to lose them all {race.Incidents.PenaltyChance:P0}, probably on lap {race.Incidents.GoneAtLap.Value:F0} (now {frame.PlayerCar.Lap})");
                next += 600;
            }
            foreach (var record in race.Incidents.Session)
                Console.WriteLine($"  lap {record.Lap,3} at {record.Fraction:F3}: {(record.CloseCall ? "close call" : $"{record.Points} points")}, {record.Cause}, wetness {record.Wetness:F0}, {record.TyreLaps} laps on the tyres, {record.GapAhead:F1} s behind and {record.GapBehind:F1} s in front of the next car, {string.Join(", ", record.Chain)}");
            foreach (var spot in race.Incidents.HotSpots)
                Console.WriteLine($"  place {spot.Fraction:F3}: {spot.Count} times in {spot.Sessions} races, {spot.Points} points, by luck {spot.ByChance:P1}{(spot.Proven ? ", a hot spot" : "")}{(spot.Condition == Condition.None ? "" : $", {spot.With} times {spot.Condition}, normally {spot.Usual:P0}")}");
            race.End();
        }
        return 0;
    }

    /// <summary>Knowledge that lives as long as the report.</summary>
    private sealed class Shelf : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _documents = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.GetValueOrDefault(key) as T;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents[key] = document;
    }
}
