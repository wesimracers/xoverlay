using System.Diagnostics;
using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// Asks the page that LMU serves on this PC for the two things its memory does not tell: the weather planned for the session
/// and how long the crew needs. Two questions per session at most, only while the driver is in the garage, only when he
/// switched it on, and never anything else: some other addresses of that page crash the game or talk to its makers' servers.
/// An answer that is late, broken or missing costs nothing but the forecast.
/// </summary>
/// <param name="now">Our own steady clock in seconds.</param>
public sealed class LmuPage(IWeb web, Func<double> now)
{
    // The number, not "localhost": the game does not listen to the newer kind of address, and trying that first costs two seconds.
    private const string Home = "http://127.0.0.1:6397", WeatherPath = "/rest/sessions/weather", StopsPath = "/rest/garage/UIScreen/RepairAndRefuel";
    private const int LargestAnswer = 256 * 1024, SlowAnswersAllowed = 2;
    /// <summary>While a session loads the page does not answer, or not yet with the right numbers.</summary>
    private const double SettleSeconds = 10, GarageSeconds = 2, Pause = 1, Slow = 0.5;
    /// <summary>Between two sessions the game shows menus and loads. After a longer break it is another evening.</summary>
    private const double LongestBreak = 600;
    private static readonly string[] Points = ["START", "NODE_25", "NODE_50", "NODE_75", "FINISH"];

    private readonly WeatherPlan?[] _plans = new WeatherPlan?[3];
    private PitTimes? _stops;
    /// <summary>The car these times belong to, and the one the question on its way is about.</summary>
    private string _stopsOf = "", _askedFor = "";
    private Task<Answer>? _question;
    private int _slow, _session;
    /// <summary>In this session. Each question is asked once, whatever comes of it.</summary>
    private bool _askedWeather, _askedStops;
    private double _since, _garageSince = double.NaN, _next, _lastLook = double.NegativeInfinity;
    private volatile bool _on, _works;
    private volatile string _state = "";

    /// <summary>An answer that takes longer is no answer.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The question that is on its way, null when there is none.</summary>
    internal Task? Question => _question;

    /// <summary>The driver's switch. Any thread.</summary>
    public bool On
    {
        get => _on;
        set => _on = value;
    }

    /// <summary>One sentence for the settings, empty while there is nothing to say. Any thread.</summary>
    public string State => _state;

    /// <summary>It has answered with something useful. Any thread.</summary>
    public bool Works => _works;

    /// <summary>For the session that is running. The warm-up has none.</summary>
    internal WeatherPlan? Plan { get; private set; }

    /// <summary>For the player's car.</summary>
    internal PitTimes? Stops { get; private set; }

    /// <summary>
    /// Another part of the weekend, or another event. The plan is fixed for a whole weekend: what was read in practice serves
    /// the race too, and nothing is asked twice.
    /// </summary>
    internal void Begin(bool sameEvent)
    {
        // The game can change number and clock of the session one after the other: that is still the same loading.
        if ((!sameEvent && now() - _since > SettleSeconds) || now() - _lastLook > LongestBreak)
        {
            Array.Clear(_plans);
            _stops = null;
        }
        _session++;
        (_askedWeather, _askedStops, _since, _garageSince) = (false, false, now(), double.NaN);
    }

    /// <summary>Called with every timing table, on the race thread. Never waits. True when there is something new to know.</summary>
    /// <param name="part">The session's place in the weekend, see <see cref="PartOf"/>.</param>
    /// <param name="inGarage">The driver looks at the garage screens and the car stands.</param>
    internal bool Look(int part, bool inGarage, string car)
    {
        _lastLook = now();
        if (_question is { IsCompleted: true }) Take(part);
        _garageSince = !inGarage ? double.NaN : double.IsNaN(_garageSince) ? now() : _garageSince;
        if (_on && _question is null && _slow < SlowAnswersAllowed && now() - _garageSince > GarageSeconds && now() > Math.Max(_since + SettleSeconds, _next))
        {
            // In the warm-up the race is the next to come.
            var hasPlan = _plans[part < 0 ? Race : part] is not null;
            if (!hasPlan && !_askedWeather) Ask(WeatherPath, car, out _askedWeather);
            else if (!_askedStops && (!hasPlan || _stops is null || _stopsOf != car)) Ask(StopsPath, car, out _askedStops);
        }
        var (plan, stops) = (part < 0 ? null : _plans[part], _stopsOf == car ? _stops : null);
        if (ReferenceEquals(plan, Plan) && ReferenceEquals(stops, Stops)) return false;
        (Plan, Stops) = (plan, stops);
        return true;
    }

    private const int Race = 2;

    /// <summary>0 practice, 1 qualifying, 2 race, -1 warm-up.</summary>
    internal static int PartOf(int sessionNumber) => sessionNumber switch { < 5 => 0, < 9 => 1, 9 => -1, _ => Race };

    private void Ask(string path, string car, out bool asked)
    {
        (asked, _askedFor) = (true, car);
        var session = _session;
        _question = Task.Run(() => AskAsync(path, session));
    }

    private void Take(int part)
    {
        var answer = _question!.Result;
        (_question, _next) = (null, now() + Pause);
        if (answer.Seconds > Slow) _slow++;
        if (answer.Session == _session)
        {
            if (answer.Weekend is { } weekend) weekend.CopyTo(_plans, 0);
            if (part >= 0) _plans[part] ??= answer.Plan;
            if (answer.Stops is { } stops) (_stops, _stopsOf) = (stops, _askedFor);
            var (hasPlan, hasTimes) = (_plans[part < 0 ? Race : part] is not null, _stops is not null);
            _works = hasPlan || hasTimes;
            _state = (hasPlan, hasTimes) switch
            {
                (true, true) => $"Forecast and pit times read at {DateTime.Now:HH:mm}.",
                (true, false) => $"Forecast read at {DateTime.Now:HH:mm}, no pit times.",
                (false, true) => $"Pit times read at {DateTime.Now:HH:mm}, no forecast.",
                _ => "LMU gave no forecast and no pit times.",
            };
        }
        if (_slow < SlowAnswersAllowed) return;
        Log.Warn("LMU's page answers too slowly and is left alone until the next start");
        (_works, _state) = (false, "LMU was too slow. Off until the next start.");
    }

    /// <param name="Seconds">How long the page took.</param>
    private sealed record Answer(int Session, double Seconds)
    {
        public WeatherPlan?[]? Weekend { get; init; }
        public WeatherPlan? Plan { get; init; }
        public PitTimes? Stops { get; init; }
    }

    /// <summary>Never throws: whatever goes wrong here is an answer without content.</summary>
    private async Task<Answer> AskAsync(string path, int session)
    {
        var started = Stopwatch.GetTimestamp();
        using var stop = new CancellationTokenSource(Patience);
        try
        {
            using var reply = await web.SendAsync(WebCall.Get(Home + path) with { Patience = Patience }, stop.Token).ConfigureAwait(false);
            // 404 and 503: no session is loaded yet.
            if (!reply.Good) return new Answer(session, 0);
            var body = await reply.ReadAllAsync(stop.Token, LargestAnswer).ConfigureAwait(false);
            var seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
            using var json = JsonDocument.Parse(body);
            return path == WeatherPath
                ? new Answer(session, seconds) { Weekend = ReadWeekend(json.RootElement) }
                : new Answer(session, seconds) { Plan = ReadPlan(json.RootElement), Stops = ReadStops(json.RootElement) };
        }
        catch (Exception error)
        {
            Log.Warn($"LMU's page did not answer {path}: {error.GetType().Name}");
            return new Answer(session, Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }

    /// <summary>All three parts of the weekend, null when none of them makes sense.</summary>
    private static WeatherPlan?[]? ReadWeekend(JsonElement root)
    {
        WeatherPlan?[] parts = [ReadPart(root, "PRACTICE"), ReadPart(root, "QUALIFY"), ReadPart(root, "RACE")];
        return Array.TrueForAll(parts, part => part is null) ? null : parts;
    }

    private static WeatherPlan? ReadPart(JsonElement root, string name)
    {
        return Get(root, name) is { } part ? Collect(i => (At("WNV_RAIN_CHANCE", i), At("WNV_SKY", i), At("WNV_TEMPERATURE", i))) : null;

        double At(string value, int i) => Get(part, Points[i]) is { } point && Get(point, value) is { } entry ? Number(entry, "currentValue") : double.NaN;
    }

    /// <summary>The pit menu's answer carries the plan of the running session too, as columns.</summary>
    private static WeatherPlan? ReadPlan(JsonElement root)
    {
        return Get(root, "weatherForecast") is { } forecast && Get(forecast, "nodes") is { } nodes ? Collect(i => (At("RainChance", i), At("Sky", i), At("Temperature", i))) : null;

        double At(string name, int i) =>
            Get(nodes, name) is { ValueKind: JsonValueKind.Array } column && i < column.GetArrayLength() && column[i].ValueKind == JsonValueKind.Number ? column[i].GetDouble() : double.NaN;
    }

    /// <summary>All five points must make sense, or there is no plan. The temperature is only asked to be sure that these are weather numbers.</summary>
    private static WeatherPlan? Collect(Func<int, (double Chance, double Sky, double Air)> point)
    {
        var plan = new WeatherPlan(new float[WeatherPlan.Points], new byte[WeatherPlan.Points]);
        for (var i = 0; i < WeatherPlan.Points; i++)
        {
            var (chance, sky, air) = point(i);
            if (chance is not (>= 0 and <= 100) || sky is not (>= 0 and <= 10) || air is not (>= -30 and <= 60)) return null;
            (plan.Chances[i], plan.Skies[i]) = ((float)chance / 100, (byte)sky);
        }
        return plan;
    }

    private static PitTimes? ReadStops(JsonElement root)
    {
        if (Get(root, "pitStopTimes") is not { } block || Get(block, "times") is not { } times) return null;
        var stops = new PitTimes
        {
            TwoTyres = Of("TwoTireChange"), FourTyres = Of("FourTireChange"), LitresPerSecond = Of("FuelFillRate"), FuelHose = Of("FuelInsert") + Of("FuelRemove"),
            EnergyPerSecond = Of("virtualEnergyFillRate") is > 0 and var rate ? rate : float.NaN, EnergyHose = Of("virtualEnergyInsert") + Of("virtualEnergyRemove"), DriverChange = Of("DriverChange"), Brakes = Of("BrakeChange"),
            RepairBody = Of("FixAeroDamage"), RepairAll = Of("FixAllDamage"), TyresBesideFuel = Of("TireTimeConcurrent") > 0,
            FuelDelay = Of("FuelRandomDelay"), TyreDelay = Of("RandomTireDelay"), RepairDelay = Of("FixRandomDelay"),
        };
        return stops is { TwoTyres: >= 0 and < 300, FourTyres: > 0 and < 300, LitresPerSecond: > 0.1f and < 50, FuelHose: >= 0 and < 60 } ? stops : null;

        float Of(string name) => (float)Number(times, name);
    }

    private static JsonElement? Get(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var found) ? found : null;

    private static double Number(JsonElement parent, string name) => Get(parent, name) is { ValueKind: JsonValueKind.Number } found ? found.GetDouble() : double.NaN;
}
