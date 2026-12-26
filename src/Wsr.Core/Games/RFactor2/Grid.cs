using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// Gives every entry a car index that it keeps for the whole session. The game's slots do not do that: a slot goes to the
/// next driver when somebody leaves, and who loses the connection comes back in another one. Then he finds his old index
/// again, with all his laps and stops.
/// </summary>
internal sealed class Grid
{
    private const int Empty = int.MinValue;
    private readonly Entry[] _entries = new Entry[Frame.MaxCars];
    /// <summary>The slot each index sits in now.</summary>
    private readonly int[] _slots = new int[Frame.MaxCars];
    private long _round;

    public Grid()
    {
        for (var i = 0; i < _entries.Length; i++) _entries[i] = new Entry();
    }

    /// <summary>One more than the highest index in use.</summary>
    public int Count { get; private set; }

    public Entry this[int car] => _entries[car];

    public bool IsHere(int car) => _slots[car] != Empty;

    /// <summary>The car in a slot, -1 when it is empty.</summary>
    public int InSlot(int slot) => _slots.AsSpan(0, Count).IndexOf(slot);

    /// <summary>Another session: everybody starts new.</summary>
    public void Clear()
    {
        foreach (var entry in _entries) entry.Clear();
        Count = 0;
    }

    /// <summary>Gives everybody the index and the id he had before this app was restarted. Whoever has left since then keeps his place in case he comes back.</summary>
    /// <param name="places">Index of now to index of then, -1 = he was not there.</param>
    public void Arrange(IReadOnlyList<int> places, IReadOnlyList<DriverEntry?> then)
    {
        var (entries, slots, taken) = ((Entry[])_entries.Clone(), (int[])_slots.Clone(), new bool[_entries.Length]);
        var spare = new Stack<Entry>(entries[Count..]);
        foreach (var car in Enumerable.Range(0, Count).OrderBy(car => places[car] < 0))
        {
            var place = places[car];
            if (place >= 0) entries[car].Id = then[place]!.EntryId;
            // Somebody new gets an index nobody has had, as always.
            else place = Array.IndexOf(taken, false, then.Count) is >= 0 and var fresh ? fresh : Array.IndexOf(taken, false);
            (_entries[place], _slots[place], taken[place], entries[car].Changed) = (entries[car], slots[car], true, true);
        }
        Count = Math.Max(then.Count, Array.LastIndexOf(taken, true) + 1);
        for (var place = 0; place < _entries.Length; place++)
        {
            if (taken[place]) continue;
            _entries[place] = spare.Pop();
            _entries[place].Clear();
            _slots[place] = Empty;
            if (place < then.Count && then[place] is { } gone) (_entries[place].Id, _entries[place].Changed) = (gone.EntryId, false);
        }
    }

    /// <summary>Before the rows of an update are looked at.</summary>
    public void Begin() => _round++;

    /// <summary>
    /// The index for a row of the timing table. -1 for a row that repeats a car of this update (seen with the player's own
    /// car), or when 128 cars are here at once.
    /// </summary>
    public int Place(ReadOnlySpan<byte> row)
    {
        var slot = Raw.Int(row, RowAt.Slot);
        var driver = Raw.Text(row, RowAt.Driver, 32);
        var vehicle = Raw.Text(row, RowAt.Vehicle, 64);
        var car = InSlot(slot);
        if (car >= 0 && _entries[car].Round == _round) return -1;
        // Another name in the same car is a driver swap of a team. Another car is another entry.
        if (car >= 0 && !_entries[car].Vehicle.Is(vehicle) && !_entries[car].Vehicle.Is([])) (_slots[car], car) = (Empty, -1);
        if (car < 0) car = Return(driver, vehicle) is >= 0 and var known ? known : Free();
        if (car < 0) return -1;
        var entry = _entries[car];
        if (entry.Id == 0) entry.Id = Name(driver, vehicle);
        _slots[car] = entry.Slot = slot;
        entry.Round = _round;
        entry.Changed |= entry.Driver.Take(driver) | entry.Vehicle.Take(vehicle) | entry.Class.Take(Raw.Text(row, RowAt.Class, 32));
        return car;
    }

    /// <summary>After the last row: who was not in the table has left.</summary>
    public void End()
    {
        for (var car = 0; car < Count; car++)
            if (_entries[car].Round != _round) _slots[car] = Empty;
    }

    /// <summary>The index of somebody who was here before and has been away for at least one update.</summary>
    private int Return(ReadOnlySpan<byte> driver, ReadOnlySpan<byte> vehicle)
    {
        for (var car = 0; car < Count; car++)
        {
            if (_slots[car] != Empty) continue;
            var entry = _entries[car];
            // Of somebody who left before this app was restarted only the id is known.
            if (entry.Vehicle.Is([]) ? entry.Id != 0 && entry.Id == Name(driver, vehicle) : entry.Driver.Is(driver) && entry.Vehicle.Is(vehicle)) return car;
        }
        return -1;
    }

    /// <summary>An index nobody has had yet, else that of the one who left longest ago.</summary>
    private int Free()
    {
        if (Count < _entries.Length)
        {
            _slots[Count] = Empty;
            return Count++;
        }
        var longest = -1;
        for (var car = 0; car < _entries.Length; car++)
            if (_slots[car] == Empty && (longest < 0 || _entries[car].Round < _entries[longest].Round)) longest = car;
        if (longest >= 0) _entries[longest].Clear();
        return longest;
    }

    private static long Name(ReadOnlySpan<byte> driver, ReadOnlySpan<byte> vehicle)
    {
        var hash = 14695981039346656037UL;
        foreach (var letter in driver) hash = (hash ^ letter) * 1099511628211;
        foreach (var letter in vehicle) hash = (hash ^ letter) * 1099511628211;
        return (long)(hash | 1);
    }

    /// <summary>What is remembered about an entry from one update to the next.</summary>
    internal sealed class Entry
    {
        public readonly Label Driver = new(32), Vehicle = new(64), Class = new(32), Model = new(30);
        /// <summary>Stands for the entry, 0 = nobody yet. Stays when the drivers of a team swap.</summary>
        public long Id;
        /// <summary>The last update it was in.</summary>
        public long Round;
        /// <summary>The facts about this car have to be written again.</summary>
        public bool Changed;
        public int Slot, ClassId;
        public bool IsAi, IsPaceCar;
        /// <summary>Place on the grid over all classes, 0 or less when there is none.</summary>
        public int GridPlace;
        /// <summary>Its row in the game's table of instruments, -1 when it has none.</summary>
        public int CarRow;
        /// <summary>Beside the player when last looked at.</summary>
        public bool Beside;
        /// <summary>The car has shown virtual energy once; without it the game writes 0 all the time.</summary>
        public bool HasEnergy;
        /// <summary>The fuel level first seen. Only one that moves is a level: servers that hide it send a fixed number.</summary>
        public float FirstFuel;
        public bool HasFuel;
        /// <summary>The game's lap counter, laps driven as one number, when both were last right, and when the car was last looked at.</summary>
        public int Laps;
        public double Driven, DrivenAt, FollowedAt;
        /// <summary>How fast it went through the pit lane, and for how many updates without a change.</summary>
        public float LaneSpeed;
        public int SteadyRounds;

        public Entry() => Clear();

        public void Clear()
        {
            foreach (var label in (ReadOnlySpan<Label>)[Driver, Vehicle, Class, Model]) label.Take([]);
            (Id, ClassId, GridPlace, CarRow, Laps, SteadyRounds) = (0, 0, -1, -1, -1, 0);
            (HasEnergy, HasFuel, IsAi, IsPaceCar, Beside, Changed) = (false, false, false, false, false, true);
            (FirstFuel, LaneSpeed, Driven, DrivenAt, FollowedAt) = (float.NaN, float.NaN, double.NaN, double.NaN, double.NaN);
        }
    }

    /// <summary>A text of the game, kept as bytes: looking whether it has changed costs nothing.</summary>
    internal sealed class Label(int most)
    {
        private readonly byte[] _text = new byte[most];
        private int _length;

        public ReadOnlySpan<byte> Bytes => _text.AsSpan(0, _length);

        public bool Is(ReadOnlySpan<byte> text) => text.SequenceEqual(Bytes);

        /// <summary>True when it was another text.</summary>
        public bool Take(ReadOnlySpan<byte> text)
        {
            if (Is(text)) return false;
            text.CopyTo(_text);
            _length = text.Length;
            return true;
        }

        public override string ToString() => Raw.Decode(Bytes);
    }
}
