using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race and asks two questions. When a car is said to be weak, even or strong in a sector: is it still so five laps later? And while some are on wets and some on slicks: what do the sectors say, and what
/// did a change of tyres bring? Prints no names.
/// </summary>
internal static class SectorReport
{
    private const int Later = 5;

    /// <param name="sectorStarts">The recordings do not hold them.</param>
    /// <param name="every">Seconds between two lines about the tyres.</param>
    /// <param name="table">A file for all laps with their sectors, to try other ways of counting.</param>
    public static int Run(string[] paths, float[] sectorStarts, double every, string table = "")
    {
        using var rows = table.Length > 0 ? new StreamWriter(table) : null;
        var race = new RaceState(NoKnowledge.Instance);
        var (track, seen, next) = ("", 0L, 0d);
        var said = new Dictionary<(int Car, int Lap, int Sector), SectorRank>();
        foreach (var path in paths)
        {
            foreach (var (frame, recorded) in new OldRecording(path).Read())
            {
                if (track.Length == 0) track = recorded.Track.Key;
                if (recorded.Track.Key != track) break;
                race.Update(frame, recorded with { Track = recorded.Track with { SectorStarts = sectorStarts } });
                while (race.Events.TryNext(ref seen, out var happened))
                {
                    if (!race.Session.IsRace || race.Session.Phase != SessionPhase.Racing) continue;
                    if (happened.Kind == RaceEventKind.TyreKindChanged) Console.WriteLine($"{frame.SessionTime / 60,6:F1} min  car {happened.Car} (class {race.Info.Driver(happened.Car)?.ClassId}) is on {(TyreKind)happened.Value} now");
                    if (happened.Kind != RaceEventKind.LapCompleted) continue;
                    if (rows is not null && race.Laps[happened.Car].All is [.., var lap])
                        rows.WriteLine(string.Join(',', happened.Car, race.Info.Driver(happened.Car)?.ClassId, happened.Lap, lap.EndedAt.ToString("F2"), lap.IsClean ? 1 : 0, (lap.Marks & LapMarks.Out) != 0 ? 1 : 0, (int)race.Tyres.Kind(happened.Car), lap.TrafficCost.ToString("F2"), lap.Time.ToString("F3"),
                            string.Join(',', Enumerable.Range(0, race.Sectors.Count).Select(sector => race.Sectors.OfLap(happened.Car, happened.Lap, sector).ToString("F3")))));
                    for (var sector = 0; sector < race.Sectors.Count; sector++)
                        if (SectorRanks.Of(race, happened.Car, sector) is { IsKnown: true } rank) said[(happened.Car, happened.Lap, sector)] = rank;
                }
                if (frame.SessionTime < next || race.Me < 0 || !race.Weather.Crossover.Active || race.Session.Phase != SessionPhase.Racing) continue;
                next = frame.SessionTime + every;
                Tyres(race);
            }
        }
        Verdicts(said);
        if (race.Me >= 0) Player(race);
        return 0;
    }

    private static void Tyres(RaceState race)
    {
        var (now, starts) = (race.Weather.Crossover, race.Info.Track.SectorStarts);
        var parts = starts.Select((start, i) => race.Weather.OtherTyresIn(start, i + 1 < starts.Count ? starts[i + 1] : 1)).ToList();
        if (parts.TrueForAll(static part => float.IsNaN(part.Gain))) return;
        var changed = Enumerable.Range(0, race.Frame.CarCount).Where(car => car != race.Me && race.Tyres.Kind(car) != race.Tyres.Kind(race.Me) && !float.IsNaN(race.Weather.TyresBring(car)))
            .Take(6).Select(car => $"{car}:{race.Weather.TyresBring(car):+0.0;-0.0}");
        Console.WriteLine($"{race.Frame.SessionTime / 60,6:F1} min  wetness {race.Frame.Weather.Wetness} {race.Weather.Track,-13} he is on {race.Tyres.Kind(race.Me)}: the others bring {now.Gain:+0.0;-0.0} s ({now.Cars} cars, {now.Trust}, better {now.Better})  "
            + string.Join("  ", parts.Select((part, i) => $"S{i + 1} {part.Gain:+0.00;-0.00} ({part.OnMine}/{part.OnOther})")) + $"  of them: {string.Join(" ", changed)}");
    }

    /// <summary>A word that is not true any more five laps later was luck.</summary>
    private static void Verdicts(Dictionary<(int Car, int Lap, int Sector), SectorRank> said)
    {
        var pairs = said.Where(pair => said.ContainsKey((pair.Key.Car, pair.Key.Lap + Later, pair.Key.Sector))).Select(pair => (Now: pair.Value, Then: said[(pair.Key.Car, pair.Key.Lap + Later, pair.Key.Sector)])).ToList();
        if (pairs.Count == 0) return;
        Console.WriteLine($"{said.Count} sentences about a sector, {pairs.Count} of them can be compared {Later} laps later");
        foreach (var verdict in (ReadOnlySpan<int>)[-1, 0, 1])
        {
            var of = pairs.Where(pair => pair.Now.Verdict == verdict).ToList();
            if (of.Count == 0) continue;
            Console.WriteLine($"  {(verdict < 0 ? "weak" : verdict > 0 ? "strong" : "even"),-6} {100f * of.Count / pairs.Count,3:F0} %: lost {of.Average(pair => pair.Now.Lost):+0.00;-0.00} s then, {of.Average(pair => pair.Then.Lost):+0.00;-0.00} s later; "
                + $"later weak {Share(-1)}, even {Share(0)}, strong {Share(1)}");
            string Share(int then) => $"{100f * of.Count(pair => pair.Then.Verdict == then) / of.Count:F0} %";
        }
        var moved = pairs.Select(static pair => MathF.Abs(pair.Then.Lost - pair.Now.Lost)).Order().ToList();
        var doubts = pairs.Select(static pair => pair.Now.Doubt).Order().ToList();
        Console.WriteLine($"  the number moves by {moved[moved.Count / 2]:F2} s in five laps (middle), {moved[moved.Count * 9 / 10]:F2} s in the worst tenth; the doubt it is given is {doubts[doubts.Count / 2]:F2} s (middle)");
    }

    private static void Player(RaceState race)
    {
        for (var sector = 0; sector < race.Sectors.Count; sector++)
        {
            var rank = SectorRanks.Of(race, race.Me, sector);
            Console.WriteLine($"at the end he is in sector {sector + 1}: {rank.Usual:F2} s, middle {rank.Middle:F2}, quickest {rank.Quickest:F2}, place {rank.Place} of {rank.Cars}, verdict {rank.Verdict}");
        }
    }
}
