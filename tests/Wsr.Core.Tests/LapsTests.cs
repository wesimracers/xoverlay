using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>A whole simulated race of every game at three frame rates, compared with what really happened in it.</summary>
public sealed class LapsTests
{
    /// <summary>Many laps and stops in little time.</summary>
    private static readonly DemoScript Short = new()
    {
        Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)),
        Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Formation = 10, RaceSeconds = 330, FuelAtStart = 0.18f, Player = 1, Seed = 31,
    };

    [Theory]
    [InlineData(Sim.IRacing, 60)]
    [InlineData(Sim.IRacing, 10)]
    [InlineData(Sim.IRacing, 2)]
    [InlineData(Sim.LeMansUltimate, 60)]
    [InlineData(Sim.LeMansUltimate, 10)]
    [InlineData(Sim.LeMansUltimate, 2)]
    [InlineData(Sim.RFactor2, 60)]
    [InlineData(Sim.RFactor2, 10)]
    [InlineData(Sim.RFactor2, 2)]
    public void Every_lap_and_every_stop_is_as_it_was(Sim sim, double rate)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Short with { Sim = sim });
        // Between two measurements of a car nobody knows what happened.
        var blind = Math.Max(1 / rate, sim == Sim.IRacing ? 0 : 0.2);
        simulator.RunUntil(420, 1 / rate, new Frame(), frame => race.Update(frame, simulator.Info));
        var stops = 0;
        for (var car = 0; car < simulator.CarCount; car++)
        {
            CompareLaps(race, simulator, car, blind);
            CompareStops(race, simulator, car, blind);
            stops += simulator.Stops(car);
        }
        Assert.True(stops >= simulator.CarCount);
        CompareEvents(race, simulator, stops);
    }

    private static void CompareLaps(RaceState race, RaceSimulator simulator, int car, double blind)
    {
        var laps = race.Laps[car].All;
        var lines = simulator.LineCrossings(car).TakeWhile(line => line <= race.Session.WonAt + 130).ToArray();
        // The race ends at the first crossing after the winner's: the simulated cars park half a lap later.
        Assert.Equal(simulator.LapsCompleted(car), laps.Length);
        Assert.True(race.Laps[car].Finished);
        var stops = simulator.PitVisits(car);
        for (var i = 0; i < laps.Length; i++)
        {
            var lap = laps[i];
            Assert.Equal(i + 1, lap.Number);
            Assert.Equal(lines[i + 1] - lines[i], lap.Time, 0.001);
            // At the line the speed hardly changes within half a second, but in the pits the car may stand there.
            Assert.Equal(lines[i + 1], lap.EndedAt, (lap.Marks & LapMarks.In) != 0 ? blind : (0.02 * blind) + 0.001);
            Assert.Equal(i == 0, (lap.Marks & LapMarks.First) != 0);
            Assert.Equal(stops.Any(stop => stop.In > lines[i] && stop.In < lines[i + 1]), (lap.Marks & LapMarks.In) != 0);
            Assert.Equal(stops.Any(stop => stop.Out > lines[i] && stop.Out < lines[i + 1]), (lap.Marks & LapMarks.Out) != 0);
            Assert.Equal((LapMarks)0, lap.Marks & (LapMarks.Incomplete | LapMarks.Neutralised | LapMarks.Invalid | LapMarks.TrackChanged));
            var since = stops.LastOrDefault(stop => stop.Out < lap.EndedAt);
            Assert.Equal(since == default ? lap.Number : lap.Number - since.Lap, lap.StintLap);
        }
        Assert.Equal(laps.ToArray().Min(lap => lap.Time), race.Laps[car].Best);
        Assert.Equal(laps[^1].Time, race.Laps[car].Last);
    }

    private static void CompareStops(RaceState race, RaceSimulator simulator, int car, double blind)
    {
        var seen = race.Pits[car].Stops;
        var real = simulator.PitVisits(car);
        Assert.True(race.Pits[car].Complete);
        Assert.Equal(real.Count, seen.Length);
        Assert.Equal(real.Count, race.Pits[car].Count);
        var live = race.Frame.Sim != Sim.IRacing;
        for (var i = 0; i < seen.Length; i++)
        {
            Assert.Equal(real[i].Lap, seen[i].Lap);
            Assert.Equal(real[i].In, seen[i].EnteredAt, blind);
            Assert.Equal(real[i].Out - real[i].In, seen[i].LaneSeconds, blind + 0.05);
            Assert.Equal(real[i].Stood, seen[i].StandSeconds, blind + 0.05);
            if (car == race.Me) Assert.Equal(real[i].Fuel, seen[i].FuelAdded, 0.2);
            else Assert.True(float.IsNaN(seen[i].FuelAdded));
            if (race.Frame.Sim == Sim.LeMansUltimate) Assert.Equal(real[i].Fuel / simulator.ClassOf(car).Tank * 100, seen[i].EnergyAdded, 0.3);
            if (live && car == race.Me) Assert.Equal(real[i].NewTyres, seen[i].NewTyres);
            if (car == race.Me) Assert.Equal(real[i].Reached - real[i].In, seen[i].ApproachSeconds, blind + 0.05);
        }
        Assert.Equal(real.Count == 0 ? -1 : real[^1].Lap, race.Pits[car].LastStopLap);
    }

    private static void CompareEvents(RaceState race, RaceSimulator simulator, int stops)
    {
        var counts = new Dictionary<RaceEventKind, int>();
        for (var number = 0L; race.Events.TryNext(ref number, out var next);) counts[next.Kind] = counts.GetValueOrDefault(next.Kind) + 1;
        Assert.Equal(1, counts[RaceEventKind.SessionStarted]);
        Assert.Equal(1, counts[RaceEventKind.GreenFlag]);
        Assert.Equal(1, counts[RaceEventKind.Checkered]);
        Assert.Equal(stops, counts[RaceEventKind.PitEntered]);
        Assert.Equal(stops, counts[RaceEventKind.PitExited]);
        Assert.Equal(Enumerable.Range(0, simulator.CarCount).Sum(simulator.LapsCompleted), counts[RaceEventKind.LapCompleted]);
        Assert.Equal(simulator.Stops(race.Me), counts.GetValueOrDefault(RaceEventKind.ServiceStarted));
        Assert.Equal(simulator.Stops(race.Me), counts.GetValueOrDefault(RaceEventKind.ServiceFinished));
        foreach (var never in new[] { RaceEventKind.CarStopped, RaceEventKind.Retired, RaceEventKind.PenaltyGiven, RaceEventKind.CautionStarted, RaceEventKind.WetnessChanged, RaceEventKind.ControlChanged, RaceEventKind.DriverChanged })
            Assert.Equal(0, counts.GetValueOrDefault(never));
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_drivers_own_stop_is_taken_apart(Sim sim)
    {
        // He creeps to the box for six seconds more than he must, and stands eight seconds after the crew is done.
        var race = Play(Short with { Sim = sim, Plants = [new(PlantKind.LateLaunch, 0, 1000, 1, Strength: 8), new(PlantKind.SlowApproach, 0, 1000, 1, Strength: 6)] }, out var simulator);
        var (stop, real) = (race.Pits[1].Stops[0], simulator.PitVisits(1)[0]);
        Assert.Equal(8, stop.WaitSeconds, 0.3);
        Assert.Equal(real.Reached - real.In, stop.ApproachSeconds, 0.2);
        var best = race.Pits.BestDriven(DemoScript.Gtp.Id);
        Assert.Equal(6, stop.LaneSeconds - stop.StandSeconds - best.Value, 0.5);
        Assert.True(race.Pits.BestDriven(77).Trust == Trust.Unknown && float.IsNaN(race.Pits[0].Stops[0].WaitSeconds));
    }

    [Fact]
    public void A_required_repair_is_work_not_waiting()
    {
        var race = Play(Short with { Plants = [new(PlantKind.RepairFlag, 60, 60, 1, Strength: 20)] }, out _);
        Assert.Equal(0, race.Pits[1].Stops[0].WaitSeconds, 0.3);
    }

    [Theory]
    [InlineData(Sim.IRacing, PenaltyReason.Unknown)]
    [InlineData(Sim.LeMansUltimate, PenaltyReason.PitSpeeding)]
    [InlineData(Sim.RFactor2, PenaltyReason.Unknown)]
    public void A_penalty_is_given_once_and_served_once(Sim sim, PenaltyReason reason)
    {
        var race = Play(Short with { Sim = sim, FuelAtStart = 1, Plants = [new(PlantKind.Penalty, 100, 120, 2, Place: (int)PenaltyReason.PitSpeeding)] }, out _);
        var story = new List<(RaceEventKind, int)>();
        for (var number = 0L; race.Events.TryNext(ref number, out var next);)
            if (next.Kind is RaceEventKind.PenaltyGiven or RaceEventKind.PenaltyServed) story.Add((next.Kind, next.Car));
        Assert.Equal([(RaceEventKind.PenaltyGiven, 2), (RaceEventKind.PenaltyServed, 2)], story);
        Assert.Equal((reason, true), (race.Status.LastPenalty(2).Reason, race.Status.LastPenalty(2).Served));
        Assert.True(Assert.Single(race.Pits[2].Stops.ToArray()).DriveThrough);
        Assert.Equal(-1, race.Pits[2].LastStopLap);
    }

    private static RaceState Play(DemoScript script, out RaceSimulator simulator)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var played = simulator = new RaceSimulator(script);
        played.RunUntil(300, 0.1, new Frame(), frame => race.Update(frame, played.Info));
        return race;
    }
}
