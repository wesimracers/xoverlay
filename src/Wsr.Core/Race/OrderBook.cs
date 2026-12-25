using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Race;

/// <summary>When the driver wants to be told something. A fixed list, so that the PC can watch for it without any AI.</summary>
public enum OrderWhen : byte
{
    /// <summary>Value in laps, a lap number, laps or minutes. EveryLaps comes when the lap time is known, ten times at most.</summary>
    EveryLaps, OnLap, InLaps, InMinutes,
    /// <summary>The gap to the car on <see cref="Order.Side"/> falls below or grows above so many seconds. The car for position, not on the road.</summary>
    GapUnder, GapOver,
    /// <summary>Fuel, or virtual energy when that ends first, for fewer laps than this.</summary>
    FuelUnder,
    RainStarts, RivalPits, LastLap,
    /// <summary>Some seconds before this corner, by its official number, or below 1 by its place on the lap: a corner can have a name and no number.</summary>
    AtTurn,
    /// <summary>At the start of a straight of six seconds or more with nobody within 1.5 seconds.</summary>
    CanDrink,
    /// <summary>No more than so many laps or minutes are left.</summary>
    LapsLeft, MinutesLeft,
}

/// <summary>Which car the driver spoke of. Unsaid: ask back, or take the one the engineer spoke of last.</summary>
public enum Side : byte { Unsaid, Ahead, Behind, Leader }

/// <summary>Something to say later, checked on this PC.</summary>
/// <param name="Topic">What to say then, as in <see cref="Util.CommandKind.QuickAsk"/>: "fuel", "gap-ahead". Empty = only the reminder itself.</param>
/// <param name="ForLaps">Ends after so many laps and may come again and again until then, 0 = ends when it has fired or the driver stops it.</param>
/// <param name="Words">The reminder in the driver's own words. Empty = the normal sentence for its kind.</param>
public sealed record Order(OrderWhen When, float Value = 0, string Topic = "", Side Side = Side.Unsaid, int ForLaps = 0, string Words = "");

/// <summary>
/// The driver's open orders, and what he does not want to hear any more in this session. An order ends after it has fired,
/// after its laps, or at the flag. Those out of the settings hold in every race. It works without AI and without internet.
/// </summary>
public sealed class OrderBook(RaceState race) : RaceModule(race)
{
    /// <summary>That he can give while he drives.</summary>
    public const int Most = 6;
    /// <summary><see cref="Order.ForLaps"/> of an order that holds until the flag.</summary>
    public const int WholeRace = 10_000;
    /// <summary>Whoever asks for a gap on every lap and forgets it shall not hear it for the rest of the race.</summary>
    private const int MostReports = 10;
    /// <summary>Seconds: how long a gap or a tank must be past its limit, how long a lap time may take, and how early a corner is announced.</summary>
    private const double Certain = 2, LapTimeBy = 6, BeforeTurn = 5;
    private const float LongStraight = 6, FreeRoad = 1.5f, Play = 0.5f;
    private static readonly int Room = Most + Enum.GetValues<TellMeKind>().Length;
    private readonly List<Order> _open = new(Room), _due = new(Room);
    private readonly Watch[] _watches = new Watch[Room];
    /// <summary>Those out of the settings. One that he has stopped stays here: it comes back in the next race.</summary>
    private List<Order> _standing = [];
    private RaceSettings? _settings;
    private readonly HashSet<string> _muted = [];
    private long _seen;
    private int _lap = -1, _ahead = -1, _behind = -1, _leader = -1;
    private double _lapAt;
    private bool _rains, _lastLap;
    private IReadOnlyList<Corner> _corners = [];

    public IReadOnlyList<Order> Open => _open;

    /// <summary>
    /// The orders that fired in this frame, in the order of their <see cref="RaceEventKind.OrderDue"/> events. The ones that ended
    /// with it are not in <see cref="Open"/> any more.
    /// </summary>
    public IReadOnlyList<Order> Due => _due;

    /// <summary>Kinds of remarks the engineer keeps to himself until the session ends.</summary>
    public IReadOnlySet<string> Muted => _muted;

    public void Mute(string kind) => _muted.Add(kind);

    /// <summary>The one he has given last. Null when only those out of the settings are open.</summary>
    public Order? Newest => _open.FindLast(order => !_standing.Contains(order));

    /// <summary>He has as many as he can give.</summary>
    public bool IsFull => _open.Count - _standing.Count(_open.Contains) >= Most;

    /// <summary>False when it is full or the order makes no sense now.</summary>
    public bool Add(Order order) => !IsFull && Put(order);

    /// <summary>One that was open before the app was started again. Those out of the settings are among them, and nobody knows here yet which these are.</summary>
    internal void GiveBack(Order order) => Put(order);

    private bool Put(Order order)
    {
        if (_open.Count == Room || Race.Me < 0 || !MakesSense(order)) return false;
        _watches[_open.Count] = new Watch { FromLap = Math.Max(1, Frame.PlayerCar.Lap), At = Race.Now, Since = double.NaN, Car = -1, Braking = BrakingFor(order) };
        _open.Add(order);
        return true;
    }

    public bool Remove(Order order)
    {
        var place = _open.IndexOf(order);
        if (place >= 0) End(place);
        return place >= 0;
    }

    /// <summary>The lap on which it is due, for a list of what comes next. -1 when it does not wait for a certain lap.</summary>
    public int LapOf(Order order)
    {
        var place = _open.IndexOf(order);
        return place < 0 ? -1 : order.When switch { OrderWhen.OnLap => (int)order.Value, OrderWhen.InLaps => _watches[place].FromLap + (int)MathF.Ceiling(order.Value), _ => -1 };
    }

    /// <summary>Minutes until it is due, NaN when it does not wait for a certain time.</summary>
    public float MinutesTo(Order order) => _open.IndexOf(order) is >= 0 and var place && order.When == OrderWhen.InMinutes ? order.Value - (float)((Race.Now - _watches[place].At) / 60) : float.NaN;

    public override void Reset()
    {
        _open.Clear();
        _due.Clear();
        _muted.Clear();
        (_standing, _settings) = ([], null);
        (_seen, _lap, _ahead, _behind, _leader) = (Race.Events.LastNumber, -1, -1, -1, -1);
    }

    private bool MakesSense(Order order) => order.When switch
    {
        OrderWhen.EveryLaps => order.Value is >= 1 and <= 200,
        OrderWhen.OnLap => order.Value > Frame.PlayerCar.Lap,
        OrderWhen.InLaps or OrderWhen.InMinutes or OrderWhen.FuelUnder => order.Value > 0,
        OrderWhen.GapUnder or OrderWhen.GapOver => order.Value > 0 && order.Side != Side.Unsaid && Race.Session.IsRace,
        OrderWhen.RainStarts => !float.IsNaN(Frame.Weather.Rain) && !Race.Weather.Raining,
        OrderWhen.RivalPits => Race.Session.IsRace,
        OrderWhen.LapsLeft => order.Value > 0 && Race.Session.IsRace,
        OrderWhen.MinutesLeft => order.Value > 0 && !double.IsNaN(Race.Session.TimeLeft),
        OrderWhen.LastLap => Race.Session.IsRace && !Race.Finish.LastLap,
        // Before the corners of a new track are known nobody can say that there is no such turn.
        OrderWhen.AtTurn => order.Value > 0 && (!Race.Track.Ready || !float.IsNaN(BrakingFor(order))),
        _ => true,
    };

    public override void Update()
    {
        _due.Clear();
        var me = Race.Me;
        Listen(me);
        if (me >= 0 && Race.Session.IsRace && !ReferenceEquals(_settings, Race.Settings)) TakeStanding();
        if (_open.Count == 0) (_ahead, _behind, _leader) = (-1, -1, -1);
        if (me < 0 || _open.Count == 0) return;
        if (Race.Laps[me].Finished || Race.Session.Phase >= SessionPhase.CoolDown)
        {
            _open.Clear();
            return;
        }
        if (Frame.PlayerCar.Lap != _lap) (_lap, _lapAt) = (Frame.PlayerCar.Lap, Race.Now);
        FindRivals();
        FindTurns();
        // The time of the finished lap comes some seconds after the line.
        var booked = Race.Now - _lapAt > LapTimeBy || (Race.Laps[me].All is [.., var last] && last.Number >= _lap - 1);
        for (var i = 0; i < _open.Count; i++)
        {
            var order = _open[i];
            ref var watch = ref _watches[i];
            var laps = booked ? _lap - watch.FromLap : _lap - 1 - watch.FromLap;
            var over = order.ForLaps > 0 && laps >= order.ForLaps;
            if (IsDue(order, ref watch, laps))
            {
                _due.Add(order);
                Race.Events.Add(RaceEventKind.OrderDue, me, value: i);
                over |= order.ForLaps == 0 && (order.When != OrderWhen.EveryLaps || ++watch.Reports == MostReports);
            }
            if (over) End(i--);
        }
    }

    /// <summary>At the beginning of a race, and when he has changed them meanwhile.</summary>
    private void TakeStanding()
    {
        _settings = Race.Settings;
        var wanted = _settings.TellMe.Select(OrderOf).Distinct().ToList();
        foreach (var gone in _standing.Except(wanted)) Remove(gone);
        // After a restart of the app they may be there already.
        foreach (var added in wanted.Except(_standing).Except(_open).ToList())
            // In the crowd of the start everybody is close: that is no news. It counts when he comes back.
            if (Put(added) && added.When == OrderWhen.GapUnder) _watches[_open.Count - 1].Told = 1;
        _standing = wanted;
    }

    private static Order OrderOf(TellMe wish) => wish.Kind switch
    {
        TellMeKind.AheadWithin => new(OrderWhen.GapUnder, wish.Value, "gap-ahead", Side.Ahead, WholeRace),
        TellMeKind.BehindWithin => new(OrderWhen.GapUnder, wish.Value, "gap-behind", Side.Behind, WholeRace),
        TellMeKind.AheadEvery => new(OrderWhen.EveryLaps, wish.Value, "gap-ahead", Side.Ahead, WholeRace),
        TellMeKind.BehindEvery => new(OrderWhen.EveryLaps, wish.Value, "gap-behind", Side.Behind, WholeRace),
        _ => new(OrderWhen.FuelUnder, wish.Value, "fuel", ForLaps: WholeRace),
    };

    private void End(int place)
    {
        _open.RemoveAt(place);
        Array.Copy(_watches, place + 1, _watches, place, Room - 1 - place);
    }

    /// <summary>What happened since the last look: rain, the last lap, somebody in the pits.</summary>
    private void Listen(int me)
    {
        (_rains, _lastLap) = (false, false);
        while (Race.Events.TryNext(ref _seen, out var news))
        {
            _rains |= news.Kind == RaceEventKind.RainStarted;
            _lastLap |= news.Kind == RaceEventKind.LastLap && news.Car == me;
            if (news.Kind != RaceEventKind.PitEntered) continue;
            for (var i = 0; i < _open.Count; i++)
                if (_open[i].When == OrderWhen.RivalPits && Means(_open[i].Side, news.Car)) _watches[i].Pitted = true;
        }
    }

    /// <summary>He who pits was ahead when he turned in; some seconds later the list may say something else.</summary>
    private bool Means(Side side, int car) => side switch { Side.Ahead => car == _ahead, Side.Behind => car == _behind, Side.Leader => car == _leader, _ => car == _ahead || car == _behind };

    /// <summary>The cars for position. Somebody who is in the pits stays what he was when he turned in until he is out again.</summary>
    private void FindRivals()
    {
        var rows = Race.Standings.Mine is { } mine ? mine.Rows : default;
        var at = 0;
        while (at < rows.Length && rows[at].Car != Race.Me) at++;
        if (at == rows.Length) return;
        Take(ref _ahead, at > 0 ? rows[at - 1].Car : -1);
        Take(ref _behind, at + 1 < rows.Length ? rows[at + 1].Car : -1);
        Take(ref _leader, at > 0 ? rows[0].Car : -1);

        void Take(ref int known, int car)
        {
            if ((known < 0 || !Race.Pits[known].InLane) && (car < 0 || !Race.Pits[car].InLane)) known = car;
        }
    }

    private bool IsDue(Order order, ref Watch watch, int laps)
    {
        switch (order.When)
        {
            case OrderWhen.EveryLaps: return laps > 0 && laps % (int)order.Value == 0 && Once(ref watch, laps);
            case OrderWhen.OnLap: return _lap >= order.Value && Once(ref watch, 1);
            case OrderWhen.InLaps: return laps >= order.Value && Once(ref watch, 1);
            case OrderWhen.InMinutes: return Race.Now - watch.At >= order.Value * 60 && Once(ref watch, 1);
            case OrderWhen.GapUnder: return Crosses(ref watch, GapTo(order.Side, ref watch), order.Value, below: true);
            case OrderWhen.GapOver: return Crosses(ref watch, GapTo(order.Side, ref watch), order.Value, below: false);
            case OrderWhen.FuelUnder: return Crosses(ref watch, float.MinNumber(Race.Fuel.LapsLeft, Race.Energy.LapsLeft), order.Value, below: true);
            case OrderWhen.LapsLeft: return Crosses(ref watch, Race.Finish.LapsToGo, order.Value, below: true);
            case OrderWhen.MinutesLeft: return Crosses(ref watch, (float)(Race.Session.TimeLeft / 60), order.Value, below: true);
            case OrderWhen.RainStarts: return _rains;
            case OrderWhen.LastLap: return _lastLap;
            case OrderWhen.RivalPits:
                var pitted = watch.Pitted;
                watch.Pitted = false;
                return pitted;
            case OrderWhen.AtTurn: return Race.Curves.Seconds(Race.Me, Frame.PlayerCar.LapFraction, watch.Braking).Value < BeforeTurn && Once(ref watch, Math.Max(1, _lap));
            default: return IsFreeStraight() && Once(ref watch, Math.Max(1, _lap));
        }
    }

    /// <summary>True the first time it is asked with this number.</summary>
    private static bool Once(ref Watch watch, int number)
    {
        if (number <= watch.Told) return false;
        watch.Told = number;
        return true;
    }

    /// <summary>
    /// True once when the value has been past its limit for two seconds, and again only after it has clearly come back.
    /// Unknown says nothing either way.
    /// </summary>
    private bool Crosses(ref Watch watch, float value, float limit, bool below)
    {
        if (float.IsNaN(value) || (below ? value >= limit : value <= limit))
        {
            watch.Since = double.NaN;
            if (below ? value > limit + Play : value < limit - Play) watch.Told = 0;
            return false;
        }
        if (double.IsNaN(watch.Since)) watch.Since = Race.Now;
        return Race.Now - watch.Since >= Certain && Once(ref watch, 1);
    }

    /// <summary>Seconds to the car for position. NaN when a gap says nothing: under yellow, or with one of the two in the pits.</summary>
    private float GapTo(Side side, ref Watch watch)
    {
        var car = side switch { Side.Ahead => _ahead, Side.Behind => _behind, _ => _leader };
        // Somebody else has taken the place: his gap begins anew.
        if (car != watch.Car) (watch.Car, watch.Since) = (car, double.NaN);
        if (car < 0 || Race.Session.Neutralised || !Race.Session.Racing || Race.Pits[car].InLane || Race.Pits[Race.Me].InLane) return float.NaN;
        // iRacing tells the gaps of the race once per lap, at the line. On the same lap the one on the road is the same and always fresh.
        if (Race.Relative.TryRow(car, out var road) && road.LapsApart == 0 && !float.IsNaN(road.Interval)) return Math.Max(0, side == Side.Behind ? -road.Interval : road.Interval);
        return side switch
        {
            Side.Behind => Race.Standings.TryRow(car, out var his) ? his.Interval : float.NaN,
            _ => !Race.Standings.TryRow(Race.Me, out var mine) ? float.NaN : side == Side.Ahead ? mine.Interval : mine.GapToLeader,
        };
    }

    /// <summary>On a new track the corners come after some laps, and they can move a little once.</summary>
    private void FindTurns()
    {
        if (ReferenceEquals(_corners, Race.Track.Corners)) return;
        _corners = Race.Track.Corners;
        for (var i = 0; i < _open.Count; i++) _watches[i].Braking = BrakingFor(_open[i]);
    }

    /// <summary>Lap fraction where the driver brakes for the turn of an order. NaN when nobody knows this number here, or when it is about no turn.</summary>
    private float BrakingFor(Order order)
    {
        if (order.When != OrderWhen.AtTurn) return float.NaN;
        if (order.Value < 1) return Race.Track.CornerBefore(order.Value)?.BrakingStart ?? float.NaN;
        foreach (var corner in Race.Track.Corners)
            if (Race.Track.PlaceAt(corner.Apex).Turn == (int)order.Value) return corner.BrakingStart;
        return float.NaN;
    }

    /// <summary>The first second of a long straight, with nobody close. In a tow or with somebody in the mirror both hands belong to the wheel.</summary>
    private bool IsFreeStraight()
    {
        if (Race.Track is not { Busy: false, SecondsSinceExit: < 1.5f, SecondsToBraking: >= LongStraight } || Race.Pits[Race.Me].InLane) return false;
        return Race.Relative.Ahead is [] or [{ Interval: >= FreeRoad }, ..] && Race.Relative.Behind is [] or [{ Interval: <= -FreeRoad }, ..];
    }

    private struct Watch
    {
        /// <summary>The lap and the moment (our clock) in which the order came.</summary>
        public int FromLap;
        public double At;
        /// <summary>The last number it has fired for, see <see cref="Once"/>.</summary>
        public int Told;
        public int Reports;
        /// <summary>Since when the value is past its limit, and the car it is about.</summary>
        public double Since;
        public int Car;
        public bool Pitted;
        /// <summary>Lap fraction where the driver brakes for the turn it is about.</summary>
        public float Braking;
    }
}
