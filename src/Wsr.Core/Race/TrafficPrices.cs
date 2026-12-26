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
/// A pass is seen when a car has left a part of the lap before one that entered it earlier. Its cost is what each of the two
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
    /// <summary>A car that loses this share of its usual time in every one of so many parts before a pass is slow for another reason than traffic.</summary>
    private const float SlowAnyway = 0.04f;
    private const int PartsCompared = 7;

    private readonly Runner?[] _runners = new Runner?[Frame.MaxCars];
    private readonly Dictionary<(int Mine, int Other, bool Wet), Table> _tables = [];
    private PriceRow[] _learned = [];

    /// <summary>Passes seen in this session and before, all classes together.</summary>
    public int Known { get; private set; }

    /// <summary>
    /// Seconds a car of <paramref name="myClass"/> loses when it meets one of <paramref name="otherClass"/> here. Whether it
    /// passes or is passed follows from the class speeds. Unknown with fewer than ten passes at this place.
    /// </summary>
    public Reading Price(int myClass, int otherClass, float fraction)
    {
        if (float.IsNaN(fraction)) return Reading.Unknown;
        var place = (int)(LapPlace.Within(fraction) * Places) % Places;
        var price = TableOf(myClass, otherClass, Frame.Weather.IsWet).At(place);
        return Reading.Estimated(float.IsNaN(price) ? TableOf(myClass, otherClass, !Frame.Weather.IsWet).At(place) : price);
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

    /// <summary>Where it costs the driver least to be passed: by the next faster class, it comes by most often. NaN while nobody knows.</summary>
    public float CheapestToBePassed()
    {
        var faster = -1;
        foreach (var table in Race.Standings.Classes)
        {
            if (Race.Standings.Mine is not { } mine || table.ClassId == mine.ClassId) break;
            if (table.Count > 0) faster = table.ClassId;
        }
        return faster < 0 ? float.NaN : Cheapest(Race.Standings.Mine!.ClassId, faster);
    }

    /// <summary>
    /// Seconds this car has lost to other classes on its running lap, an estimate: what it lost in the parts around every pass.
    /// Where that cannot be measured, the usual price of the place. 0 when it met nobody.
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
        foreach (ref readonly var pass in Race.Field.Finished)
        {
            var runner = _runners[pass.Car] ??= new Runner();
            runner.Drive(pass, Race.Field.SlowerThanUsual(pass.Part));
            if (pass.Clean && Info.Driver(pass.Car) is { } driver) FindPasses(pass, driver, runner);
            runner.Settle();
        }
    }

    /// <summary>
    /// Two cars have changed places when the one that drove into the part last came out of it first. They are compared as soon
    /// as both are through: LMU and rFactor 2 show the player's car as it is now and the others up to 0.2 s later.
    /// </summary>
    private void FindPasses(in PartPass pass, DriverEntry driver, Runner runner)
    {
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (_runners[car] is not { } other || other == runner || Info.Driver(car) is not { } his) continue;
            var (from, until, back) = other.WasIn(pass.Part);
            if (from < pass.From && until > pass.Until) TakePass(pass.Part, driver, runner, 1, his, other, back);
            else if (from > pass.From && until < pass.Until) TakePass(pass.Part, his, other, back, driver, runner, 1);
        }
    }

    private void TakePass(int part, DriverEntry faster, Runner passer, int passerBack, DriverEntry slower, Runner passed, int passedBack)
    {
        if (!IsFaster(faster, slower)) return;
        Known++;
        var place = part * Places / FieldScout.Parts;
        passer.Meet(TableOf(faster.ClassId, slower.ClassId, Frame.Weather.IsWet), place, passerBack, PartsBefore);
        passed.Meet(TableOf(slower.ClassId, faster.ClassId, Frame.Weather.IsWet), place, passedBack, before: 0);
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

        /// <summary>The usual price: of this place, else of the whole lap, else of any class anywhere.</summary>
        public float Guess(int place) => At(place) is var here && !float.IsNaN(here) ? here : Total < FewestPasses ? CommonPrice : _total / Total;

        /// <summary>
        /// How much of a shared loss belongs to a pass here. It starts from the common price and follows the place slowly, so that
        /// a rare class is not taken for a cheap one.
        /// </summary>
        public float Weight(int place) => Math.Max(0.02f, (_sum[place] + (5 * CommonPrice)) / (_passes[place] + 5));

        public PriceRow ToRow() => new(mine, other, wet, [.. _passes], [.. _passes.Select((passes, place) => passes == 0 ? 0 : MathF.Round(_sum[place] / passes, 3))]);
    }

    /// <summary>A pass whose cost is still being measured.</summary>
    /// <param name="Step">The part in which it happened, counted by the runner. It had begun to cost time <paramref name="Before"/> parts earlier.</param>
    private readonly record struct Meeting(Table Table, int Place, int Step, int Before, float Weight);

    /// <summary>One car and what it lost in its latest parts.</summary>
    private sealed class Runner
    {
        /// <summary>Long enough for a pass, the parts around it, and later passes that share them.</summary>
        private const int Steps = 16;
        /// <summary>When the car was in its latest parts, NaN where that was not clean.</summary>
        private readonly (double From, double Until)[] _times = new (double, double)[Steps];
        /// <summary>Seconds it lost there, and the same as a share of the usual time. NaN where nobody knows.</summary>
        private readonly float[] _lost = new float[Steps], _slower = new float[Steps];
        /// <summary>The weights of all passes that share the loss of a part, 0 where there was no traffic.</summary>
        private readonly float[] _shared = new float[Steps];
        private readonly Meeting[] _open = new Meeting[Steps];
        private int _openCount, _step, _part;
        private double _until;

        public Runner() => Clear();

        public float ThisLap { get; private set; }

        public void Clear()
        {
            Break();
            (_step, _part, _until, ThisLap) = (0, 0, double.NaN, 0);
        }

        /// <summary>The car was out of sight: what was being measured is lost.</summary>
        private void Break()
        {
            Array.Fill(_times, (double.NaN, double.NaN));
            Array.Fill(_lost, float.NaN);
            Array.Fill(_slower, float.NaN);
            Array.Clear(_shared);
            _openCount = 0;
        }

        private static int Slot(int step) => (step + Steps) % Steps;

        /// <summary>The car has finished a part. <paramref name="fieldSlower"/> is what everybody loses there now: rain is no traffic.</summary>
        public void Drive(in PartPass pass, float fieldSlower)
        {
            if (pass.From != _until)
            {
                Break();
                if (pass.Part <= _part || !(pass.From - _until < 60)) ThisLap = 0;
            }
            var (slot, usual) = (Slot(_step++), pass.Clean ? pass.Usual : float.NaN);
            _times[slot] = pass.Clean ? (pass.From, pass.Until) : (double.NaN, double.NaN);
            _lost[slot] = Math.Clamp((float)(pass.Until - pass.From) - (usual * (1 + fieldSlower)), -1, 3);
            _slower[slot] = _lost[slot] / usual;
            (_part, _until) = (pass.Part, pass.Until);
            // The lap book has read the finished lap in this frame already: what its last part has cost comes on top of the next one.
            if (pass.Part == FieldScout.Parts - 1) ThisLap = 0;
            if (_shared[slot] > 0) Charge(slot);
            _shared[Slot(_step + PartsAfter)] = 0;
        }

        private void Charge(int slot) => ThisLap += float.IsNaN(_lost[slot]) ? 0 : _lost[slot];

        /// <summary>When the car was in this part of the lap, and how many parts back that is: 1 = it has just finished it. NaN when that was not clean or is too long ago to look at the parts before it.</summary>
        public (double From, double Until, int Back) WasIn(int part)
        {
            var back = ((_part - part + FieldScout.Parts) % FieldScout.Parts) + 1;
            var (from, until) = back <= Steps - PartsBefore - PartsCompared ? _times[Slot(_step - back)] : (double.NaN, double.NaN);
            return (from, until, back);
        }

        /// <summary>The car has met another class so many parts back: what it loses around there is traffic.</summary>
        public void Meet(Table table, int place, int back, int before)
        {
            var step = _step - back;
            if (float.IsNaN(_lost[Slot(step)]) || IsSlow(step - before - PartsCompared, step - before))
            {
                ThisLap += table.Guess(place);
                return;
            }
            var weight = table.Weight(place);
            for (var part = step - before; part <= step + PartsAfter; part++)
            {
                if (_shared[Slot(part)] == 0 && part < _step) Charge(Slot(part));
                _shared[Slot(part)] += weight;
            }
            if (_openCount < _open.Length) _open[_openCount++] = new Meeting(table, place, step, before, weight);
        }

        /// <summary>Learns the price of the passes that share nothing with the next ones any more.</summary>
        public void Settle()
        {
            for (var i = _openCount - 1; i >= 0; i--)
            {
                var meeting = _open[i];
                var after = meeting.Step + PartsAfter;
                if (_step <= after + PartsBefore) continue;
                _open[i] = _open[--_openCount];
                var lost = 0f;
                for (var part = meeting.Step - meeting.Before; part <= after; part++) lost += _lost[Slot(part)] * meeting.Weight / _shared[Slot(part)];
                if (!float.IsNaN(lost) && !IsSlow(after + 1, _step)) meeting.Table.Add(meeting.Place, lost);
            }
        }

        /// <summary>Even in its best part before or after a pass the car was much slower than usual: a cool-down lap, damage or an empty tank, but not the traffic.</summary>
        private bool IsSlow(int from, int until)
        {
            var best = float.MaxValue;
            for (var part = from; part < until; part++) best = float.MinNumber(best, _slower[Slot(part)]);
            return best is > SlowAnyway and < float.MaxValue;
        }
    }
}
