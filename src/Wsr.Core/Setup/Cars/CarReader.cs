using System.Globalization;
using System.Text.Json;
using Wsr.Core.Model;

namespace Wsr.Core.Setup.Cars;

/// <summary>
/// Puts a car together from several places that describe it: the general words, its kind, the car itself, the user's file. The
/// later one wins, for every single value. Whatever makes no sense is told and skipped, and the value below it counts.
/// This happens when somebody asks for the car: in one evening that is a handful out of a hundred.
/// </summary>
internal sealed class CarReader
{
    private static readonly string[] Numbers = ["step", "min", "max", "off", "choices"],
        CarWords = ["kind", "paths", "names", "class", "wheelbase", "kg", "abs", "rideHeight", "wing", "settings",
            "order", "manualOrder", "cockpit", "pits", "controls", "dials", "notes", "manual", "rebuilt"],
        SettingWords = ["name", "unit", "higher", "balance", "effect", "note", .. Numbers], HeightWords = ["front", "rear", "note"], WingWords = ["up", "down", "most"];
    private readonly JsonElement _ours;
    private readonly List<Lazy<CarFacts>> _cars = [];
    /// <summary>What the games call the cars.</summary>
    private readonly Dictionary<string, Lazy<CarFacts>> _names = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Names of LMU, whose beginning is enough.</summary>
    private readonly List<(string Letters, Lazy<CarFacts> Car)> _beginnings = [];

    /// <summary>A place that describes something. Mistakes are only expected, and told, in the user's.</summary>
    private readonly record struct Layer(JsonElement Json, bool IsOwn);

    /// <param name="ours">Our data file: "order", "settings", "kinds", "cars". Both documents stay open.</param>
    /// <param name="own">The user's file: cars by name, written like ours.</param>
    public CarReader(JsonElement ours, JsonElement? own)
    {
        _ours = ours;
        var corrections = own is { } file ? OwnByCar(file) : [];
        foreach (var entry in ours.GetProperty("cars").EnumerateObject())
        {
            Layer[] places = [.. Kinds(entry.Value), new Layer(entry.Value, false)];
            Add(entry.Name, corrections.Remove(entry.Name, out var correction) ? [.. places, correction] : places);
        }
        foreach (var (name, added) in corrections)
        {
            var kinds = Kinds(added.Json).ToList();
            if (kinds.Count == 0 && added.Json.TryGetProperty("kind", out _))
                Tell($"{name}: \"kind\" must be one of {string.Join(", ", ours.GetProperty("kinds").EnumerateObject().Select(kind => kind.Name))}. Skipped.");
            Add(name, [.. kinds, added]);
        }
    }

    /// <summary>One plain sentence each. The user's mistakes are all known at the start, not in the middle of a race.</summary>
    public List<string> Problems { get; } = [];

    private void Tell(string problem)
    {
        if (!Problems.Contains(problem)) Problems.Add(problem);
    }

    public IEnumerable<CarFacts> All => _cars.Select(car => car.Value);

    public CarFacts? Find(string carPath)
    {
        if (Plain(carPath) is { Length: > 0 } path && _names.TryGetValue(path, out var exact)) return exact.Value;
        // iRacing writes its names in small letters only, LMU never does.
        if (!carPath.Any(char.IsAsciiLetterUpper)) return null;
        var asked = Letters(carPath);
        return _beginnings.Where(name => name.Letters.Length > 0 && asked.StartsWith(name.Letters, StringComparison.Ordinal)).OrderBy(name => name.Letters.Length).LastOrDefault().Car?.Value;
    }

    /// <param name="places">All places that describe the car, the most general first.</param>
    private void Add(string name, Layer[] places)
    {
        // Two threads that ask at the same moment both build it: nobody waits for the other.
        var car = new Lazy<CarFacts>(() => Build(name, places), LazyThreadSafetyMode.PublicationOnly);
        _cars.Add(car);
        foreach (var path in NamesOf(name, places)) _names[Plain(path)] = car;
        foreach (var beginning in places.SelectMany(place => List(name, [place], "names"))) _beginnings.Add((Letters(beginning), car));
        if (places[^1].IsOwn) _ = car.Value;
    }

    /// <summary>From all places: a further name costs none of the others. The user may leave them out when he already calls the car as the game does.</summary>
    private List<string> NamesOf(string car, Layer[] places)
    {
        List<string> names = [.. places.SelectMany(place => List(car, [place], "paths").Concat(List(car, [place], "names")))];
        return names.Count > 0 ? names : [car];
    }

    /// <summary>The user's entries by the name of our car, which he may also call as the game does. The others are cars we do not have.</summary>
    private Dictionary<string, Layer> OwnByCar(JsonElement own)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var car in _ours.GetProperty("cars").EnumerateObject())
            foreach (var name in NamesOf(car.Name, [new Layer(car.Value, false)])) known[Plain(name)] = car.Name;
        foreach (var car in _ours.GetProperty("cars").EnumerateObject()) known[car.Name] = car.Name;
        var found = new Dictionary<string, Layer>();
        foreach (var entry in own.EnumerateObject())
        {
            var car = known.GetValueOrDefault(Plain(entry.Name), entry.Name);
            if (entry.Value.ValueKind != JsonValueKind.Object) Tell($"{entry.Name}: after the name of a car comes {{ ... }}. Skipped.");
            else if (!found.TryAdd(car, new Layer(entry.Value, true)))
            {
                Tell($"{entry.Name}: this car stands there twice. Only the last one counts.");
                found[car] = new Layer(entry.Value, true);
            }
        }
        return found;
    }

    /// <summary>The kinds a car belongs to, the most general first.</summary>
    private IEnumerable<Layer> Kinds(JsonElement car)
    {
        var (chain, kinds) = (new Stack<Layer>(), _ours.GetProperty("kinds"));
        for (var key = "kind"; car.TryGetProperty(key, out var name) && name.ValueKind == JsonValueKind.String && kinds.TryGetProperty(name.GetString()!, out car); key = "like")
            chain.Push(new Layer(car, false));
        return chain;
    }

    private CarFacts Build(string key, Layer[] layers)
    {
        CheckWords(key, layers, CarWords);
        var settings = Settings(key, layers);
        return new CarFacts
        {
            Paths = NamesOf(key, layers), Name = key.EndsWith(" (LMU)", StringComparison.Ordinal) ? key[..^6] : key, Class = Text(key, layers, "class"),
            Wheelbase = Number(key, layers, "wheelbase", 500, 6000) / 1000, WeightKg = Number(key, layers, "kg", 50, 10000), Checked = IsChecked(layers, "wheelbase", "kg"),
            HasAbs = Yes(key, layers, "abs"), RideHeight = RideHeight(key, layers), Wing = Wing(key, layers), Settings = settings,
            TestOrder = [.. List(key, [new Layer(_ours, false), .. layers], "order").Where(id => Has(key, settings, id))],
            ManualOrder = [.. List(key, layers, "manualOrder").Where(id => Has(key, settings, id))],
            InCockpit = [.. List(key, layers, "cockpit").Where(id => Has(key, settings, id))],
            // Also what the garage shows and nobody has written down anything else about.
            InPits = [.. List(key, layers, "pits").Where(id => Has(key, settings, id) || IsKnown(id))],
            ControlNames = Map(key, layers, "controls").Where(pair => IsControl(key, pair.Value)).ToDictionary(pair => pair.Key, pair => Enum.Parse<InCarControl>(pair.Value)),
            Dials = Map(key, layers, "dials").Where(pair => IsControl(key, pair.Key) && Has(key, settings, pair.Value)).ToDictionary(pair => Enum.Parse<InCarControl>(pair.Key), pair => pair.Value),
            Notes = [.. layers.SelectMany(layer => List(key, [layer], "notes"))],
            RebuiltIn = Last(key, layers, "rebuilt", "", "a year and a month: \"2026.12\"", json =>
                json.ValueKind == JsonValueKind.String && json.GetString() is { } month && DateOnly.TryParseExact(month, "yyyy.MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? (true, month) : (false, "")),
            ManualUrl = Last(key, layers, "manual", "", "an address that begins with https://", json =>
                json.ValueKind == JsonValueKind.String && json.GetString() is { } address && address.StartsWith("https://", StringComparison.Ordinal) ? (true, address) : (false, "")),
        };
    }

    /// <summary>Lists may name settings this car does not have. The user hears of names that no car has.</summary>
    private bool Has(string car, List<SettingFacts> settings, string id)
    {
        var has = settings.Exists(setting => setting.Id == id);
        if (!has && !IsKnown(id)) Tell($"{car}: there is no setting \"{id}\". Skipped.");
        return has;
    }

    private bool IsKnown(string setting) => _ours.GetProperty("settings").TryGetProperty(setting, out _);

    /// <summary>A number, or the end of the list, would lie behind the arrays in which the readers keep the values.</summary>
    private bool IsControl(string car, string name)
    {
        var isKnown = Enum.TryParse<InCarControl>(name, out var control) && control < InCarControl.Count && control.ToString() == name;
        if (!isKnown) Tell($"{car}: there is no control \"{name}\". Skipped.");
        return isKnown;
    }

    // ---- one setting ----

    private List<SettingFacts> Settings(string car, Layer[] layers)
    {
        var general = _ours.GetProperty("settings");
        var found = new List<(string Id, List<Layer> Layers)>();
        foreach (var layer in layers)
        {
            if (!layer.Json.TryGetProperty("settings", out var settings)) continue;
            if (settings.ValueKind == JsonValueKind.Null) found.Clear();
            else if (settings.ValueKind != JsonValueKind.Object) Tell($"{car}: after \"settings\" comes {{ ... }}. Skipped.");
            else
                foreach (var entry in settings.EnumerateObject())
                    foreach (var id in Ids(entry.Name)) Take(id, entry.Value, layer.IsOwn);
        }
        return [.. found.Select(setting => Setting($"{car}, {setting.Id}", setting.Id, [.. setting.Layers]))];

        void Take(string id, JsonElement value, bool isOwn)
        {
            var at = found.FindIndex(setting => setting.Id == id);
            var isNew = !general.TryGetProperty(id, out var words);
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (at >= 0) found.RemoveAt(at);
            }
            else if (value.ValueKind != JsonValueKind.Object) Tell($"{car}, {id}: after the name of a setting comes {{ ... }}. Skipped.");
            else if (isNew && !value.TryGetProperty("name", out _)) Tell($"{car}: there is no setting \"{id}\". For a new one add a \"name\". Skipped.");
            else if (at >= 0) found[at].Layers.Add(new Layer(value, isOwn));
            else found.Add((id, isNew ? [new Layer(value, isOwn)] : [new Layer(words, false), new Layer(value, isOwn)]));
        }
    }

    /// <summary>"{}-bar abs" stands for "front-bar", "rear-bar" and "abs".</summary>
    private static IEnumerable<string> Ids(string key) => key.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .SelectMany(id => id.StartsWith("{}", StringComparison.Ordinal) ? (string[])["front" + id[2..], "rear" + id[2..]] : [id]);

    private SettingFacts Setting(string where, string id, Layer[] layers)
    {
        CheckWords(where, layers, SettingWords);
        var (min, max) = (Number(where, layers, "min"), Number(where, layers, "max"));
        if (min > max)
        {
            Tell($"{where}: the smallest number is larger than the largest. Both are skipped.");
            (min, max) = (float.NaN, float.NaN);
        }
        var amount = Text(where, layers, "higher", "more", "less", "unknown") switch { "" or "more" => Direction.HigherIsMore, "less" => Direction.HigherIsLess, _ => Direction.Unknown };
        var balance = Last(where, layers, "balance", "???", "three signs for entry, middle and exit: + more oversteer, - more understeer, ? unknown", json =>
            json.ValueKind == JsonValueKind.String && json.GetString() is { Length: 3 } signs && signs.AsSpan().IndexOfAnyExcept("+-?") < 0 ? (true, signs) : (false, ""));
        return new SettingFacts(id, Text(where, layers, "name"), amount, new BalanceEffect(Sign(0), Sign(1), Sign(2)), Number(where, layers, "step", 0.0001f), min, max, Number(where, layers, "off"),
            Text(where, layers, "effect"))
        {
            Unit = Text(where, layers, "unit"), Choices = List(where, layers, "choices"), Note = Text(where, layers, "note"), Checked = IsChecked(layers, Numbers),
        };

        // The file says what MORE of it does. A dial that runs backwards turns that round, an unknown one says nothing.
        Direction Sign(int phase) => (Direction)(balance[phase] switch { '+' => 1, '-' => -1, _ => 0 } * (int)amount);
    }

    private RideHeightTarget? RideHeight(string car, Layer[] layers)
    {
        var (where, target) = ($"{car}, rideHeight", Inside(car, layers, "rideHeight"));
        CheckWords(where, target, HeightWords);
        return target.Length == 0 ? null
            : new RideHeightTarget(Number(where, target, "front"), Number(where, target, "rear"), Text(where, target, "note")) { Checked = IsChecked(target, "front", "rear") };
    }

    private WingRule? Wing(string car, Layer[] layers)
    {
        var (where, rule) = ($"{car}, wing", Inside(car, layers, "wing"));
        CheckWords(where, rule, WingWords);
        if (rule.Length == 0) return null;
        var (up, down) = (Pair("up"), Pair("down"));
        return new WingRule(up.Front, up.Rear, down.Front, down.Rear, Number(where, rule, "most")) { Checked = IsChecked(rule, "up", "down") };

        (float Front, float Rear) Pair(string key) => Last(where, rule, key, (float.NaN, float.NaN), "two numbers in millimetres, front and rear: [-1.5, 4.5]", json =>
            json.ValueKind == JsonValueKind.Array && json.GetArrayLength() == 2 && IsNumber(json[0], out var front) && IsNumber(json[1], out var rear) ? (true, (front, rear)) : (false, default));
    }

    private Layer[] Inside(string where, Layer[] layers, string key)
    {
        var inside = new List<Layer>();
        foreach (var layer in layers)
        {
            if (!layer.Json.TryGetProperty(key, out var part)) continue;
            if (part.ValueKind == JsonValueKind.Null) inside.Clear();
            else if (part.ValueKind == JsonValueKind.Object) inside.Add(new Layer(part, layer.IsOwn));
            else Tell($"{where}: after \"{key}\" comes {{ ... }}. Skipped.");
        }
        return [.. inside];
    }

    // ---- one value: the last place that has a good one ----

    private T Last<T>(string where, Layer[] layers, string key, T none, string must, Func<JsonElement, (bool Good, T Value)> read)
    {
        for (var i = layers.Length - 1; i >= 0; i--)
        {
            if (!layers[i].Json.TryGetProperty(key, out var json)) continue;
            if (json.ValueKind == JsonValueKind.Null) return none;
            if (read(json) is (true, var value)) return value;
            Tell($"{where}: \"{key}\" must be {must}. Skipped.");
        }
        return none;
    }

    private string Text(string where, Layer[] layers, string key, params string[] allowed) =>
        Last(where, layers, key, "", allowed.Length == 0 ? "a text in quotation marks" : string.Join(", ", allowed.Select(word => $"\"{word}\"")), json =>
            json.ValueKind == JsonValueKind.String && json.GetString() is { } text && (allowed.Length == 0 || allowed.Contains(text)) ? (true, text) : (false, ""));

    private float Number(string where, Layer[] layers, string key, float least = float.MinValue, float most = float.MaxValue) =>
        Last(where, layers, key, float.NaN, least == float.MinValue ? "a number" : most == float.MaxValue ? "a number above 0" : $"a number from {least} to {most}", json =>
            IsNumber(json, out var number) && number >= least && number <= most ? (true, number) : (false, 0));

    /// <summary>1e99 is a number too, but nothing that anybody can set.</summary>
    private static bool IsNumber(JsonElement json, out float number)
    {
        number = 0;
        return json.ValueKind == JsonValueKind.Number && json.TryGetSingle(out number) && float.IsFinite(number);
    }

    private bool Yes(string where, Layer[] layers, string key) =>
        Last(where, layers, key, false, "true or false", json => (json.ValueKind is JsonValueKind.True or JsonValueKind.False, json.ValueKind == JsonValueKind.True));

    private IReadOnlyList<string> List(string where, Layer[] layers, string key) =>
        Last<IReadOnlyList<string>>(where, layers, key, [], "a list of texts: [\"one\", \"two\"]", json =>
            json.ValueKind != JsonValueKind.Array || json.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String) ? (false, [])
                : (true, [.. json.EnumerateArray().Select(item => item.GetString()!)]));

    /// <summary>Pairs of texts. A null takes one away that a kind has brought.</summary>
    private Dictionary<string, string> Map(string where, Layer[] layers, string key)
    {
        var pairs = new Dictionary<string, string>();
        foreach (var layer in Inside(where, layers, key))
            foreach (var pair in layer.Json.EnumerateObject())
            {
                if (pair.Value.ValueKind == JsonValueKind.String) pairs[pair.Name] = pair.Value.GetString()!;
                else pairs.Remove(pair.Name);
            }
        return pairs;
    }

    /// <summary>What the user wrote himself he has seen. Of ours the last place that gives one of the numbers, or speaks of them, has to say so.</summary>
    private static bool IsChecked(Layer[] layers, params ReadOnlySpan<string> numbers)
    {
        for (var i = layers.Length - 1; i >= 0; i--)
        {
            var speaks = layers[i].Json.TryGetProperty("checked", out var said);
            foreach (var key in numbers) speaks |= layers[i].Json.TryGetProperty(key, out _);
            if (speaks) return layers[i].IsOwn || said.ValueKind == JsonValueKind.True;
        }
        return false;
    }

    private void CheckWords(string where, Layer[] layers, string[] known)
    {
        foreach (var layer in layers.Where(layer => layer.IsOwn))
            foreach (var entry in layer.Json.EnumerateObject().Where(entry => !known.Contains(entry.Name)))
                Tell($"{where}: \"{entry.Name}\" is unknown here. Possible are {string.Join(", ", known)}. Skipped.");
    }

    // ---- names ----

    /// <summary>iRacing writes "mx5 mx52016" in one place and "mx5\mx52016" in another.</summary>
    private static string Plain(string name) => name.Replace('\\', ' ').Trim();

    /// <summary>"Ferrari_296_LMGT3" and "Ferrari 296 LMGT3 Evo" begin with the same letters.</summary>
    private static string Letters(string name) => string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
}
