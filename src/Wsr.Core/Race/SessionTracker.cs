using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Which session is running, how far it is, and when it starts over.</summary>
public sealed class SessionTracker(RaceState race) : RaceModule(race)
{
    /// <summary>Seconds without a frame after which nobody knows what happened meanwhile.</summary>
    private const double Hole = 3;
    private double _settledAt, _seenAt;
    private Steady<bool> _neutral;
    private int _leader = -1, _leaderLaps;
    private bool _watching, _late, _greenTold, _lastLapTold, _endTold;

    public SessionKind Kind { get; private set; }
    public SessionPhase Phase { get; private set; }
    public string Name { get; private set; } = "";
    public bool IsRace => Kind == SessionKind.Race;
    /// <summary>See <see cref="SessionItem.Alone"/>: nobody else is on the driver's road.</summary>
    public bool Alone { get; private set; }
    /// <summary>What is driven now decides about places.</summary>
    public bool IsForPlaces => Kind is SessionKind.Race or SessionKind.Qualifying;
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
    /// <summary>Session time of the green flag, NaN before it. When we came later it is worked out from the clock; NaN when the race has none.</summary>
    public double GreenAt { get; private set; } = double.NaN;
    /// <summary>We were there at the green flag. False in a running race: what happened before we came is unknown.</summary>
    public bool SawStart => !_late && !double.IsNaN(GreenAt);
    /// <summary>Session time at which the winner of the race finished, NaN before. Whoever crosses the line after him has finished too, see <see cref="CarLaps.Finished"/>.</summary>
    public double WonAt { get; private set; } = double.NaN;
    /// <summary>Laps of the winner when he finished while nobody looked: in iRacing whoever has as many has finished too. -1 otherwise, then <see cref="WonAt"/> is exact.</summary>
    internal int WonLaps { get; private set; } = -1;
    /// <summary>Something of the end has passed while nobody looked: of whoever goes from now on only the game knows whether he had finished.</summary>
    internal bool MissedTheEnd { get; private set; }
    /// <summary>Full length of the session in seconds, NaN when it is limited by laps only.</summary>
    public double TimeLimit { get; private set; } = double.NaN;
    /// <summary>Seconds right before this frame that nobody has seen: the app was started again, or the game stood still for a while. 0 in all other frames.</summary>
    public double Away { get; private set; }

    public override void Reset()
    {
        (_settledAt, _seenAt) = (Race.Now + Race.Settles, double.NaN);
        (Kind, Phase, Name) = (SessionKind.Unknown, SessionPhase.Unknown, "");
        TimeLeft = TimeGone = GreenAt = WonAt = TimeLimit = double.NaN;
        (_neutral, _leader, Away, WonLaps) = (default, -1, 0, -1);
        // _watching = _late = _greenTold = _lastLapTold = _endTold = MissedTheEnd = false;  // 261226-111726 CLA
        _watching = _late = _greenTold = _lastLapTold = _endTold = MissedTheEnd = Alone = false;  // 261226-111726 CLA
    }

    public override void Begin() => Race.Events.Add(RaceEventKind.SessionStarted);

    public override void Update()
    {
        // if (Info.Session(Frame.SessionIndex) is { } session) (Kind, Name, TimeLimit) = (session.Kind, session.Name, session.TimeLimit);  // 261226-111726 CLA
        if (Info.Session(Frame.SessionIndex) is { } session) (Kind, Name, TimeLimit, Alone) = (session.Kind, session.Name, session.TimeLimit, session.Alone);  // 261226-111726 CLA
        Phase = Frame.Phase;
        TimeLeft = Math.Max(0, Frame.TimeRemaining);
        (Away, _seenAt) = (Frame.SessionTime - _seenAt is > Hole and var away ? away : 0, Frame.SessionTime);
        if (!_watching && Phase != SessionPhase.Unknown)
        {
            (_watching, _late, _endTold) = (true, Racing, Phase >= SessionPhase.Checkered);
            if (_endTold) (WonAt, MissedTheEnd) = (Frame.SessionTime, true);
        }
        MissedTheEnd |= Away > 0 && Phase >= SessionPhase.Checkered;
        if (IsRace && Racing && double.IsNaN(GreenAt))
        {
            // While a game loads, a race that is long under way can look like one before the start. The flag may also have fallen while nobody looked.
            _late = _late || LapsAreDone() || Away > 0;
            if (!_late) GreenAt = Frame.SessionTime;
            // A clock that has run out does not tell for how long.
            else if (!Settling && TimeLeft > 0) GreenAt = Frame.SessionTime + TimeLeft - TimeLimit;
        }
        var worked = TimeLimit - TimeLeft;
        TimeGone = IsRace ? Frame.SessionTime - GreenAt : double.IsNaN(worked) ? Frame.SessionTime : worked;
        if (IsRace && Phase >= SessionPhase.Checkered && double.IsNaN(WonAt)) LookForWinner();
        if (!Settling) Tell();
    }

    private void Tell()
    {
        if (!_endTold && Phase >= SessionPhase.Checkered)
        {
            _endTold = true;
            Race.Events.Add(RaceEventKind.Checkered);
        }
        if (!IsRace || !Racing) return;
        if (!_greenTold && SawStart) Race.Events.Add(RaceEventKind.GreenFlag);
        _greenTold = true;
        if (_neutral.Take(Neutralised, Race.Now, 1, out _)) Race.Events.Add(Neutralised ? RaceEventKind.CautionStarted : RaceEventKind.CautionEnded);
        if (_lastLapTold || Race.Me < 0 || !OnLastLap(Race.Me)) return;
        _lastLapTold = true;
        Race.Events.Add(RaceEventKind.LastLap, Race.Me);
    }

    /// <summary>By more than a quarter of the cars: at the start iRacing counts one too many for some of them.</summary>
    private bool LapsAreDone()
    {
        var (all, done) = (0, 0);
        for (var car = 0; car < Frame.CarCount; car++)
        {
            all += Frame.Cars[car].InWorld ? 1 : 0;
            done += Frame.Cars[car].LapsCompleted > 0 ? 1 : 0;
        }
        return done > all / 4;
    }

    /// <summary>The forecast says so, or this lap must be the last: by the lap limit, begun under the white flag, or begun after the clock had run out.</summary>
    private bool OnLastLap(int me)
    {
        ref readonly var mine = ref Frame.Cars[me];
        if (Race.Laps[me].Finished) return false;
        if (Race.Finish.LastLap || (Frame.LapLimit > 0 && mine.LapsCompleted == Frame.LapLimit - 1)) return true;
        // Whoever leads the race and comes round after zero has finished with that.
        return Race.Passed(me, 0, out _) && double.IsNaN(WonAt) && ((Frame.Flags & TrackFlags.White) != 0 || (TimeLeft == 0 && mine.Position != 1));
    }

    /// <summary>
    /// LMU says it for every car. iRacing shows the flag some seconds before the leader is at the line, so his crossing counts:
    /// a car that crosses the line before him has another lap to go. A leader who has just begun a lap when the flag appears
    /// has won already: it came with him, or the game stood still. So has one who is anywhere but before the line when somebody
    /// looks again: the flag and he came while nobody looked.
    /// </summary>
    private void LookForWinner()
    {
        var (first, farthest, most) = (-1, double.NegativeInfinity, 0);
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (Info.Driver(car) is not { IsPaceCar: false }) continue;
            if (sample.Outcome == CarOutcome.Finished)
            {
                WonAt = LineOf(car);
                return;
            }
            most = Math.Max(most, sample.LapsCompleted);
            if (sample.RaceDistance > farthest) (first, farthest) = (car, sample.RaceDistance);
        }
        if (_leader < 0 && first >= 0 && Frame.Cars[first].LapFraction < (Away > 0 ? 0.9f : 0.3f)) WonAt = LineOf(first);
        // Compared with the leader of the frame before: position and lap count may change a moment apart.
        else if (_leader >= 0 && (Race.Passed(_leader, 0, out _) || Frame.Cars[_leader].LapsCompleted > _leaderLaps)) WonAt = LineOf(_leader);
        // Under the flag he was on his way to the line, and now he is gone.
        else if (_leader >= 0 && Away > 0 && !Frame.Cars[_leader].InWorld) (WonAt, most) = (first < 0 ? Frame.SessionTime : LineOf(first), Math.Max(most, _leaderLaps + 1));
        else if (first >= 0) (_leader, _leaderLaps) = (first, Frame.Cars[first].LapsCompleted);
        if (!(Away > 0) || double.IsNaN(WonAt)) return;
        WonLaps = most;
        // The winner has left already. Who is still there may have a lap to go.
        if (first < 0 || Frame.Cars[first].LapsCompleted < most) WonAt = Frame.SessionTime;
    }

    /// <summary>When a car that has just begun a lap crossed the line: in this frame or, as the lap book has seen it, some seconds ago. While nobody looked: worked out from where it is now.</summary>
    private double LineOf(int car)
    {
        if (Race.Passed(car, 0, out var at)) return at;
        if (Away > 0) return Frame.SessionTime - float.MaxNumber(0, Frame.Cars[car].LapFraction * Race.Laps[car].Guess);
        var since = Race.Laps[car].RunningSince;
        return Frame.SessionTime - since < 10 ? since : Frame.SessionTime;
    }
}
