using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>A fact together with what it is about and what it proves.</summary>
/// <param name="Turn">Of a fact about one corner its number, else 0.</param>
internal sealed record FactEntry(Fact Fact, Subject Subject, Claim Proves, int Turn = 0)
{
    public Subject Cars => Subject & Meaning.Who;
}

/// <summary>The sheet prepared for checking sentences: every fact with its meaning, and the cars by number, name and class.</summary>
internal sealed class FactIndex
{
    private const Subject Front = Subject.Ahead | Subject.RoadAhead, Rear = Subject.Behind | Subject.RoadBehind;
    private readonly Dictionary<string, Subject> _numbers = [], _names = [];
    /// <summary>For each car the places it has in the sheet: the leader may be the car ahead too, and one from a look-up is in front or behind.</summary>
    private readonly Dictionary<Subject, Subject> _same = [], _sides = [];
    private readonly List<(string[] Words, Subject Cars)> _classes = [];
    private readonly HashSet<string> _given = [], _changed = [], _field = [];
    private readonly Dictionary<string, Subject> _rows = [];

    /// <param name="rows">The rows of the class that count, see <see cref="RowsNamed"/>. Null = all of them: a short list from a look-up.</param>
    public FactIndex(FactSheet all, Lexicon lexicon, IReadOnlySet<string>? rows = null)
    {
        var facts = rows is null ? all.Facts : [.. all.Facts.Where(fact => RowOf(fact.Path) is not { } row || rows.Contains(row))];
        var known = new Dictionary<string, Subject>
        {
            ["ahead"] = Subject.Ahead, ["behind"] = Subject.Behind, ["leader"] = Subject.Leader, ["road_ahead"] = Subject.RoadAhead, ["road_behind"] = Subject.RoadBehind, ["me"] = Subject.None,
        };
        // Every "x.car" or "x_name" makes a car of all facts that start with x, "stop.now_ahead" for example.
        var others = new Queue<Subject>([Subject.Car1, Subject.Car2, Subject.Car3, Subject.Car4, Subject.Car5, Subject.Car6, Subject.Car7]);
        var (mine, myClass) = (Text("me.car"), Text("me.class"));
        foreach (var fact in facts)
        {
            if (Ending(fact.Path) is not (var owner, "car" or "name") || known.ContainsKey(owner)) continue;
            // In a list of cars the driver's own may be one of them.
            if (Text(owner + ".is") == "me" || (mine is not null && fact.Text == mine)) known[owner] = Subject.None;
            // The next car has a block of its own, and its row tells more of it: the best lap.
            else if (owner.StartsWith(Rows, StringComparison.Ordinal) && OwnBlocks.FirstOrDefault(block => Text(block + ".car") == fact.Text) is { } block) known[owner] = _rows[owner] = known[block];
            else if (others.TryDequeue(out var other))
            {
                known[owner] = other;
                if (owner.StartsWith(Rows, StringComparison.Ordinal)) _rows[owner] = other;
                // "slower_ahead" is where it is, "stop.now_ahead" where it would be after a stop.
                _sides[other] = owner.EndsWith("behind", StringComparison.Ordinal) ? Rear : owner.EndsWith("ahead", StringComparison.Ordinal) ? Front : Subject.None;
            }
        }
        foreach (var word in all.Field) _field.UnionWith(Token.Split(word, lexicon).Select(token => token.Text));
        var turns = facts.Where(fact => fact.Where.Turn > 0 && Ending(fact.Path).Key == "where").ToLookup(fact => Ending(fact.Path).Owner, fact => fact.Where.Turn);
        var classes = new Dictionary<Subject, string?>();
        foreach (var fact in facts)
        {
            var owner = known.Keys.Where(name => fact.Path.StartsWith(name, StringComparison.Ordinal) && fact.Path.Length > name.Length && fact.Path[name.Length] is '.' or '_').MaxBy(name => name.Length);
            var car = owner is null ? Subject.None : known[owner];
            // The name of a car's own block says nothing more: "a.gap_s", "ahead.gap_s".
            var words = owner is not null && !owner.Contains('.', StringComparison.Ordinal) ? fact.Path[(owner.Length + 1)..] : fact.Path;
            Entries.Add(new FactEntry(fact, ImpliedBy(fact.Kind, car | Meaning.Of(words)), Meaning.ProvenBy(fact), turns[fact.Path[..Math.Max(0, fact.Path.IndexOf('.', StringComparison.Ordinal))]].FirstOrDefault()));
            if (fact.Text.Length == 0) continue;
            var tokens = Token.Split(fact.Text, lexicon).Where(token => token.Kind is TokenKind.Word or TokenKind.Whole).Select(token => token.Text).ToArray();
            _given.UnionWith(tokens);
            _given.UnionWith(tokens.Zip(tokens.Skip(1), (word, number) => word + number)); // "GT3" is more than "GT" and "3"
            if (fact.Path.StartsWith("program_", StringComparison.Ordinal)) _changed.UnionWith(tokens);
            switch (Ending(fact.Path).Key)
            {
                case "car": _numbers[fact.Text] = _numbers.GetValueOrDefault(fact.Text) | car; break;
                case "name": foreach (var token in tokens.Where(token => token.Length > 2)) _names[token] = _names.GetValueOrDefault(token) | car; break;
                case "side" when car != 0: _sides[car] = fact.Text == "ahead" ? Front : Rear; break;
                case "class" when car != 0 || fact.Path == "me.class":
                    classes[car] = fact.Text;
                    if (car == 0 || fact.Text != myClass) _classes.Add((tokens, car)); // "P4 in GTP" is no car when that is his own class
                    break;
            }
        }
        // The same number twice is the same car: the one behind may also be the one behind after a stop.
        foreach (var name in _names.Keys) foreach (var cars in _numbers.Values) if ((cars & _names[name]) != 0) _names[name] |= cars;
        // Two classes may use the same number.
        foreach (var cars in _numbers.Values)
            foreach (var car in Each(cars))
                _same[car] = Each(cars).Where(other => classes.GetValueOrDefault(other, myClass) == classes.GetValueOrDefault(car, myClass)).Aggregate(Subject.None, (all, other) => all | other);
        NameWorstTyre();
        // A forecast of who would be ahead after a stop puts nobody there now.
        var (isAhead, isBehind) = (Has("ahead."), Has("behind."));
        HasRivals = isAhead || isBehind || !(Has("road_ahead.") || Has("road_behind."));
        HasRejoin = Entries.Exists(entry => entry.Subject.HasFlag(Subject.AfterStop));
        if (Entries.Find(entry => entry.Fact.Path == "me.place") is { Fact.Value: >= 1 } place)
        {
            if (place.Fact.Value > 1 && isAhead) Add("ahead.place", place.Fact.Value - 1, Subject.Ahead);
            if (isBehind) Add("behind.place", place.Fact.Value + 1, Subject.Behind);
        }

        // Nobody has said of the cars in the list who is quicker, but their pace does, when no other lap speaks against it.
        foreach (var (row, car) in _rows)
        {
            var isHim = Slower("pace_lap_time") is >= 0.35f;
            if (Entries.Exists(entry => entry.Cars == car && entry.Fact.Path.EndsWith(".faster", StringComparison.Ordinal)) || !isHim && Slower("pace_lap_time") is not <= -0.35f || Slower("best_lap_time") * (isHim ? 1 : -1) <= 0 || Slower("last_lap_time") * (isHim ? 1 : -1) <= 0) continue;
            Entries.Add(new FactEntry(new Fact($"{row}.faster", FactKind.Word, float.NaN, isHim ? "him" : "me", Trust.Estimated), car | Subject.Faster, isHim ? Claim.HimFaster : Claim.MeFaster));

            // By how much the driver's own lap is slower than his, NaN when one of them is not known.
            float Slower(string key) => Time("me." + key) - Time($"{row}.{key}");
            float Time(string path) => facts.FirstOrDefault(fact => fact.Path == path) is { Kind: FactKind.LapTime } lap ? lap.Value : float.NaN;
        }

        // "lap_9_time" and "stop_on_lap_12.lane_s" have the number of a lap in their names: whoever speaks of them may say "lap nine".
        foreach (var lap in facts.Select(fact => LapIn(fact.Path)).Where(lap => lap > 0).ToHashSet()) Entries.Add(new FactEntry(new Fact($"lap_{lap}", FactKind.LapNumber, lap, "", Trust.Measured), Subject.None, Claim.None));

        // Who is P4 has P3 ahead and P5 behind.
        void Add(string path, float value, Subject car) => Entries.Add(new FactEntry(new Fact(path, FactKind.Place, value, "", place.Fact.Trust), car, Claim.None));

        bool Has(string block) => facts.Any(fact => fact.Path.StartsWith(block, StringComparison.Ordinal));

        string? Text(string path) => facts.FirstOrDefault(fact => fact.Path == path && fact.Kind != FactKind.NotReported).Text;
    }

    private const string Rows = "field_";
    private static readonly string[] OwnBlocks = ["ahead", "behind", "leader"];

    /// <summary>"field_3" of "field_3.gap_s", null when it is no row of a class.</summary>
    private static string? RowOf(string path) => path.StartsWith(Rows, StringComparison.Ordinal) && path.IndexOf('.', StringComparison.Ordinal) is > 0 and var dot ? path[..dot] : null;

    /// <summary>The rows of the class that a sentence speaks of, by number, name or place, without the cars that have a block of their own. A few of them: nobody speaks of ten cars in one sentence.</summary>
    public static HashSet<string> RowsNamed(FactSheet sheet, string sentence, Lexicon lexicon)
    {
        const int most = 4;
        var (named, words, places) = (new HashSet<string>(), (HashSet<string>?)null, (HashSet<float>)[]);
        foreach (var fact in sheet.Facts)
        {
            if (RowOf(fact.Path) is not { } row) continue;
            if (words is null)
            {
                var tokens = Token.Split(sentence, lexicon);
                words = [.. tokens.Select(token => token.Text)];
                places = [.. new NumberFinder(lexicon, tokens).Find().Where(number => number.Can(FactKind.Place)).Select(number => (float)number.Meanings[0].Value)];
            }
            var isNamed = fact.Path.AsSpan(row.Length) switch
            {
                ".car" => words.Contains(fact.Text),
                ".name" => Token.Split(fact.Text, lexicon).Any(token => token.Text.Length > 2 && words.Contains(token.Text)),
                ".place" => places.Contains(fact.Value),
                _ => false,
            };
            if (isNamed && !sheet.Facts.Any(other => other.Path == "me.car" && other.Text == NumberOf(row))) named.Add(row);
            if (named.Count == most) break;
        }
        return named;

        string? NumberOf(string row) => sheet.Facts.FirstOrDefault(fact => fact.Path == row + ".car").Text;
    }

    /// <summary>The rows of the class in which these cars stand.</summary>
    public HashSet<string> RowsOf(Subject cars) => [.. _rows.Where(row => (row.Value & cars) != 0).Select(row => row.Key)];

    /// <summary>The cars in these rows. An index with other rows calls them by other names.</summary>
    public Subject CarsIn(IEnumerable<string> rows) => rows.Aggregate(Subject.None, (all, row) => all | _rows.GetValueOrDefault(row));

    /// <summary>"lap_9_time" and "lap_9.time": the number of the lap a fact is of, 0 when it is of none.</summary>
    public static int LapIn(string path)
    {
        const string name = "lap_";
        var at = path.IndexOf(name, StringComparison.Ordinal);
        if (at < 0 || (at > 0 && path[at - 1] is not ('.' or '_'))) return 0;
        var end = at + name.Length;
        while (end < path.Length && char.IsAsciiDigit(path[end])) end++;
        return end < path.Length && path[end] is '_' or '.' && int.TryParse(path.AsSpan(at + name.Length, end - at - name.Length), out var lap) ? lap : 0;
    }

    /// <summary>The worst tyre has a name too: "rear right, seventy percent" and "the worst is at seventy percent" are the same fact.</summary>
    private void NameWorstTyre()
    {
        var worst = Meaning.Of(Entries.Find(entry => entry.Fact.Kind == FactKind.Word && entry.Fact.Path.EndsWith(".worst", StringComparison.Ordinal))?.Fact.Text ?? "");
        if ((worst & Meaning.Wheel) == 0) return;
        for (var i = 0; i < Entries.Count; i++) if (Entries[i].Subject.HasFlag(Subject.Worst)) Entries[i] = Entries[i] with { Subject = Entries[i].Subject | (worst & Meaning.Wheel) };
    }

    public List<FactEntry> Entries { get; } = [];

    /// <summary>The next cars for position are given; without them "car ahead" is the next on the road.</summary>
    public bool HasRivals { get; }

    /// <summary>A forecast for the place after a stop is given.</summary>
    public bool HasRejoin { get; }

    public bool Is(string path, string text) => Entries.Exists(entry => entry.Fact.Path == path && entry.Fact.Text == text);

    /// <summary>NaN when it is not given.</summary>
    public float ValueOf(string path) => Entries.Find(entry => entry.Fact.Path == path)?.Fact.Value ?? float.NaN;

    /// <summary>One of the facts shows one of these.</summary>
    public bool Shows(Claim claim) => Entries.Exists(entry => (entry.Proves & claim) != 0);

    /// <summary>The number or a part of the name of somebody in this session, also of those the sheet says nothing about.</summary>
    public bool IsInField(string word) => _numbers.ContainsKey(word) || _names.ContainsKey(word) || _field.Contains(word);

    /// <summary>A word that stands in one of the texts of the sheet.</summary>
    public bool IsGiven(string word) => _given.Contains(word);

    /// <summary>A word in the name or the values of a setting that he has just changed, see <see cref="Talk.AppTools"/>.</summary>
    public bool IsChanged(string word) => _changed.Contains(word);

    /// <summary>He has done something in the program on the driver's word.</summary>
    public bool HasChange => Entries.Exists(static entry => entry.Fact.Path == "program.workshop" || (entry.Fact.Path.StartsWith("program_", StringComparison.Ordinal) && entry.Fact.Path.EndsWith(".done", StringComparison.Ordinal)));

    /// <summary>The next car for position that has this place: "3.8 to P3".</summary>
    public Subject CarsPlaced(FoundNumber number)
    {
        var cars = Subject.None;
        foreach (var entry in Entries) if (entry.Fact.Kind == FactKind.Place && entry.Cars != 0 && number.Meanings is [{ Kind: FactKind.Place } place, ..] && place.Value == entry.Fact.Value) cars |= entry.Cars;
        return cars;
    }

    /// <summary>The cars with this number, or null when the sheet has none. The driver's own car gives <see cref="Subject.None"/>.</summary>
    public Subject? CarsNumbered(string digits) => _numbers.TryGetValue(digits, out var cars) ? cars : null;

    /// <summary>The cars a {path} names. "stop.now_ahead_car" is that car and not the one ahead now, unless both have the same number.</summary>
    public Subject CarsCalled(FactEntry entry) => Ending(entry.Fact.Path).Key is not ("car" or "name" or "place") ? Subject.None
        : Same((entry.Cars & Meaning.OtherCars) is not Subject.None and var other ? other : entry.Cars);

    public Subject? CarsNamed(string word) => _names.TryGetValue(word, out var cars) ? cars : null;

    /// <summary>The same cars under all the names they have in the sheet.</summary>
    public Subject Same(Subject cars) => Each(cars).Aggregate(cars, (all, car) => all | _same.GetValueOrDefault(car));

    /// <summary>Where these cars are: ahead, behind, or leading. None when nobody knows.</summary>
    public Subject SidesOf(Subject cars) => Each(cars).Aggregate(cars & (Front | Rear | Subject.Leader), (all, car) => all | _sides.GetValueOrDefault(car));

    private static IEnumerable<Subject> Each(Subject cars)
    {
        for (var rest = (ulong)(cars & Meaning.Who); rest != 0; rest &= rest - 1) yield return (Subject)(rest & (~rest + 1));
    }

    /// <summary>A class that starts at this token, "GT3". The driver's own has no cars.</summary>
    public (Subject Cars, int Length)? ClassAt(List<Token> tokens, int at)
    {
        var found = Subject.None;
        var length = 0;
        foreach (var (words, cars) in _classes)
            if (at + words.Length <= tokens.Count && words.Index().All(word => tokens[at + word.Index].Text == word.Item)) (found, length) = (found | cars, words.Length);
        return length > 0 ? (found, length) : null;
    }

    /// <summary>What a kind says without words: litres are fuel, a percentage that is added is energy, points are incidents, the number of the running lap is about now.</summary>
    private static Subject ImpliedBy(FactKind kind, Subject subject) => kind switch
    {
        FactKind.Litres or FactKind.LitresPerLap => subject | Subject.Fuel,
        FactKind.Percent when subject.HasFlag(Subject.Add) => subject | Subject.Energy,
        FactKind.Points => subject | Subject.Incidents | ((subject & Meaning.Amount) == 0 ? Subject.SoFar : Subject.None),
        FactKind.Count when subject.HasFlag(Subject.Stop) && (subject & Meaning.Amount) == 0 => subject | Subject.SoFar,
        FactKind.Place when (subject & (Meaning.WhichPlace | Meaning.Who)) == 0 => subject | Subject.InClass,
        FactKind.LapNumber when subject == Subject.None => Subject.Now,
        _ => subject,
    };

    /// <summary>"stop.now_ahead" and "car" of "stop.now_ahead_car".</summary>
    private static (string Owner, string Key) Ending(string path) => path.LastIndexOfAny(['.', '_']) is > 0 and var cut ? (path[..cut], path[(cut + 1)..]) : ("", path);
}
