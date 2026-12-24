using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>
/// An invented race of which the truth is known, told as the real games tell it: iRacing counts places and gaps only when a car comes over
/// the line, the others know no incident points. A test can change every frame before the race state sees it.
/// </summary>
internal sealed class FactsRace
{
    public static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: true);
    private const double Often = 60, Long = 200;
    private readonly Queue<(double At, FactSheet Sheet)> _pictures = new();
    /// <summary>For every car when it came over the line, by the number of laps it had done then, and how far it was at the last look.</summary>
    private readonly List<double>[] _lines = [.. Enumerable.Range(0, Frame.MaxCars).Select(_ => new List<double>())];
    private readonly (double Distance, double At)[] _before = new (double, double)[Frame.MaxCars];
    private long _seen;

    public FactsRace(DemoScript script, IKnowledge? knowledge = null)
    {
        Truth = new RaceSimulator(script);
        Race = new RaceState(knowledge ?? NoKnowledge.Instance);
        Info = Truth.Info;
        if (script.Sim != Sim.IRacing) Info = Info with { Rules = Info.Rules with { IncidentPenaltyAt = -1, IncidentPenaltyEvery = -1 } };
    }

    public RaceSimulator Truth { get; }
    public RaceState Race { get; }
    public Frame Frame { get; } = new();
    public RaceInfo Info { get; set; }
    /// <summary>The picture of some laps ago, null in the first minutes.</summary>
    public FactSheet? Earlier => _pictures.TryPeek(out var oldest) && Truth.Time - oldest.At > Long / 2 ? oldest.Sheet : null;
    /// <summary>What the game shows differently from the invented race.</summary>
    public Action<Frame>? Twist { get; set; }
    /// <summary>Share of the lap by which the line lies before that of the invented race, whose cars stand in their boxes just before it. On many tracks the boxes are behind the line.</summary>
    public double LineEarlier { get; init; }

    /// <summary>Laps driven as a decimal number.</summary>
    public double Distance(int car) => Truth.Distance(car) + LineEarlier;

    /// <param name="step">Half a second is fine for laps long ago.</param>
    public FactsRace To(double seconds, double step = 0.5, Action<RaceEvent>? news = null, Action? each = null)
    {
        Truth.RunUntil(seconds, step, Frame, _ =>
        {
            TellAsTheGameDoes();
            Twist?.Invoke(Frame);
            Race.Update(Frame, Info);
            while (Race.Events.TryNext(ref _seen, out var next)) news?.Invoke(next);
            if (_pictures.Count == 0 || Truth.Time - _pictures.Last().At >= Often) _pictures.Enqueue((Truth.Time, Whole()));
            while (_pictures.Count > 1 && Truth.Time - _pictures.Peek().At > Long) _pictures.Dequeue();
            each?.Invoke();
        });
        return this;
    }

    /// <summary>Runs until the player stands in front of something, at most so many seconds.</summary>
    public bool Until(Func<bool> reached, double atMost, double step = 0.1)
    {
        for (var end = Truth.Time + atMost; Truth.Time < end;)
        {
            To(Truth.Time + step, step);
            if (reached()) return true;
        }
        return false;
    }

    private void TellAsTheGameDoes()
    {
        for (var car = 0; car < Truth.CarCount; car++)
        {
            ref var sample = ref Frame.Cars[car];
            var (distance, before, lines) = (Distance(car), _before[car], _lines[car]);
            if (LineEarlier > 0) (sample.LapsCompleted, sample.LapFraction) = (Math.Max(-1, (int)Math.Floor(distance)), (float)(distance - Math.Floor(distance)));
            sample.Lap = sample.LapsCompleted + 1;
            // The same lap has the same number for everybody; what nobody has seen has no time.
            while (lines.Count <= Math.Floor(distance)) lines.Add(before.At > 0 ? before.At + ((lines.Count - before.Distance) / (distance - before.Distance) * (Truth.Time - before.At)) : double.NaN);
            _before[car] = (distance, Truth.Time);
        }
        if (Frame.Sim != Sim.IRacing)
        {
            (Frame.Player.Incidents, Frame.Player.TeamIncidents) = (-1, -1);
            Frame.Known |= KnownFacts.BodyDamage | KnownFacts.Punctures;
            return;
        }
        if (Truth.Phase != SessionPhase.Racing) return;
        var order = Enumerable.Range(0, Truth.CarCount).OrderByDescending(car => _lines[car].Count).ThenBy(car => _lines[car].Count > 0 ? _lines[car][^1] : -Distance(car)).ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var (car, laps) = (order[i], _lines[order[i]].Count - 1);
            ref var sample = ref Frame.Cars[car];
            (sample.Position, sample.ClassPosition) = (i + 1, 1 + order.Take(i).Count(other => Truth.ClassOf(other) == Truth.ClassOf(car)));
            sample.TimeBehindLeader = i == 0 ? 0 : laps > 0 && _lines[order[0]].Count > laps && _lines[car][laps] - _lines[order[0]][laps] is > 0 and var behind ? (float)behind : float.NaN;
        }
    }

    public FactSheet Whole(PictureRules? rules = null) => RacePicture.Whole(Race, rules ?? Rules);

    public FactSheet For(string call, CallSubject? subject = null) => RacePicture.For(call, Race, Rules, subject);

    /// <summary>The strategist says only what the test plants.</summary>
    public FactsRace WithoutStrategist()
    {
        Planted.Silence(Race);
        return this;
    }

    /// <summary>Puts a result into a module that nobody can bring about by playing.</summary>
    public static void Plant(object module, string property, object? value)
    {
        // A stop now is the first of the stops on the next laps.
        if (module is StrategyDesk && value is RejoinForecast now && typeof(StrategyDesk).GetProperty(property)!.SetMethod is null) (property, value) = (nameof(StrategyDesk.Rejoin), new[] { now });
        Planted.Set(module, property, value);
    }
}

internal static class Sheets
{
    public static Fact? Find(this FactSheet sheet, string path) => sheet.Facts.Where(fact => fact.Path == path && fact.Kind != FactKind.NotReported).Select(fact => (Fact?)fact).FirstOrDefault();

    public static float Value(this FactSheet sheet, string path) => sheet.Find(path)?.Value ?? throw new ArgumentException($"{path} is not in the sheet: {sheet.ToJson()}");

    public static string? Text(this FactSheet sheet, string path) => sheet.Find(path)?.Text;

    public static bool Has(this FactSheet sheet, string path) => sheet.Find(path) is not null;
}
