using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>A fact together with what it is about and what it proves.</summary>
internal sealed record FactEntry(Fact Fact, Subject Subject, Claim Proves)
{
    public Subject Cars => Subject & Meaning.Who;
}

/// <summary>The sheet prepared for checking sentences: every fact with its meaning, and the cars by number, name and class.</summary>
internal sealed class FactIndex
{
    private readonly Dictionary<string, Subject> _numbers = [], _names = [];
    private readonly List<(string[] Words, Subject Cars)> _classes = [];
    private readonly HashSet<string> _given = [];

    public FactIndex(FactSheet sheet, Lexicon lexicon)
    {
        var known = new Dictionary<string, Subject>
        {
            ["ahead"] = Subject.Ahead, ["behind"] = Subject.Behind, ["leader"] = Subject.Leader, ["road_ahead"] = Subject.RoadAhead, ["road_behind"] = Subject.RoadBehind, ["me"] = Subject.None,
        };
        // Every "x.car" or "x_name" makes a car of all facts that start with x, "stop.now_ahead" for example.
        var others = new Queue<Subject>([Subject.Car1, Subject.Car2, Subject.Car3, Subject.Car4]);
        foreach (var fact in sheet.Facts)
            if (Ending(fact.Path) is (var owner, "car" or "name") && !known.ContainsKey(owner) && others.TryDequeue(out var other)) known[owner] = other;
        var myClass = sheet.Facts.FirstOrDefault(fact => fact.Path == "me.class").Text;
        foreach (var fact in sheet.Facts)
        {
            var owner = known.Keys.Where(name => fact.Path.StartsWith(name, StringComparison.Ordinal) && fact.Path.Length > name.Length && fact.Path[name.Length] is '.' or '_').MaxBy(name => name.Length);
            var car = owner is null ? Subject.None : known[owner];
            // The name of a car's own block says nothing more: "a.gap_s", "ahead.gap_s".
            var words = owner is not null && !owner.Contains('.', StringComparison.Ordinal) ? fact.Path[(owner.Length + 1)..] : fact.Path;
            Entries.Add(new FactEntry(fact, ImpliedBy(fact.Kind, car | Meaning.Of(words)), Meaning.ProvenBy(fact)));
            if (fact.Text.Length == 0) continue;
            var tokens = Token.Split(fact.Text, lexicon).Where(token => token.Kind is TokenKind.Word or TokenKind.Whole).Select(token => token.Text).ToArray();
            _given.UnionWith(tokens);
            _given.UnionWith(tokens.Zip(tokens.Skip(1), (word, number) => word + number)); // "GT3" is more than "GT" and "3"
            switch (Ending(fact.Path).Key)
            {
                case "car": _numbers[fact.Text] = _numbers.GetValueOrDefault(fact.Text) | car; break;
                case "name": foreach (var token in tokens.Where(token => token.Length > 2)) _names[token] = _names.GetValueOrDefault(token) | car; break;
                case "class" when car == 0 ? fact.Path == "me.class" : fact.Text != myClass: _classes.Add((tokens, car)); break;
            }
        }
        // The same number twice is the same car: the one behind may also be the one behind after a stop.
        foreach (var name in _names.Keys) foreach (var cars in _numbers.Values) if ((cars & _names[name]) != 0) _names[name] |= cars;
        NameWorstTyre();
        HasRivals = Entries.Exists(entry => (entry.Subject & (Subject.Ahead | Subject.Behind)) != 0) || !Entries.Exists(entry => (entry.Subject & (Subject.RoadAhead | Subject.RoadBehind)) != 0);
        HasRejoin = Entries.Exists(entry => entry.Subject.HasFlag(Subject.AfterStop));
        if (Entries.Find(entry => entry.Fact.Path == "me.place") is { Fact.Value: >= 1 } mine)
        {
            if (mine.Fact.Value > 1 && Entries.Exists(entry => entry.Subject.HasFlag(Subject.Ahead))) Add("ahead.place", mine.Fact.Value - 1, Subject.Ahead);
            if (Entries.Exists(entry => entry.Subject.HasFlag(Subject.Behind))) Add("behind.place", mine.Fact.Value + 1, Subject.Behind);
        }

        // Who is P4 has P3 ahead and P5 behind.
        void Add(string path, float place, Subject car) => Entries.Add(new FactEntry(new Fact(path, FactKind.Place, place, "", mine.Fact.Trust), car, Claim.None));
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

    /// <summary>A word that stands in one of the texts of the sheet.</summary>
    public bool IsGiven(string word) => _given.Contains(word);

    /// <summary>The next car for position that has this place: "3.8 to P3".</summary>
    public Subject CarsPlaced(FoundNumber number)
    {
        var cars = Subject.None;
        foreach (var entry in Entries) if (entry.Fact.Kind == FactKind.Place && entry.Cars != 0 && number.Meanings is [{ Kind: FactKind.Place } place, ..] && place.Value == entry.Fact.Value) cars |= entry.Cars;
        return cars;
    }

    /// <summary>The cars with this number, or null when the sheet has none. The driver's own car gives <see cref="Subject.None"/>.</summary>
    public Subject? CarsNumbered(string digits) => _numbers.TryGetValue(digits, out var cars) ? cars : null;

    /// <summary>The side a car is on: that of the block with its name or number, "stop.now_ahead_car" is ahead.</summary>
    public Subject SideOf(Subject cars) => Entries.Where(entry => (entry.Cars & cars & Meaning.OtherCars) != 0).Aggregate(cars, (side, entry) => side | entry.Cars) & ~Meaning.OtherCars;

    /// <summary>The cars a {path} names. "stop.now_ahead_car" is that car and not the one ahead now, unless both have the same number.</summary>
    public Subject CarsCalled(FactEntry entry)
    {
        if (Ending(entry.Fact.Path).Key is not ("car" or "name")) return Subject.None;
        var car = (entry.Cars & Meaning.OtherCars) is not Subject.None and var other ? other : entry.Cars;
        return _numbers.Values.Where(cars => (cars & car) != 0).Aggregate(car, (all, cars) => all | cars);
    }

    public Subject? CarsNamed(string word) => _names.TryGetValue(word, out var cars) ? cars : null;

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
