using System.Globalization;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Doctor;

/// <param name="Saving">Windows' energy saver, the power plan "Power saver" or the power mode for the best efficiency.</param>
public readonly record struct PowerState(bool OnBattery, bool Saving);

/// <summary>
/// What can go wrong before the race has begun. Every check gets plain facts and answers with one finding or none. It speaks
/// only when it is sure: whoever hears a false alarm twice does not listen the third time.
/// </summary>
public static class Checks
{
    private const long Megabyte = 1 << 20, LeastFree = 1024 * Megabyte;
    private const string OldOverlays = "OverlayApp", CrewChief = "CrewChiefV4";

    /// <summary>Programs that only draw overlays. SimHub, Discord and others with more to do are not here: most people run them without any harm.</summary>
    private static readonly (string Program, string Name)[] OverlayPrograms = [("RacelabApps", "RaceLab"), ("iOverlay", "iOverlay"), ("irdashies", "irDashies"), ("tinypedal", "TinyPedal")];

    /// <summary>All programs that <see cref="OtherPrograms"/> wants to know about, without ".exe".</summary>
    public static IReadOnlyList<string> OtherProgramNames { get; } = [OldOverlays, CrewChief, .. OverlayPrograms.Select(known => known.Program)];

    /// <param name="reason">Why the game tells us nothing, or would not when it is started, in the words of the part that reads it. Empty = nothing known.</param>
    public static Finding? Game(string? reason) => string.IsNullOrEmpty(reason) ? null : new(true, "No data from the game", reason);

    /// <param name="wanted">The driver lets the app switch on iRacing's telemetry file.</param>
    public static Finding? Files(string? reason, bool wanted) => string.IsNullOrEmpty(reason) || !wanted ? null : new(false, "iRacing writes no telemetry files", reason);

    public static Finding? Setup(string? reason) => string.IsNullOrEmpty(reason) ? null : new(false, "iRacing does not show your setup", reason);

    /// <summary>OBS opens a page once, at its own start. When this app was not there yet, the source stays empty, and viewers see the garage.</summary>
    /// <param name="now">What the cover shows, null while nobody has opened it.</param>
    public static Finding? GarageCover(bool wanted, bool obsRuns, bool? now) => !wanted || !obsRuns || now is not null ? null
        : new(true, "Viewers can see your garage", "OBS has not opened the garage cover. Refresh that source in OBS.", "Stream and phone");

    /// <param name="free">Bytes, negative when unknown.</param>
    public static Finding? Drive(string name, long free) => free is < 0 or >= LeastFree ? null
        : new(true, $"Drive {name} is almost full", $"Only {free / Megabyte} MB are left. Make room, otherwise the race cannot be recorded and settings are lost.", "ms-settings:storagesense");

    public static Finding? Power(PowerState power) =>
        power.OnBattery ? new(true, "This PC runs on its battery", "Plug it in. On the battery Windows slows the game down.")
        : power.Saving ? new(true, "Windows saves power", "That slows the game down. Choose another power mode.", "ms-settings:powersleep")
        : null;

    /// <summary>Overlays whose monitor is off or gone. They still appear, but in front of the driver.</summary>
    public static Finding? Monitors(AppSettings settings, IReadOnlyList<Overlay> overlays, IReadOnlyList<Screen> screens, Sim game = Sim.None)
    {
        if (screens.Count == 0) return null;
        var layout = settings.Layouts.Find(layout => layout.Name == settings.FixedLayout);
        var lost = overlays.Where(overlay => settings.Overlay(overlay.Spec, layout, game) is { On: true, Monitor.Length: > 0 } own && screens.All(screen => screen.Id != own.Monitor)).Select(overlay => overlay.Spec.Title).ToList();
        if (lost.Count == 0) return null;
        var one = lost.Count == 1;
        return new(true, "A monitor is not connected", $"{Format.List(lost)} {(one ? "belongs to it and shows" : "belong to it and show")} up on the game's monitor instead. Switch it on, or move {(one ? "the overlay" : "them")}.", "Overlays");
    }

    /// <param name="running">Those of <see cref="OtherProgramNames"/> that run now.</param>
    /// <param name="engineerTalks">Our own engineer speaks in the race.</param>
    public static IEnumerable<Finding?> OtherPrograms(IReadOnlyCollection<string> running, bool engineerTalks)
    {
        if (running.Contains(OldOverlays)) yield return new(true, "The old Overlay Manager is running", "Every overlay is there twice. Close it.");
        var others = OverlayPrograms.Where(known => running.Contains(known.Program)).Select(known => known.Name).ToList();
        if (others.Count > 0) yield return new(false, "More than one overlay program", $"{Format.List(others)} {(others.Count == 1 ? "is" : "are")} running too. Together they are a common cause of stutter.");
        if (engineerTalks && running.Contains(CrewChief)) yield return new(false, "Two voices", "Crew Chief is running too, and both will talk to you. Switch one of them off.", "Engineer");
    }

    /// <param name="missing">The driver's names for controllers that his buttons need and that are not there.</param>
    /// <param name="gameRuns">Before that a wheel is often still switched off, which is nothing to worry about.</param>
    public static Finding? Controllers(IReadOnlyList<string> missing, bool gameRuns) => missing.Count switch
    {
        0 => null,
        1 => new(gameRuns, $"{missing[0]} is not connected", "Some of your buttons need it. Plug it in or switch it on.", "Buttons"),
        _ => new(gameRuns, $"{Format.List(missing)} are not connected", "Some of your buttons need them. Plug them in or switch them on.", "Buttons"),
    };

    /// <summary>What the parts of the app say about themselves: a sign-in that has ended, a key that is missing, a program in the way.</summary>
    /// <param name="parts">All but the one that asks.</param>
    public static IEnumerable<Finding?> Parts(IEnumerable<PartStatus> parts) => parts
        .Where(part => part.Health is Health.Attention or Health.Broken)
        .Select(part => new Finding(true, $"{part.Name}: {(part.Health == Health.Broken ? "not working" : "please look")}", part.Text, part.Page));

    /// <param name="problem">Why sign-ins and keys cannot be read or saved, for the user. Empty = all is well.</param>
    public static Finding? Logins(string problem) => problem.Length == 0 ? null : new(true, "Trouble with your sign-ins", problem);

    /// <param name="problem">Why this user does not have the data that he shares, or wanted to. Empty = all is well.</param>
    /// <param name="ahead">A newer version that somebody else uses with the same data, null when there is none.</param>
    public static IEnumerable<Finding?> SharedData(string problem, Version? ahead)
    {
        if (problem.Length > 0) yield return new(true, "Trouble with the shared data", problem, "General");
        if (ahead is not null) yield return new(false, $"Somebody who shares your settings has version {ahead}", "Update too. An older version loses settings that it does not know.");
    }

    /// <param name="wanted">The driver talks to the engineer or answers his chat by voice.</param>
    public static Finding? Microphone(bool blocked, bool wanted) => !blocked || !wanted ? null
        : new(true, "Windows blocks the microphone", "The engineer cannot hear you. Let desktop apps use the microphone.", "ms-settings:privacy-microphone");

    /// <summary>On the grid: fuel that would be missing at the end of the race, or before the first stop.</summary>
    /// <param name="margin">Laps too many (+) or too few (-) at the finish without a stop.</param>
    public static Finding? Tank(float level, float capacity, float perLap, float margin, bool metric)
    {
        const float lapsToMention = 1.5f;
        if (!(perLap > 0) || !(level >= 0) || !(margin < 0)) return null;
        var missing = -margin * perLap;
        // Written so that an unknown tank counts as one that cannot take more.
        if (level + missing <= capacity) return new(true, "Not enough fuel for the race", $"{Amount(level, metric)} are about {Laps(-margin)} short. With about {Amount(MathF.Ceiling(missing), metric)} more you would not have to stop.");
        var further = (capacity - level) / perLap;
        return further < lapsToMention || float.IsNaN(further) ? null
            : new(false, "The tank is not full", $"{Amount(level, metric)} of {Amount(capacity, metric)}. A full tank takes you about {Laps(further)} further before the first stop.");
    }

    /// <summary>The habit from one series costs twenty seconds in the other.</summary>
    /// <param name="now">iRacing's tag for the rules of the series.</param>
    /// <param name="before">The same of the last race in this car, null when there was none.</param>
    /// <param name="stops">This race cannot be finished without a stop.</param>
    public static Finding? PitRules(string now, string? before, bool stops) => before is null || BothAtOnce(now) == BothAtOnce(before) ? null
        : new(stops, "Other pit rules than last time", BothAtOnce(now)
            ? "Here the tyres are changed while the tank fills. In your last race with this car they came after the fuel."
            : "Here the tank is filled first, then come the tyres. In your last race with this car both happened at once.");

    /// <summary>
    /// The wrong setup is on the car for a race, as far as its name says for certain what it is made for. The finding never says
    /// the name: it may be a bought setup, and findings are also spoken and written into reports.
    /// </summary>
    /// <param name="setup">What the name of its file says.</param>
    /// <param name="rebuilt">See <see cref="PlayerCarInfo.RebuiltIn"/>.</param>
    public static Finding? SetupOnCar(SetupName setup, in WeatherSample weather, string rebuilt = "")
    {
        const string whileYouCan = "Load another one while you can still get into the garage.";
        return MadeFor(setup, weather, rebuilt) switch
        {
            "qualifying" => new(true, "The qualifying setup is on the car", $"This is the race. {whileYouCan}"),
            "wet" => new(true, "The setup for a wet track is on the car", $"The track is dry. {whileYouCan}"),
            "dry" => new(true, "The setup for a dry track is on the car", $"The track is wet. {whileYouCan}"),
            "older" => new(true, "The setup is older than the car", $"The game has changed this car in {DateOnly.ParseExact(rebuilt, "yyyy.MM", CultureInfo.InvariantCulture):MMMM yyyy}. {whileYouCan}"),
            _ => null,
        };
    }

    /// <summary>What it is made for when that is certainly not this race: "qualifying", "wet", "dry", or "older", the car as it was before an update. Else empty.</summary>
    public static string MadeFor(SetupName setup, in WeatherSample weather, string rebuilt)
    {
        const int dry = 1, lightlyWet = 4;
        return setup.Kind == SetupKind.Qualifying ? "qualifying"
            : setup is { Wet: true, Dry: false } && weather is { Wetness: dry, DeclaredWet: false } and not { Rain: > 0 } ? "wet"
            : setup is { Wet: false, Dry: true } && weather.Wetness >= lightlyWet ? "dry"
            : setup.Version.Length > 0 && string.CompareOrdinal(setup.Version, rebuilt) < 0 ? "older" : "";
    }

    private static bool BothAtOnce(string tag) => tag is "IMSA" or "NEC" or "DTM";

    private static string Amount(float litres, bool metric) => metric ? $"{litres:F0} litres" : $"{litres / 3.785412f:F1} gallons";

    private static string Laps(float laps) => MathF.Round(laps) is var whole && whole <= 1 ? "one lap" : $"{whole:F0} laps";
}
