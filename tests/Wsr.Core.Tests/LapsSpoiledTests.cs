using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>
/// Whole simulated races that arrive as real games deliver them: lost pictures, a clock that stalls, cars that blink, flags that
/// flicker, counters that waver and times that come late. Nothing may get lost, nothing invented.
/// </summary>
public sealed class LapsSpoiledTests
{
    private static readonly DemoScript Short = new()
    {
        Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)),
        Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 5)], Formation = 10, RaceSeconds = 420, FuelAtStart = 0.18f, Player = 1,
    };

    [Theory]
    [InlineData(Sim.IRacing, 1)]
    [InlineData(Sim.IRacing, 2)]
    [InlineData(Sim.LeMansUltimate, 3)]
    [InlineData(Sim.RFactor2, 4)]
    public void No_lap_and_no_stop_gets_lost_or_invented(Sim sim, int seed)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Short with { Sim = sim, Seed = seed });
        var trouble = new Trouble(simulator, sim, seed);
        simulator.RunUntil(520, 0.1, new Frame(), frame =>
        {
            if (trouble.Spoil(frame, simulator.Time)) race.Update(frame, simulator.Info);
        });
        Assert.True(trouble.Count > 40);
        for (var car = 0; car < simulator.CarCount; car++)
        {
            var (laps, stops) = (race.Laps[car].All.ToArray(), race.Pits[car].Stops.ToArray());
            var (lines, visits) = (simulator.LineCrossings(car), simulator.PitVisits(car));
            Assert.Equal(Enumerable.Range(1, simulator.LapsCompleted(car)), laps.Select(lap => lap.Number));
            Assert.All(laps, lap => Assert.Equal(lines[lap.Number] - lines[lap.Number - 1], lap.Time, 0.05));
            Assert.Equal(visits.Select(visit => visit.Lap), stops.Select(stop => stop.Lap));
            Assert.All(stops.Zip(visits), both => Assert.Equal(both.Second.Stood, both.First.StandSeconds, 1.6));
            Assert.Equal((true, true, visits.Count), (race.Laps[car].Finished, race.Pits[car].Complete, race.Pits[car].Count));
        }
        var told = new Dictionary<RaceEventKind, int>();
        for (var number = 0L; race.Events.TryNext(ref number, out var next);) told[next.Kind] = told.GetValueOrDefault(next.Kind) + 1;
        foreach (var never in new[] { RaceEventKind.CarStopped, RaceEventKind.Retired, RaceEventKind.BackUnderway, RaceEventKind.CautionStarted, RaceEventKind.PenaltyGiven, RaceEventKind.ControlChanged }) Assert.False(told.ContainsKey(never), never.ToString());
        Assert.Equal((1, 1, told[RaceEventKind.PitEntered]), (told[RaceEventKind.GreenFlag], told[RaceEventKind.Checkered], told[RaceEventKind.PitExited]));
    }

    private sealed class Trouble(RaceSimulator simulator, Sim sim, int seed)
    {
        private readonly Random _dice = new(seed);
        private readonly Victim[] _cars = [.. Enumerable.Range(0, Frame.MaxCars).Select(_ => new Victim())];
        private double _blindUntil, _stallUntil, _clock;

        public int Count { get; private set; }

        /// <summary>False when this picture never reaches us.</summary>
        public bool Spoil(Frame frame, double now)
        {
            if (Happens(60)) _blindUntil = now + Up(1.5);
            if (now < _blindUntil) return false;
            for (var car = 0; car < frame.CarCount; car++) Spoil(ref frame.Cars[car], _cars[car], now, frame.Phase >= SessionPhase.Racing && !simulator.Finished(car));
            if (now > _stallUntil && Happens(40)) (_stallUntil, _clock) = (now + 0.25, frame.SessionTime);
            if (now > _stallUntil) return true;
            frame.SessionTime = _clock;
            for (var car = 0; car < frame.CarCount; car++) frame.Cars[car].SeenAt = Math.Min(frame.Cars[car].SeenAt, _clock);
            return true;
        }

        private void Spoil(ref CarSample car, Victim victim, double now, bool racing)
        {
            var (laps, far) = (car.LapsCompleted, !car.OnPitRoad && car.LapFraction is > 0.1f and < 0.85f);
            if (!car.LastLap.Equals(victim.Real)) (victim.Real, victim.ShowAt) = (car.LastLap, now + Up(2));
            if (now >= victim.ShowAt) victim.Shown = victim.Real;
            car.LastLap = victim.Shown;
            if (racing && laps > victim.Laps && laps > 0 && Happens(0.3)) victim.WaversUntil = now + Up(1.5);
            victim.Laps = laps;
            if (racing && now > victim.Until + 6 && far && Happens(100)) (victim.What, victim.Until) = (_dice.Next(3), now + (_dice.Next(3) == 0 ? 1 : 4.4));
            if (racing && car.OnPitRoad && now > victim.Until && Happens(20)) (victim.What, victim.Until) = (3, now + Up(0.8));
            // The clock of the race stands still for three pictures at most: what the car has done comes a moment later.
            if (now < victim.WaversUntil && (int)(now * 3) % 2 == 0) (car.LapsCompleted, car.Lap) = (laps - 1, laps);
            if (now > victim.Until) return;
            if (victim.What == 0) car = CarSample.Unknown with { LastLap = car.LastLap, LapsCompleted = laps };
            else if (victim.What == 1) (car.OnPitRoad, car.Spot) = (true, TrackSpot.PitLane);
            else if (victim.What == 2 && sim == Sim.IRacing) (car.LapsCompleted, car.Lap) = (laps + 1, laps + 2);
            else if (victim.What == 3) (car.OnPitRoad, car.Spot) = (false, TrackSpot.OnTrack);
        }

        /// <summary>Once in so many seconds.</summary>
        private bool Happens(double seconds)
        {
            var now = _dice.NextDouble() < 0.1 / seconds;
            Count += now ? 1 : 0;
            return now;
        }

        private double Up(double seconds) => _dice.NextDouble() * seconds;
    }

    private sealed class Victim
    {
        /// <summary>0 = away, 1 = the pit flag is on, 2 = one lap too many, 3 = the pit flag is off in the pit lane.</summary>
        public int What, Laps = -1;
        public double Until, WaversUntil, ShowAt = double.NaN;
        public float Real = float.NaN, Shown = float.NaN;
    }
}
