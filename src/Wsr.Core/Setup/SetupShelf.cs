using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>A setup the driver has had on a car.</summary>
/// <param name="Print">See <see cref="SetupReader.PrintOf"/>.</param>
/// <param name="Told">What the driver or the game has said about its origin, Unknown = nobody has said anything yet.</param>
/// <param name="From">Print of the setup it was made from, 0 when it came as it is.</param>
/// <param name="IsCopy">It was surely made from that one. False = the two are only much alike: then it is as closed as the other one, but never as open.</param>
/// <param name="Laps">Driven with it while we watched.</param>
internal sealed record ShelfSetup(long Print, string Name, SetupOrigin Told, long From, bool IsCopy, string Build, DateTimeOffset First, DateTimeOffset Last, int Laps, SetupSheet Sheet);

internal sealed record ShelfDocument : KnowledgeDocument
{
    public IReadOnlyList<ShelfSetup> Setups { get; set; } = [];
}

/// <summary>
/// Every setup seen on a car, by its content. It knows where each one came from, because the driver or the game said so or
/// because it was made from one that is known, and it alone decides what may be told to an AI. The worker changes it; any
/// thread may ask, because the lists are replaced and never changed.
/// </summary>
internal sealed class SetupShelf(IKnowledge knowledge, ICarLibrary cars) : ISetupShelf
{
    /// <summary>The store does not read files above a megabyte, and LMU writes 160 lines for a setup, twice as many as iRacing.</summary>
    private const int Most = 40, MostLines = 4500;
    /// <summary>So long the name of a setup can come after its content.</summary>
    private static readonly TimeSpan JustCame = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<(Sim Sim, string Car), IReadOnlyList<ShelfSetup>> _cars = new();
    private volatile bool _boughtAllowed;
    private volatile Labels? _labels;

    private sealed record Labels(IReadOnlyList<ShelfSetup> Setups, bool BoughtAllowed, IReadOnlyDictionary<long, string> ByPrint);

    /// <summary>The driver has allowed that values of bought setups go to the AI.</summary>
    public bool BoughtAllowed { get => _boughtAllowed; set => _boughtAllowed = value; }

    /// <summary>The setups of a car, the one that was on it last first.</summary>
    public IReadOnlyList<ShelfSetup> Of(Sim sim, string car) => _cars.TryGetValue((sim, car), out var known) ? known : Load(sim, car);

    /// <summary>Reads them again, because the driver may have erased what was learned.</summary>
    public IReadOnlyList<ShelfSetup> Load(Sim sim, string car) => _cars[(sim, car)] = knowledge.Load(Key(sim, car), SetupJson.Default.ShelfDocument)?.Setups ?? [];

    /// <summary>Takes in the setup that is on the car now and gives it back as the shelf knows it. Null while the car does not stand on its wheels yet.</summary>
    /// <param name="before">What was on the car before in this session, with all its laps. The same name and other values: the driver has changed it in the garage.</param>
    /// <param name="now">When it was seen: for one from an old recording that may be long ago.</param>
    public ShelfSetup? Take(Sim sim, SetupSheet sheet, ShelfSetup? before, string build, DateTimeOffset now)
    {
        if (sheet.Values.Count == 0 || !SetupReader.StandsOnItsWheels(sheet)) return null;
        var setups = Of(sim, sheet.CarPath);
        var known = Find(setups, sheet);
        // iRacing tells the content of the next setup and its name one after the other. When the content came first, this name, and where the game says it is from, belong to what has just come.
        if (known is { Laps: 0 } && known.Print == before?.Print && known.Name != sheet.Name && now - known.First < JustCame)
        {
            var named = known with { Name = sheet.Name, Told = sheet.Origin, From = 0, IsCopy = false, Last = now, Build = build, Sheet = sheet };
            Keep(sim, sheet.CarPath, [.. setups.Select(setup => setup == known ? named : setup)]);
            return named;
        }
        // iRacing tells the name of a setup and its content in two places. The content from before does not become the game's own because the name is already the next one's.
        var said = sheet.Origin == SetupOrigin.Game && known is not null && known.Print == before?.Print ? SetupOrigin.Unknown : sheet.Origin;
        var (from, isCopy) = known is null && said == SetupOrigin.Unknown ? ParentOf(setups, sheet, before) : (0, false);
        // Every turn in the garage is another setup. One that was only passed on the way to the next, and never driven, is not worth keeping.
        var passed = before is { Laps: 0 } && before.Name == sheet.Name ? setups.FirstOrDefault(setup => setup is { Laps: 0, Told: SetupOrigin.Unknown, From: not 0 } && setup.Print == before.Print && setup != known) : null;
        if (passed is not null && from == passed.Print) (from, isCopy) = (passed.From, isCopy && passed.IsCopy);
        var fresh = known is null
            ? new ShelfSetup(SetupReader.PrintOf(sheet), sheet.Name, said, from, isCopy, build, now, now, 0, sheet)
            : now < known.Last ? known with { First = now < known.First ? now : known.First, Told = known.Told == SetupOrigin.Unknown ? said : known.Told }
            : known with { Name = sheet.Name.Length > 0 ? sheet.Name : known.Name, Told = known.Told == SetupOrigin.Unknown ? said : known.Told, Last = now, Build = build, Sheet = sheet };
        Keep(sim, sheet.CarPath, [.. setups.Where(setup => setup != known && setup != passed).Prepend(fresh).OrderByDescending(setup => setup.Last)]);
        return fresh;
    }

    /// <summary>The driver says where a setup is from. Everything that was made from it follows.</summary>
    public void Tell(Sim sim, string car, long print, SetupOrigin origin) => Change(sim, car, print, setup => setup with { Told = origin });

    public void AddLaps(Sim sim, string car, long print, int laps) => Change(sim, car, print, setup => setup with { Laps = setup.Laps + laps });

    /// <summary>Takes a setup off the shelf. What was made from it keeps its origin.</summary>
    public void Remove(Sim sim, string car, long print) => Keep(sim, car, Without(Of(sim, car), setup => setup.Print == print));

    /// <summary>It was taken off by mistake.</summary>
    public void PutBack(Sim sim, string car, ShelfSetup setup) => Keep(sim, car, [.. Of(sim, car).Where(other => other.Print != setup.Print).Append(setup).OrderByDescending(other => other.Last)]);

    private void Change(Sim sim, string car, long print, Func<ShelfSetup, ShelfSetup> change) => Keep(sim, car, [.. Of(sim, car).Select(setup => setup.Print == print ? change(setup) : setup)]);

    /// <summary>The oldest go when there are too many, first those that were never driven. The one on the car stays.</summary>
    private void Keep(Sim sim, string car, IReadOnlyList<ShelfSetup> setups)
    {
        while (setups.Count > Most || (setups.Count > 1 && setups.Sum(setup => setup.Sheet.Values.Count) > MostLines))
        {
            var last = setups.Skip(1).OrderBy(setup => setup.Laps > 0).ThenBy(setup => setup.Last).First();
            setups = Without(setups, setup => setup == last);
        }
        _cars[(sim, car)] = setups;
        knowledge.Save(Key(sim, car), new ShelfDocument { Setups = setups, GameBuild = setups.Count > 0 ? setups[0].Build : "" }, SetupJson.Default.ShelfDocument);
    }

    private static List<ShelfSetup> Without(IReadOnlyList<ShelfSetup> setups, Predicate<ShelfSetup> goes) =>
        [.. setups.Where(setup => !goes(setup)).Select(setup => setups.Any(parent => goes(parent) && parent.Print == setup.From) ? setup with { Told = setup.Told == SetupOrigin.Unknown ? OriginOf(setups, setup) : setup.Told, From = 0 } : setup)];

    public static SetupOrigin OriginOf(IReadOnlyList<ShelfSetup> setups, ShelfSetup setup)
    {
        var isCopy = true;
        // A chain can close to a ring when somebody goes back and forth between two setups.
        for (var steps = 0; steps < Most; steps++)
        {
            if (setup.Told != SetupOrigin.Unknown) return isCopy || setup.Told == SetupOrigin.Bought ? setup.Told : SetupOrigin.Unknown;
            if (setups.FirstOrDefault(parent => parent.Print == setup.From && parent != setup) is not { } parent) break;
            isCopy &= setup.IsCopy;
            setup = parent;
        }
        return SetupOrigin.Unknown;
    }

    public bool IsRestricted(SetupOrigin origin) => origin is SetupOrigin.Unknown or SetupOrigin.Bought && !BoughtAllowed;

    /// <summary>
    /// What the setups are called, by their print. One that was changed in the garage keeps the name of its file, so the later
    /// ones of a name also say what is different from the first: "race_v3, rear wing 8 degrees".
    /// </summary>
    public static IReadOnlyDictionary<long, string> Titles(IEnumerable<ShelfSetup> setups)
    {
        var (titles, taken) = (new Dictionary<long, string>(), new HashSet<string>());
        foreach (var namesakes in setups.GroupBy(setup => setup.Name))
        {
            var first = namesakes.MinBy(setup => setup.First)!;
            foreach (var setup in namesakes.OrderBy(setup => setup.First))
            {
                var title = $"{NameOf(setup)}{(setup == first ? "" : Different(first, setup))}";
                var name = title;
                for (var number = 2; !taken.Add(name); number++) name = $"{title} ({number})";
                titles[setup.Print] = name;
            }
        }
        return titles;

        // Nobody says "race dot s t o".
        static string NameOf(ShelfSetup setup) => setup.Name.Length == 0 ? "Setup without a name" : Path.GetExtension(setup.Name) is ".sto" or ".svm" ? Path.GetFileNameWithoutExtension(setup.Name) : setup.Name;

        static string Different(ShelfSetup first, ShelfSetup setup)
        {
            var changes = SetupDifference.Between(first.Sheet, setup.Sheet, null).Where(SetupDifference.IsSetting).ToList();
            return changes.Count > 2 ? $", {changes.Count} changes" : string.Concat(changes.Select(change => $", {SettingNames.InSentence(change.Name)} {change.To}"));
        }
    }

    /// <summary>The name for an AI: a restricted setup only gets a number, and it is not used to describe others either.</summary>
    public string LabelOf(IReadOnlyList<ShelfSetup> setups, ShelfSetup setup)
    {
        // Asked for every setup and every word about it, but it only changes with the shelf.
        var known = _labels;
        if (known?.Setups != setups || known.BoughtAllowed != BoughtAllowed) _labels = known = new Labels(setups, BoughtAllowed, LabelsFor(setups));
        return known.ByPrint[setup.Print];
    }

    private Dictionary<long, string> LabelsFor(IReadOnlyList<ShelfSetup> setups)
    {
        var closed = setups.Select(setup => (Setup: setup, Origin: OriginOf(setups, setup))).Where(pair => IsRestricted(pair.Origin)).ToLookup(pair => pair.Origin, pair => pair.Setup);
        var labels = new Dictionary<long, string>(Titles(setups.Except(closed.SelectMany(alike => alike))));
        foreach (var alike in closed)
            foreach (var setup in alike) labels[setup.Print] = alike.Key == SetupOrigin.Bought ? $"bought setup {Number(alike, setup)}" : $"setup {Number(alike, setup)} of unknown origin";
        return labels;

        static int Number(IEnumerable<ShelfSetup> alike, ShelfSetup setup) => 1 + alike.Count(other => other.First < setup.First);
    }

    // ---- what other projects may ask ----

    SetupOrigin ISetupShelf.OriginOf(SetupSheet sheet) => Entry(sheet) is var (setups, setup) ? OriginOf(setups, setup) : SetupOrigin.Unknown;

    public SetupForAi ForAi(SetupSheet sheet)
    {
        if (Entry(sheet) is not var (setups, setup)) return SetupForAi.Unknown;
        var origin = OriginOf(setups, setup);
        // Tyre pressures are left out everywhere: nobody shall give advice on them.
        return new SetupForAi(LabelOf(setups, setup), origin, IsRestricted(origin) ? null :
            [.. SetupReader.Read(sheet).All.Where(line => line.Meaning is { Kind: LineKind.Setting or LineKind.Reading, Area: not Area.Pressure }).Select(line => new SettingForAi(line.Meaning.Id, line.Text, line.Meaning.Kind == LineKind.Reading))]);
    }

    /// <summary>What may be told about the way from one setup to another. Null when one of them is restricted: the difference to a known setup would give it away.</summary>
    public IReadOnlyList<SettingChange>? ChangesForAi(SetupSheet from, SetupSheet to)
    {
        if (Entry(from) is not var (setups, one) || Entry(to) is not var (_, two) || IsRestricted(OriginOf(setups, one)) || IsRestricted(OriginOf(setups, two))) return null;
        var steps = LearnedSteps(setups);
        return [.. SetupDifference.Between(from, to, cars.Find(from.CarPath), id => steps.GetValueOrDefault(id, float.NaN)).Where(change => !SetupDifference.IsPressure(change))];
    }

    /// <summary>Where it stands on the shelf, null when it was never on a car.</summary>
    public (IReadOnlyList<ShelfSetup> Setups, ShelfSetup Setup)? Entry(SetupSheet sheet)
    {
        foreach (var ((_, car), setups) in _cars)
            if (car == sheet.CarPath && Find(setups, sheet) is { } setup) return (setups, setup);
        return null;
    }

    /// <summary>
    /// The settings of a car that are new or gone since the setup before this one, when a season of the game lies between
    /// them: older setups do not compare any more. Empty when nothing has changed. Not in LMU, where all cars have the same list.
    /// </summary>
    public static (IReadOnlyList<string> New, IReadOnlyList<string> Gone) GarageNews(IReadOnlyList<ShelfSetup> setups, ShelfSetup now)
    {
        if (now.Sheet.Positions.Count > 0 || setups.FirstOrDefault(setup => setup.Print != now.Print) is not { } old || Judge.SeasonOf(old.Build) >= Judge.SeasonOf(now.Build)) return ([], []);
        var (before, today) = (Names(old), Names(now));
        return ([.. today.Except(before)], [.. before.Except(today)]);

        static HashSet<string> Names(ShelfSetup setup) => [.. SetupReader.Read(setup.Sheet).All.Where(SetupReader.IsPart).Select(line => line.Meaning.Id.Length > 0 ? SettingNames.NameOf(line.Meaning.Id) : line.Meaning.Name)];
    }

    /// <summary>Smallest step of every setting as far as the setups of this season show it, by id. What moves by itself shows no steps.</summary>
    public static IReadOnlyDictionary<string, float> LearnedSteps(IReadOnlyList<ShelfSetup> setups)
    {
        var season = setups.Select(setup => Judge.SeasonOf(setup.Build)).DefaultIfEmpty().Max();
        return setups.Where(setup => Judge.SeasonOf(setup.Build) == season).SelectMany(setup => SetupReader.Read(setup.Sheet).All)
            .Where(line => line.Meaning is { Kind: LineKind.Setting, Id.Length: > 0 } && SetupReader.DriftOf(line) == 0).GroupBy(line => line.Meaning.Id)
            .Select(lines => (lines.Key, Step: SetupDifference.StepOf(lines))).Where(pair => pair.Step > 0).ToDictionary(pair => pair.Key, pair => pair.Step);
    }

    // ---- recognising ----

    /// <summary>The same content, whatever it is called now.</summary>
    private static ShelfSetup? Find(IReadOnlyList<ShelfSetup> setups, SetupSheet sheet)
    {
        var print = SetupReader.PrintOf(sheet);
        return setups.FirstOrDefault(setup => setup.Print == print) ?? setups.FirstOrDefault(setup => Alike(setup.Sheet, sheet) == 1);
    }

    /// <summary>
    /// The setup this one was made from, 0 when it does not look like any. Two setups of one car always have much in common,
    /// so an open one must be all but the same, or have the same name and most settings. For a closed one less is enough.
    /// </summary>
    private static (long Print, bool IsCopy) ParentOf(IReadOnlyList<ShelfSetup> setups, SetupSheet sheet, ShelfSetup? before)
    {
        var parent = setups.Select(other =>
        {
            // LMU does not always know a name, and two setups without one have nothing to do with each other.
            var (alike, isNamesake, isClosed) = (Alike(other.Sheet, sheet), sheet.Name.Length > 0 && other.Name == sheet.Name, OriginOf(setups, other) is SetupOrigin.Unknown or SetupOrigin.Bought);
            var isCopy = alike >= (isNamesake ? 0.8f : 0.97f);
            return (Setup: other, Alike: alike, IsCopy: isCopy, IsClosed: isClosed, IsNear: isCopy || (isClosed && alike >= (isNamesake ? 0.6f : 0.85f)), WasOnCar: isNamesake && other.Print == before?.Print);
        }).Where(other => other.IsNear).OrderByDescending(other => other.WasOnCar).ThenByDescending(other => other.IsClosed).ThenByDescending(other => other.Alike).FirstOrDefault();
        return (parent.Setup?.Print ?? 0, parent.IsCopy);
    }

    /// <summary>Share of the settings that are equal, 0..1. 1 = the same setup.</summary>
    public static float Alike(SetupSheet one, SetupSheet two) => SetupReader.Apart(SetupReader.Read(one), SetupReader.Read(two)) is { Of: > 0 } apart ? 1 - ((float)apart.Paths.Count / apart.Of) : 0;

    private static KnowledgeKey Key(Sim sim, string car) => new("setups", sim, Car: car);
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(ShelfDocument))]
internal sealed partial class SetupJson : JsonSerializerContext;
