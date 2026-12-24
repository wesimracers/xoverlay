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
    /// <summary>What the game says about a stop: asked for, driving to the box, the crew works, and leaving it.</summary>
    private const byte Asked = 1, AtWork = 3, Leaving = 4;
    /// <summary>Who drives a car: nobody, the driver at this PC, or a replay.</summary>
    private const int Nobody = -1, Driver = 0, InReplay = 3;
    private readonly int[] _order = new int[Frame.MaxCars];
    private readonly int[] _limitVotes = new int[128];
    private double _greenAt = double.NaN;
    private int _ownPhase, _ownControl, _ownPitState, _pitLimit = -1;
    private float _pitBox = float.NaN;
    private bool _blue;

    private void TakeCars(ReadOnlySpan<byte> rows)
    {
        (_me, _ownControl) = (-1, Nobody);
        _grid.Begin();
        _neighbours.Clear();
        for (var at = 0; at < rows.Length; at += RowAt.Bytes)
        {
            var row = rows.Slice(at, RowAt.Bytes);
            var car = _grid.Place(row);
            if (car < 0) continue;
            if (Raw.Flag(row, RowAt.IsPlayer)) TakeOwnRow(car, row);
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
        (_ownPhase, _ownPitState) = (row[RowAt.Phase], row[RowAt.PitState]);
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
        var isAi = control == 1 && car != _me;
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
        sample.SeenAt = _clock;
        Place(ref sample, LapsDriven(entry, row, sample.Spot == TrackSpot.NotInWorld));
        TakeTimes(ref sample, row);
        sample.Position = row[RowAt.Place];
        sample.PitStops = Raw.Short(row, RowAt.Stops);
        sample.PenaltyCount = Raw.Short(row, RowAt.Penalties);
        var finish = row[RowAt.Finish];
        sample.Outcome = finish switch { 1 => CarOutcome.Finished, 2 => CarOutcome.Retired, 3 => CarOutcome.Disqualified, _ => _race ? CarOutcome.Running : CarOutcome.Unknown };
        sample.Flags = (sample.PenaltyCount > 0 ? CarFlags.Black : 0) | (finish == 3 ? CarFlags.Disqualified : 0) | (pits == Asked ? CarFlags.PitRequested : 0);
        // Everybody's first lap begins with the green flag.
        if (_race && _phase >= Green && double.IsNaN(_greenAt) && Raw.Short(row, RowAt.Laps) == 0 && Raw.Double(row, RowAt.LapStart) is > 0 and var start) _greenAt = start;
        LearnPitLimit(entry, sample);
        if (!HasRow(entry)) entry.CarRow = RowOf(entry.Slot);
        if (entry.CarRow < 0) ClearInstruments(ref sample);
        else if (car == _me) TakeInstruments(ref sample, entry, row, _mine);
        else if (TryCopy(Instruments(entry.CarRow), _other)) TakeInstruments(ref sample, entry, row, _other);
        _factsOld |= entry.Changed;
    }

    private bool HasRow(Grid.Entry entry) => entry.CarRow >= 0 && entry.CarRow < InstrumentRows && Raw.Int(Instruments(entry.CarRow), CarAt.Slot) == entry.Slot;

    /// <summary>What only this game says about a car.</summary>
    private protected virtual void TakeMoreOf(ref CarSample sample, Grid.Entry entry, ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments)
    {
    }

    /// <summary>Sector times are added up in the table, and sector 3 has the number 0.</summary>
    private void TakeTimes(ref CarSample sample, ReadOnlySpan<byte> row)
    {
        sample.Sector = row[RowAt.Sector] switch { 1 => 0, 2 => 1, 0 => 2, _ => -1 };
        sample.RunningSectors = Apart(Raw.Positive(row, RowAt.Sector1), Raw.Positive(row, RowAt.Sector2));
        sample.LastSectors = Apart(Raw.Positive(row, RowAt.LastSector1), Raw.Positive(row, RowAt.LastSector2));
        sample.BestLapSectors = Apart(Raw.Single(row, RowAt.BestLapSector1), Raw.Single(row, RowAt.BestLapSector2));
        sample.LastLap = Raw.Positive(row, RowAt.LastLap);
        sample.BestLap = Raw.Positive(row, RowAt.BestLap);
        var behind = Raw.Number(row, RowAt.BehindLeader);
        sample.TimeBehindLeader = !_race ? float.NaN : row[RowAt.Place] == 1 ? 0 : behind > 0 ? behind : float.NaN;
    }

    private static Splits Apart(float one, float both) => new(one > 0 ? one : float.NaN, one > 0 && both > one ? both - one : float.NaN);

    /// <summary>
    /// Laps driven as one number that never jumps. Before the line at the green flag the distance is negative, and so is this.
    /// The game counts a lap at the timing line and begins the distance at the start line, which can lie some metres apart:
    /// for the moment between the two the car stays where it was.
    /// </summary>
    private double LapsDriven(Grid.Entry entry, ReadOnlySpan<byte> row, bool parked)
    {
        var laps = Raw.Short(row, RowAt.Laps);
        // In the pit lane the distance can run on beyond the lap: it stops there and never wraps.
        var driven = laps + Math.Min(Raw.Double(row, RowAt.Distance) / _length, AlmostALap);
        // The formation lap crosses the line too, and does not count.
        if (_race && _phase < Green) return driven - Math.Floor(driven) - 1;
        if (!parked && _clock - entry.DrivenAt < 2)
        {
            if (driven < entry.Driven - 0.5 && laps == entry.Laps) return laps + AlmostALap;
            if (driven > entry.Driven + 0.5 && laps == entry.Laps + 1) return driven - 1;
        }
        (entry.Laps, entry.Driven, entry.DrivenAt) = (laps, driven, parked ? double.NaN : _clock);
        return driven;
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
        if (timing[RowAt.Control] == 2 && _clock - seen is > 1 and < 60) sample.SeenAt = seen;
        sample.Rpm = Raw.Positive(car, CarAt.Rpm);
        sample.Gear = float.IsNaN(sample.Rpm) ? sbyte.MinValue : (sbyte)Math.Clamp(Raw.Int(car, CarAt.Gear), -1, 20);
        sample.Steering = -Raw.Number(car, CarAt.Steering) * float.DegreesToRadians(Raw.Single(car, CarAt.SeenWheelRange) / 2);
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
    private protected virtual char MarkOf(ReadOnlySpan<byte> car, int wheel)
    {
        var name = Raw.Text(car, wheel < 2 ? CarAt.FrontCompoundName : CarAt.RearCompoundName, 18);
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
        player.InReplay = _ownControl == InReplay;
        player.Driving = _driving && _ownControl == Driver;
        player.InGarage = me.Spot == TrackSpot.NotInWorld;
        if (!me.InWorld || !_hasMine) return;
        _own.Read(_mine, player, now, Sim == Sim.LeMansUltimate);
        FillMore(frame, _grid[_me], _mine);
        // The pit lane begins between two timing tables; the instruments mark it with the sign of the sector.
        me.OnPitRoad = Raw.Int(_mine, CarAt.Sector) < 0 || me.Spot == TrackSpot.PitStall;
        if (me.Spot != TrackSpot.PitStall) me.Spot = me.OnPitRoad ? TrackSpot.PitLane : OwnCar.IsOffTrack(_mine) ? TrackSpot.OffTrack : TrackSpot.OnTrack;
        MoveOn(ref me, _grid[_me], player.Speed, now);
        (me.Speed, me.Rpm, me.Gear, me.Steering) = (player.Speed, player.Rpm, player.Gear, player.Steering);
        (me.X, me.Z) = (Raw.Number(_mine, CarAt.Position), Raw.Number(_mine, CarAt.Position + 16));
        me.FuelFraction = player.FuelFraction;
        player.InPitStall = me.Spot == TrackSpot.PitStall;
        player.PitServiceActive = player.InPitStall && _ownPitState == AtWork;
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

    private void LookBeside(PlayerSample player)
    {
        _neighbours.Begin(_mine, _classes[_grid[_me].ClassId].Size);
        for (var i = 0; i < _neighbours.Count; i++)
            if (HasRow(_neighbours[i]) && TryCopy(Instruments(_neighbours[i].CarRow), _other)) _neighbours.Look(i, _other);
        player.Beside = _neighbours.Result(player.Speed);
    }
}
