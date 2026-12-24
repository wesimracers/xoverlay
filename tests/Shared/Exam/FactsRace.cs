using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>An invented race of which the truth is known. A test can change every frame before the race state sees it.</summary>
internal sealed class FactsRace
{
    public static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: true);
    private const double Often = 60, Long = 200;
    private readonly Queue<(double At, FactSheet Sheet)> _pictures = new();
    private long _seen;

    public FactsRace(DemoScript script, IKnowledge? knowledge = null)
    {
        Truth = new RaceSimulator(script);
        Race = new RaceState(knowledge ?? NoKnowledge.Instance);
        Info = Truth.Info;
    }

    public RaceSimulator Truth { get; }
    public RaceState Race { get; }
    public Frame Frame { get; } = new();
    public RaceInfo Info { get; set; }
    /// <summary>The picture of some laps ago, null in the first minutes.</summary>
    public FactSheet? Earlier => _pictures.TryPeek(out var oldest) && Truth.Time - oldest.At > Long / 2 ? oldest.Sheet : null;
    /// <summary>What the game shows differently from the invented race.</summary>
    public Action<Frame>? Twist { get; set; }

    /// <param name="step">Half a second is fine for laps long ago.</param>
    public FactsRace To(double seconds, double step = 0.5, Action<RaceEvent>? news = null, Action? each = null)
    {
        Truth.RunUntil(seconds, step, Frame, _ =>
        {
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

    public FactSheet Whole(PictureRules? rules = null) => RacePicture.Whole(Race, rules ?? Rules);

    public FactSheet For(string call, CallSubject? subject = null) => RacePicture.For(call, Race, Rules, subject);

    /// <summary>Puts a result into a module that nobody can bring about by playing.</summary>
    public static void Plant(object module, string property, object? value)
    {
        var found = module.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new ArgumentException($"{module.GetType().Name} has no {property}.");
        found.SetValue(module, value);
    }
}

internal static class Sheets
{
    public static Fact? Find(this FactSheet sheet, string path) => sheet.Facts.Where(fact => fact.Path == path && fact.Kind != FactKind.NotReported).Select(fact => (Fact?)fact).FirstOrDefault();

    public static float Value(this FactSheet sheet, string path) => sheet.Find(path)?.Value ?? throw new ArgumentException($"{path} is not in the sheet: {sheet.ToJson()}");

    public static string? Text(this FactSheet sheet, string path) => sheet.Find(path)?.Text;

    public static bool Has(this FactSheet sheet, string path) => sheet.Find(path) is not null;
}
