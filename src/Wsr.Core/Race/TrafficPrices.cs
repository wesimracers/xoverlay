using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What cars of class <paramref name="Mine"/> lost when they met class <paramref name="Other"/>, for each of the places of the lap.</summary>
internal sealed record PriceRow(string Mine, string Other, bool Wet, int[] Passes, float[] Seconds);

internal sealed record PriceDocument(int Passes, PriceRow[] Rows) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(PriceDocument))]
internal sealed partial class PriceJson : JsonSerializerContext;

/// <summary>
/// What it costs to pass and to be passed by another class, place by place, learned from every pass of the whole field and
/// kept per track. The place decides between nothing and half a second.
/// A pass is seen when a car leaves a part of the lap before one that entered it earlier. Its cost is what each of the two
/// lost in the parts around it against its own usual time there, corrected by what the whole field loses there now. When
/// several passes lie close together they share the loss, so that the sum over a lap stays right.
/// </summary>
public sealed class TrafficPrices(RaceState race) : RaceModule(race)
{
    public const int Places = 20;

    /// <summary>
    /// Parts of the lap (see <see cref="FieldScout.Parts"/>) in which a pass costs time: the faster car is held up before it,
    /// both lose their line after it. Seen in recorded races.
    /// </summary>
    private const int PartsBefore = 3, PartsAfter = 2;
    private const int FewestPasses = 10, MostPasses = 200;
    /// <summary>Until something is known: seconds per pass, about right for every class in real and recorded races.</summary>
    private const float CommonPrice = 0.2f;
    /// <summary>A car that loses this share of its usual time in every part is slow for another reason than traffic.</summary>
    private const float SlowAnyway = 0.04f;

    private readonly Runner?[] _runners = new Runner?[Frame.MaxCars];
    private readonly Dictionary<(int Mine, int Other, bool Wet), Table> _tables = [];
    private PriceRow[] _learned = [];

    /// <summary>Passes seen in this session and before, all classes together.</summary>
    public int Known { get; private set; }

    private bool IsWet => Frame.Weather.Wetness >= 3;

    /// <summary>
    /// Seconds a car of <paramref name="myClass"/> loses when it meets one of <paramref name="otherClass"/> here. Whether it
    /// passes or is passed follows from the class speeds. Unknown with fewer than ten passes at this place.
    /// </summary>
    public Reading Price(int myClass, int otherClass, float fraction)
    {
        if (float.IsNaN(fraction)) return Reading.Unknown;
        var place = (int)((fraction - MathF.Floor(fraction)) * Places) % Places;
        var price = TableOf(myClass, otherClass, IsWet).At(place);
        return Reading.Estimated(float.IsNaN(price) ? TableOf(myClass, otherClass, !IsWet).At(place) : price);
    }

    /// <summary>
    /// Lap fraction of the middle of the cheapest place, NaN until the prices of three quarters of the lap are known. Its
    /// neighbours count too, so that luck at one place does not decide.
    /// </summary>
    public float Cheapest(int myClass, int otherClass)
    {
        Span<float> prices = stackalloc float[Places];
        var known = 0;
        for (var place = 0; place < Places; place++)
        {
            prices[place] = Price(myClass, otherClass, (place + 0.5f) / Places).Value;
            if (!float.IsNaN(prices[place])) known++;
        }
        if (known < Places * 3 / 4) return float.NaN;
        var (best, lowest) = (float.NaN, float.MaxValue);
        for (var place = 0; place < Places; place++)
        {
            var around = (prices[(place + Places - 1) % Places] + (2 * prices[place]) + prices[(place + 1) % Places]) / 4;
            if (around < lowest) (best, lowest) = ((place + 0.5f) / Places, around);
        }
        return best;
    }

    /// <summary>
    /// Seconds this car has lost to other classes on its running lap, an estimate. 0 when it met nobody. First the usual price
    /// of the place, some corners later what was really lost.
    /// </summary>
    public float OnThisLap(int car) => Math.Max(0, _runners[car]?.ThisLap ?? 0);

    public override void Reset()
    {
        foreach (var runner in _runners) runner?.Clear();
        _tables.Clear();
        _learned = [];
        Known = 0;
    }

    public override void Forget(int car) => _runners[car]?.Clear();

    public override void Begin()
    {
        if (Info.Track.Key.Length == 0 || Race.Knowledge.Load(Key, PriceJson.Default.PriceDocument) is not { } document) return;
        if (!GameUpdate.Between(Info.Sim, document.GameBuild, Info.GameBuild)) (_learned, Known) = (document.Rows, document.Passes);
    }

    public override void Store()
    {
        if (Info.Track.Key.Length == 0 || !_tables.Values.Any(table => table.HasNews)) return;
        var used = _tables.Values.Where(table => table.Total > 0).Select(table => table.ToRow()).ToArray();
        // Classes that did not drive today keep what they have.
        PriceRow[] rows = [.. used, .. _learned.Where(row => !used.Any(other => (other.Mine, other.Other, other.Wet) == (row.Mine, row.Other, row.Wet)))];
        Race.Knowledge.Save(Key, new PriceDocument(Known, rows) { GameBuild = Info.GameBuild }, PriceJson.Default.PriceDocument);
    }

    private KnowledgeKey Key => new("traffic-price", Info.Sim, Info.Track.Key);

    public override void Update()
    {
        var finished = Race.Field.Finished;
        foreach (ref readonly var pass in finished) (_runners[pass.Car] ??= new Runner()).Drive(pass, Race.Field.SlowerThanUsual(pass.Part));
        foreach (ref readonly var pass in finished) FindPasses(finished, pass);
        foreach (ref readonly var pass in finished) _runners[pass.Car]!.Settle();
    }

    /// <summary>Every car that entered the part before this one and has not left it before this one has been passed in it.</summary>
    private void FindPasses(ReadOnlySpan<PartPass> finished, in PartPass pass)
    {
        if (!pass.Clean || Info.Driver(pass.Car) is not { } driver) return;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            var (part, since, clean) = Race.Field.PartOf(car);
            if (clean && part == pass.Part && since < pass.From && Frame.Cars[car].InWorld) TakePass(pass, driver, car, back: 0);
        }
        // Both can leave the part between two measurements.
        foreach (ref readonly var other in finished)
            if (other.Clean && other.Part == pass.Part && other.From < pass.From && other.Until > pass.Until) TakePass(pass, driver, other.Car, back: 1);
    }

    /// <param name="back">1 = the slower car has finished that part too, 0 = it is still in it.</param>
    private void TakePass(in PartPass pass, DriverEntry faster, int car, int back)
    {
        if (Info.Driver(car) is not { } slower || !IsFaster(faster, slower) || _runners[car] is not { } passed) return;
        Known++;
        var place = pass.Part * Places / FieldScout.Parts;
        _runners[pass.Car]!.Meet(TableOf(faster.ClassId, slower.ClassId, IsWet), place, back: 1, PartsBefore);
        passed.Meet(TableOf(slower.ClassId, faster.ClassId, IsWet), place, back, before: 0);
    }

    private static bool IsFaster(DriverEntry one, DriverEntry other) =>
        one.ClassId != other.ClassId && (one.ClassSpeed != other.ClassSpeed ? one.ClassSpeed > other.ClassSpeed : one.ReferenceLap < other.ReferenceLap);

    private Table TableOf(int mine, int other, bool wet) =>
        _tables.TryGetValue((mine, other, wet), out var known) ? known : _tables[(mine, other, wet)] = Recall(NameOf(mine), NameOf(other), wet);

    private Table Recall(string mine, string other, bool wet)
    {
        var table = new Table(mine, other, wet);
        if (Array.Find(_learned, row => row.Mine == mine && row.Other == other && row.Wet == wet) is { } row) table.Take(row);
        return table;
    }

    private string NameOf(int classId)
    {
        foreach (var driver in Info.Drivers)
            if (driver?.ClassId == classId) return FieldScout.NameOf(driver);
        return "";
    }

    /// <summary>What one class lost when it met another one, place by place.</summary>
    private sealed class Table(string mine, string other, bool wet)
    {
        private readonly int[] _passes = new int[Places];
        private readonly float[] _sum = new float[Places];
        private float _total;

        public string Mine => mine;
        public string Other => other;
        public bool HasNews { get; private set; }
        public int Total { get; private set; }

        public void Take(PriceRow row)
        {
            for (var place = 0; place < Math.Min(Places, Math.Min(row.Passes.Length, row.Seconds.Length)); place++)
            {
                if (row.Passes[place] <= 0 || !float.IsFinite(row.Seconds[place])) continue;
                // Old passes never outweigh what is seen today completely.
                _passes[place] = Math.Min(row.Passes[place], MostPasses);
                _sum[place] = row.Seconds[place] * _passes[place];
                Total += _passes[place];
                _total += _sum[place];
            }
        }

        public void Add(int place, float seconds)
        {
            _passes[place]++;
            _sum[place] += seconds;
            Total++;
            _total += seconds;
            HasNews = true;
        }

        /// <summary>NaN with fewer than ten passes.</summary>
        public float At(int place) => _passes[place] < FewestPasses ? float.NaN : _sum[place] / _passes[place];

        /// <summary>The best guess: of this place, else of the whole lap, else of any class anywhere.</summary>
        public float Guess(int place) => At(place) is var here && !float.IsNaN(here) ? here : Total < FewestPasses ? CommonPrice : _total / Total;

        /// <summary>
        /// How much of a shared loss belongs to a pass here. It starts from the common price and follows the place slowly, so that
        /// a rare class is not taken for a cheap one.
        /// </summary>
        public float Weight(int place) => Math.Max(0.02f, (_sum[place] + (5 * CommonPrice)) / (_passes[place] + 5));

        public PriceRow ToRow() => new(mine, other, wet, [.. _passes], [.. _passes.Select((passes, place) => passes == 0 ? 0 : MathF.Round(_sum[place] / passes, 3))]);
    }

    /// <summary>A pass whose cost is still being measured.</summary>
    /// <param name="Step">The part in which it happened, counted by the runner.</param>
    /// <param name="Guess">What was assumed so far on lap <paramref name="Lap"/>.</param>
    private readonly record struct Meeting(Table Table, int Place, int Step, int Before, float Guess, float Weight, int Lap);

    /// <summary>One car and what it lost in its latest parts.</summary>
    private sealed class Runner
    {
        /// <summary>Long enough for a pass, the parts around it, and later passes that share them.</summary>
        private const int Steps = 16;
        private readonly float[] _lost = new float[Steps];
        /// <summary>The same as a share of the usual time.</summary>
        private readonly float[] _slower = new float[Steps];
        /// <summary>The weights of all passes that share the loss of a part.</summary>
        private readonly float[] _shared = new float[Steps];
        private readonly Meeting[] _open = new Meeting[Steps];
        private int _openCount, _step, _lap, _part;
        private double _until;

        public Runner() => Clear();

        public float ThisLap { get; private set; }

        public void Clear()
        {
            Break();
            (_step, _lap, _part, _until, ThisLap) = (0, 0, 0, double.NaN, 0);
        }

        /// <summary>The car was out of sight: what was being measured is lost.</summary>
        private void Break()
        {
            Array.Fill(_lost, float.NaN);
            Array.Fill(_slower, float.NaN);
            Array.Clear(_shared);
            _openCount = 0;
        }

        /// <summary>The car has finished a part. <paramref name="fieldSlower"/> is what everybody loses there now: rain is no traffic.</summary>
        public void Drive(in PartPass pass, float fieldSlower)
        {
            if (pass.From != _until)
            {
                Break();
                if (pass.Part <= _part || !(pass.From - _until < 60)) NewLap();
            }
            var lost = pass.Clean ? (float)(pass.Until - pass.From) - (pass.Usual * (1 + fieldSlower)) : float.NaN;
            (_lost[_step % Steps], _slower[_step % Steps]) = (Math.Clamp(lost, -1, 3), lost / pass.Usual);
            _step++;
            _shared[(_step + PartsAfter) % Steps] = 0;
            (_part, _until) = (pass.Part, pass.Until);
            if (pass.Part == FieldScout.Parts - 1) NewLap();
        }

        private void NewLap() => (_lap, ThisLap) = (_lap + 1, 0);

        /// <param name="back">1 = it happened in the part just finished, 0 = in the running one.</param>
        public void Meet(Table table, int place, int back, int before)
        {
            var (step, guess) = (_step - back, table.Guess(place));
            ThisLap += guess;
            if (_openCount == _open.Length) return;
            var weight = table.Weight(place);
            for (var part = step - before; part <= step + PartsAfter; part++) _shared[(part + Steps) % Steps] += weight;
            _open[_openCount++] = new Meeting(table, place, step, before, guess, weight, _lap);
        }

        /// <summary>Measures the passes for which no later one can change the shares any more.</summary>
        public void Settle()
        {
            for (var i = _openCount - 1; i >= 0; i--)
            {
                var meeting = _open[i];
                if (_step <= meeting.Step + PartsAfter + PartsBefore) continue;
                _open[i] = _open[--_openCount];
                var lost = 0f;
                for (var part = meeting.Step - meeting.Before; part <= meeting.Step + PartsAfter; part++)
                    lost += _lost[(part + Steps) % Steps] * meeting.Weight / _shared[(part + Steps) % Steps];
                if (float.IsNaN(lost) || IsSlow(_step - Steps, meeting.Step - meeting.Before) || IsSlow(meeting.Step + PartsAfter + 1, _step)) continue;
                meeting.Table.Add(meeting.Place, lost);
                if (meeting.Lap == _lap) ThisLap += lost - meeting.Guess;
            }
        }

        /// <summary>
        /// Even the best part before or after a pass was much slower than usual: a cool-down lap, damage or an empty tank, but
        /// not the traffic.
        /// </summary>
        private bool IsSlow(int from, int until)
        {
            var best = float.MaxValue;
            for (var part = from; part < until; part++) best = float.MinNumber(best, _slower[(part + Steps) % Steps]);
            return best is > SlowAnyway and < float.MaxValue;
        }
    }
}
