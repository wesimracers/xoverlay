using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>A setup that the game itself offers for a car, as it was when he had it on.</summary>
/// <param name="Name">"ringmeister", without the ending of the file.</param>
/// <param name="Build">Version of the game: they change these setups with their updates.</param>
internal sealed record GameSetup(string Name, string Build, DateTimeOffset Seen, SetupSheet Sheet);

internal sealed record GameSetupDocument : KnowledgeDocument
{
    public string CarName { get; set; } = "";
    /// <summary>The newest of each name.</summary>
    public IReadOnlyList<GameSetup> Setups { get; set; } = [];
}

internal sealed record GameSetupCars : KnowledgeDocument
{
    public IReadOnlyList<string> Cars { get; set; } = [];
    /// <summary>His old telemetry files have been looked through for them.</summary>
    public bool FilesAreRead { get; set; }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true)]
[JsonSerializable(typeof(GameSetupDocument))]
[JsonSerializable(typeof(GameSetupCars))]
internal sealed partial class GameSetupJson : JsonSerializerContext;

/// <param name="Id">See <see cref="SettingFacts.Id"/>.</param>
public readonly record struct GameSetupValue(string Id, string Name, string Value);

/// <param name="Class">"GT3", empty when nobody knows.</param>
/// <param name="IsOlder">Seen with an older version of the game than the newest one of all: it may be another one now.</param>
public sealed record GameSetupRow(string Car, string Class, string Setup, string Build, DateTimeOffset Seen, bool IsOlder, IReadOnlyList<GameSetupValue> Values);

/// <summary>
/// "Which cars have traction control 3 in ringmeister?" The game packs its own setups into the files of its cars and shows the values only of the one that is on the car. So every one that he loads is kept here with its
/// values and the version of the game, and can be put beside those of all other cars, also before a race and without a game. They are the game's own: nothing in them is bought. Any thread.
/// </summary>
public sealed class GameSetups(IKnowledge knowledge, ICarLibrary cars)
{
    /// <summary>What drivers ask for first: what is turned in the car, and the wing.</summary>
    public static readonly string[] Usual = ["traction-control", "traction-control-gain", "abs", "brake-bias", "rear-wing"];
    private const string Topic = "game-setups", CarsTopic = "game-setup-cars";
    private static readonly Dictionary<string, string> Said = new() { ["tc"] = "traction control", ["tc1"] = "traction control", ["tcs"] = "traction control", ["tc2"] = "traction control gain", ["bias"] = "brake bias", ["bb"] = "brake bias", ["arb"] = "anti-roll bar", ["wing"] = "rear wing" };
    private readonly Lock _use = new();
    private readonly Dictionary<(Sim, string), GameSetupDocument> _known = [];
    private readonly Dictionary<Sim, GameSetupCars> _cars = [];

    /// <summary>Another one after every change.</summary>
    public object News { get; private set; } = new();

    public bool FilesAreRead => CarsOf(Sim.IRacing).FilesAreRead;

    /// <summary>All of his old files have been looked at.</summary>
    public void HaveReadFiles()
    {
        lock (_use) Save(Sim.IRacing, CarsOf(Sim.IRacing) with { FilesAreRead = true });
    }

    /// <param name="info">With one of the game's own setups on the car that nobody has changed. Everything else is left alone.</param>
    public void Keep(RaceInfo info, DateTimeOffset at)
    {
        if (!IsOwn(info) || info.Setup is not { } sheet || !SetupReader.StandsOnItsWheels(sheet)) return;
        var (sim, car, name) = (info.Sim, info.PlayerCar.Path, NameOf(sheet.Name));
        lock (_use)
        {
            var known = Of(sim, car);
            // One of an older evening does not take the place of a newer one.
            if (known.Setups.FirstOrDefault(setup => setup.Name == name) is { } before && (before.Seen >= at || (before.Build == info.GameBuild && SetupReader.PrintOf(before.Sheet) == SetupReader.PrintOf(sheet)))) return;
            var now = known with { CarName = info.PlayerCar.Name.Length > 0 ? info.PlayerCar.Name : car, Setups = [.. known.Setups.Where(setup => setup.Name != name).Append(new GameSetup(name, info.GameBuild, at, sheet with { CarPath = car }))], GameBuild = info.GameBuild };
            _known[(sim, car)] = now;
            knowledge.Save(new KnowledgeKey(Topic, sim, Car: car), now, GameSetupJson.Default.GameSetupDocument);
            if (CarsOf(sim) is var all && !all.Cars.Contains(car)) Save(sim, all with { Cars = [.. all.Cars, car] });
            News = new object();
        }
    }

    /// <summary>It came with the game, and he has not turned anything in it.</summary>
    internal static bool IsOwn(RaceInfo info) =>
        info.PlayerCar is { Path.Length: > 0, SetupModified: false } && info.Setup is { Origin: SetupOrigin.Game or SetupOrigin.Series, Values.Count: > 0, Name.Length: > 0 } && !info.Setup.Name.AsSpan().ContainsAny('/', '\\');

    /// <summary>The names of them and in how many cars each is known, the most common first.</summary>
    public IReadOnlyList<(string Name, int Cars)> Names(Sim sim = Sim.IRacing)
    {
        lock (_use) return [.. CarsOf(sim).Cars.SelectMany(car => Of(sim, car).Setups.Select(static setup => setup.Name)).CountBy(static name => name).OrderByDescending(static name => name.Value).ThenBy(static name => name.Key, StringComparer.Ordinal).Select(static name => (name.Key, name.Value))];
    }

    /// <summary>One line for each car that is known with it.</summary>
    /// <param name="setup">Name or a part of it, empty = all of them.</param>
    /// <param name="setting">What he wants to see, in his words or ours: "TC", "rear wing". Empty = <see cref="Usual"/>.</param>
    /// <param name="car">Name of a car or a class, or a part of it. Empty = all.</param>
    public IReadOnlyList<GameSetupRow> Table(string setup = "", string setting = "", string car = "", Sim sim = Sim.IRacing)
    {
        var (wanted, asked, of) = (Words(NameOf(setup)), InOurWords(setting), Words(car));
        var rows = new List<GameSetupRow>();
        lock (_use)
        {
            foreach (var path in CarsOf(sim).Cars)
            {
                var known = Of(sim, path);
                var facts = cars.Find(path);
                var (name, group) = (facts?.Name ?? known.CarName, facts?.Class ?? "");
                if (of.Length > 0 && !Fits(of, $"{name} {known.CarName} {group} {path}")) continue;
                foreach (var one in known.Setups.Where(one => wanted.Length == 0 || Fits(wanted, one.Name)))
                    rows.Add(new GameSetupRow(name, group, one.Name, one.Build, one.Seen, false, ValuesOf(one.Sheet, asked)));
            }
        }
        // The whole name before a part of it: "fixed" is not "daytona fixed".
        if (wanted.Length > 0 && rows.Exists(row => Words(row.Setup).SequenceEqual(wanted))) rows.RemoveAll(row => !Words(row.Setup).SequenceEqual(wanted));
        var newest = rows.Select(static row => row.Build).Max(StringComparer.Ordinal) ?? "";
        return [.. rows.Select(row => row with { IsOlder = string.CompareOrdinal(row.Build, newest) < 0 }).OrderBy(static row => row.Class, StringComparer.Ordinal).ThenBy(static row => row.Car, StringComparer.Ordinal).ThenBy(static row => row.Setup, StringComparer.Ordinal)];
    }

    /// <summary>The same on all wheels, or on left and right, stands there once.</summary>
    private static List<GameSetupValue> ValuesOf(SetupSheet sheet, string[] asked)
    {
        var lines = SetupReader.Read(sheet).All.Where(static line => line.Meaning.Kind == LineKind.Setting && line.Meaning.Id.Length > 0).GroupBy(static line => line.Meaning.Id);
        return [.. lines.Where(line => asked.Length == 0 ? Usual.Contains(line.Key) : Fits(asked, $"{line.First().Meaning.Name} {line.Key}"))
            .OrderBy(line => Array.IndexOf(Usual, line.Key) is >= 0 and var place ? place : Usual.Length)
            .Select(static line => new GameSetupValue(line.Key, line.First().Meaning.Name, string.Join(" / ", line.Select(static one => Short(one.Text)).Distinct())))];
    }

    /// <summary>"3 (TC)" is a 3 under the heading "Traction control", and "7 degrees" are 7\u00B0.</summary>
    private static string Short(string text) => text.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end && text.EndsWith(')') ? text[..end] : text.Replace(" degrees", "\u00B0", StringComparison.Ordinal).Replace(" deg", "\u00B0", StringComparison.Ordinal);

    private static string[] InOurWords(string setting) => Words(string.Join(' ', Words(setting).Select(static word => Said.GetValueOrDefault(word, word))));

    private static bool Fits(string[] wanted, string text)
    {
        var there = Words(text);
        return Array.TrueForAll(wanted, word => Array.Exists(there, other => other.StartsWith(word, StringComparison.Ordinal)));
    }

    private static string[] Words(string text) => text.ToLowerInvariant().Split([' ', '_', '-', '/', '.', ','], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>"ringmeister.sto" and "&lt;ringmeister.sto&gt;", as iRacing writes it in its list, are the same.</summary>
    private static string NameOf(string file) => file.Trim('<', '>', ' ') is var name && name.EndsWith(".sto", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private GameSetupCars CarsOf(Sim sim)
    {
        lock (_use) return _cars.TryGetValue(sim, out var known) ? known : _cars[sim] = knowledge.Load(CarsKey(sim), GameSetupJson.Default.GameSetupCars) ?? new GameSetupCars();
    }

    private void Save(Sim sim, GameSetupCars all) => knowledge.Save(CarsKey(sim), _cars[sim] = all, GameSetupJson.Default.GameSetupCars);

    private GameSetupDocument Of(Sim sim, string car) =>
        _known.TryGetValue((sim, car), out var known) ? known : _known[(sim, car)] = knowledge.Load(new KnowledgeKey(Topic, sim, Car: car), GameSetupJson.Default.GameSetupDocument) ?? new GameSetupDocument();

    private static KnowledgeKey CarsKey(Sim sim) => new(CarsTopic, sim);
}
