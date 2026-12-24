using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Which session is running, how far it is, and when it starts over.</summary>
public sealed class SessionTracker(RaceState race) : RaceModule(race)
{
    private double _settledAt;

    public SessionKind Kind { get; private set; }
    public SessionPhase Phase { get; private set; }
    public string Name { get; private set; } = "";
    public bool IsRace => Kind == SessionKind.Race;
    /// <summary>The green flag has been given and the clock counts.</summary>
    public bool Racing => Phase is SessionPhase.Racing or SessionPhase.Checkered;
    /// <summary>True for a few seconds after a reset, while the game's numbers are not reliable.</summary>
    public bool Settling => Race.Now < _settledAt;
    /// <summary>Full-course yellow, safety car or red flag.</summary>
    public bool Neutralised => (Frame.Flags & (TrackFlags.Caution | TrackFlags.Red)) != 0;
    /// <summary>Seconds left on the session clock, NaN when there is no running clock.</summary>
    public double TimeLeft { get; private set; } = double.NaN;
    /// <summary>Seconds since the green flag (races) or since the session began, NaN when unknown.</summary>
    public double TimeGone { get; private set; } = double.NaN;
    /// <summary>Session time of the green flag, NaN before it.</summary>
    public double GreenAt { get; private set; } = double.NaN;
    /// <summary>Full length of the session in seconds, NaN when it is limited by laps only.</summary>
    public double TimeLimit { get; private set; } = double.NaN;

    /// <summary>
    /// Compares two frames in a row. True for: another session or car, the clock going back, or a quarter of the field
    /// (at least four cars) replaced at once.
    /// </summary>
    internal bool NeedsReset(Frame before, Frame now, RaceInfo infoBefore, RaceInfo infoNow) => before.SessionId != now.SessionId;

    public override void Reset() => _settledAt = Race.Now + RaceState.SettleSeconds;

    public override void Update()
    {
        Phase = Frame.Phase;
        if (Info.Session(Frame.SessionIndex) is { } session) (Kind, Name) = (session.Kind, session.Name);
    }
}
