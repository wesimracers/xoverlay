using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class RaceStateTests
{
    private static RaceInfo Facts(long session, params long[] entries) => new()
    {
        SessionId = session, Track = new TrackInfo { Key = $"track-{session}", LengthMetres = 5400 }, Drivers = [.. entries.Select((id, i) => new DriverEntry { CarIndex = i, EntryId = id })],
    };

    [Fact]
    public void A_new_session_is_noticed_also_with_one_frame_object()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var frame = new Frame { SessionId = 1 };
        race.Update(frame, Facts(1, 1));
        var epoch = race.Epoch;
        frame.SessionId = 2;
        race.Update(frame, Facts(1, 1));
        Assert.Equal(epoch + 1, race.Epoch);
        Assert.Equal("", race.Info.Track.Key);      // the old text is not used for the new session
        race.Update(frame, Facts(2, 1));
        Assert.Equal("track-2", race.Info.Track.Key);
        Assert.Equal(epoch + 1, race.Epoch);        // the late text is no second reset
    }

    [Fact]
    public void A_new_frame_knows_nothing() => Assert.True(float.IsNaN(new Frame().Cars[5].EnergyFraction) && !new Frame().Cars[5].InWorld);

    [Fact]
    public void A_restart_of_the_game_in_the_same_race_loses_nothing()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy);
        var frame = new Frame();
        simulator.RunUntil(900, 0.1, frame, f => race.Update(f, simulator.Info));
        var (epoch, curve) = (race.Epoch, race.Curves.CellTimes(3).Length);
        Assert.True(curve > 0);
        race.GoSilent();
        Assert.False(race.Live);
        simulator.RunUntil(960, 1, new Frame(), _ => { });
        simulator.Step(0.02, frame);
        race.Update(frame, simulator.Info);
        Assert.True(race.Live);
        Assert.Equal(epoch, race.Epoch);
        Assert.Equal(curve, race.Curves.CellTimes(3).Length);
    }

    [Fact]
    public void A_finished_session_can_be_copied_before_it_is_forgotten()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy);
        var frame = new Frame();
        simulator.RunUntil(900, 0.1, frame, f => race.Update(f, simulator.Info));
        var (track, curve) = ("", 0);
        race.Ending += ended => (track, curve) = (ended.Info.Track.Key, ended.Curves.CellTimes(3).Length);
        frame.SessionId = 77;
        race.Update(frame, simulator.Info);
        Assert.Equal("demo-park", track);
        Assert.True(curve > 0);
        Assert.Equal(0, race.Curves.CellTimes(3).Length);
    }

    [Fact]
    public void Somebody_else_in_the_same_slot_does_not_inherit_the_pace()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy);
        var frame = new Frame();
        simulator.RunUntil(900, 0.1, frame, f => race.Update(f, simulator.Info));
        Assert.True(race.Curves.CellTimes(3).Length > 0);
        var drivers = simulator.Info.Drivers.ToArray();
        drivers[4] = drivers[4]! with { Name = "Second driver of the same team" };
        drivers[3] = drivers[3]! with { EntryId = 999 };
        race.Update(frame, simulator.Info with { Version = 2, Drivers = drivers });
        Assert.Equal(0, race.Curves.CellTimes(3).Length);
        Assert.True(race.Curves.CellTimes(4).Length > 0);
    }

    [Fact]
    public void A_broken_listener_does_not_keep_old_numbers_alive()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy);
        var frame = new Frame();
        simulator.RunUntil(900, 0.1, frame, f => race.Update(f, simulator.Info));
        race.Ending += _ => throw new InvalidOperationException("a full disk");
        frame.SessionId = 77;
        race.Update(frame, simulator.Info);
        Assert.Equal(0, race.Curves.CellTimes(3).Length);
    }

    [Fact]
    public void A_result_for_the_old_session_never_arrives_in_the_new_one()
    {
        var jobs = new Waiting();
        var race = new RaceState(NoKnowledge.Instance, jobs);
        var frame = new Frame { SessionId = 1, SessionTime = 100, Clock = 100 };
        race.Update(frame, Facts(1, 1));
        var taken = new List<string>();
        race.InBackground(() => "old", taken.Add);
        frame.SessionId = 2;
        race.Update(frame, Facts(2, 1));
        race.InBackground(() => "new", taken.Add);
        jobs.Finish();
        frame.Clock = 200;
        race.Update(frame, Facts(2, 1));
        Assert.Equal(["new"], taken);
    }

    private sealed class Waiting : IWorker
    {
        private readonly List<Action> _jobs = [];
        public void Run(Action job) => _jobs.Add(job);
        public void Finish() => _jobs.ForEach(job => job());
    }

    /// <summary>LMU: cars measured five times a second, frames sixty times.</summary>
    [Theory]
    [InlineData(5.0)]
    [InlineData(60.0)]
    public void The_line_is_timed_exactly_whatever_the_rate_of_the_game(double carsPerSecond)
    {
        const double lap = 97.3, start = 10;
        var race = new RaceState(NoKnowledge.Instance);
        var frame = new Frame { SessionId = 1, CarCount = 1 };
        var facts = Facts(1, 1);
        var (crossings, sector) = (new List<double>(), new List<double>());
        for (var n = 0; n < 60 * 500; n++)
        {
            var now = start + (n / 60.0);
            var measured = Math.Floor((now - 0.013) * carsPerSecond) / carsPerSecond;
            var distance = (measured - start) / lap;
            frame.SessionTime = frame.Clock = now;
            frame.Cars[0] = CarSample.Unknown with { Spot = TrackSpot.OnTrack, SeenAt = measured, LapsCompleted = (int)Math.Floor(distance), LapFraction = (float)(distance - Math.Floor(distance)) };
            race.Update(frame, facts);
            if (race.Passed(0, 0, out var at)) crossings.Add(at);
            if (race.Passed(0, 0.37f, out at)) sector.Add(at);
        }
        Assert.Equal(6, crossings.Count);           // the start and five laps, none missed, none twice
        for (var i = 0; i < 6; i++) Assert.Equal(start + (i * lap), crossings[i], 0.0005);
        Assert.Equal(5, sector.Count);
        for (var i = 0; i < sector.Count; i++) Assert.Equal(start + ((i + 0.37) * lap), sector[i], 0.0005);
    }
}
