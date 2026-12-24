using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>What has happened lately, what the driver has asked to be told, and what is still missing.</summary>
internal sealed partial class Blocks
{
    /// <summary>What is worth telling about an event, null when nothing is.</summary>
    private static string? NewsOf(in RaceEvent happened, bool isMine) => happened.Kind switch
    {
        RaceEventKind.GreenFlag => "race_started", RaceEventKind.CautionStarted => "neutralised", RaceEventKind.CautionEnded => "green_again", RaceEventKind.Checkered => "chequered_flag",
        RaceEventKind.RainStarted => "rain_started", RaceEventKind.RainStopped => "rain_stopped", RaceEventKind.DeclaredWet => "declared_wet", RaceEventKind.DeclaredDry => "declared_dry",
        RaceEventKind.WetnessChanged => happened.Value > happened.Before ? "track_became_wetter" : "track_became_drier",
        RaceEventKind.PitEntered => "came_into_the_pits", RaceEventKind.PitExited => happened.Before >= 2 ? "left_the_pits_after_a_stop" : "left_the_pits_without_a_stop",
        RaceEventKind.Retired => "retired", RaceEventKind.BackUnderway => "back_underway", RaceEventKind.CarStopped => "stopped_on_track", RaceEventKind.DriverChanged => "another_driver",
        RaceEventKind.PenaltyGiven => "penalty_given", RaceEventKind.PenaltyServed => "penalty_served", RaceEventKind.ClassBest => "fastest_lap_of_the_class",
        RaceEventKind.PaceSlower => "became_slower", RaceEventKind.PaceFaster => "became_faster",
        RaceEventKind.PositionGained when isMine => "gained_a_place", RaceEventKind.PositionLost when isMine => "lost_a_place", RaceEventKind.PersonalBest when isMine => "own_best_lap",
        RaceEventKind.IncidentPoints when isMine => "incident_points", RaceEventKind.OffTrack when isMine => "off_track", RaceEventKind.BlueFlag when isMine => "blue_flag",
        _ => null,
    };

    /// <summary>The newest things that happened to the driver, to his rivals and to the race, each kind once.</summary>
    /// <param name="most">How many.</param>
    /// <param name="counts">Whose events: a car, or -1 for the race itself.</param>
    /// <returns>How many there are, one more than <paramref name="most"/> when not all are told.</returns>
    public int News(int most, double seconds, Func<int, bool> counts)
    {
        // Places change to and fro while everybody stops, and a fastest lap is old as soon as there is a faster one.
        const double sameStory = 120;
        var told = new List<RaceEvent>(most);
        for (var at = race.Events.LastNumber - 1; at >= BeforeOldest; at--)
        {
            var number = at;
            if (!race.Events.TryNext(ref number, out var next) || next.Kind == RaceEventKind.SessionStarted || race.Now - next.Clock > seconds) break;
            if (NewsOf(next, next.Car == race.Me) is null || !counts(next.Car)) continue;
            if (told.Exists(newer => newer.Kind == next.Kind && (next.Kind == RaceEventKind.ClassBest || (newer.Car == next.Car && newer.Clock - next.Clock < sameStory)))) continue;
            if (told.Count == most) return most + 1;
            told.Add(next);
            Tell(next, $"event_{told.Count}");
        }
        return told.Count;
    }

    private void Tell(in RaceEvent happened, string block)
    {
        var isMine = happened.Car >= 0 && happened.Car == race.Me;
        Sheet.Block(block).Word("what", NewsOf(happened, isMine)!);
        if (isMine) Sheet.Word("who", "me");
        else if (happened.Car >= 0) Identity(happened.Car, withClass: true);
        Put("ago", (float)(race.Now - happened.Clock), FactKind.Seconds);
        switch (happened.Kind)
        {
            case RaceEventKind.PositionGained or RaceEventKind.PositionLost:
                Put("place", happened.Value, FactKind.Place);
                Put("place_before", happened.Before, FactKind.Place);
                break;
            case RaceEventKind.IncidentPoints:
                Put("points", happened.Value, FactKind.Points);
                At("where", happened.Fraction);
                break;
            case RaceEventKind.PersonalBest or RaceEventKind.ClassBest: Put("lap_time", happened.Value, FactKind.LapTime); break;
            case RaceEventKind.PaceSlower or RaceEventKind.PaceFaster: Put("change", MathF.Abs(happened.Value), FactKind.SecondsPerLap, 1); break;
            case RaceEventKind.OffTrack or RaceEventKind.CarStopped: At("where", happened.Fraction); break;
            case RaceEventKind.PitExited when happened.Before >= 2: NewTyres(happened.Car); break;
        }
    }

    /// <summary>What the newest stop of a car has put on it: another kind of tyre is news, the same kind only when we know it.</summary>
    private void NewTyres(int car)
    {
        if (race.Pits[car].Stops is not [.., var stop]) return;
        var (before, after) = (TyreMark.KindOf(stop.TyreBefore), TyreMark.KindOf(stop.TyreAfter));
        if (before != after && after != TyreKind.Unknown) Sheet.Word("changed_to", TyreWord(after)!);
        else if (stop.NewTyres) Sheet.Word("new_tyres", "yes");
    }

    /// <summary>What the PC watches for because the driver asked.</summary>
    public void Orders()
    {
        for (var i = 0; i < race.Orders.Open.Count; i++)
        {
            var order = race.Orders.Open[i];
            Sheet.Block($"reminder_{i + 1}").Word("when", order.When switch
            {
                OrderWhen.EveryLaps => "every_laps", OrderWhen.OnLap => "on_lap", OrderWhen.InLaps => "in_laps", OrderWhen.InMinutes => "in_minutes",
                OrderWhen.GapUnder => "gap_under", OrderWhen.GapOver => "gap_over",
                OrderWhen.FuelUnder => "fuel_under_laps", OrderWhen.RainStarts => "rain_starts", OrderWhen.RivalPits => "rival_pits", OrderWhen.LastLap => "last_lap", OrderWhen.AtTurn => "at_turn", _ => "can_drink",
            });
            Word("about", order.Topic);
            Word("side", order.Side == Side.Unsaid ? null : order.Side.ToString().ToLowerInvariant());
            if (order.Value > 0) Sheet.Setting("value", order.Value.ToString("0.#"));
        }
    }

    /// <summary>What will be known after some more laps, so that nobody calls it impossible.</summary>
    public void NotYet()
    {
        Sheet.Block("not_known_yet");
        if (!HasMe || !Frame.Player.Driving) return;
        if (race.Fuel is { Available: true, PerLap: not > 0 }) Sheet.Word("fuel_per_lap", "needs a clean lap first");
        if (float.IsNaN(race.Pace[race.Me].Now)) Sheet.Word("own_pace", "needs a few clean laps first");
        if (Frame.Sim == Sim.IRacing && !Tread(0).IsKnown) Sheet.Word("tyre_tread", "this game tells it only when the tyres come off at a stop");
        if (race.Driving.Health is { SinceLap: >= 0, Trust: Trust.Unknown }) Sheet.Word("loss_since_the_last_contact", "needs a few clean laps first");
        if (InRace && !race.Finish.Finished && race.Strategy.Plan is null) Sheet.Word("plan", "the strategist needs some clean laps first");
        const string changed = "not measured since the last change of places or stop";
        if (InRace && Leader != race.Me && NextInClass(race.Me, -1) is >= 0 and var ahead && Between(ahead, race.Me) is (float.NaN, 0, _)) Sheet.Word("gap_ahead", changed);
        if (InRace && NextInClass(race.Me, 1) is >= 0 and var behind && Between(behind, race.Me) is (float.NaN, 0, _)) Sheet.Word("gap_behind", changed);
    }

    /// <summary>What this game never tells, so that nobody makes it up.</summary>
    public void NotReported()
    {
        Sheet.Block("tyres").Unknown("pressure");
        if (HasMe && Frame.Sim != Sim.IRacing && !Tread(0).IsKnown) Sheet.Unknown("tread");
        if ((Frame.Known & KnownFacts.BodyDamage) == 0) Sheet.Block("damage").Unknown("body");
        if (race.Weather.Forecast.Count == 0) Sheet.Block("weather").Unknown("forecast");
        Sheet.Block("rivals").Unknown("tread");
        if (Frame.Sim != Sim.LeMansUltimate) Sheet.Unknown("fuel");
    }
}
