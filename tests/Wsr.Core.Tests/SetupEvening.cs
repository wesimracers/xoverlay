using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>A practice session that is really driven: out of the garage, laps, back in, another setup.</summary>
internal sealed class SetupEvening
{
    public readonly LapsStage Stage;
    public SetupLab Lab { get; private set; }
    public MemoryKnowledge Knowledge { get; private set; }
    public readonly StandingClock Time = new(new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero));
    private readonly Random _random = new(3);
    private readonly Func<LapsStage, RaceState> _through;

    /// <param name="through">What the app sees of it: the stage itself, or what a real reader finds in the memory of the game.</param>
    /// <param name="shopOf">See <see cref="SetupLab.ShopOf"/>.</param>
    public SetupEvening(SetupSheet? setup, SessionKind kind = SessionKind.Testing, Sim sim = Sim.IRacing, MemoryKnowledge? knowledge = null, string car = "demogt3", Func<LapsStage, RaceState>? through = null, Func<Sim, string, string, string>? shopOf = null)
    {
        _through = through ?? (stage => stage.Race);
        Knowledge = knowledge ?? new MemoryKnowledge();
        Lab = new SetupLab(Knowledge, new StageCars(Facts), RunAtOnce.Instance, Time) { ShopOf = shopOf ?? ((_, _, _) => "") };
        Stage = new LapsStage(1, kind, sim, at: 0.02, phase: SessionPhase.Racing) { Cockpit = Sit };
        Stage.Info = Stage.Info with { GameBuild = "2026.12.16.02", Track = Stage.Info.Track with { Name = "Demo Park" }, PlayerCar = new PlayerCarInfo { Path = car, Name = "Demo GT3" }, Setup = setup };
        Park();
    }

    public LabView View => Lab.View;

    /// <summary>In the garage nobody drives.</summary>
    public void Sit(PlayerSample player) => (player.FuelLitres, player.Driving) = (40, !Car.Stands);

    private StageCar Car => Stage.Cars[0];

    private void Run(double seconds)
    {
        for (var steps = seconds / Stage.Step; steps > 0; steps--)
        {
            Stage.Run(Stage.Step);
            Time.Now = Time.Now.AddSeconds(Stage.Step);
            Lab.Follow(_through(Stage));
        }
    }

    private void RunTo(double distance)
    {
        while (Car.Distance < distance) Run(Stage.Step);
    }

    /// <summary>Straight into the box: he presses Escape.</summary>
    private void Park()
    {
        (Car.Spot, Car.Stands, Car.OnPitRoad) = (TrackSpot.PitStall, true, true);
        Run(20);
    }

    public void Load(SetupSheet sheet)
    {
        Stage.Info = Stage.Info with { Setup = sheet, Version = Stage.Info.Version + 1 };
        Run(10);
    }

    /// <summary>He reads what is asked and presses a button.</summary>
    public void Press(CommandKind command)
    {
        Time.Now = Time.Now.AddSeconds(2);
        Lab.Handle(new AppCommand(command));
    }

    /// <summary>An out lap, one on cold tyres and so many more, then back to the garage.</summary>
    /// <param name="late">The setup is known only some seconds after leaving, as in LMU.</param>
    /// <param name="stays">He is still on the track at the end.</param>
    public void Drive(int laps, double lap = 60, SetupSheet? late = null, Action<int>? each = null, bool stays = false)
    {
        (Car.Spot, Car.Stands, Car.Slower) = (TrackSpot.PitLane, false, 1);
        Run(6);
        (Car.Spot, Car.OnPitRoad) = (TrackSpot.OnTrack, false);
        if (late is not null) Load(late);
        GoOn(laps + 2, lap, each, stays);
    }

    /// <summary>More laps for somebody who has stayed out.</summary>
    public void GoOn(int laps, double lap = 60, Action<int>? each = null, bool stays = false)
    {
        for (var i = 1; i <= laps; i++)
        {
            Car.LapTime = lap + (0.1 * Bell(_random));
            each?.Invoke(i);
            RunTo(Math.Floor(Car.Distance) + 1.05);
        }
        if (!stays) Park();
    }

    /// <summary>The app falls over without a word and is started again. Only what was written by then is left.</summary>
    public void Crash()
    {
        var left = new MemoryKnowledge();
        foreach (var (key, file) in Knowledge.Files) left.Files[key] = file;
        (Knowledge, Lab) = (left, new SetupLab(left, new StageCars(Facts), RunAtOnce.Instance, Time));
        Lab.Follow(_through(Stage));
    }

    /// <summary>An hour later, in the garage of another session.</summary>
    public void NewSession(RaceInfo info, SessionKind kind = SessionKind.Testing)
    {
        Stage.Info = info with { SessionId = Stage.Info.SessionId + 1, Sessions = [new SessionItem(0, kind, kind.ToString(), 3600, -1)] };
        Time.Now = Time.Now.AddHours(1);
        Park();
    }
}
