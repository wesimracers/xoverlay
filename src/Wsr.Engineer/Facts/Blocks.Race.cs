using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>The session, the driver's own race, his points and penalties, his car.</summary>
internal sealed partial class Blocks
{
    /// <summary>From this chance on the number of laps is said without "about".</summary>
    private const float SureOfLaps = 0.9f;

    /// <param name="flag">The flag it is about, null = the most urgent one that is shown.</param>
    public void Session(string? flag = null)
    {
        var (session, finish) = (race.Session, race.Finish);
        Sheet.Block("session");
        Word("game", Frame.Sim.Name());
        Word("kind", session.Kind switch
        {
            SessionKind.Testing => "testing", SessionKind.Practice => "practice", SessionKind.Qualifying => "qualifying", SessionKind.WarmUp => "warmup", SessionKind.Race => "race", _ => null,
        });
        Word("phase", PhaseNow());
        Word("data", race.Live ? null : Frame.SessionId == 0 ? "none, no game is running" : "old, the game has stopped sending");
        Word("flag", flag ?? FlagNow(Frame.Flags));
        Yes("joined_late", InRace && !session.SawStart);
        if (!session.IsRace && HasMe) Sheet.Word("places_and_gaps", "by best lap");
        if (HasMe && session.Racing && !finish.Finished)
        {
            if (Mine.Lap > 0) Sheet.Add("lap", Mine.Lap, FactKind.LapNumber);
            Put("left", (float)session.TimeLeft, FactKind.Minutes, 1);
        }
        if (!session.IsRace || finish.LapsTotal < 0) return;
        var trust = finish.Certainty >= SureOfLaps ? Trust.Measured : Trust.Estimated;
        if (!finish.Finished) Put("to_go", finish.LapsToGo, FactKind.Laps, 1, trust);
        Sheet.Add("total", finish.LapsTotal, FactKind.Laps, 0, trust);
        if (finish.LapsTotalOther != finish.LapsTotal)
        {
            Sheet.Add("total_may_be", finish.LapsTotalOther, FactKind.Laps, 0, Trust.Estimated);
            Sheet.Add("total_sure", finish.Certainty, FactKind.Share, 0, Trust.Estimated);
        }
        // The race itself notices the last lap too, when the forecast had its doubts.
        Yes("last_lap", !finish.Finished && (finish.LastLap || (HasMe && LastOf(RaceEventKind.LastLap, race.Me) is not null)));
    }

    private string? PhaseNow()
    {
        var session = race.Session;
        // The winner is home, the driver is not.
        if (session.Phase == SessionPhase.Checkered && HasRace) return "the_first_have_finished";
        if (session.Phase >= SessionPhase.Checkered || race.Finish.Finished) return "finished";
        if (session.Phase == SessionPhase.Racing) return (Frame.Flags & TrackFlags.Red) != 0 ? "stopped" : session.Neutralised ? "neutralised" : "green";
        return session.Phase switch { SessionPhase.Formation => "formation", SessionPhase.Garage or SessionPhase.WarmUp => "garage", _ => null };
    }

    /// <summary>The most urgent flag, "none" when nothing is shown.</summary>
    private static string FlagNow(TrackFlags flags)
    {
        foreach (var name in (ReadOnlySpan<string>)["red", "green_next", "caution", "yellow", "blue", "white"])
            if (IsShown(name, flags)) return name;
        return "none";
    }

    /// <summary>A flag by the name the calls have for it.</summary>
    public static bool IsShown(string flag, TrackFlags flags) => (flags & flag switch
    {
        "red" => TrackFlags.Red, "green_next" => TrackFlags.OneToGreen, "caution" => TrackFlags.Caution, "yellow" => TrackFlags.Yellow, "blue" => TrackFlags.Blue, "white" => TrackFlags.White, _ => TrackFlags.None,
    }) != 0;

    public void Me()
    {
        Sheet.Block("me");
        if (!HasMe) return;
        var (me, session) = (race.Me, race.Session);
        Identity(me, withClass: true);
        if (race.Standings.Mine is { } table && race.Standings.TryRow(me, out var row))
        {
            var place = Place(me);
            Sheet.Add("class_cars", table.Count, FactKind.Count);
            if (IsOn && race.Strategy.NetPosition > 0) Sheet.Add("net_place", race.Strategy.NetPosition, FactKind.Place, 0, Trust.Estimated);
            if (InRace && place > 0 && row.PlacesGained + row.ClassPosition - place is { } gained and not 0) Sheet.Add(gained > 0 ? "places_gained_since_start" : "places_lost_since_start", Math.Abs(gained), FactKind.Places);
            if (InRace && race.Standings.StartOf(me) is > 0 and var start) Sheet.Add("grid_place", start, FactKind.Place);
            Yes("nobody_behind", session.IsRace && Next(1) < 0);
        }
        Yes("finished", race.Finish.Finished);
        Word("driving", race.IsPast ? "no, he is looking at a replay, and all of this is about the moment it shows" : Frame.Player.Driving ? null : Frame.Player.InReplay ? "no, a replay is running" : Frame.Player.InGarage ? "no, in the garage" : "no, somebody else drives or he is not in the car");
        Word("pits", PitsOf(me));
        if (Frame.Player.Driving && !race.Pits[me].InLane && Mine.InWorld) At("where", Mine.LapFraction);
        Word("flag", OwnFlag());
        LapTimes(me);
        Pace(me);
        var clean = CleanLaps(race.Laps[me].All);
        if (clean > 0) Sheet.Add("clean", clean, FactKind.Laps);
        Stint(me);
    }

    private string? OwnFlag() => (Mine.Flags & CarFlags.Disqualified) != 0 || race.Status[race.Me] == CarStatus.Disqualified ? "disqualified"
        : (Mine.Flags & CarFlags.Repair) != 0 ? "repair" : (Mine.Flags & CarFlags.Black) != 0 ? "black" : null;

    private void LapTimes(int car)
    {
        var (last, best, counts) = (race.Laps[car].Last, race.Laps.BestOf(car), race.Laps[car].LastCounts);
        Put("last_lap_time", last, FactKind.LapTime);
        if (last > 0 && !counts) Sheet.Word("last_lap_counts", "no");
        Put("best_lap_time", best, FactKind.LapTime);
        if (car != race.Me || race.Info.Driver(car) is not { } driver) return;
        Yes("last_lap_is_best", counts && last <= best + SameTime);
        Yes("has_fastest_lap", best <= race.Laps.ClassBest(driver.ClassId) + SameTime);
    }

    /// <summary>Games round lap times in their own ways.</summary>
    private const float SameTime = 0.0006f;

    private void Pace(int car)
    {
        var pace = race.Pace[car];
        Put("pace_lap_time", pace.Now, FactKind.LapTime);
        if (float.IsNaN(pace.Now)) return;
        var change = MathF.Round(MathF.Abs(pace.Shift), 1);
        Sheet.Word("pace_trend", change == 0 ? "steady" : pace.Shift > 0 ? "slower" : "faster");
        if (change > 0) Sheet.Add("pace_change", change, FactKind.SecondsPerLap, 1);
        // What he may believe of a change in the setup, and of one quick lap.
        if (car == race.Me && pace.CleanLaps >= LapsToVary) Put("laps_vary_by", pace.Noise, FactKind.Seconds, 1, Trust.Estimated);
    }

    /// <summary>Clean laps after which his own say how far they lie apart, and not what is usual in his class.</summary>
    private const int LapsToVary = 6;

    /// <summary>Laps in a row without a mistake. Laps through the pits and behind the safety car are neither.</summary>
    private static int CleanLaps(ReadOnlySpan<LapRecord> laps)
    {
        const LapMarks mistake = LapMarks.Incident | LapMarks.OffTrack | LapMarks.Invalid | LapMarks.Slow | LapMarks.Incomplete;
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && ((laps[i].Marks & mistake) == 0 || (laps[i].Marks & (LapMarks.In | LapMarks.Out)) != 0); i--)
            if ((laps[i].Marks & (LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.First)) == 0) count++;
        return count;
    }

    // ---- points and penalties ----

    public void Limits()
    {
        var incidents = race.Incidents;
        Sheet.Block("limits");
        Number("points", incidents.Points, FactKind.Points);
        if (incidents.NextPenaltyAt >= 0) Sheet.Add("limit_points", incidents.NextPenaltyAt, FactKind.Points);
        Number("left_points", incidents.Left, FactKind.Points);
        if (incidents.DisqualifyAt >= 0) Sheet.Add("disqualified_at_points", incidents.DisqualifyAt, FactKind.Points);
        Put("track_limit_points", incidents.TrackLimitPoints, FactKind.Points, 2);
        Put("track_limit_penalty_at_points", incidents.TrackLimitAt, FactKind.Points, 2);
        Put("track_limit_left_points", incidents.TrackLimitLeft, FactKind.Points, 2);
        // Gone after the flag is not gone.
        if (incidents.GoneAtLap.IsKnown && race.Finish.LapsTotal > 0 && incidents.GoneAtLap.Value <= race.Finish.LapsTotal)
            Put("gone_on_lap", MathF.Floor(incidents.GoneAtLap.Value), FactKind.LapNumber, 0, incidents.GoneAtLap.Trust);
        Put("penalty_chance", incidents.PenaltyChance, FactKind.Share, 0, Trust.Estimated);
        // The corner that has cost him most of them today. One accident is no habit. LMU has no incident points: there one cut counts as much as the other.
        var today = incidents.Session.Where(one => one is { Points: > 0 } or { Points: < 0, CloseCall: false, Cause: IncidentCause.OffTrack }).Select(one => (Points: Math.Abs(one.Points), Place: race.Track.PlaceAt(one.Fraction))).ToList();
        foreach (var same in today.GroupBy(one => (one.Place.Kind, one.Place.Turn, one.Place.Name)))
            if (same.First().Place.HasName() && same.Count() > 1 && same.Sum(one => one.Points) * 2 > today.Sum(one => one.Points)) Sheet.Where("where", same.First().Place);
    }

    public void Penalty()
    {
        Sheet.Block("penalty");
        if (!HasMe) return;
        var (open, note) = (race.Status.OpenPenalties(race.Me), race.Status.LastPenalty(race.Me));
        if ((open <= 0 && double.IsNaN(note.At)) || OwnFlag() == "disqualified") return;
        Yes("open", open > 0);
        if (open > 1) Sheet.Add("open_count", open, FactKind.Count);
        var (reason, isSure) = ReasonOf(note);
        Word("kind", note.Kind switch
        {
            PenaltyKind.DriveThrough => "drive_through", PenaltyKind.StopAndGo => "stop_and_go", PenaltyKind.TimeAdded => "time", _ => Frame.Sim == Sim.IRacing ? "black_flag" : null,
        });
        Word("reason", reason);
        if (reason is not null && !isSure) Sheet.Word("sure", "no");
        Yes("served", open <= 0 && note.Served);
    }

    /// <summary>LMU says why. In iRacing the moment gives it away: the points have just gone over the limit, or the car was in the pit lane or at the start.</summary>
    private (string? Reason, bool IsSure) ReasonOf(PenaltyNote note)
    {
        const double justBefore = 15, atTheStart = 60;
        if (note.Reason != PenaltyReason.Unknown)
            return (note.Reason switch
            {
                PenaltyReason.PitSpeeding => "pit_speeding", PenaltyReason.TrackLimits => "track_limits", PenaltyReason.Contact => "contact",
                PenaltyReason.JumpStart => "jump_start", PenaltyReason.Energy => "too_much_energy", _ => null,
            }, true);
        if (Frame.Sim != Sim.IRacing || double.IsNaN(note.At)) return (null, false);
        if (LastOf(RaceEventKind.IncidentPoints, race.Me) is { } points && Math.Abs(points.SessionTime - note.At) < justBefore && CrossedALimit(points)) return ("incident_points", true);
        var pits = race.Pits[race.Me];
        if (note.At > pits.EnteredAt && note.At < pits.EnteredAt + pits.LaneSeconds + justBefore) return ("pit_speeding", false);
        return note.At - race.Session.GreenAt is >= 0 and < atTheStart ? ("jump_start", false) : (null, false);
    }

    /// <summary>With these points the driver has reached what costs a penalty.</summary>
    private bool CrossedALimit(in RaceEvent points) => IncidentBook.NextLimit(race.Incidents.Points - (int)points.Value, race.Info.Rules) is > 0 and var limit && race.Incidents.Points >= limit;

    // ---- the car ----

    /// <summary>What is wrong with the way the car stands in its box.</summary>
    public void Stall()
    {
        Sheet.Block("stall");
        Word("is", Frame.Player.StallStatus switch
        {
            PitStallStatus.TooFarLeft => "left", PitStallStatus.TooFarRight => "right", PitStallStatus.TooFarForward => "forward", PitStallStatus.TooFarBack => "back", PitStallStatus.BadAngle => "crooked",
            PitStallStatus.CannotRepair => "beyond_repair", _ => null,
        });
    }

    public void Damage()
    {
        Sheet.Block("damage");
        if (!HasMe) return;
        var player = Frame.Player;
        if ((Frame.Known & KnownFacts.RepairNeeded) != 0) Sheet.Word("repair", player.RepairNeeded ? "yes" : "no");
        var trouble = player.Trouble;
        if ((Frame.Known & KnownFacts.BodyDamage) != 0)
            Sheet.Word("body", (trouble & (CarTrouble.HeavyBodyDamage | CarTrouble.PartLost)) != 0 ? "heavy" : (trouble & CarTrouble.BodyDamage) != 0 ? "yes" : "no");
        if (player.FastRepairsLeft >= 0) Sheet.Word("fast_repair", player.FastRepairsLeft > 0 ? "yes" : "no");
        Word("flat_tyre", (trouble & CarTrouble.FlatLeftFront) != 0 ? "lf" : (trouble & CarTrouble.FlatRightFront) != 0 ? "rf"
            : (trouble & CarTrouble.FlatLeftRear) != 0 ? "lr" : (trouble & CarTrouble.FlatRightRear) != 0 ? "rr" : null);
        Word("engine", (trouble & CarTrouble.Stalled) != 0 ? "stalled" : (trouble & CarTrouble.OilPressure) != 0 ? "low oil pressure" : (trouble & CarTrouble.FuelPressure) != 0 ? "low fuel pressure"
            : (trouble & (CarTrouble.WaterHot | CarTrouble.OilHot)) != 0 ? "too hot" : null);
    }

    /// <summary>What the stopwatch says about the car since the last contact.</summary>
    /// <param name="alsoUnknown">Say that nobody knows yet whether the last contact has cost anything.</param>
    public void Health(bool alsoUnknown = true)
    {
        var check = race.Driving.Health;
        Sheet.Block("health");
        if (check.SinceLap < 0) return;
        if (check.Trust == Trust.Unknown) Word("loss", alsoUnknown ? "unknown" : null);
        else if (!(check.TopSpeedLoss >= CarCheck.NoLoss)) Sheet.Word("loss", "none");
        else
        {
            Put("loss", check.TopSpeedLoss, FactKind.Speed, 0, check.Trust);
            Put("loss", check.SecondsPerLap, FactKind.SecondsPerLap, 1, Trust.Estimated);
            // Before he stands in his box no game says how long a repair takes. But what it may cost, the laps after his stop tell.
            var until = race.Strategy.Plan is { Stops: [var next, ..] } ? Math.Max(0, next.Lap - Mine.Lap) : 0;
            if (InRace && check.SecondsPerLap * (race.Finish.LapsToGo - until) is >= 1 and var worth) Put("repair_worth", worth, FactKind.Seconds, 0, Trust.Estimated);
        }
        if (MathF.Abs(check.Pull) >= CarCheck.NoPull) Sheet.Add("pull", MathF.Abs(check.Pull) * (MathF.PI / 180), FactKind.Angle, 0, check.Trust);
    }
}
