using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What a nearby car means to the player.</summary>
public enum RelativeRole : byte
{
    Unknown,
    /// <summary>Same class, same lap: fighting for the same place.</summary>
    Rival,
    /// <summary>Same class, but a lap or more apart.</summary>
    SameClassOtherLap,
    /// <summary>Faster class: will come past, or is on the way past.</summary>
    FasterClass,
    /// <summary>Slower class: to be overtaken.</summary>
    SlowerClass,
}

public struct RelativeRow
{
    public int Car;
    /// <summary>Seconds on the road. Positive = the car is ahead of the player, negative = behind.</summary>
    public float Interval;
    public Trust Trust;
    /// <summary>Distance on the road in metres, same sign.</summary>
    public float Metres;
    /// <summary>Whole laps this car leads the player by in the race (+) or trails (-).</summary>
    public int LapsApart;
    /// <summary>How the interval changes, seconds per second, negative = getting closer. NaN when unknown.</summary>
    public float Closing;
    public RelativeRole Role;
}

/// <summary>Cars around the player on the road, by time, whatever their class. Pace car and absent cars are left out.</summary>
public sealed class RelativeBoard : RaceModule
{
    /// <summary>Seconds over which a change of the interval is averaged.</summary>
    private const float ClosingWindow = 1.5f;
    private readonly RelativeRow[] _ahead = new RelativeRow[Frame.MaxCars], _behind = new RelativeRow[Frame.MaxCars];
    private readonly (float Gap, double Clock, float Rate)[] _history = new (float, double, float)[Frame.MaxCars];
    private int _aheadCount, _behindCount;

    public RelativeBoard(RaceState race) : base(race) => Reset();

    /// <summary>Closest first.</summary>
    public ReadOnlySpan<RelativeRow> Ahead => _ahead.AsSpan(0, _aheadCount);
    /// <summary>Closest first.</summary>
    public ReadOnlySpan<RelativeRow> Behind => _behind.AsSpan(0, _behindCount);

    /// <summary>Row of a car, or false when it is not on the road.</summary>
    public bool TryRow(int car, out RelativeRow row)
    {
        foreach (ref readonly var ahead in Ahead)
            if (ahead.Car == car)
            {
                row = ahead;
                return true;
            }
        foreach (ref readonly var behind in Behind)
            if (behind.Car == car)
            {
                row = behind;
                return true;
            }
        row = default;
        return false;
    }

    public override void Reset()
    {
        _aheadCount = _behindCount = 0;
        Array.Fill(_history, (float.NaN, double.NaN, float.NaN));
    }

    public override void Update()
    {
        _aheadCount = _behindCount = 0;
        var me = Race.Me;
        if (me < 0 || !Frame.Cars[me].InWorld || Info.Driver(me) is not { } mine) return;
        var here = Frame.Cars[me];
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var other = ref Frame.Cars[car];
            if (car == me || !other.InWorld || Info.Driver(car) is not { IsPaceCar: false, IsSpectator: false } driver)
            {
                _history[car] = (float.NaN, double.NaN, float.NaN);
                continue;
            }
            var place = PlaceNow(other, here.SeenAt);
            var road = place - here.LapFraction;
            road -= MathF.Round(road);
            var ahead = road > 0;
            var gap = ahead ? Race.Curves.Seconds(me, here.LapFraction, place) : Race.Curves.Seconds(car, place, here.LapFraction);
            // Closer to the truth than any guess about pace: how long ago the one ahead was where the one behind is now.
            if (!Race.Curves.Knows(ahead ? me : car) && Race.Curves.Since(ahead ? car : me, ahead ? here.LapFraction : place) is > 0 and var since) gap = Reading.Estimated(since);
            var row = new RelativeRow
            {
                Car = car, Interval = ahead ? gap.Value : -gap.Value, Trust = gap.Trust, Metres = road * Race.Track.Length, LapsApart = LapsApart(here, other, road),
                Closing = Closing(car, gap.Value),
            };
            row.Role = RoleOf(mine, driver, row.LapsApart);
            if (ahead) Insert(_ahead, ref _aheadCount, row, road);
            else Insert(_behind, ref _behindCount, row, -road);
        }
    }

    /// <summary>LMU and rFactor 2 tell five times a second where the others are, but at any time where the player is: by now they have moved on.</summary>
    private float PlaceNow(in CarSample other, double now)
    {
        var way = other.Speed * (float)(now - other.SeenAt) / Race.Track.Length;
        if (!(way > 0) || now - other.SeenAt > 0.5) return other.LapFraction;
        way += other.LapFraction;
        return way < 1 ? way : way - 1;
    }

    /// <summary>Whole laps between the two in the race. Only races have laps that count.</summary>
    private int LapsApart(in CarSample here, in CarSample other, float road)
    {
        return Race.Session.IsRace ? (int)Math.Round(other.RaceDistance - here.RaceDistance - road) : 0;
    }

    internal static RelativeRole RoleOf(DriverEntry mine, DriverEntry other, int lapsApart)
    {
        if (mine.ClassId == other.ClassId) return lapsApart == 0 ? RelativeRole.Rival : RelativeRole.SameClassOtherLap;
        if (mine.ClassSpeed == other.ClassSpeed && (float.IsNaN(mine.ReferenceLap) || float.IsNaN(other.ReferenceLap))) return RelativeRole.Unknown;
        var faster = mine.ClassSpeed != other.ClassSpeed ? other.ClassSpeed > mine.ClassSpeed : other.ReferenceLap < mine.ReferenceLap;
        return faster ? RelativeRole.FasterClass : RelativeRole.SlowerClass;
    }

    private float Closing(int car, float gap)
    {
        var (before, clock, rate) = _history[car];
        var elapsed = Race.Now - clock;
        if (float.IsNaN(gap) || double.IsNaN(clock) || elapsed > 3 || MathF.Abs(gap - before) > 5)
        {
            _history[car] = (gap, Race.Now, float.NaN);
            return float.NaN;
        }
        if (elapsed < 0.1) return rate;
        var fresh = (float)((gap - before) / elapsed);
        var weight = (float)Math.Min(1, elapsed / ClosingWindow);
        rate = float.IsNaN(rate) ? fresh : rate + ((fresh - rate) * weight);
        _history[car] = (gap, Race.Now, rate);
        return rate;
    }

    /// <summary>Keeps the row list ordered by distance on the road.</summary>
    private void Insert(RelativeRow[] rows, ref int count, in RelativeRow row, float distance)
    {
        var length = float.IsNaN(Race.Track.Length) ? 1 : Race.Track.Length;
        var at = count++;
        while (at > 0 && MathF.Abs(float.IsNaN(rows[at - 1].Metres) ? 0 : rows[at - 1].Metres) > distance * length)
        {
            rows[at] = rows[at - 1];
            at--;
        }
        rows[at] = row;
    }
}
