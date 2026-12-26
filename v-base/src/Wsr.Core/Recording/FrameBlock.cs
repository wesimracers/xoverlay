using System.Runtime.CompilerServices;
using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>
/// Up to five seconds of frames as whole numbers. The race thread fills it, the worker packs it, a replay reads it back.
/// Every block stands alone: a damaged one costs five seconds and nothing else.
/// A car is stored only when the game measured it again: 60 times per second in iRacing, five times in LMU and rFactor 2.
/// </summary>
internal sealed class FrameBlock
{
    public const int MostFrames = 300;
    private const double MostSeconds = 5;
    /// <summary>Own columns before the fields: session time, our clock, tick, end of the session, start of the lap, time of the game's replay. Car columns: when it was seen.</summary>
    private const int OwnTimes = 6, CarTimes = 1;
    /// <summary>Codes in place of a number: not known; seen in this very frame; exactly nothing left on the clock.</summary>
    private const int Unknown = int.MinValue, SeenNow = int.MaxValue, OutOfTime = int.MaxValue;
    private static readonly List<int> SliceColumns = [];
    private static readonly Counts Mine = Count();

    /// <summary>Fields per list. A recording made with fewer fields stays readable: the missing ones are unknown.</summary>
    private readonly record struct Counts(int OwnRare, int OwnOften, int CarRare, int CarOften, int ReportRare)
    {
        public int OwnColumns => OwnTimes + OwnOften;
        public int CarColumns => CarTimes + CarOften;
        public int Rare => OwnRare + (CarRare * Frame.MaxCars) + (ReportRare * Frame.MaxReports);
        public int CarAt => OwnRare;
        public int ReportAt => OwnRare + (CarRare * Frame.MaxCars);
    }

    private readonly record struct Change(int Frame, int Field, int Value);

    private Counts _counts = Mine;
    private int[] _own = [], _cars = [];
    private readonly UInt128[] _measured = new UInt128[MostFrames];
    private readonly List<Change> _changes = new(8192);
    private int[] _rare = [], _lastCars = [];
    private int _carNumbers;
    private long _tick, _session, _clock;
    // Reading only.
    private int _next, _nextRow, _nextChange;
    // Packing only, kept so that a long race leaves no garbage.
    private int[] _places = [], _slices = [], _ofCars = [];
    private readonly int[] _firstOfCar = new int[Frame.MaxCars + 1];

    /// <summary>The session of all its frames. It is not packed with them: a whole file is about one session, and a copy for others must not tell which one.</summary>
    public long SessionId { get; set; }
    public int Frames { get; private set; }
    /// <summary>Our clock at the first and at the last frame.</summary>
    public double StartedAt => _clock / 1e6;
    public double EndedAt => ClockAt(Frames - 1);
    /// <summary>Session time of the last frame, NaN when unknown.</summary>
    public double SessionTime => SessionTimeAt(Frames - 1);

    // ---- writing ----

    /// <summary>The frame belongs into the next block: this one is full, or the frame is of another session or much later.</summary>
    public bool IsFullFor(Frame frame) => Frames > 0 && (Frames == MostFrames || frame.SessionId != SessionId || !(frame.Clock - StartedAt is >= 0 and < MostSeconds)
        || Math.Abs(frame.SessionTime - (_session / 1e6)) > 1000 || _changes.Count + Mine.Rare > _changes.Capacity);

    public void Clear() => Frames = _next = 0;

    /// <summary>
    /// Adds a frame and rounds its numbers to what is stored. The race state gets the frame after that, so a replay works with
    /// exactly the same numbers and comes to exactly the same results.
    /// </summary>
    public void Write(Frame frame)
    {
        if (Frames == 0) Begin(frame);
        var row = _own.AsSpan(Frames * Mine.OwnColumns, Mine.OwnColumns);
        var seenNow = frame.SessionTime;
        row[0] = Micro(ref frame.SessionTime, _session);
        row[1] = Micro(ref frame.Clock, _clock);
        row[2] = (int)Math.Clamp(frame.Tick - _tick, int.MinValue, int.MaxValue);
        // Both stand still while the clocks run: the session ends at a fixed time, the lap began at one.
        row[3] = frame.TimeRemaining == 0 ? OutOfTime : Milli(frame.TimeRemaining + frame.SessionTime);
        row[4] = Milli(frame.SessionTime - frame.Player.CurrentLapTime);
        row[5] = Milli(frame.ReplayTime);
        SetLinkedTimes(frame, row);
        var own = new Writer(this, row[OwnTimes..], 0);
        FrameFields.Own(frame, ref own);
        for (var i = 0; i < frame.ReportCount; i++)
        {
            var report = new Writer(this, default, Mine.ReportAt + (i * Mine.ReportRare));
            FrameFields.Report(ref frame.Reports[i], ref report);
        }
        UInt128 measured = 0;
        var most = _carNumbers + (frame.CarCount * Mine.CarColumns);
        if (most > _cars.Length) Array.Resize(ref _cars, Math.Max(most, _cars.Length * 3 / 2));
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref var sample = ref frame.Cars[car];
            var now = _cars.AsSpan(_carNumbers, Mine.CarColumns);
            now[0] = Seen(ref sample.SeenAt, seenNow, frame.SessionTime, _session);
            var fields = new Writer(this, now[CarTimes..], Mine.CarAt + (car * Mine.CarRare));
            FrameFields.Car(ref sample, ref fields);
            var last = _lastCars.AsSpan(car * Mine.CarColumns, Mine.CarColumns);
            if (now.SequenceEqual(last)) continue;
            now.CopyTo(last);
            measured |= UInt128.One << car;
            _carNumbers += Mine.CarColumns;
        }
        _measured[Frames++] = measured;
    }

    private void Begin(Frame frame)
    {
        SessionId = frame.SessionId;
        _tick = frame.Tick;
        _session = double.IsNaN(frame.SessionTime) ? 0 : (long)Math.Round(frame.SessionTime * 1e6);
        _clock = (long)Math.Round(frame.Clock * 1e6);
        Prepare(MostFrames);
    }

    /// <summary>Room for the numbers, and nothing known. What grows with the first frames of a session stays as large as it is.</summary>
    private void Prepare(int frames)
    {
        Grow(ref _own, frames * _counts.OwnColumns);
        Grow(ref _rare, _counts.Rare);
        Grow(ref _lastCars, Frame.MaxCars * _counts.CarColumns);
        Array.Clear(_rare);
        Array.Clear(_lastCars);
        _changes.Clear();
        _carNumbers = _next = _nextRow = _nextChange = 0;
    }

    private static void Grow(ref int[] array, int size)
    {
        if (array.Length < size) array = new int[size];
    }

    private static int Micro(ref double value, long start)
    {
        if (double.IsNaN(value)) return Unknown;
        var micro = (long)Math.Round(value * 1e6);
        value = micro / 1e6;
        return (int)Math.Clamp(micro - start, int.MinValue + 1, int.MaxValue);
    }

    private static int Milli(double value) => double.IsNaN(value) ? Unknown : (int)Math.Clamp(Math.Round(value * 1e3), int.MinValue + 1, int.MaxValue - 1);

    private static void SetLinkedTimes(Frame frame, ReadOnlySpan<int> row)
    {
        frame.TimeRemaining = row[3] switch { Unknown => double.NaN, OutOfTime => 0, _ => (row[3] / 1e3) - frame.SessionTime };
        frame.Player.CurrentLapTime = row[4] == Unknown ? float.NaN : (float)(frame.SessionTime - (row[4] / 1e3));
        frame.ReplayTime = row[5] == Unknown ? double.NaN : row[5] / 1e3;
    }

    /// <summary>
    /// In the same steps as the session clock: a car that was measured in an earlier frame keeps exactly the time it had there,
    /// otherwise it would look like a new measurement. More than half an hour ago is as good as half an hour ago.
    /// </summary>
    private static int Seen(ref double seenAt, double measuredNow, double sessionTime, long start)
    {
        if (double.IsNaN(seenAt)) return Unknown;
        if (seenAt.Equals(measuredNow))
        {
            seenAt = sessionTime;
            return SeenNow;
        }
        var micro = (int)Math.Clamp(Math.Round(seenAt * 1e6) - start, Unknown + 1, SeenNow - 1);
        seenAt = (start + micro) / 1e6;
        return micro;
    }

    // ---- reading ----

    /// <summary>All frames have been read.</summary>
    public bool IsRead => _next == Frames;
    /// <summary>Our clock and the session time at the frame that is read next, NaN when there is none.</summary>
    public double NextClock => IsRead ? double.NaN : ClockAt(_next);
    /// <summary>Our clock at the one after that, NaN when it is not in this block.</summary>
    public double LaterClock => _next + 1 < Frames ? ClockAt(_next + 1) : double.NaN;
    public double NextSessionTime => IsRead ? double.NaN : SessionTimeAt(_next);

    private double ClockAt(int frame) => (_clock + _own[(frame * _counts.OwnColumns) + 1]) / 1e6;

    private double SessionTimeAt(int frame) => _own[frame * _counts.OwnColumns] is var time and not Unknown ? (_session + time) / 1e6 : double.NaN;

    /// <summary>Fills the frame with the next one of this block.</summary>
    /// <param name="whole">False = it is passed over: only what the game reported and the driver's mark are right. That takes a quarter of the time.</param>
    public void Read(Frame frame, bool whole = true)
    {
        if (whole) frame.Clear();
        frame.SessionId = SessionId;
        for (; _nextChange < _changes.Count && _changes[_nextChange].Frame == _next; _nextChange++) _rare[_changes[_nextChange].Field] = _changes[_nextChange].Value;
        var row = _own.AsSpan(_next * _counts.OwnColumns, _counts.OwnColumns);
        frame.SessionTime = SessionTimeAt(_next);
        frame.Clock = ClockAt(_next);
        frame.Tick = _tick + row[2];
        SetLinkedTimes(frame, row);
        var own = new Reader(_rare.AsSpan(0, _counts.OwnRare), row[OwnTimes..]);
        FrameFields.Own(frame, ref own);
        if (frame.CarCount is < 0 or > Frame.MaxCars || frame.ReportCount is < 0 or > Frame.MaxReports) throw new InvalidDataException("Not a frame.");
        for (var i = 0; i < frame.ReportCount; i++)
        {
            var report = new Reader(_rare.AsSpan(_counts.ReportAt + (i * _counts.ReportRare), _counts.ReportRare), default);
            FrameFields.Report(ref frame.Reports[i], ref report);
        }
        for (var car = 0; car < frame.CarCount; car++)
        {
            var last = _lastCars.AsSpan(car * _counts.CarColumns, _counts.CarColumns);
            if ((_measured[_next] >> car & 1) != 0)
            {
                _cars.AsSpan(_nextRow, _counts.CarColumns).CopyTo(last);
                _nextRow += _counts.CarColumns;
            }
            if (!whole) continue;
            ref var sample = ref frame.Cars[car];
            sample.SeenAt = last[0] switch { Unknown => double.NaN, SeenNow => frame.SessionTime, _ => (_session + last[0]) / 1e6 };
            var fields = new Reader(_rare.AsSpan(_counts.CarAt + (car * _counts.CarRare), _counts.CarRare), last[CarTimes..]);
            FrameFields.Car(ref sample, ref fields);
        }
        _next++;
    }

    // ---- packing, on the worker ----

    /// <summary>Column by column, because neighbours in time are alike.</summary>
    public void Put(NumberBuffer to)
    {
        foreach (var number in (ReadOnlySpan<long>)[Mine.OwnRare, Mine.OwnOften, Mine.CarRare, Mine.CarOften, Mine.ReportRare, _tick, _session, _clock, Frames, _changes.Count]) to.Put(number);
        UInt128 before = 0;
        foreach (var measured in _measured.AsSpan(0, Frames))
        {
            to.Put((long)(ulong)(measured ^ before));
            to.Put((long)(ulong)((measured ^ before) >> 64));
            before = measured;
        }
        var last = default(Change);
        foreach (var change in _changes)
        {
            to.Put(change.Frame - last.Frame);
            to.Put(change.Field - last.Field);
            last = change;
        }
        foreach (var change in _changes) to.Put(change.Value);
        FindPlaces();
        for (var column = 0; column < Mine.OwnColumns; column += ColumnsTogether(column)) to.PutColumn(_own, OwnPlaces(column), column);
        for (var column = 0; column < Mine.CarColumns; column++)
            for (var car = 0; car < Frame.MaxCars; car++) to.PutColumn(_cars, CarPlaces(car), column);
    }

    public void Take(NumberBuffer from)
    {
        _counts = new Counts((int)from.Take(), (int)from.Take(), (int)from.Take(), (int)from.Take(), (int)from.Take());
        (_tick, _session, _clock, Frames) = (from.Take(), from.Take(), from.Take(), (int)from.Take());
        var changes = (int)from.Take();
        const int mostFields = 1000;
        if (Frames is < 0 or > MostFrames || _counts is { OwnRare: < 0 or > mostFields } or { OwnOften: < 0 or > mostFields } or { CarRare: < 0 or > mostFields } or { CarOften: < 0 or > mostFields } or { ReportRare: < 0 or > mostFields })
            throw new InvalidDataException("Not a block of frames.");
        Prepare(Frames);
        UInt128 measured = 0;
        for (var i = 0; i < Frames; i++) _measured[i] = measured ^= (ulong)from.Take() | (UInt128)(ulong)from.Take() << 64;
        var last = default(Change);
        for (var i = 0; i < changes; i++) _changes.Add(last = new Change(last.Frame + (int)from.Take(), last.Field + (int)from.Take(), 0));
        for (var i = 0; i < changes; i++) _changes[i] = _changes[i] with { Value = (int)from.Take() };
        FindPlaces();
        Grow(ref _cars, _carNumbers);
        for (var column = 0; column < _counts.OwnColumns; column += ColumnsTogether(column)) from.TakeColumn(_own, OwnPlaces(column), column);
        for (var column = 0; column < _counts.CarColumns; column++)
            for (var car = 0; car < Frame.MaxCars; car++) from.TakeColumn(_cars, CarPlaces(car), column);
    }

    /// <summary>Works out where the numbers of every column stand, in the order of time.</summary>
    private void FindPlaces()
    {
        const int slices = PlayerSample.FastSlices;
        Grow(ref _places, Frames);
        Grow(ref _slices, Frames * slices);
        for (var i = 0; i < Frames; i++) _places[i] = i * _counts.OwnColumns;
        for (var i = 0; i < Frames * slices; i++) _slices[i] = (i / slices * _counts.OwnColumns) + (i % slices);

        // The rows of the cars lie as they came, frame by frame. Sorted by car: first how many each one has, then where they are.
        Array.Clear(_firstOfCar);
        foreach (var measured in _measured.AsSpan(0, Frames))
            for (var left = measured; left != 0; left &= left - 1) _firstOfCar[(int)UInt128.TrailingZeroCount(left) + 1]++;
        for (var car = 0; car < Frame.MaxCars; car++) _firstOfCar[car + 1] += _firstOfCar[car];
        Grow(ref _ofCars, _firstOfCar[^1]);
        Span<int> filled = stackalloc int[Frame.MaxCars];
        _firstOfCar.AsSpan(0, Frame.MaxCars).CopyTo(filled);
        _carNumbers = 0;
        foreach (var measured in _measured.AsSpan(0, Frames))
        {
            for (var left = measured; left != 0; left &= left - 1)
            {
                _ofCars[filled[(int)UInt128.TrailingZeroCount(left)]++] = _carNumbers;
                _carNumbers += _counts.CarColumns;
            }
        }
    }

    private static int ColumnsTogether(int column) => SliceColumns.Contains(column) ? PlayerSample.FastSlices : 1;

    private ReadOnlySpan<int> OwnPlaces(int column) => SliceColumns.Contains(column) ? _slices.AsSpan(0, Frames * PlayerSample.FastSlices) : _places.AsSpan(0, Frames);

    private ReadOnlySpan<int> CarPlaces(int car) => _ofCars.AsSpan(_firstOfCar[car].._firstOfCar[car + 1]);

    // ---- fields ----

    private readonly ref struct Step(int bits)
    {
        private readonly float _perUnit = Power(bits), _size = Power(-bits);

        public int Number(float value) => float.IsNaN(value) ? Unknown : (int)MathF.Round(value * _perUnit);

        public float Value(int number) => number == Unknown ? float.NaN : number * _size;

        private static float Power(int bits) => BitConverter.Int32BitsToSingle((127 + bits) << 23);
    }

    private ref struct Writer(FrameBlock block, Span<int> often, int at) : IFieldVisitor
    {
        private readonly Span<int> _known = block._rare.AsSpan(at), _often = often;
        private int _field, _column;

        public void Rare<T>(ref T value) where T : unmanaged
        {
            var now = Unsafe.SizeOf<T>() switch { 1 => Unsafe.As<T, byte>(ref value), 2 => Unsafe.As<T, ushort>(ref value), _ => Unsafe.As<T, int>(ref value) };
            if (_known[_field] != now)
            {
                _known[_field] = now;
                block._changes.Add(new Change(block.Frames, at + _field, now));
            }
            _field++;
        }

        public void Often(ref float value, int bits)
        {
            var unit = new Step(bits);
            var number = unit.Number(value);
            _often[_column++] = number;
            value = unit.Value(number);
        }

        public void Slices(Span<float> values, int bits)
        {
            foreach (ref var value in values) Often(ref value, bits);
        }
    }

    private ref struct Reader(ReadOnlySpan<int> rare, ReadOnlySpan<int> often) : IFieldVisitor
    {
        private readonly ReadOnlySpan<int> _rare = rare, _often = often;
        private int _field, _column;

        public void Rare<T>(ref T value) where T : unmanaged
        {
            if (_field < _rare.Length)
            {
                var stored = _rare[_field];
                if (Unsafe.SizeOf<T>() == 1) Unsafe.As<T, byte>(ref value) = (byte)stored;
                else if (Unsafe.SizeOf<T>() == 2) Unsafe.As<T, ushort>(ref value) = (ushort)stored;
                else Unsafe.As<T, int>(ref value) = stored;
            }
            _field++;
        }

        public void Often(ref float value, int bits)
        {
            if (_column < _often.Length) value = new Step(bits).Value(_often[_column]);
            _column++;
        }

        public void Slices(Span<float> values, int bits)
        {
            foreach (ref var value in values) Often(ref value, bits);
        }
    }

    private ref struct Counter : IFieldVisitor
    {
        public int RareFields, OftenFields;

        public void Rare<T>(ref T value) where T : unmanaged => RareFields++;

        public void Often(ref float value, int bits) => OftenFields++;

        public void Slices(Span<float> values, int bits)
        {
            SliceColumns.Add(OwnTimes + OftenFields);
            OftenFields += values.Length;
        }
    }

    private static Counts Count()
    {
        Counter own = default, car = default, report = default;
        var (sample, given) = (CarSample.Unknown, default(GameReport));
        FrameFields.Own(new Frame(), ref own);
        FrameFields.Car(ref sample, ref car);
        FrameFields.Report(ref given, ref report);
        return new Counts(own.RareFields, own.OftenFields, car.RareFields, car.OftenFields, report.RareFields);
    }
}
