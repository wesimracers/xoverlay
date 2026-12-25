using System.Text.Json.Serialization;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>
/// All runs with one car on one track, over all evenings, and what they prove. Tracks are not mixed: a wing that helps at
/// Monza hurts elsewhere. Belongs to the worker.
/// </summary>
internal sealed class RunBook
{
    /// <summary>The store does not read files above a megabyte. Lap times are kept much longer than corners. Some drivers turn a knob on every other lap, so runs can be short.</summary>
    private const int MostRuns = 200, MostLaps = 800, MostPasses = 6000, MostNotes = 1000;
    /// <summary>Share of the lap within which two corners are the same one: the slowest point is not in the same place on every evening.</summary>
    private const float SamePlace = 0.015f;
    private readonly IKnowledge _knowledge;
    /// <summary>A book of many evenings is large. The run that goes on has a small file of its own.</summary>
    private readonly KnowledgeKey _key, _openKey;
    private IReadOnlyList<Corner>? _today;

    public RunBook(IKnowledge knowledge, Sim sim, string track, string car)
    {
        (_knowledge, _key, _openKey) = (knowledge, new KnowledgeKey("test-runs", sim, track, car), new KnowledgeKey("test-run-now", sim, track, car));
        var known = knowledge.Load(_key, RunsJson.Default.RunsDocument);
        (Runs, Corners) = ([.. (known?.Runs ?? []).Select(run => run.Open())], known?.Corners ?? new Dictionary<int, KnownCorner>());
        Interrupted = knowledge.Load(_openKey, RunsJson.Default.RunsDocument)?.Runs is [var open, ..] ? open.Open() : null;
        if (Interrupted is not null) Take(Interrupted);
    }

    /// <summary>The app, or the PC, has ended in the middle of this run.</summary>
    public TestRun? Interrupted { get; }

    /// <summary>By the number they have in the runs.</summary>
    public IReadOnlyDictionary<int, KnownCorner> Corners { get; private set; }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<TestRun> Runs { get; private set; }

    /// <summary>Adds a run, or puts it in the place of the same one that has gone on since.</summary>
    public void Take(TestRun run)
    {
        List<TestRun> runs = [.. Runs.Where(known => known.At != run.At).Append(run).OrderBy(known => known.At)];
        while (runs.Count > MostRuns || (runs.Count > 1 && runs.Sum(known => known.Laps.Count) > MostLaps)) runs.RemoveAt(0);
        for (var i = 0; i < runs.Count - 1 && runs.Sum(known => known.Passes.Count) > MostPasses; i++) runs[i] = runs[i] with { Passes = [] };
        for (var i = 0; i < runs.Count - 1 && runs.Sum(known => known.Feelings.Count) > MostNotes; i++) runs[i] = runs[i] with { Feelings = [] };
        Runs = runs;
    }

    /// <summary>The run that goes on, after every lap of it. Null when it is over and the book has it.</summary>
    public void SaveOpen(TestRun? run) => _knowledge.Save(_openKey, new RunsDocument { Runs = run is null ? [] : [StoredRun.Of(run)] }, RunsJson.Default.RunsDocument);

    public void Save() => _knowledge.Save(_key, new RunsDocument { Runs = [.. Runs.Select(StoredRun.Of)], Corners = Corners, GameBuild = Runs.Count > 0 ? Runs[^1].GameBuild : "" }, RunsJson.Default.RunsDocument);

    /// <summary>
    /// The corners as they are counted now. After more laps the app may know one more or one less than on the evening before:
    /// then the older runs get the numbers of today. Gives back the new number of every old one, 0 = it is gone, or null when nothing has changed.
    /// </summary>
    /// <param name="length">Metres of a lap.</param>
    public IReadOnlyDictionary<int, int>? Know(IReadOnlyList<Corner> today, float length = float.NaN)
    {
        if (today.Count == 0 || ReferenceEquals(today, _today)) return null;
        _today = today;
        var before = Corners;
        Corners = Named(today, length);
        var numbers = before.ToDictionary(old => old.Key, old => today.Where(corner => Apart(corner, old.Value) < SamePlace).MinBy(corner => Apart(corner, old.Value))?.Number ?? 0);
        if (numbers.All(corner => corner.Key == corner.Value)) return null;
        Runs = [.. Runs.Select(run => run with
        {
            Passes = [.. run.Passes.Where(pass => numbers.GetValueOrDefault(pass.Corner) > 0).Select(pass => pass with { Corner = numbers[pass.Corner] })],
            Feelings = [.. run.Feelings.Select(note => note with { Corner = numbers.GetValueOrDefault(note.Corner) })],
        })];
        return numbers;

        static float Apart(Corner corner, KnownCorner old) => MathF.Abs(corner.Apex - old.Place) is var apart && apart > 0.5f ? 1 - apart : apart;
    }

    private static Dictionary<int, KnownCorner> Named(IReadOnlyList<Corner> corners, float length)
    {
        var names = corners.Select(NameOf).ToList();
        return corners.Select((corner, i) => (corner.Number, Known: new KnownCorner(names[i] + Part(i), corner.Apex))).ToDictionary(corner => corner.Number, corner => corner.Known);

        string NameOf(Corner corner)
        {
            if (corner.Called.Length > 0) return corner.Called;
            var words = corner.Official > 0 ? $"turn {corner.Official}" : SessionNumbers.WordsFor(corner, corner.Apex, length);
            return char.ToUpperInvariant(words[0]) + words[1..];
        }

        // The two halves of one turn have the same number.
        string Part(int i) => names.Count(name => name == names[i]) == 1 ? "" : $", part {names.Take(i + 1).Count(name => name == names[i])}";
    }

    /// <summary>
    /// The driver's own spread from lap to lap here, in percent of the lap: how much two laps in a row differ, so that fuel
    /// and tyres stay out of it. NaN until there are ten such pairs.
    /// </summary>
    public double Noise
    {
        get
        {
            const double usual = 0.35;
            var apart = Runs.SelectMany(run => Judge.Counted(run) is var laps ? laps.Zip(laps.Skip(1)).Where(pair => pair.Second.Number == pair.First.Number + 1).Select(pair => Math.Abs(pair.Second.Time / pair.First.Time - 1) * 100.0) : []).ToList();
            if (apart.Count < 10) return double.NaN;
            var seen = 1.4826 * Judge.MiddleOf(apart) / Math.Sqrt(2);
            return Math.Sqrt(((apart.Count * seen * seen) + (6 * usual * usual)) / (apart.Count + 6));
        }
    }

    /// <summary>A normal clean lap in seconds, NaN when there is none.</summary>
    public double UsualLap => Judge.MiddleOf(Runs.SelectMany(Judge.Counted).Select(lap => (double)lap.Time));

    /// <summary>How much faster the second setup is than the first.</summary>
    public Evidence Compare(ShelfSetup first, ShelfSetup second, IReadOnlyList<ShelfSetup> shelf) => TimeOf(SidesOf(first, second, shelf), first, second, shelf);

    /// <summary>The same for another measure, in one phase of the corners.</summary>
    public Evidence Compare(ShelfSetup first, ShelfSetup second, Measure about, FeelingPhase phase, IReadOnlyList<ShelfSetup> shelf) =>
        Judge.Compare(SidesOf(first, second, shelf), about, Scale.Of(about).Noise * 2, phase: phase, season: SeasonOf(shelf));

    /// <summary>Everything the runs say about the second setup against the first.</summary>
    public SetupResult ResultOf(ShelfSetup first, ShelfSetup second, IReadOnlyList<ShelfSetup> shelf)
    {
        var sides = SidesOf(first, second, shelf);
        var time = TimeOf(sides, first, second, shelf);
        var (other, race) = RaceWorth.Of(sides, time);
        return new SetupResult(second, time, race, other, About(Measure.Balance), About(Measure.SlideSeconds));

        Evidence About(Measure about) => Judge.Compare(sides, about, Scale.Of(about).Noise * 2, season: SeasonOf(shelf));
    }

    private Evidence TimeOf(IReadOnlyList<RunSide> sides, ShelfSetup first, ShelfSetup second, IReadOnlyList<ShelfSetup> shelf) =>
        Judge.Compare(sides, Measure.LapTime, SetupDifference.ExpectedGain(SetupDifference.Between(first.Sheet, second.Sheet, null)), Noise, season: SeasonOf(shelf));

    private static int SeasonOf(IReadOnlyList<ShelfSetup> shelf) => shelf.Select(setup => Judge.SeasonOf(setup.Build)).DefaultIfEmpty().Max();

    /// <summary>
    /// The runs that say something about this pair. Not only those with exactly these two setups: when the same change was
    /// tried on another evening from another starting point, with a softer bar on both sides for example, it counts too.
    /// </summary>
    private List<RunSide> SidesOf(ShelfSetup first, ShelfSetup second, IReadOnlyList<ShelfSetup> shelf)
    {
        var (one, two) = (SetupReader.Read(first.Sheet), SetupReader.Read(second.Sheet));
        HashSet<string> changed = [.. SetupReader.Apart(one, two).Paths];
        var places = new Dictionary<long, (bool Other, string Besides)>();
        foreach (var setup in shelf.Append(first).Append(second).DistinctBy(setup => setup.Print))
        {
            var here = SetupReader.Read(setup.Sheet);
            var apart = SetupReader.Apart(one, here).Paths;
            var (isFirst, isSecond) = (!apart.Any(changed.Contains), !SetupReader.Apart(two, here).Paths.Any(changed.Contains));
            if (isFirst != isSecond) places[setup.Print] = (isSecond, string.Join(';', apart.Where(path => !changed.Contains(path)).Order(StringComparer.Ordinal).Select(path => $"{path}={here[path]?.Text}")));
        }
        return [.. Runs.Where(run => places.ContainsKey(run.Print)).Select(run => new RunSide(run, places[run.Print].Other, places[run.Print].Besides))];
    }
}

/// <param name="Place">Its slowest point as a share of the lap.</param>
internal sealed record KnownCorner(string Name, float Place);

internal sealed record RunsDocument : KnowledgeDocument
{
    public IReadOnlyDictionary<int, KnownCorner> Corners { get; init; } = new Dictionary<int, KnownCorner>();
    public IReadOnlyList<StoredRun> Runs { get; init; } = [];
}

/// <summary>A run as it is kept: of the corners only what comparisons need, as a row of numbers, or a season would fill the disk.</summary>
/// <param name="Controls">Only those the car has: number of the control and its value in turns.</param>
/// <param name="Passes">Ten numbers for every pass, see <see cref="Of"/>.</param>
internal sealed record StoredRun(string Setup, long Print, long Session, DateTimeOffset At, string GameBuild, IReadOnlyList<float> Controls, IReadOnlyList<LapRecord> Laps, IReadOnlyList<float> Passes, IReadOnlyList<FeelingNote> Feelings)
{
    private const int Size = 10, LongestNote = 200;

    public static StoredRun Of(TestRun run) => new(run.Setup, run.Print, run.Session, run.At, run.GameBuild,
        [.. run.Controls.SelectMany((value, i) => float.IsNaN(value) ? [] : new[] { i, Short(value) })],
        [.. run.Laps.Select(lap => lap with { Time = Short(lap.Time), EndedAt = Math.Round(lap.EndedAt, 1), FuelUsed = Short(lap.FuelUsed), FuelLeft = Short(lap.FuelLeft), EnergyUsed = Short(lap.EnergyUsed), TrackTemp = Short(lap.TrackTemp), TrafficCost = Short(lap.TrafficCost) })],
        [.. run.Passes.SelectMany(pass => new[] { pass.Corner, pass.Lap, pass.Time, pass.BalanceEntry, pass.BalanceMiddle, pass.BalanceExit, pass.SlideSeconds, pass.BrakePoint, pass.Gear, pass.Traffic ? 1 : 0 }).Select(Short)],
        [.. run.Feelings.Select(note => note.Words.Length > LongestNote ? note with { Words = note.Words[..LongestNote] } : note)]);

    public TestRun Open()
    {
        var controls = new float[(int)InCarControl.Count];
        Array.Fill(controls, float.NaN);
        for (var i = 0; i + 1 < Controls.Count; i += 2)
            if (Controls[i] < controls.Length) controls[(int)Controls[i]] = Controls[i + 1];
        var passes = new List<CornerPass>(Passes.Count / Size);
        for (var i = 0; i + Size <= Passes.Count; i += Size)
            passes.Add(new CornerPass
            {
                Corner = (int)Passes[i], Lap = (int)Passes[i + 1], Time = Passes[i + 2], BalanceEntry = Passes[i + 3], BalanceMiddle = Passes[i + 4], BalanceExit = Passes[i + 5], SlideSeconds = Passes[i + 6], BrakePoint = Passes[i + 7],
                Gear = (sbyte)Passes[i + 8], Traffic = Passes[i + 9] > 0,
            });
        return new TestRun(Setup, At, GameBuild, controls, Laps, passes, Feelings) { Print = Print, Session = Session };
    }

    private static float Short(float value) => MathF.Round(value, 3);
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(RunsDocument))]
internal sealed partial class RunsJson : JsonSerializerContext;
