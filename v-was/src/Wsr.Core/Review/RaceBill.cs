using Wsr.Core.Race;

namespace Wsr.Core.Review;

/// <summary>Where a second was lost or won: where, never why. The first eight add up to the gap; the last two are estimates of what is hidden in them.</summary>
public enum BillPart : byte
{
    /// <summary>The car's own normal laps: for every lap the middle one of the nine nearest free laps.</summary>
    Pace,
    /// <summary>What laps more than 3% above the car's own normal lap cost. Never measured against the class: that turns steady slowness into trouble.</summary>
    SlowLaps,
    /// <summary>The small rest of all other free laps.</summary>
    LapToLap,
    /// <summary>From the entry to the exit line, less what the road beside the lane takes at normal pace.</summary>
    PitLane,
    /// <summary>What the laps into and out of the pits cost beside the lane.</summary>
    InAndOutLaps,
    /// <summary>From the green flag to the end of the first lap, so the place on the grid is in it.</summary>
    FirstLap,
    /// <summary>Laps on which the whole track was neutralised.</summary>
    Yellow,
    /// <summary>Laps that the app did not see, or not all of.</summary>
    NotSeen,
    /// <summary>Lost to other classes.</summary>
    Traffic,
    /// <summary>Visits to the pits only to serve a penalty.</summary>
    Penalties,
}

/// <param name="Seconds">Mine minus theirs: positive = lost, negative = won. Whole tenths, so that the lines add up on paper too.</param>
/// <param name="Mine">Seconds beside the car's own normal laps; for <see cref="BillPart.Pace"/> the mean normal lap itself.</param>
/// <param name="MyCount">Laps or visits behind it.</param>
public readonly record struct BillLine(BillPart Part, float Seconds, float Mine, float Theirs, int MyCount, int TheirCount)
{
    public bool IsEstimate => Part >= BillPart.Traffic;
}

/// <summary>What the bill needs of one car. Copies, because it is made on another thread.</summary>
public sealed record BillCar(LapRecord[] Laps, PitStop[] Stops, PenaltyNote Penalty)
{
    public string Number { get; init; } = "";
    /// <summary>Who drives it. Several share a car in a team race: then the team.</summary>
    public string Name { get; init; } = "";
    /// <summary>In class, 0 when unknown.</summary>
    public int Place { get; init; }

    /// <summary>On the race thread.</summary>
    public static BillCar Of(RaceState race, int car, int place = 0)
    {
        var (entry, isTeam) = (race.Info.Driver(car), race.Info.Rules.TeamRacing);
        return new(race.Laps[car].All.ToArray(), race.Pits[car].Stops.ToArray(), race.Status.LastPenalty(car))
        {
            Number = entry?.CarNumber ?? "", Name = (isTeam && entry?.TeamName is { Length: > 0 } team ? team : entry?.Name) ?? "", Place = place,
        };
    }
}

/// <summary>Where every second between two cars went, up to the last line that both have crossed. "set" for the same reason as in <see cref="History.SessionRecord"/>.</summary>
public sealed record RaceBill
{
    private const int Parts = 8, Nearest = 9, FewestFree = 3;
    private const double SlowFrom = 0.03;

    /// <summary>The other car, as in <see cref="BillCar"/>. In LMU several can have the same number. The name is private: never on the picture and in no summary.</summary>
    public string Number { get; set; } = "";
    public string Name { get; set; } = "";
    public int Place { get; set; }
    /// <summary>Laps that both have finished: up to there they are compared.</summary>
    public int Laps { get; set; }
    /// <summary>All laps of the other car. More than <see cref="Laps"/> when the driver was lapped or left earlier.</summary>
    public int TheirLaps { get; set; }
    /// <summary>Seconds between the two at that line, positive = the other one was ahead.</summary>
    public float Gap { get; set; }
    /// <summary>In the order of <see cref="BillPart"/>. There is no line where neither car has anything.</summary>
    public IReadOnlyList<BillLine> Lines { get; set; } = [];
    /// <summary>Seconds per lap lost to the other car in each twentieth of the lap, empty when unknown.</summary>
    public IReadOnlyList<float> Sections { get; set; } = [];
    /// <summary>At most two places where much of that loss sits, or of the gain when there is more of it, the largest first; empty when it is spread over the lap.</summary>
    public IReadOnlyList<Place> Places { get; set; } = [];

    /// <summary>Laps of one of the two that nobody saw.</summary>
    public int Unseen()
    {
        var line = Lines.FirstOrDefault(line => line.Part == BillPart.NotSeen);
        return Math.Max(line.MyCount, line.TheirCount);
    }

    /// <summary>With the stops of one car among the laps nobody saw, every other line can mislead.</summary>
    public bool MissesTooMuch() => Unseen() > Laps * 0.25f;

    /// <param name="greenAt">Session time of the green flag, NaN when nobody knows it.</param>
    /// <param name="road">Share of a normal lap that the road beside the pit lane takes, 0 when unknown. Without it an extra stop looks dearer than it was, and the laps around it cheaper.</param>
    /// <returns>Null when one of the two has driven too few free laps to say what is normal for it.</returns>
    public static RaceBill? Between(BillCar mine, BillCar theirs, double greenAt, float road = 0)
    {
        var last = LastOfBoth(mine.Laps, theirs.Laps);
        if (last < 0 || Side.Of(mine, last, greenAt, road) is not { } me || Side.Of(theirs, last, greenAt, road) is not { } other) return null;
        Span<double> apart = stackalloc double[Parts];
        for (var part = 0; part < Parts; part++) apart[part] = me.Seconds[part] - other.Seconds[part];
        Span<int> tenths = stackalloc int[Parts];
        var gap = InTenths(apart, tenths);
        var lines = new List<BillLine>(Parts + 2);
        for (var part = 0; part < Parts; part++)
            if (me.Counts[part] + other.Counts[part] > 0) lines.Add(new BillLine((BillPart)part, tenths[part] / 10f, me.Shown(part, last), other.Shown(part, last), me.Counts[part], other.Counts[part]));
        Estimate(BillPart.Traffic, me.Traffic, other.Traffic);
        Estimate(BillPart.Penalties, me.Penalties, other.Penalties);
        return new RaceBill { Number = theirs.Number, Name = theirs.Name, Place = theirs.Place, Laps = last, TheirLaps = theirs.Laps[^1].Number, Gap = gap / 10f, Lines = lines };

        void Estimate(BillPart part, (double Seconds, int Count) my, (double Seconds, int Count) its)
        {
            if (my.Count + its.Count > 0) lines.Add(new BillLine(part, (float)Math.Round(my.Seconds - its.Seconds, 1), (float)my.Seconds, (float)its.Seconds, my.Count, its.Count));
        }
    }

    /// <summary>The newest lap whose end was seen of both cars, -1 when there is none.</summary>
    private static int LastOfBoth(LapRecord[] mine, LapRecord[] theirs)
    {
        var (i, j) = (mine.Length - 1, theirs.Length - 1);
        while (i >= 0 && j >= 0)
        {
            if (mine[i].Number > theirs[j].Number || (mine[i].Marks & LapMarks.Incomplete) != 0) i--;
            else if (theirs[j].Number > mine[i].Number || (theirs[j].Marks & LapMarks.Incomplete) != 0) j--;
            else return mine[i].Number;
        }
        return -1;
    }

    /// <summary>Rounds the parts so that they still add up to their rounded sum: what is missing goes to those that were cut the most.</summary>
    private static int InTenths(ReadOnlySpan<double> seconds, Span<int> tenths)
    {
        Span<double> cut = stackalloc double[seconds.Length];
        var sum = 0.0;
        for (var i = 0; i < seconds.Length; i++)
        {
            sum += seconds[i] * 10;
            tenths[i] = (int)Math.Floor(seconds[i] * 10);
            cut[i] = (seconds[i] * 10) - tenths[i];
        }
        var all = (int)Math.Round(sum, MidpointRounding.AwayFromZero);
        var missing = all;
        foreach (var part in tenths) missing -= part;
        for (; missing > 0; missing--)
        {
            var most = 0;
            for (var i = 1; i < cut.Length; i++)
                if (cut[i] > cut[most]) most = i;
            tenths[most]++;
            cut[most] = 0;
        }
        return all;
    }

    /// <summary>One car's time from the green flag to a line, taken apart. The parts are the whole of it, whatever happened.</summary>
    private sealed class Side
    {
        public readonly double[] Seconds = new double[Parts];
        public readonly int[] Counts = new int[Parts];
        public (double Seconds, int Count) Traffic, Penalties;

        public float Shown(int part, int laps) => (float)(part == (int)BillPart.Pace ? Seconds[part] / laps : Seconds[part]);

        public static Side? Of(BillCar car, int last, double greenAt, float road)
        {
            var count = car.Laps.Length;
            while (count > 0 && car.Laps[count - 1].Number > last) count--;
            var laps = car.Laps.AsSpan(0, count);
            var lines = new double[count + 1];
            var free = new List<int>(count);
            // Without a green flag any moment serves, as long as it is the same for both cars.
            lines[0] = double.IsNaN(greenAt) ? 0 : greenAt;
            for (var i = 0; i < count; i++)
            {
                lines[i + 1] = LineAt(laps, i);
                if (i > 0 && laps[i].Number == laps[i - 1].Number + 1 && (laps[i].Marks & (LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incomplete)) == 0) free.Add(i);
            }
            if (free.Count < FewestFree) return null;
            var side = new Side();
            for (var i = 0; i < count; i++)
            {
                var (normal, driven) = (Normal(lines, free, i), i == 0 ? laps[i].Number : laps[i].Number - laps[i - 1].Number);
                var outside = lines[i + 1] - lines[i] - side.TakeLane(car, lines[i], lines[i + 1], road * normal, out var isPenalty);
                side.Take(laps[i], driven, normal, outside, sawStart: !double.IsNaN(greenAt));
                // Without the penalty he would not have braked for the lane, nor had to get up to speed again.
                if (isPenalty) side.Penalties.Seconds += outside - (driven * normal);
            }
            return side;
        }

        /// <summary>When the car crossed the line. Of a lap that was not seen to its end the lap after it knows it better.</summary>
        private static double LineAt(ReadOnlySpan<LapRecord> laps, int i)
        {
            const double patience = 15;
            if ((laps[i].Marks & LapMarks.Incomplete) == 0 || i + 1 >= laps.Length || laps[i + 1].Number != laps[i].Number + 1 || (laps[i + 1].Marks & LapMarks.Incomplete) != 0) return laps[i].EndedAt;
            var better = laps[i + 1].EndedAt - laps[i + 1].Time;
            return Math.Abs(better - laps[i].EndedAt) < patience ? better : laps[i].EndedAt;
        }

        /// <param name="driven">More than one when some before it were not seen.</param>
        /// <param name="outside">Seconds that the car was not in the pit lane.</param>
        private void Take(in LapRecord lap, int driven, double normal, double outside, bool sawStart)
        {
            var rest = outside - (driven * normal);
            Add(BillPart.Pace, driven * normal, driven);
            Add(driven > 1 || (lap.Marks & LapMarks.Incomplete) != 0 || (lap.Number == 1 && !sawStart) ? BillPart.NotSeen
                : lap.Number == 1 ? BillPart.FirstLap
                : (lap.Marks & LapMarks.Neutralised) != 0 ? BillPart.Yellow
                : (lap.Marks & (LapMarks.In | LapMarks.Out)) != 0 ? BillPart.InAndOutLaps
                : rest > normal * SlowFrom ? BillPart.SlowLaps
                : BillPart.LapToLap, rest, driven);
            if (lap.TrafficCost > 0) Traffic = (Traffic.Seconds + lap.TrafficCost, Traffic.Count + 1);
        }

        /// <summary>
        /// What the pit lane has cost between two lines. Nobody drives through it without a stop but for a penalty; a visit with
        /// a stop was one when it was the first after a penalty and we know that nothing was done to the car.
        /// </summary>
        /// <param name="road">What the road beside the lane takes at normal pace.</param>
        /// <param name="isPenalty">All that he did in the lane between the two lines was to serve one.</param>
        /// <returns>The seconds that count here, so that the rest of the lap can count elsewhere.</returns>
        private double TakeLane(BillCar car, double from, double until, double road, out bool isPenalty)
        {
            var (all, answered, served) = (0.0, false, 0.0);
            foreach (ref readonly var stop in car.Stops.AsSpan())
            {
                var first = !answered && stop.EnteredAt > car.Penalty.At;
                answered |= first;
                // A visit that goes on after the line counts on the next lap with the rest of it.
                var share = (Math.Min(until, stop.EnteredAt + stop.LaneSeconds) - Math.Max(from, stop.EnteredAt)) / stop.LaneSeconds;
                if (!(share > 0)) continue;
                var (cost, begins) = (share * (stop.LaneSeconds - road), stop.EnteredAt >= from ? 1 : 0);
                Add(BillPart.PitLane, cost, begins);
                if (stop.DriveThrough || (first && IsIdle(stop))) (Penalties, served) = ((Penalties.Seconds + cost, Penalties.Count + begins), served + cost);
                all += cost;
            }
            isPenalty = all > 0 && served == all;
            return all;
        }

        /// <summary>The game tells about fuel, about energy or about neither.</summary>
        private static bool IsIdle(in PitStop stop) => !stop.NewTyres && float.MaxNumber(stop.FuelAdded, stop.EnergyAdded) < 0.5f;

        private void Add(BillPart part, double seconds, int count)
        {
            Seconds[(int)part] += seconds;
            Counts[(int)part] += count;
        }

        /// <summary>The middle one of the nearest free laps.</summary>
        private static double Normal(double[] lines, List<int> free, int lap)
        {
            Span<double> near = stackalloc double[Nearest];
            var later = free.BinarySearch(lap);
            if (later < 0) later = ~later;
            var (earlier, count) = (later - 1, 0);
            while (count < near.Length && (earlier >= 0 || later < free.Count))
            {
                var at = later >= free.Count || (earlier >= 0 && lap - free[earlier] <= free[later] - lap) ? free[earlier--] : free[later++];
                near[count++] = lines[at + 1] - lines[at];
            }
            near[..count].Sort();
            return (near[(count - 1) / 2] + near[count / 2]) / 2;
        }
    }
}
