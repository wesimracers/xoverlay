using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

public abstract partial class EngineReader
{
    /// <summary>A step back smaller than this is our own estimate running ahead of the timing table, a larger one a car that was moved.</summary>
    private const double HoldMetres = 20;
    /// <summary>As close to the end of a lap as a car gets before the lap is counted.</summary>
    private const double AlmostALap = 1 - 1e-9;
    /// <summary>A car farther away cannot be beside us before the next timing table.</summary>
    private const float NearMetres = 40;
    /// <summary>What the game says about a stop: asked for, the crew works, and leaving the box. 2 is on the way to it. LMU has other habits, see <see cref="CrewWorks"/>.</summary>
    private protected const byte Asked = 1, AtWork = 3, Leaving = 4;
    /// <summary>Who drives a car: nobody, the driver at this PC, the computer, somebody at another PC, or a replay.</summary>
    private const int Nobody = -1, Driver = 0, Computer = 1, Remote = 2, InReplay = 3;
    private readonly int[] _order = new int[Frame.MaxCars];
    private readonly int[] _limitVotes = new int[128];
    private int _ownPhase, _ownControl, _pitLimit = -1;
    private double _ownLapStart;
    private float _pitBox = float.NaN;
    private bool _blue, _marksLane, _crewWorks;

    /// <param name="own">Where the player's row begins, -1 = he has none.</param>
    private void TakeCars(ReadOnlySpan<byte> rows, int own)
    {
        (_me, _ownControl) = (-1, Nobody);
        _grid.Begin();
        _neighbours.Clear();
        for (var at = 0; at < rows.Length; at += RowAt.Bytes)
        {
            var row = rows.Slice(at, RowAt.Bytes);
            if (at != own && Raw.Flag(row, RowAt.IsPlayer)) continue;
            var car = _grid.Place(row);
            if (car < 0) continue;
            if (at == own) TakeOwnRow(car, row);
            TakeCar(car, row);
        }
        _grid.End();
        for (var car = 0; car < _grid.Count; car++)
            if (!_grid.IsHere(car)) _cars[car] = CarSample.Unknown;
        CountClassPlaces();
        if (_me >= 0 && _hasMine) FindNeighbours();
    }

    private void TakeOwnRow(int car, ReadOnlySpan<byte> row)
    {
        (_me, _ownControl) = (car, (sbyte)row[RowAt.Control]);
        (_ownPhase, _crewWorks, _ownLapStart) = (row[RowAt.Phase], CrewWorks(row), Raw.Double(row, RowAt.LapStart));
        _blue = row[RowAt.Flag] == 6;
        var box = Raw.Single(row, RowAt.PitBox);
        if (box.Equals(_pitBox)) return;
        (_pitBox, _factsOld) = (box, true);
    }

    private void TakeCar(int car, ReadOnlySpan<byte> row)
    {
        var entry = _grid[car];
        ref var sample = ref _cars[car];
        var control = (sbyte)row[RowAt.Control];
        // Until the driver gets in, the game itself holds his car: that makes him no computer driver.
        var isAi = control == Computer && car != _me;
        entry.Changed |= isAi != entry.IsAi;
        entry.IsAi = isAi;
        if (entry.Changed) entry.ClassId = ClassIdOf(entry.Class.Bytes);
        var grid = _race ? Raw.Int(row, RowAt.Grid) : -1;
        _factsOld |= grid != entry.GridPlace;
        entry.GridPlace = grid;

        sample.Speed = OwnCar.SpeedOf(row, RowAt.Speed);
        (sample.X, sample.Z) = (Raw.Number(row, RowAt.Position), Raw.Number(row, RowAt.Position + 16));
        var pits = row[RowAt.PitState];
        sample.OnPitRoad = Raw.Flag(row, RowAt.InPits) || pits == AtWork;
        var parked = Raw.Flag(row, RowAt.InGarage) && !(sample.Speed > 0.5f) && pits != AtWork && !(car == _me && _driving);
        sample.Spot = parked || control < 0 ? TrackSpot.NotInWorld : !sample.OnPitRoad ? TrackSpot.OnTrack : sample.Speed < 0.3f && pits is AtWork or Leaving ? TrackSpot.PitStall : TrackSpot.PitLane;
        if (TryFollow(entry, row, sample.Spot == TrackSpot.NotInWorld, out var driven))
        {
            sample.SeenAt = _clock;
            Place(ref sample, driven);
        }
        // Counted by the game, but not over the line yet: its time would look like that of the lap before.
        if (Raw.Short(row, RowAt.Laps) <= sample.LapsCompleted) TakeTimes(ref sample, row);
        sample.Sector = row[RowAt.Sector] switch { 1 => 0, 2 => 1, 0 => 2, _ => -1 };
        sample.Position = row[RowAt.Place];
        var behind = Raw.Number(row, RowAt.BehindLeader);
        sample.TimeBehindLeader = !_race ? float.NaN : sample.Position == 1 ? 0 : behind > 0 ? behind : float.NaN;
        sample.PitStops = Raw.Short(row, RowAt.Stops);
        sample.PenaltyCount = Raw.Short(row, RowAt.Penalties);
        var finish = row[RowAt.Finish];
        sample.Outcome = finish switch { 1 => CarOutcome.Finished, 2 => CarOutcome.Retired, 3 => CarOutcome.Disqualified, _ => _race ? CarOutcome.Running : CarOutcome.Unknown };
        sample.Flags = (sample.PenaltyCount > 0 ? CarFlags.Black : 0) | (finish == 3 ? CarFlags.Disqualified : 0) | (pits == Asked ? CarFlags.PitRequested : 0);
        LearnPitLimit(entry, sample);
        if (!HasInstruments(entry)) ClearInstruments(ref sample);
        else if (car == _me) TakeInstruments(ref sample, entry, row, _mine);
        else if (TryCopy(Instruments(entry.CarRow), _other)) TakeInstruments(ref sample, entry, row, _other);
        _factsOld |= entry.Changed;
    }

    /// <summary>The crew has the car in its hands.</summary>
    private protected virtual bool CrewWorks(ReadOnlySpan<byte> row) => row[RowAt.PitState] == AtWork;

    /// <summary>What only this game says about a car.</summary>
    private protected virtual void TakeMoreOf(ref CarSample sample, Grid.Entry entry, ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments)
    {
    }

    /// <summary>Sector times are added up in the table.</summary>
    private static void TakeTimes(ref CarSample sample, ReadOnlySpan<byte> row)
    {
        sample.RunningSectors = Apart(Raw.Positive(row, RowAt.Sector1), Raw.Positive(row, RowAt.Sector2));
        sample.LastSectors = Apart(Raw.Positive(row, RowAt.LastSector1), Raw.Positive(row, RowAt.LastSector2));
        sample.BestLapSectors = Apart(Raw.Single(row, RowAt.BestLapSector1), Raw.Single(row, RowAt.BestLapSector2));
        sample.LastLap = Raw.Positive(row, RowAt.LastLap);
        sample.BestLap = Raw.Positive(row, RowAt.BestLap);
    }

    private static Splits Apart(float one, float both) => new(one > 0 ? one : float.NaN, one > 0 && both > one ? both - one : float.NaN);

    /// <summary>
    /// Laps driven as one number that never jumps. Before the line at the green flag the distance is negative, and so is this.
    /// The game counts a lap at one line and begins its distance at another, which can lie some metres apart, and in the pit
    /// lane the distance can run on beyond the lap. The right lap is then the one closest to where the car was, but never one
    /// that the game has not counted.
    /// </summary>
    /// <returns>False while the car is over the line and not counted yet: its place is not known at this moment.</returns>
    private bool TryFollow(Grid.Entry entry, ReadOnlySpan<byte> row, bool parked, out double driven)
    {
        var laps = Raw.Short(row, RowAt.Laps);
        var place = Raw.Double(row, RowAt.Distance) / _length;
        driven = laps + place;
        // The formation lap crosses the line too, and does not count.
        if (_race && _phase < Green)
        {
            driven -= Math.Floor(driven) + 1;
            return true;
        }
        // Whoever stands at the end of the lap when the green flag falls, as in the pit lane, has still to cross the line once.
        var isStart = double.IsNaN(entry.FollowedAt) && laps == 0 && _race && _clock - _greenAt < 5;
        var apart = !parked && _clock - entry.FollowedAt < 2 ? Math.Round(entry.Driven - driven) : isStart ? -1 : 0;
        entry.FollowedAt = parked ? double.NaN : _clock;
        if (apart == -1 && place > 0.8) driven--;
        // What is not counted soon is not counted at all, or only behind the pit lane: until then the car waits at the line.
        else if (((apart == 1 && driven >= 0) || (place >= 1 && entry.Driven < laps + AlmostALap)) && _clock - entry.DrivenAt < 0.5) return false;
        // Nobody is more than a lap before the line. A place that makes no sense would give a number of laps that makes none either.
        driven = Math.Max(-1, Math.Min(driven, laps + AlmostALap));
        (entry.Laps, entry.Driven, entry.DrivenAt) = (laps, driven, _clock);
        return true;
    }

    private static void Place(ref CarSample sample, double driven)
    {
        var laps = Math.Floor(driven);
        (sample.LapsCompleted, sample.Lap) = double.IsNaN(driven) ? (-1, -1) : ((int)laps, (int)laps + 1);
        sample.LapFraction = sample.Spot == TrackSpot.NotInWorld ? float.NaN : Math.Min((float)(driven - laps), MathF.BitDecrement(1));
    }

    private static void ClearInstruments(ref CarSample sample)
    {
        (sample.Tyre, sample.TyreIndex, sample.Gear) = (TyreMark.Unknown, -1, sbyte.MinValue);
        sample.Rpm = sample.Steering = sample.FuelFraction = sample.EnergyFraction = sample.TrackLimitPoints = float.NaN;
    }

    private void TakeInstruments(ref CarSample sample, Grid.Entry entry, ReadOnlySpan<byte> timing, ReadOnlySpan<byte> car)
    {
        // Of a car whose connection hangs the instruments stand still; the timing table goes on guessing.
        var seen = Raw.Double(car, CarAt.Clock);
        if (timing[RowAt.Control] == Remote && _clock - seen is > 1 and < 60) sample.SeenAt = seen;
        sample.Rpm = Raw.Positive(car, CarAt.Rpm);
        sample.Gear = float.IsNaN(sample.Rpm) ? sbyte.MinValue : (sbyte)Math.Clamp(Raw.Int(car, CarAt.Gear), -1, 20);
        sample.Steering = OwnCar.ToTheLeft(car) * float.DegreesToRadians(Raw.Single(car, CarAt.SeenWheelRange) / 2);
        if (sample.Spot == TrackSpot.OnTrack && OwnCar.IsOffTrack(car)) sample.Spot = TrackSpot.OffTrack;
        TakeCompound(ref sample, car);
        TakeFuel(ref sample, entry, Raw.Number(car, CarAt.Fuel) / Raw.Positive(car, CarAt.Tank));
        TakeMoreOf(ref sample, entry, timing, car);
    }

    /// <summary>Servers can hide the fuel of the others: then the game shows a number that never moves.</summary>
    private protected static void TakeFuel(ref CarSample sample, Grid.Entry entry, float share)
    {
        if (!(share > 0)) return;
        if (float.IsNaN(entry.FirstFuel)) entry.FirstFuel = share;
        entry.HasFuel |= MathF.Abs(share - entry.FirstFuel) > 0.005f;
        sample.FuelFraction = entry.HasFuel ? Math.Min(share, 1) : float.NaN;
    }

    private void TakeCompound(ref CarSample sample, ReadOnlySpan<byte> car)
    {
        Span<char> marks = stackalloc char[PlayerSample.Wheels];
        for (var i = 0; i < marks.Length; i++) marks[i] = MarkOf(car, i);
        sample.Tyre = MostOf(marks);
        sample.TyreIndex = sample.Tyre == TyreMark.Unknown ? -1 : car[CarAt.FrontCompound];
    }

    /// <summary>One letter for a car that may stand on two compounds: the one on most wheels, and that of the rear tyres when it is two and two.</summary>
    internal static char MostOf(ReadOnlySpan<char> marks)
    {
        var (best, most) = (marks[2], 0);
        foreach (var mark in marks)
            if (marks.Count(mark) is var count && (count > most || (count == most && mark == marks[2]))) (best, most) = (mark, count);
        return best;
    }

    /// <summary>rFactor 2 only has the name that the maker of the car gave the tyre.</summary>
    private protected virtual char MarkOf(ReadOnlySpan<byte> car, int wheel) => MarkOf(Raw.Text(car, wheel < 2 ? CarAt.FrontCompoundName : CarAt.RearCompoundName, 18));

    /// <summary>"Medium", "98% Soft", "Rain": 'D' when the name says nothing about the hardness.</summary>
    internal static char MarkOf(ReadOnlySpan<byte> name)
    {
        if (name.IsEmpty || Raw.Says(name, "N/A"u8)) return TyreMark.Unknown;
        if (Raw.Says(name, "wet"u8) || Raw.Says(name, "rain"u8) || Raw.Says(name, "inter"u8)) return 'W';
        return Raw.Says(name, "soft"u8) ? 'S' : Raw.Says(name, "med"u8) ? 'M' : Raw.Says(name, "hard"u8) ? 'H' : 'D';
    }

    /// <summary>The engine only knows the place over all classes, and two cars can have the same one for a moment.</summary>
    private void CountClassPlaces()
    {
        var count = 0;
        for (var car = 0; car < _grid.Count; car++)
            if (_grid.IsHere(car) && _cars[car].Position > 0) _order[count++] = (_cars[car].Position << 8) | car;
        _order.AsSpan(0, count).Sort();
        Span<int> places = stackalloc int[MostClasses + 1];
        places.Clear();
        foreach (var key in _order.AsSpan(0, count)) _cars[key & 0xFF].ClassPosition = ++places[_grid[key & 0xFF].ClassId];
    }

    /// <summary>
    /// No table says how fast one may drive in the pit lane. Whoever drives there keeps exactly to it: two cars with the same
    /// steady speed are the answer.
    /// </summary>
    private void LearnPitLimit(Grid.Entry entry, in CarSample sample)
    {
        entry.SteadyRounds = sample.Spot == TrackSpot.PitLane && MathF.Abs(sample.Speed - entry.LaneSpeed) < 0.05f ? entry.SteadyRounds + 1 : 0;
        entry.LaneSpeed = sample.Speed;
        if (entry.SteadyRounds != 8) return;
        var limit = (int)MathF.Round((sample.Speed * 3.6f) + 0.3f);
        if (limit is < 30 or > 120 || ++_limitVotes[limit] < 2 || limit == _pitLimit || (_pitLimit > 0 && _limitVotes[limit] <= _limitVotes[_pitLimit])) return;
        (_pitLimit, _factsOld) = (limit, true);
    }

    private void ForgetLane()
    {
        Array.Clear(_limitVotes);
        _pitLimit = -1;
    }

    private void FindNeighbours()
    {
        ref readonly var me = ref _cars[_me];
        if (me.Spot is not (TrackSpot.OnTrack or TrackSpot.OffTrack)) return;
        for (var car = 0; car < _grid.Count; car++)
        {
            ref readonly var other = ref _cars[car];
            var (x, z) = (other.X - me.X, other.Z - me.Z);
            var isNear = car != _me && other.Spot is TrackSpot.OnTrack or TrackSpot.OffTrack && _grid[car].CarRow >= 0 && (x * x) + (z * z) < NearMetres * NearMetres;
            if (isNear) _neighbours.Add(_grid[car], _classes[_grid[car].ClassId].Size);
            else _grid[car].Beside = false;
        }
    }

    private void FillPlayer(Frame frame, double now)
    {
        var player = frame.Player;
        ref var me = ref frame.PlayerCar;
        player.Driving = _driving && _ownControl == Driver;
        player.InGarage = me.Spot == TrackSpot.NotInWorld;
        if (!me.InWorld || !_hasMine) return;
        // While a team mate drives at his own PC only pedals and motion of the car are alive here, everything else stands still.
        var isHere = _ownControl != Remote;
        _own.Read(_mine, player, now, Sim == Sim.LeMansUltimate, isHere);
        player.EnergyFraction = me.EnergyFraction;
        if (isHere) FillMore(frame, _grid[_me], _mine);
        else frame.Known = KnownFacts.None;
        // At the line the instruments know first.
        if (Math.Max(_ownLapStart, Raw.Double(_mine, CarAt.LapStart)) is > 0 and var start && now - start is >= 0 and < 7200 and var running) player.CurrentLapTime = (float)running;
        // The pit lane begins between two timing tables. A game that marks it in the instruments, with the sign of the sector, knows first.
        var isMarked = Raw.Int(_mine, CarAt.Sector) < 0;
        _marksLane |= isMarked;
        me.OnPitRoad = isMarked || me.Spot == TrackSpot.PitStall || (me.OnPitRoad && !_marksLane);
        if (me.Spot != TrackSpot.PitStall) me.Spot = me.OnPitRoad ? TrackSpot.PitLane : OwnCar.IsOffTrack(_mine) ? TrackSpot.OffTrack : TrackSpot.OnTrack;
        MoveOn(ref me, _grid[_me], player.Speed, now);
        (me.Speed, me.Rpm, me.Gear, me.Steering) = (player.Speed, player.Rpm, player.Gear, player.Steering);
        (me.X, me.Z) = (Raw.Number(_mine, CarAt.Position), Raw.Number(_mine, CarAt.Position + 16));
        if (isHere) me.FuelFraction = player.FuelFraction;
        player.InPitStall = me.Spot == TrackSpot.PitStall;
        player.PitServiceActive = player.InPitStall && _crewWorks;
        if (!me.OnPitRoad) LookBeside(player);
    }

    /// <summary>What only this game says about the player's car.</summary>
    private protected abstract void FillMore(Frame frame, Grid.Entry entry, ReadOnlySpan<byte> instruments);

    /// <summary>
    /// The timing table knows the place of a car five times a second, 16 m apart at full speed. For the player's car the
    /// speed fills in between; the next table corrects it by centimetres, and never backwards.
    /// </summary>
    private void MoveOn(ref CarSample me, Grid.Entry entry, float speed, double now)
    {
        var table = me.LapsCompleted + (double)me.LapFraction;
        var elapsed = now - _clock;
        var place = table + (elapsed is > 0 and < 0.6 ? speed * elapsed / _length : 0);
        if (now >= _placeAt && place < _place && (_place - place) * _length < HoldMetres) place = _place;
        // Only the game counts laps: in the pit lane and before the start the line itself changes nothing.
        if (_race && _phase < Green) place = place - Math.Floor(place) - 1;
        else if (me.OnPitRoad) place = Math.Min(place, entry.Laps + AlmostALap);
        (_place, _placeAt) = (place, now);
        Place(ref me, place);
        me.SeenAt = now;
    }

    /// <summary>LMU's online qualifying is private: the others are in the timing and even have a place on the road, but nobody can see or touch them.</summary>
    private bool IsAlone => Sim == Sim.LeMansUltimate && _network != 0 && _sessionNumber is >= 5 and < 9;

    private void LookBeside(PlayerSample player)
    {
        if (IsAlone)
        {
            player.Beside = SideBySide.Clear;
            return;
        }
        _neighbours.Begin(_mine, _classes[_grid[_me].ClassId].Size);
        for (var i = 0; i < _neighbours.Count; i++)
            if (HasInstruments(_neighbours[i]) && TryCopy(Instruments(_neighbours[i].CarRow), _other)) _neighbours.Look(i, _other);
        player.Beside = _neighbours.Result(player.Speed);
    }
}
