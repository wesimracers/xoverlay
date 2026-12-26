using System.Text;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;

namespace Wsr.Core.History;

/// <summary>One text on the screen and where it stood in its overlay.</summary>
public sealed record ShownText(string Overlay, Box Box, string Text)
{
    public static IEnumerable<ShownText> In(string overlay, DisplayList list)
    {
        var all = new List<ShownText>(list.Count);
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text) all.Add(new ShownText(overlay, command.Box, list.TextOf(command).ToString()));
        return all;
    }
}

/// <summary>The readable part of a problem report: what the driver saw, and the numbers behind it. Names of people are taken out.</summary>
internal static class ReportText
{
    private const string Somebody = "(name)";

    /// <summary>The numbers of the driver's car, of the car in question and of the two around the driver. On the race thread.</summary>
    public static List<string> Facts(RaceState race, string what)
    {
        var frame = race.Frame;
        var lines = new List<string>
        {
            $"session time {frame.SessionTime:F3}, left {frame.TimeRemaining:F1}, phase {frame.Phase}, flags {frame.Flags}, cars {frame.CarCount}, last data {race.Now:F3}",
            $"fuel {frame.Player.FuelLitres:F2}, per lap {race.Fuel.PerLap:F2}, laps left {race.Fuel.LapsLeft:F2}, laps in total {race.Finish.LapsTotal}",
        };
        var cars = new List<int> { race.Me };
        if (int.TryParse(what[(what.IndexOf(':', StringComparison.Ordinal) + 1)..], out var asked)) cars.Add(asked);
        if (race.Relative.Ahead.Length > 0) cars.Add(race.Relative.Ahead[0].Car);
        if (race.Relative.Behind.Length > 0) cars.Add(race.Relative.Behind[0].Car);
        foreach (var car in cars.Distinct())
        {
            if ((uint)car >= (uint)frame.CarCount || race.Info.Driver(car) is not { } driver) continue;
            ref readonly var sample = ref frame.Cars[car];
            var gap = race.Me < 0 || car == race.Me ? Reading.Unknown : race.Curves.Gap(car, race.Me);
            lines.Add($"{(car == race.Me ? "my car" : "car")} {car}, number {driver.CarNumber}, {driver.ClassName}, {CarOf(race.Info, driver.CarName)}: place {sample.Position} ({sample.ClassPosition} in class), laps {sample.LapsCompleted}, at {sample.LapFraction:F5} of the lap, {sample.Spot}, "
                + $"last {sample.LastLap:F3}, best {sample.BestLap:F3}, game gap {sample.TimeBehindLeader:F3}, seconds to my car {gap.Value:F3} ({gap.Trust}), seen {frame.SessionTime - sample.SeenAt:F2} s ago, speed {sample.Speed:F1}, tyre {(sample.Tyre == '\0' ? '?' : sample.Tyre)}");
        }
        return lines;
    }

    public static string Write(string what, IReadOnlyList<string> facts, IReadOnlyList<ShownText> shown, RaceInfo info)
    {
        var names = BeginningsOfNames(info);
        var text = new StringBuilder();
        text.AppendLine($"wesimracers {typeof(ReportText).Assembly.GetName().Version?.ToString(3)}, report of a problem");
        text.AppendLine($"Looked wrong: {(what.Length == 0 ? "not said" : WithoutNames(what, names))}");
        text.AppendLine($"Saved: {DateTime.Now:yyyy-MM-dd HH:mm}, system {Environment.OSVersion.Version}");
        text.AppendLine($"Game: {info.Sim} {info.GameBuild}, {info.Track.Name} {info.Track.Layout}, {CarOf(info, info.PlayerCar.Name)}");
        text.AppendLine();
        text.AppendLine("What the overlays said");
        text.AppendLine(Of(shown, cell => WithoutNames(cell, names)));
        text.AppendLine("What the app knew");
        foreach (var fact in facts) text.AppendLine("  " + fact);
        return text.ToString();
    }

    /// <summary>The texts of every overlay, row by row as they stand on the screen.</summary>
    /// <param name="clean">What becomes of each of them.</param>
    public static string Of(IReadOnlyList<ShownText> shown, Func<string, string> clean)
    {
        var text = new StringBuilder();
        foreach (var overlay in shown.GroupBy(shown => shown.Overlay))
        {
            text.AppendLine($"[{overlay.Key}]");
            foreach (var row in Rows(overlay)) text.AppendLine("  " + string.Join(" | ", row.Select(cell => clean(cell.Text))));
        }
        return text.ToString();
    }

    private static string CarOf(RaceInfo info, string name) => Nameless.IsTeam(info, name) ? Somebody : name;

    /// <summary>Texts whose middles are on the same height, from left to right.</summary>
    private static IEnumerable<List<ShownText>> Rows(IEnumerable<ShownText> overlay)
    {
        List<ShownText> row = [];
        foreach (var cell in overlay.OrderBy(cell => Middle(cell)))
        {
            if (row.Count > 0 && Middle(cell) - Middle(row[0]) > Math.Min(cell.Box.Height, row[0].Box.Height) / 2)
            {
                yield return [.. row.OrderBy(cell => cell.Box.X)];
                row = [];
            }
            row.Add(cell);
        }
        if (row.Count > 0) yield return [.. row.OrderBy(cell => cell.Box.X)];

        static int Middle(ShownText cell) => cell.Box.Y + (cell.Box.Height / 2);
    }

    /// <summary>Overlays cut names or show only three letters, so every beginning of a name counts. Words of cars and classes that also stand in a team name are kept.</summary>
    internal static HashSet<string> BeginningsOfNames(RaceInfo info)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drivers = info.Drivers.OfType<DriverEntry>().ToList();
        var harmless = drivers.SelectMany(driver => Words(Nameless.IsTeam(info, driver.CarName) ? driver.ClassName : $"{driver.CarName} {driver.ClassName}")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var word in drivers.SelectMany(driver => Words(driver.Name).Concat(Words(driver.TeamName).Where(word => !harmless.Contains(word)))))
        {
            // Two letters say nothing in our script unless they are the whole name, "Li Wu". In Chinese script one is enough.
            var least = word[0] < 0x250 ? Math.Clamp(word.Length, 2, 3) : 1;
            for (var length = least; length <= word.Length; length++) known.Add(word[..length]);
        }
        return known;
    }

    internal static string WithoutNames(string text, HashSet<string> names) => Words(text).Any(names.Contains) ? Somebody : text;

    private static IEnumerable<string> Words(string text)
    {
        for (var from = 0; from < text.Length; from++)
        {
            if (!char.IsLetter(text[from])) continue;
            var to = from;
            while (to < text.Length && char.IsLetter(text[to])) to++;
            yield return text[from..to];
            from = to;
        }
    }
}
