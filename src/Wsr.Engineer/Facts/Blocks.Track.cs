using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>Weather, grip, places on the lap, and how the driver drives them.</summary>
internal sealed partial class Blocks
{
    private static readonly string?[] Wetness = [null, "dry", "mostly dry", "very lightly wet", "lightly wet", "moderately wet", "very wet", "extremely wet"];

    // ---- weather ----

    public void Weather()
    {
        var (weather, trend) = (Frame.Weather, race.Weather);
        Sheet.Block("weather");
        Word("track", weather.Wetness < Wetness.Length ? Wetness[weather.Wetness] : null);
        Word("trend", trend.Track switch { TrackTrend.Drying => "drying", TrackTrend.Steady => "steady", TrackTrend.GettingWetter => "wetter", _ => null });
        if (!float.IsNaN(weather.Rain)) Sheet.Word("rain", trend.Raining ? "yes" : "no");
        if (weather.DeclaredWet) Sheet.Word("declared", "wet");
        Put("air", weather.AirTemp, FactKind.Celsius);
        Put("track", weather.TrackTemp, FactKind.Celsius);
        const float felt = 1.5f;
        if (MathF.Abs(trend.TrackTempChange) >= felt) Sheet.Word("track_temperature", trend.TrackTempChange > 0 ? "rising" : "falling");
        Put("wind", weather.WindSpeed, FactKind.Speed);
        Yes("wind_matters", trend.WindMatters);
        OtherTyres();
        Forecast();
    }

    /// <summary>Which kind of tyre is quicker now, and how well that is known.</summary>
    private void OtherTyres()
    {
        var crossover = race.Weather.Crossover;
        if (!crossover.Active || crossover.Better == TyreKind.Unknown) return;
        if (crossover.Trust != Trust.Measured)
        {
            Word("maybe_tyre", TyreWord(crossover.Better));
            return;
        }
        Word("faster_tyre", TyreWord(crossover.Better));
        Put("faster_by", MathF.Abs(crossover.Gain), FactKind.SecondsPerLap, 1, Trust.Estimated);
        if (crossover.Better == TyreKind.Dry && Frame.Weather.Wetness > 1) StillDamp();
    }

    /// <summary>The longest stretch where slicks still lose, as long as it is only a small part of the lap.</summary>
    private void StillDamp()
    {
        var (all, longest, from) = (0, 0, 0);
        for (int part = 0, run = 0; part < FieldScout.Parts; part++)
        {
            run = race.Weather.IsDamp(part) ? run + 1 : 0;
            if (run > 0) all++;
            if (run > longest) (longest, from) = (run, part - run + 1);
        }
        if (all is > 0 and <= FieldScout.Parts / 4 && race.Track.PlaceAt((from + (longest / 2f)) / FieldScout.Parts) is { Kind: PlaceKind.Turn or PlaceKind.StraightAfterTurn } place) Sheet.Where("damp_where", place);
    }

    /// <summary>When the rain comes, or while it rains when it ends, so that nobody has to read that out of a list. And how far the forecast looks when it does not say.</summary>
    private void Forecast()
    {
        const float likely = 0.5f, dry = 0.2f;
        var (now, trust, age) = (Frame.SessionTime, race.Weather.ForecastTrust, (float)(race.Now - race.Weather.ForecastAt));
        var coming = race.Weather.Forecast.Where(point => point.To > now).ToList();
        if (coming.Count == 0) return;
        var (from, most, covers) = (coming.FindIndex(point => point.Chance >= likely), coming.Max(point => point.Chance), coming[^1].To - now);
        // Dry only when it speaks of the whole rest of the session.
        if (trust != Trust.Old && most < dry && covers >= (double.IsNaN(race.Session.TimeLeft) ? 0 : race.Session.TimeLeft))
        {
            Sheet.Word("forecast", "dry");
            return;
        }
        Put("rain_chance", from >= 0 ? coming[from].Chance : most, FactKind.Share, 0, trust, age);
        if (from >= 0 && !race.Weather.Raining) Minutes("rain_in", coming[from].From);
        else if (from != 0) Minutes("forecast_covers", coming[^1].To);
        else if (coming.FindIndex(point => point.Chance < likely) is > 0 and var end) Minutes("rain_ends_in", coming[end].From);
        else if (coming[^1].HasEnd) Minutes("rain_for_at_least", coming[^1].To);
        else Sheet.Word("rain_end", "not_said");

        void Minutes(string name, double until) => Put(name, (float)Math.Max(0, until - now), FactKind.Minutes, 0, trust, age);
    }

    // ---- places ----

    /// <summary>Where the field has just become slower, the stretch that begins next.</summary>
    public void Grip()
    {
        Sheet.Block("grip");
        var next = -1;
        var stretches = race.Field.Slippery;
        for (var i = 0; i < stretches.Length; i++)
            if (next < 0 || Way(stretches[i].From) < Way(stretches[next].From)) next = i;
        if (next >= 0) Stretch(stretches[next].From, stretches[next].To);
    }

    private void Stretch(float from, float to)
    {
        var (first, last) = (race.Track.PlaceAt(from), race.Track.PlaceAt(to));
        if (first.Kind == PlaceKind.Unknown || last.Kind == PlaceKind.Unknown) return;
        // The same corner twice is one place.
        if (first.Kind != PlaceKind.Share && first with { Fraction = 0 } == last with { Fraction = 0 }) At("where", first);
        else
        {
            At("from_where", first);
            At("to_where", last);
        }
    }

    /// <summary>How far it is to a place, as a share of the lap.</summary>
    private float Way(float to)
    {
        var way = HasMe && Mine.InWorld ? to - Mine.LapFraction : to;
        return way - MathF.Floor(way);
    }

    /// <summary>The next place of the lap that catches many drivers.</summary>
    public void Trap()
    {
        Sheet.Block("trap");
        var next = float.NaN;
        foreach (ref readonly var trap in race.Field.Traps)
            if (float.IsNaN(next) || Way(trap.Fraction) < Way(next)) next = trap.Fraction;
        At("where", next);
    }

    /// <summary>For the picture: where many leave the track, and while a faster class comes, where being passed costs least.</summary>
    public void PlacesToKnow()
    {
        if (race.Field.Traps.Length > 0)
        {
            Trap();
            Sheet.Word("why", "many cars leave the track there");
        }
        if (!IsOn || race.Traffic.FasterBehind is not [{ MeetsIn: >= 0 }, ..]) return;
        Cheap();
        if (Sheet.Facts is [.., { Path: "cheap.where" }]) Sheet.Word("why", "being passed costs him least there");
    }

    /// <summary>Where the sun stands in the driver's eyes when he brakes: low, and in the direction he drives.</summary>
    public void Sun()
    {
        const float low = 12 * (MathF.PI / 180), ahead = 20 * (MathF.PI / 180);
        var weather = Frame.Weather;
        Sheet.Block("sun");
        if (!(weather.SunHeight > 0) || !(weather.SunHeight < low)) return;
        foreach (var corner in race.Track.Corners)
        {
            var off = race.Track.DirectionAt(corner.BrakingStart) - weather.SunFrom;
            if (float.IsNaN(off) || MathF.Abs(off - (MathF.Round(off / MathF.Tau) * MathF.Tau)) >= ahead) continue;
            At("where", corner.Apex);
            return;
        }
    }

    public void Wind()
    {
        Sheet.Block("wind");
        if (Tailwind(race) is { } corner) At("where", corner.Apex);
    }

    /// <summary>The fastest braking zone into which a strong wind blows from behind: there the wings lose most, and the car arrives faster over the ground. Null when there is none that has a name.</summary>
    internal static Corner? Tailwind(RaceState race)
    {
        const float felt = 5, bit = 0.004f;     // m/s, and a share of the lap
        if (!race.Weather.WindMatters || race.Me < 0) return null;
        var (worst, shortest, wind) = ((Corner?)null, float.PositiveInfinity, race.Frame.Weather);
        foreach (var corner in race.Track.Corners)
        {
            var behind = -wind.WindSpeed * MathF.Cos(wind.WindFrom - race.Track.DirectionAt(corner.BrakingStart));
            var seconds = race.Curves.Seconds(race.Me, corner.BrakingStart - bit, corner.BrakingStart).Value;
            // "At thirty percent of the lap" helps nobody at the wheel.
            if (corner.Slows && behind >= felt && seconds < shortest && race.Track.PlaceAt(corner.Apex).Kind is PlaceKind.Turn or PlaceKind.StraightAfterTurn) (worst, shortest) = (corner, seconds);
        }
        return worst;
    }

    // ---- driving ----

    /// <summary>What he calls corners himself, so that a brain knows what "Karussell" is when he says it.</summary>
    public void CornerNames()
    {
        const int most = 400;
        var names = string.Join(", ", race.Track.Corners.Where(corner => corner.Own.Length > 0 && corner.Called == corner.Own).Select(corner => corner.Official > 0 ? $"{corner.Own} = turn {corner.Official}" : corner.Own));
        if (names.Length > 0) Sheet.Block("corners").Read("his_names_for_them", names, most);
    }

    /// <summary>A corner in which the driver loses against his own best pass, the worst one first.</summary>
    /// <param name="corner">Our own number of the corner, 0 = the worst.</param>
    public void Corner(int corner = 0)
    {
        const float worthIt = 0.1f;
        Sheet.Block("corner");
        CornerSummary? found = null;
        foreach (var known in race.Driving.Corners)
            if (corner > 0 ? known.Corner == corner : known.TypicalLoss >= worthIt && !(known.TypicalLoss <= found?.TypicalLoss)) found = known;
        if (found is null) return;
        At("where", PlaceOf(found.Corner));
        Put("lost", found.TypicalLoss, FactKind.Seconds, 1);
        if (race.Driving.BestAndUsual(found.Corner) is var (best, usual)) WhatHeDoesBetterAtHisBest(best, usual);
    }

    /// <summary>The first thing in the corner that is another one in his own best pass: he has done it already, so he can.</summary>
    private void WhatHeDoesBetterAtHisBest(CornerPass best, CornerPass usual)
    {
        const float step = 5, most = 15, slower = 1, laterOnThrottle = 8;
        var later = MathF.Min(most, MathF.Floor((usual.BrakePoint - best.BrakePoint) / step) * step);
        if (later >= step) Put("brake_later", later, FactKind.Metres);
        else if (best.ApexSpeed - usual.ApexSpeed >= slower) Sheet.Word("phase", "middle");
        else if (usual.ThrottlePoint - best.ThrottlePoint >= laterOnThrottle) Sheet.Word("phase", "exit");
    }
}
