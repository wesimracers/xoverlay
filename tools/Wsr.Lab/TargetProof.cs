using System.Globalization;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>
/// The proof of the target lap. Invented drivers take one corner in another way than an invented coach, never twice the same, through the
/// same frames as in the game. What the page and the engineer find is held against what is really different.
/// </summary>
internal static class TargetProof
{
    /// <summary>Seconds, or a share of what it costs. Nobody brakes twice at the same metre: of ninety such practices half were within 0.02 s of the truth, nine of ten within 0.06 s, and the worst was 0.14 s off.</summary>
    private const float Size = 0.15f, SizeShare = 0.25f;

    private static readonly (string Name, TargetCause Cause, Func<TargetTurn[], int, TargetTurn[]> Of)[] Faults =
    [
        ("brakes 15 m earlier", TargetCause.BrakesLater, static (turns, turn) => TargetStage.BrakesEarlierAsHard(turns, turn)),
        ("brakes 15 m earlier, softly", TargetCause.BrakesLater, static (turns, turn) => TargetStage.BrakesEarlier(turns, turn)),
        ("8 km/h slower inside", TargetCause.CarriesSpeed, static (turns, turn) => TargetStage.SlowerInside(turns, turn)),
        ("foot down 20 m later", TargetCause.ThrottleEarlier, static (turns, turn) => TargetStage.ThrottleLater(turns, turn)),
        ("one gear lower", TargetCause.OtherGear, static (turns, turn) => TargetStage.LowerGear(turns, turn)),
        ("no fault at all", TargetCause.None, static (turns, _) => turns),
    ];

    /// <summary>What was found of one driver.</summary>
    /// <param name="Truth">Seconds that his fault really costs.</param>
    /// <param name="FoundAfter">Laps until the corner stood out from the others, 0 = never.</param>
    /// <param name="Others">Other corners that stood out at any time.</param>
    private sealed record Found(int Turn, float Truth, float Lost, TargetCause Cause, int FoundAfter, int Others, IReadOnlyList<string> Said);

    public static int Run(int laps, float weight)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var coach = TargetStage.Lap(TargetStage.AtTheLimit());
        var limit = TargetStage.AtTheLimit(weight);
        // What the heavier car costs is lost everywhere and no fault of any corner.
        var clean = TargetStage.Lap(limit, weight).Time;
        Console.WriteLine($"coach {coach.Time:F3} s; every driver {laps} laps{(weight > 1 ? $" with a car that is {weight - 1:P0} heavier and {clean - coach.Time:F2} s slower for it" : "")}");
        var wrong = 0;
        foreach (var (name, cause, of) in Faults)
        {
            var all = Enumerable.Range(0, TargetStage.Turns.Length).AsParallel().AsOrdered().Select(turn => Drive(of(limit, turn), turn, laps, weight, coach, clean)).ToList();
            Console.WriteLine(name);
            foreach (var found in all)
            {
                var isFound = found.FoundAfter > 0;
                var isRight = cause == TargetCause.None ? !isFound : found.Others == 0 && (!isFound || found.Cause == cause) && MathF.Abs(found.Lost - found.Truth) < Math.Max(Size, found.Truth * SizeShare);
                if (!isRight) wrong++;
                Console.WriteLine($"  {(isRight ? " " : "!")} turn {found.Turn + 1}: costs {found.Truth:F2} s, found {found.Lost:F2} s, {found.Cause}, {(isFound ? $"stands out after {found.FoundAfter} laps" : "does not stand out")}{(found.Others > 0 ? $", {found.Others} other corners named" : "")}{(found.Said.Count > 0 ? $". \"{found.Said[^1]}\"" : "")}");
            }
        }
        Console.WriteLine(wrong == 0 ? "nothing wrong" : $"{wrong} wrong");
        return wrong == 0 ? 0 : 1;
    }

    private static Found Drive(TargetTurn[] driver, int turn, int laps, float weight, TargetLap coach, float clean)
    {
        var settings = new AppSettings();
        settings.Engineer.TalkLevel = TalkLevel.Talkative;
        var (stage, line, luck) = (new TargetStage(perSecond: 20), new StageLine(), new Random(turn));
        var (race, director) = (stage.Race, new Director(line, new StageDesk(), () => settings));
        race.Settings = settings.Race;
        race.Target.Choose(coach);
        var (after, others) = (0, new HashSet<int>());
        for (var lap = 1; lap <= laps; lap++)
        {
            stage.Drive(TargetStage.Lap(TargetStage.Human(driver, luck), weight), each: _ =>
            {
                // An invented circuit has no official numbers.
                if (race.Track.Corners is [{ Official: 0 }, ..] corners) Planted.Set<IReadOnlyList<Corner>>(race.Track, nameof(TrackModel.Corners), [.. corners.Select(corner => corner with { Official = corner.Number })]);
                line.Step(race.Now);
                director.Watch(race);
            });
            foreach (var corner in race.Target.Corners)
                if (corner.Clear && corner.Corner.Number == turn + 1) after = after == 0 ? lap : after;
                else if (corner.Clear) others.Add(corner.Corner.Number);
        }
        var found = race.Target.Corners.First(corner => corner.Corner.Number == turn + 1);
        // What is lost everywhere is told apart from the corner.
        return new Found(turn, TargetStage.Lap(driver, weight).Time - clean, found.Worth, found.Cause, after, others.Count, [.. line.Heard.Where(heard => heard.Call.Name == "target.corner").Select(heard => heard.Text)]);
    }
}
