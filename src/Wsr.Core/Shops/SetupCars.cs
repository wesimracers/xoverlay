using System.Collections.Frozen;

namespace Wsr.Core.Shops;

/// <summary>iRacing's cars by the folder of their setups, which is also the name the game itself uses. The facts are in setup-cars.txt.</summary>
public static class SetupCars
{
    private const string Old = "old";

    /// <summary>Words of cars that say nothing without another one: classes, series, ordinary words, and "RAM", which is also Road America.</summary>
    private static readonly FrozenSet<string> Ordinary = ("gt gte gt1 gt2 gt3 gt4 gtp gto lmp1 lmh lmdh tcr dp cup series racing racecar racer challenge classic academy limited global super pro sprint stock car street late model " +
        "mini truck trucks tour modified legends next gen gen2 gen3 spec track mission performance national nationwide winged non outlaw micro midget dirt road off oil lucas big block silver crown cross formula lights prototype " +
        "rookie coupe evo hybrid type indy daytona grand prix outdoors gander euro eagle panther casino conqueror cutlass ram ray r8 v8 v8gp c1 t3").Split(' ').ToFrozenSet();

    private static readonly string[] Classes = ["gt1", "gt2", "gt3", "gt4", "gte", "gtp", "gto", "tcr", "cup", "challenge"];

    private static readonly FrozenDictionary<string, Known> Table = NameWords.Table("setup-cars.txt").Select(line => new Known(line[0], line[1], line.Length > 2 ? line[2] : "")).ToFrozenDictionary(car => car.Folder, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Parts = Table.Values.SelectMany(car => car.Words).ToHashSet();

    /// <summary>"Lamborghini Temerario GT3" for "lamborghinitemerariogt3". The folder itself when the car is newer than this version of the app.</summary>
    public static string NameOf(string folder) => Table.TryGetValue(folder, out var car) ? car.Name : folder;

    /// <summary>It stands in the name of some car.</summary>
    internal static bool IsWord(string word) => Parts.Contains(word);

    /// <summary>
    /// A shop can mean only one car by this word, so an answer is worth remembering: it names a class, "992gt3", or all cars that
    /// fit are of the same one. "Ferrari" is another car in the next race, and "GT3" alone is none.
    /// </summary>
    /// <param name="fits">The cars it can mean, none when nobody knows the word.</param>
    internal static bool NamesOne(string word, IReadOnlyList<string> fits) => !Ordinary.Contains(word)
        && (fits.Count == 0 || Array.Exists(Classes, word.Contains) || fits.Select(folder => string.Join(' ', Classes.Where(one => Table.TryGetValue(folder, out var car) && car.Words.Contains(one)))).Distinct().Count() == 1);

    /// <summary>The car whose folder has exactly this name, in a zip that is built like the folders of the game. Null when there is none.</summary>
    internal static string? ByFolder(string folder, IReadOnlyDictionary<string, string> learned) => Table.TryGetValue(folder, out var car) ? car.Folder : learned.Keys.FirstOrDefault(known => known.Equals(folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>The cars a name can mean, by their folders. One = sure, several = ask, null = it names none.</summary>
    /// <param name="taken">Words that mean something else already. Those that name the car are added.</param>
    /// <param name="learned">Cars that are not in our table, folder and name.</param>
    /// <param name="isUsed">The driver has setups of this car.</param>
    internal static Found? Find(string[] words, bool[] taken, IReadOnlyDictionary<string, string> learned, Func<string, bool> isUsed)
    {
        Known[] cars = [.. Table.Values, .. learned.Where(car => !Table.ContainsKey(car.Key)).Select(car => new Known(car.Key, car.Value, ""))];
        var parts = learned.Count == 0 ? Parts : cars.SelectMany(car => car.Words).ToHashSet();
        var (found, meant) = (default(HashSet<Known>), new List<string>());
        for (var from = 0; from < words.Length; from++)
        {
            // Words of cars that stand together, "m4gt3" taken apart into "m4" and "gt3".
            var run = new List<(string Part, int Word)>();
            for (; from < words.Length && !taken[from] && Split(words[from], parts) is { } split; from++) run.AddRange(split.Select(part => (part, from)));
            if (Longest(cars, run) is not var (fits, start, count)) continue;
            meant.Add(string.Concat(run.Skip(start).Take(count).Select(part => part.Part).Distinct()));
            foreach (var (_, word) in run.Skip(start).Take(count)) taken[word] = true;
            if (found is null) found = fits;
            // "Cup9922 ... PorscheCup": the second one says less, and both are true. When they contradict each other all are possible.
            else if (found.Overlaps(fits)) found.IntersectWith(fits);
            else found.UnionWith(fits);
        }
        if (found is null) return null;
        if (found.Any(car => !car.IsOld)) found.RemoveWhere(car => car.IsOld && !isUsed(car.Folder));
        // "Mercedes-AMG GT3 2020": a year decides when several cars are left, and says nothing otherwise.
        if (found.Count > 1 && found.Where(car => words.Where((word, i) => !taken[i]).Contains(car.Year)).ToHashSet() is { Count: > 0 } ofYear) found = ofYear;
        return new Found([.. found.Select(car => car.Folder).Order(StringComparer.Ordinal)], string.Join(' ', meant));
    }

    /// <param name="Words">What named it, "992 cup": so an answer can be remembered for the next time.</param>
    internal sealed record Found(IReadOnlyList<string> Folders, string Words);

    /// <summary>The most words in a row that fit to a car, and all cars they fit to.</summary>
    private static (HashSet<Known> Cars, int Start, int Count)? Longest(Known[] cars, List<(string Part, int Word)> run)
    {
        for (var count = run.Count; count > 0; count--)
        {
            var (fits, first) = (new HashSet<Known>(), -1);
            for (var start = 0; start + count <= run.Count; start++)
            {
                var some = run.GetRange(start, count);
                if (some.TrueForAll(part => SaysNothing(part.Part))) continue;
                var before = fits.Count;
                fits.UnionWith(cars.Where(car => some.TrueForAll(part => car.Words.Contains(part.Part))));
                if (first < 0 && fits.Count > before) first = start;
            }
            if (first >= 0) return (fits, first, count);
        }
        return null;
    }

    private static bool SaysNothing(string part) => Ordinary.Contains(part) || (part.Length < 3 && (part.All(char.IsAsciiDigit) || part.All(char.IsAsciiLetter)));

    /// <summary>A word as words of cars that stand in it without a gap, as few as possible. Null when something else is in it.</summary>
    private static string[]? Split(string word, HashSet<string> parts)
    {
        const int longest = 40;
        if (parts.Contains(word)) return [word];
        if (word.Length > longest) return null;
        string[]? best = null;
        for (var end = word.Length - 1; end > 0; end--)
            if (parts.Contains(word[..end]) && Split(word[end..], parts) is { } rest && (best is null || rest.Length + 1 < best.Length)) best = [word[..end], .. rest];
        return best;
    }

    private sealed class Known(string folder, string name, string more)
    {
        public string Folder => folder;
        public string Name => name;
        public bool IsOld { get; } = more.StartsWith(Old, StringComparison.Ordinal);
        /// <summary>Not those of the folder: "astonmartin dbr9" would make every Aston Martin this one. Single letters say nothing, only the R of "GT3 R" does.</summary>
        public HashSet<string> Words { get; } = [.. NameWords.Of($"{name} {more}").Where(word => word != Old && (word.Length > 1 || word == "r") && !IsYear(word))];
        /// <summary>The one in its name, empty when there is none.</summary>
        public string Year { get; } = NameWords.Of(name).FirstOrDefault(IsYear) ?? "";

        private static bool IsYear(string word) => word.Length == 4 && word[..2] is "19" or "20" && word.All(char.IsAsciiDigit);
    }
}
