using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TrackTrend : sbyte { Unknown = -2, Drying = -1, Steady = 0, GettingWetter = 1 }

/// <summary>Is it time for the other kind of tyre? Built from what every car of every class loses against its own dry pace.</summary>
public readonly record struct Crossover
{
    /// <summary>There are cars on both kinds, or the track changes: the question is real.</summary>
    public bool Active { get; init; }
    /// <summary>The kind that is faster now, Unknown when too close to call or when only one car says so.</summary>
    public TyreKind Better { get; init; }
    /// <summary>Seconds per lap the other kind would bring the player, negative when it would cost.</summary>
    public float Gain { get; init; }
    /// <summary>Change of <see cref="Gain"/> per lap.</summary>
    public float GainTrend { get; init; }
    /// <summary>Cars on the other kind that this rests on, and their laps. 0 = nobody has tried it: worked out from what such tyres usually cost.</summary>
    public int Cars { get; init; }
    public int Laps { get; init; }
    /// <summary>Measured with three cars, or two cars for two laps each. Estimated with fewer and outside of races: not proven.</summary>
    public Trust Trust { get; init; }
}

/// <summary>A piece of a rain forecast. iRacing gives apps none: then it is what the driver read aloud.</summary>
/// <param name="From">Session time.</param>
/// <param name="Chance">0..1.</param>
/// <param name="Rain">Expected strength 0..1, NaN when unknown.</param>
public readonly record struct RainPoint(double From, double To, float Chance, float Rain, bool FromDriver)
{
    /// <summary>Seconds a period of rain is taken to last when the driver has said no end.</summary>
    public const double Assumed = 1800;

    /// <summary>False when nobody has said when it ends: whoever speaks of it must not make one up.</summary>
    public bool HasEnd => !FromDriver || Math.Abs(To - From - Assumed) > 0.5;
}

/// <summary>
/// What the weather does and what it means for the tyres. A driver on wets feels nothing of a drying track: his lap times stay
/// the same. So every car is a test driver. Each is compared only with itself: how it stood against the field on the same
/// tyres before, and how it stands now. All paces are natural logarithms: differences are shares of a lap, and cars, classes
/// and the reference they are measured with drop out.
/// </summary>
public sealed partial class WeatherTrend : RaceModule
{
    /// <summary>Seconds.</summary>
    private const double LookEvery = 5, AMoment = 5, TwoLooks = 10, OneMinute = 60, FourMinutes = 240, TenMinutes = 600, HalfAnHour = 1800;
    private const float StrongWind = 8, CalmerWind = 7;
    private const float RainLikely = 0.5f;
    /// <summary>
    /// Share of the game's reference lap. In steady rain it goes up and down by less than that all the time: in a recorded race "the track is getting wetter"
    /// was told for a tenth of a percent, and nothing changed for the rest of the evening. Roads that really dried became one to seven percent faster.
    /// </summary>
    private const float RealChange = 0.002f;

    private double _nextLook, _wetterAt, _drierAt;
    private Steady<bool> _rain;
    private Steady<byte> _wetness;
    private Steady<int> _track;
    /// <summary>The lowest and the highest reference lap since it has turned round, and where it has gone since then: 1 = slower, -1 = faster, 0 = nowhere yet.</summary>
    private float _lowest, _highest;
    private int _way;
    private bool _forecastWrong;
    private RaceInfo? _rubberOf;
    private (int Session, float Level) _rubberFor;

    public WeatherTrend(RaceState race) : base(race) => Reset();

    public TrackTrend Track { get; private set; } = TrackTrend.Unknown;
    /// <summary>Change of the track temperature over the last ten minutes, NaN when unknown.</summary>
    public float TrackTempChange { get; private set; } = float.NaN;
    public bool Raining => _rain.Value;

    /// <summary>In order of time, empty when there is none.</summary>
    public IReadOnlyList<RainPoint> Forecast { get; private set; } = [];
    /// <summary>Our clock when the forecast was taken.</summary>
    public double ForecastAt { get; private set; } = double.NaN;

    /// <summary>Estimated as long as it holds. Old when the sky has proved it wrong, or half an hour after the driver read it. Unknown when there is none.</summary>
    public Trust ForecastTrust => Forecast.Count == 0 ? Trust.Unknown : _forecastWrong || (Forecast[0].FromDriver && Race.Now - ForecastAt > HalfAnHour) ? Trust.Old : Trust.Estimated;

    /// <summary>Seconds until the forecast has rain at 50% or more, 0 when it should rain now, NaN when it has none.</summary>
    public float RainIn
    {
        get
        {
            for (var i = 0; i < Forecast.Count; i++)
                if (Forecast[i].Chance >= RainLikely && Forecast[i].To > Frame.SessionTime) return (float)Math.Max(0, Forecast[i].From - Frame.SessionTime);
            return float.NaN;
        }
    }

    /// <summary>A new forecast replaces the old one. On the race thread.</summary>
    public void Take(IReadOnlyList<RainPoint> forecast) => (Forecast, ForecastAt, _forecastWrong) = (forecast, Race.Now, false);

    /// <summary>Wind along the car in m/s: positive = headwind. NaN when the game has no wind.</summary>
    public float HeadWind { get; private set; } = float.NaN;
    /// <summary>Wind across the car in m/s: positive = pushes to the right.</summary>
    public float SideWind { get; private set; } = float.NaN;
    /// <summary>Strong enough to change braking points or balance: about 30 km/h.</summary>
    public bool WindMatters { get; private set; }

    /// <summary>Rubber on the track in the game's words, empty when unknown.</summary>
    public string Rubber { get; private set; } = "";

    public override void Reset()
    {
        ForgetField();
        (_nextLook, _wetterAt, _drierAt) = (0, double.NaN, double.NaN);
        (_rain, _wetness, _track, _lowest, _highest, _way) = (default, default, default, float.NaN, float.NaN, 0);
        _forecastWrong = WindMatters = false;
        (_rubberOf, Rubber, Track) = (null, "", TrackTrend.Unknown);
        TrackTempChange = HeadWind = SideWind = float.NaN;
        (Forecast, ForecastAt) = ([], double.NaN);
    }

    public override void Update()
    {
        var weather = Frame.Weather;
        FeelWind(weather);
        NameRubber(weather.Rubber);
        var rain = weather.Rain > (Raining ? 0.001f : 0.01f);
        // A shower comes and goes: it has stopped only after a minute without a drop.
        if (!float.IsNaN(weather.Rain) && _rain.Take(rain, Race.Now, rain ? AMoment : OneMinute, out _)) Race.Events.Add(rain ? RaceEventKind.RainStarted : RaceEventKind.RainStopped);
        if (weather.Wetness > 0 && _wetness.Take(weather.Wetness, Race.Now, AMoment, out var before))
            (_wetterAt, _drierAt) = weather.Wetness > before ? (Race.Now, double.NaN) : (double.NaN, Race.Now);
        // After the flag everybody rolls home: that says nothing about the track.
        if (Race.Now < _nextLook || Race.Session.Phase >= SessionPhase.Checkered) return;
        _nextLook = Race.Now + LookEvery;
        Look(weather);
    }

    private void FeelWind(in WeatherSample weather)
    {
        var from = weather.WindFrom - Frame.Player.Heading;
        (HeadWind, SideWind) = (weather.WindSpeed * MathF.Cos(from), -weather.WindSpeed * MathF.Sin(from));
        WindMatters = weather.WindSpeed > (WindMatters ? CalmerWind : StrongWind);
    }

    /// <summary>iRacing tells it once per session of the event; "carry over" only says that it is still what it was before. LMU has five steps.</summary>
    private void NameRubber(float level)
    {
        if (ReferenceEquals(_rubberOf, Info) && _rubberFor.Session == Frame.SessionIndex && _rubberFor.Level.Equals(level)) return;
        (_rubberOf, _rubberFor) = (Info, (Frame.SessionIndex, level));
        if (!float.IsNaN(level))
        {
            Rubber = level switch { < 0.125f => "green", < 0.375f => "low", < 0.625f => "medium", < 0.875f => "high", _ => "saturated" };
            return;
        }
        Rubber = "";
        for (var session = Math.Min(Frame.SessionIndex, Info.Sessions.Count - 1); session >= 0; session--)
        {
            if (!Info.RubberText.TryGetValue(session, out var text) || text.Length == 0) continue;
            var carried = text.EndsWith("carry over", StringComparison.OrdinalIgnoreCase);
            if (Rubber.Length == 0 || !carried) Rubber = text.Replace("usage", "", StringComparison.OrdinalIgnoreCase).Replace("carry over", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (!carried) return;
        }
    }

    /// <summary>Every few seconds: what does the field say?</summary>
    private void Look(in WeatherSample weather)
    {
        var now = LookAtField(weather);
        TrackTempChange = weather.TrackTemp - Ago(TenMinutes).TrackTemp;
        FollowReference(now.Reference);
        var trend = TrendOf(now, weather);
        // The first word counts at once, another one when it has held for a minute. When the game itself measures the water two looks are enough, but not for "it is over": a road dries ever more slowly.
        _track.Take((int)trend, Race.Now, Track == TrackTrend.Unknown ? 0 : trend == TrackTrend.Steady || float.IsNaN(now.Reference) ? OneMinute : TwoLooks, out _);
        Track = (TrackTrend)_track.Value;
        Compare(weather);
        FindDampParts(now, weather);
        if (!_forecastWrong) _forecastWrong = IsForecastWrong();
    }

    /// <summary>It has turned round when it is clearly above its lowest or below its highest value since the last time.</summary>
    private void FollowReference(float reference)
    {
        if (float.IsNaN(reference)) return;
        (_lowest, _highest) = (float.MinNumber(_lowest, reference), float.MaxNumber(_highest, reference));
        if (_way <= 0 && reference > _lowest * (1 + RealChange)) (_way, _highest) = (1, reference);
        else if (_way >= 0 && reference < _highest * (1 - RealChange)) (_way, _lowest) = (-1, reference);
    }

    /// <summary>
    /// The game's reference lap, its steps, and the pace of the larger group on the same tyres against four minutes ago. A step
    /// counts for ten minutes. Water that nobody adds to dries up: without rain a step down counts until the next one, or until
    /// the field on dry tyres does not get faster any more.
    /// </summary>
    private TrackTrend TrendOf(in Moment now, in WeatherSample weather)
    {
        const float clearly = 0.02f, hardly = 0.01f, moves = 0.0004f, stillMoves = 0.0002f;
        const double justNow = 90;
        var before = Ago(FourMinutes);
        // iRacing makes its reference lap slower with the water on the track, long before the next step. On a dry track it stands still to the last digit, so a short look back is enough: in
        // recorded showers it knew a minute sooner than with a long one that it got wetter, and did not go on saying "drying" when the rain had begun again.
        var reference = (now.Reference / Ago(justNow).Reference) - 1;
        if (_way > 0 && now.Reference >= _highest && reference > (Track == TrackTrend.GettingWetter ? stillMoves : moves)) return TrackTrend.GettingWetter;
        // In the crowd of the first laps everybody is slow.
        var enough = Race.Session is { IsRace: true, TimeGone: < 2 * FourMinutes } ? int.MaxValue : 5;
        var (onDry, onWet) = (Math.Min(now.DryCars, before.DryCars) >= enough, Math.Min(now.WetCars, before.WetCars) >= enough);
        var slower = onDry ? now.Dry - before.Dry : onWet ? now.Wet - before.Wet : float.NaN;
        if (weather.Wetness == 0 && float.IsNaN(slower)) return TrackTrend.Unknown;
        if (weather.Wetness == 1 && !Raining) return TrackTrend.Steady;
        if (_way < 0 && now.Reference <= _lowest && reference < -(Track == TrackTrend.Drying ? stillMoves : moves)) return TrackTrend.Drying;
        // Its last step says nothing any more when the reference lap has turned round since.
        if ((_way >= 0 && Race.Now - _wetterAt < TenMinutes) || slower > (Track == TrackTrend.GettingWetter ? hardly : clearly)) return TrackTrend.GettingWetter;
        if (slower < (Track == TrackTrend.Drying ? -hardly : -clearly)) return TrackTrend.Drying;
        if (_way <= 0 && Race.Now - _drierAt < (Raining ? TenMinutes : double.PositiveInfinity) && !(onDry && MathF.Abs(slower) < hardly)) return TrackTrend.Drying;
        return double.IsNaN(before.At) ? TrackTrend.Unknown : TrackTrend.Steady;
    }

    /// <summary>It should have rained for ten minutes and has not, or the other way round.</summary>
    private bool IsForecastWrong()
    {
        for (var i = 0; i < Forecast.Count; i++)
            if (Frame.SessionTime > Forecast[i].From + TenMinutes && Frame.SessionTime < Forecast[i].To) return Raining ? Forecast[i].Chance == 0 : Forecast[i].Chance > RainLikely && _wetness.Value <= 1;
        return false;
    }
}
