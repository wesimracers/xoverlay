using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>
/// Takes everything out of a recording that tells who drove: names, teams, ids, the number of the event and of the session
/// (worked out from it), the digits of ratings by which a profile could be found, and the driver's setup with its name.
/// People become "Driver 1", "Driver 2"; a driver change stays a driver change. What was learned earlier, the driver's own
/// words, his cars and pieces that cannot be read are left out. The frames hold nothing but numbers of the race.
/// </summary>
public static class Nameless
{
    private const long SomeSession = 1;

    public static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var parts = RecordingFile.Parts(source);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        RecordingFile.Begin(target);
        foreach (var part in From(parts.Select(place => RecordingFile.Read(source, place)))) RecordingFile.Write(target, part);
    }

    internal static IEnumerable<Part> From(IEnumerable<Part> parts)
    {
        var people = new Numbering<(long, string)>();
        var teams = new Numbering<string>();
        var cars = new Numbering<string>();
        var entries = new Numbering<long>();
        return parts.Select(Clean).OfType<Part>();

        Part? Clean(Part part)
        {
            try
            {
                return part.Kind switch
                {
                    PartKind.About => RecordingFile.Text(part.Kind, part.First, RecordingFile.ValueOf(part, RecordingJson.Default.RecordingAbout) with { SessionId = SomeSession }, RecordingJson.Default.RecordingAbout),
                    PartKind.Info => RecordingFile.Text(part.Kind, part.First, WithoutPeople(RecordingFile.ValueOf(part, RecordingJson.Default.RaceInfo)), RecordingJson.Default.RaceInfo),
                    PartKind.Inputs => RecordingFile.Text(part.Kind, part.First, WithoutWords(RaceInputs.FromText(RecordingFile.TextOf(part))).ToText()),
                    PartKind.Events or PartKind.Frames => part,
                    _ => null,
                };
            }
            catch (Exception error) when (RecordingFile.IsDamage(error))
            {
                return null;
            }
        }

        RaceInfo WithoutPeople(RaceInfo info)
        {
            return info with
            {
                SessionId = SomeSession, EventKey = "", Setup = null, PlayerCar = info.PlayerCar with { SetupName = "", Path = Car(info.PlayerCar.Path), Name = Car(info.PlayerCar.Name) },
                Drivers = [.. info.Drivers.Select(driver => driver is null ? null : driver with
                {
                    Name = $"Driver {people.Of((driver.DriverId, driver.Name))}", TeamName = driver.TeamName.Length == 0 ? "" : $"Team {teams.Of(driver.TeamName)}",
                    DriverId = driver.DriverId == 0 ? 0 : people.Of((driver.DriverId, driver.Name)), EntryId = entries.Of(driver.EntryId),
                    CarPath = Car(driver.CarPath), CarName = Car(driver.CarName),
                    Rating = driver.Rating < 0 ? driver.Rating : (driver.Rating + 50) / 100 * 100, Licence = driver.Licence.Split(' ')[0],
                })],
            };

            string Car(string name) => IsTeam(info, name) ? $"Car {cars.Of(name)}" : name;
        }
    }

    /// <summary>rFactor 2 has no names of models: there a car is called like its team.</summary>
    internal static bool IsTeam(RaceInfo info, string car) => car.Length > 0 && info.Drivers.Any(driver => driver?.TeamName == car);

    private static RaceInputs WithoutWords(RaceInputs inputs)
    {
        inputs.Settings.RedlineByCar.Clear();       // which cars he drives, and in rFactor 2 for which teams
        inputs.Settings.Target.Lap = "";            // whose lap he drives against
        return inputs with { Orders = [.. inputs.Orders.Select(order => order with { Words = "" })] };
    }

    /// <summary>1 for the first one that is asked for, 2 for the next.</summary>
    private sealed class Numbering<T> where T : notnull
    {
        private readonly Dictionary<T, int> _known = [];

        public int Of(T value) => _known.TryGetValue(value, out var number) ? number : _known[value] = _known.Count + 1;
    }
}
