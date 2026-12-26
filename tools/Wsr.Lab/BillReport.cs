using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Review;

namespace Wsr.Lab;

/// <summary>Plays a race and prints where the time between any two of its cars went. Tells cars by their numbers only.</summary>
internal static class BillReport
{
    /// <param name="paths">A recording of this app, old recordings that follow each other, or "demo:busy" for an invented race.</param>
    /// <param name="me">Car number, empty = the player.</param>
    /// <param name="other">Car number, empty = the best of the class besides <paramref name="me"/>, "all" = every pair, which only checks that each bill adds up.</param>
    /// <param name="picture">Where to save the picture for others, empty = nowhere.</param>
    public static int Run(string[] paths, string me, string other, string picture)
    {
        var race = Play(paths);
        var cars = race.Info.Drivers.OfType<DriverEntry>().Where(driver => race.Laps[driver.CarIndex].All.Length > 0).ToList();
        if (other == "all") return CheckAll(race, cars);
        var mine = me.Length > 0 ? cars.First(car => car.CarNumber == me) : race.Info.Driver(_player)!;
        // In the order of the last line that was seen of them.
        var order = cars.Where(car => car.ClassId == mine.ClassId).OrderByDescending(car => race.Laps[car.CarIndex].All[^1].Number).ThenBy(car => race.Laps[car.CarIndex].All[^1].EndedAt).ToList();
        var rival = other.Length > 0 ? cars.First(car => car.CarNumber == other) : order.First(car => car != mine);
        var place = order.IndexOf(mine) + 1;
        if (RaceBill.Between(BillCar.Of(race, mine.CarIndex), BillCar.Of(race, rival.CarIndex, order.IndexOf(rival) + 1), race.Session.GreenAt, RaceBills.RoadBesideTheLane(race, mine.ClassId)) is not { } bill)
        {
            Console.WriteLine("One of the two has too few free laps for a bill.");
            return 1;
        }
        // The notes are about the player only.
        if (RaceBills.Of(race, mine.CarIndex, _ => 0, mine.CarIndex == _player ? Notes : null)().FirstOrDefault(one => one.Number == rival.CarNumber) is { } whole) bill = bill with { Sections = whole.Sections, Places = whole.Places };
        var result = new SessionRecord { At = DateTimeOffset.Now, Track = race.Info.Track.Name, Car = mine.CarName, Class = mine.ClassName, End = SessionEnd.Finished, ClassPlace = place, CarsInClass = order.Count, Laps = race.Laps[mine.CarIndex].All[^1].Number };
        Console.WriteLine($"{race.Info.Track.Name}: car {mine.CarNumber} against car {rival.CarNumber}, {mine.ClassName}{(rival.ClassId == mine.ClassId ? "" : $" and {rival.ClassName}")}");
        Console.WriteLine(string.Join(' ', BillWords.Headline(result, bill)));
        foreach (var line in BillChart.Exact(bill)) Console.WriteLine($"  {BillWords.Title(line.Part),-16} {BillChart.Signed(line.Seconds),9}   {BillWords.Detail(line)}");
        Console.WriteLine($"  {"Together",-16} {BillChart.Signed(bill.Gap),9}");
        foreach (var line in bill.Lines.Where(line => line.IsEstimate)) Console.WriteLine($"~ {BillWords.Estimate(result, bill, line)}");
        Console.WriteLine(BillWords.Reach(bill, result.Laps));
        Console.WriteLine($"{BillWords.OnTheLap(bill)} {bill.Sections.Sum():F2} s\n  {string.Join(' ', bill.Sections.Select(lost => $"{lost:F2}"))}");
        if (picture.Length > 0)
        {
            using var drawn = ReviewPicture.Draw(result, bill, new FontSet([new BuiltInFonts()], BuiltInFonts.Family));
            Png.Save(picture, drawn);
        }
        return 0;
    }

    private static readonly SectionNotes Notes = new();
    private static int _player = -1;

    private static RaceState Play(string[] paths)
    {
        var frame = new Frame();
        if (paths is [var demo] && demo.StartsWith("demo", StringComparison.Ordinal))
        {
            var invented = new RaceState(NoKnowledge.Instance);
            var simulator = new RaceSimulator(OverlaySheet.Script(demo.Length > 5 ? demo[5..] : "busy"));
            simulator.RunUntil(4000, 0.1, frame, _ => Take(invented, frame, simulator.Info));
            return invented;
        }
        if (paths is [var recording] && recording.EndsWith(".wsr", StringComparison.Ordinal))
        {
            using var replay = new ReplayReader(recording);
            var again = new RaceState(replay.Knowledge);
            replay.Feed(again, frame, each: Follow);
            return again;
        }
        var old = new RaceState(NoKnowledge.Instance);
        var track = "";
        foreach (var path in paths)
        {
            foreach (var (now, info) in new OldRecording(path).Read())
            {
                // The last block of a recording can already name the next event.
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key != track) break;
                Take(old, now, info);
            }
        }
        return old;
    }

    private static void Take(RaceState race, Frame frame, RaceInfo info)
    {
        race.Update(frame, info);
        Follow(race);
    }

    private static void Follow(RaceState race)
    {
        if (race.Me >= 0) _player = race.Me;
        Notes.Follow(race);
    }

    private static int CheckAll(RaceState race, List<DriverEntry> cars)
    {
        var (pairs, without, wrong) = (0, 0, 0);
        var copies = cars.ToDictionary(car => car.CarIndex, car => BillCar.Of(race, car.CarIndex));
        foreach (var mine in cars)
        {
            foreach (var other in cars.Where(car => car != mine))
            {
                if (RaceBill.Between(copies[mine.CarIndex], copies[other.CarIndex], race.Session.GreenAt, RaceBills.RoadBesideTheLane(race, mine.ClassId)) is not { } bill)
                {
                    without++;
                    continue;
                }
                pairs++;
                var apart = copies[mine.CarIndex].Laps.First(lap => lap.Number == bill.Laps).EndedAt - copies[other.CarIndex].Laps.First(lap => lap.Number == bill.Laps).EndedAt;
                var tenths = bill.Lines.Where(line => !line.IsEstimate).Sum(line => (int)MathF.Round(line.Seconds * 10));
                if (tenths == (int)MathF.Round(bill.Gap * 10) && Math.Abs(apart - bill.Gap) <= 0.0501) continue;
                wrong++;
                Console.WriteLine($"cars {mine.CarNumber} and {other.CarNumber}: lines {tenths / 10f:F1}, gap {bill.Gap:F1}, at the line {apart:F2}");
            }
        }
        Console.WriteLine($"{pairs} pairs of {cars.Count} cars, {wrong} do not add up, {without} without a bill");
        return wrong == 0 ? 0 : 1;
    }
}
