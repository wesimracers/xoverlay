using System.Text.Json;
using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>
/// Takes everything out of a recording that tells who drove: names, teams, ids, the number of the event, and the driver's
/// setup with its name. People become "Driver 1", "Driver 2"; a driver change stays a driver change. What was learned earlier
/// and the driver's own words are left out completely. The frames hold numbers only.
/// </summary>
public static class Nameless
{
    public static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        RecordingFile.Begin(target);
        foreach (var part in From(RecordingFile.Parts(source).Select(place => RecordingFile.Read(source, place)))) RecordingFile.Write(target, part);
    }

    internal static IEnumerable<Part> From(IEnumerable<Part> parts)
    {
        var people = new Numbering<(long, string)>();
        var teams = new Numbering<string>();
        var entries = new Numbering<long>();
        foreach (var part in parts)
        {
            if (part.Kind != PartKind.Learned) yield return part.Kind switch { PartKind.Info => Clean(part), PartKind.Inputs => WithoutWords(part), _ => part };
        }

        Part Clean(Part part)
        {
            var info = JsonSerializer.Deserialize(RecordingFile.TextOf(part), RecordingJson.Default.RaceInfo)!;
            info = info with
            {
                EventKey = "", Setup = null, PlayerCar = info.PlayerCar with { SetupName = "" },
                Drivers = [.. info.Drivers.Select(driver => driver is null ? null : driver with
                {
                    Name = $"Driver {people.Of((driver.DriverId, driver.Name))}", TeamName = $"Team {teams.Of(driver.TeamName)}",
                    DriverId = driver.DriverId == 0 ? 0 : people.Of((driver.DriverId, driver.Name)), EntryId = entries.Of(driver.EntryId),
                })],
            };
            return RecordingFile.Text(PartKind.Info, part.First, JsonSerializer.SerializeToUtf8Bytes(info, RecordingJson.Default.RaceInfo));
        }
    }

    private static Part WithoutWords(Part part)
    {
        var inputs = JsonSerializer.Deserialize(RecordingFile.TextOf(part), RecordingJson.Default.RaceInputs)!;
        inputs = inputs with { Orders = [.. inputs.Orders.Select(order => order with { Words = "" })] };
        return RecordingFile.Text(PartKind.Inputs, part.First, JsonSerializer.SerializeToUtf8Bytes(inputs, RecordingJson.Default.RaceInputs));
    }

    /// <summary>1 for the first one that is asked for, 2 for the next.</summary>
    private sealed class Numbering<T> where T : notnull
    {
        private readonly Dictionary<T, int> _known = [];

        public int Of(T value) => _known.TryGetValue(value, out var number) ? number : _known[value] = _known.Count + 1;
    }
}
