using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Race;

/// <summary>
/// Everything the app knows about the running session, worked out once per frame and shared by overlays, the engineer and
/// the recorder. Belongs to the race thread; other threads ask for copies through the loop.
/// </summary>
public sealed class RaceState
{
    /// <summary>After a reset the numbers of the game jump around for a moment. Nothing is learned or shown during this time.</summary>
    public const double SettleSeconds = 6;

    private readonly RaceModule[] _modules;

    public RaceState(IKnowledge knowledge)
    {
        Knowledge = knowledge;
        _modules =
        [
            Session = new(this),
            Events = new(this),
            Pedals = new(this),
            Track = new(this),
            Laps = new(this),
            Pits = new(this),
            Curves = new(this),
            Pace = new(this),
            Finish = new(this),
            Standings = new(this),
            Relative = new(this),
            Sectors = new(this),
            Status = new(this),
            Tyres = new(this),
            Fuel = new(this, ResourceKind.Fuel),
            Energy = new(this, ResourceKind.Energy),
            Weather = new(this),
            Delta = new(this),
            Driving = new(this),
            Traffic = new(this),
            Incidents = new(this),
            Strategy = new(this),
            Entrants = new(this),
        ];
    }

    public IKnowledge Knowledge { get; }
    /// <summary>The driver's choices, replaced on the race thread after every change.</summary>
    public RaceSettings Settings { get; set; } = new();
    public Frame Frame { get; private set; } = new();
    public RaceInfo Info { get; private set; } = RaceInfo.Empty;
    /// <summary>Goes up with every reset, so others notice that old numbers are gone.</summary>
    public int Epoch { get; private set; }
    /// <summary>Our own steady clock in seconds.</summary>
    public double Now => Frame.Clock;
    /// <summary>The car of the driver we work for, or -1.</summary>
    public int Me => Frame.HasPlayer ? Frame.PlayerIndex : -1;

    public SessionTracker Session { get; }
    public RaceEventLog Events { get; }
    public PedalTrace Pedals { get; }
    public TrackModel Track { get; }
    public LapBook Laps { get; }
    public PitBook Pits { get; }
    public PaceCurves Curves { get; }
    public PaceBook Pace { get; }
    public RaceFinish Finish { get; }
    public StandingsBoard Standings { get; }
    public RelativeBoard Relative { get; }
    public SectorBoard Sectors { get; }
    public CarStatusBoard Status { get; }
    public TyreBook Tyres { get; }
    public ResourcePlan Fuel { get; }
    public ResourcePlan Energy { get; }
    public WeatherTrend Weather { get; }
    public DeltaBoard Delta { get; }
    public DrivingAnalysis Driving { get; }
    public TrafficRadar Traffic { get; }
    public IncidentBook Incidents { get; }
    public StrategyDesk Strategy { get; }
    public EntrantBook Entrants { get; }

    /// <summary>Takes in a new frame. The frame stays owned by the reader and is only valid until the next call.</summary>
    public void Update(Frame frame, RaceInfo info)
    {
        var reset = Session.NeedsReset(Frame, frame, Info, info);
        Frame = frame;
        Info = info;
        if (reset) Reset();
        Session.Update();
        if (Session.Settling) return;
        for (var i = 1; i < _modules.Length; i++) _modules[i].Update();
    }

    /// <summary>Same car class, both known.</summary>
    public bool SameClass(int a, int b) => Info.Driver(a) is { } one && Info.Driver(b) is { } two && one.ClassId == two.ClassId;

    /// <summary>The game has closed: its last numbers are gone and every overlay hides.</summary>
    public void GameClosed()
    {
        Frame = new Frame();
        Info = RaceInfo.Empty;
        Reset();
    }

    public void Reset()
    {
        Epoch++;
        foreach (var module in _modules) module.Reset();
    }
}
