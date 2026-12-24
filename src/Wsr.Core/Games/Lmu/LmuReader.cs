using System.Buffers.Binary;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// Le Mans Ultimate. Everything lies in one block of memory that the game publishes itself. It guards it with a lock, which
/// this reader looks at but never takes: if Windows paused us while we held it, the game would have to wait.
/// </summary>
public sealed class LmuReader : EngineReader
{
    /// <summary>What the game calls its two blocks: the data, and the state of its lock.</summary>
    public const string MemoryName = "LMU_Data", GateName = "LMU_SharedMemoryLockData";

    // Where the tables lie in the block.
    private const int Size = 324_824, Version = 64 /* int */, UserFolder = 332 /* text 260 */, SessionStart = 1632, TextLength = 2184 /* int */, TimingStart = 2192;
    private const int TextStart = 62_928, TextBytes = 65_536, InstrumentCount = 128_464 /* byte */, InstrumentStart = 128_468, Rows = 104;
    private const int Attempts = 3;
    private const double LookEverySeconds = 1, SilentSeconds = 60, StuckSeconds = 1;
    private readonly IGameMemory _memory, _gate;
    private readonly LmuPage? _page;
    private readonly CarNames? _names;
    private readonly ICarLibrary? _library;
    private readonly Func<double> _now;
    private readonly ResultsText _results;
    private readonly SetupOnCar _setup;
    private readonly byte[] _text = new byte[TextBytes];
    private int _textLength, _rules;
    private double _nextLook = double.NegativeInfinity, _waitingSince = double.NaN, _shutSince = double.NaN;
    private IReadOnlyList<RainPoint> _forecast = [];
    private (WeatherPlan? Plan, double Start, double Seconds) _forecastOf;

    /// <param name="page">LMU's local page, null = it is never asked.</param>
    /// <param name="names">Remembers which entry drives which car.</param>
    /// <param name="library">Knows the wheelbase of the cars.</param>
    /// <param name="now">Our own steady clock in seconds.</param>
    public LmuReader(IGameMemory memory, IGameMemory gate, IWorker worker, Func<double> now, LmuPage? page = null, CarNames? names = null, ICarLibrary? library = null)
    {
        (_memory, _gate, _page, _names, _library, _now) = (memory, gate, page, names, library, now);
        _results = new ResultsText(Grid, Report);
        _setup = new SetupOnCar(worker, now);
    }

    public override Sim Sim => Sim.LeMansUltimate;

    public override IReadOnlyList<string> ProcessNames { get; } = ["Le Mans Ultimate"];

    /// <summary>The game has events of its own, but they are always on. Whoever maps the memory may offer a better alarm, wanted only while driving.</summary>
    public override nint NewsEvent => Driving ? _memory.NewsEvent : 0;

    /// <summary>LMU's folder "UserData" as the running game names it, empty before. Private: it can hold the user's name.</summary>
    public string UserData { get; private set; } = "";

    private protected override KnownFacts Known => KnownFacts.Abs | KnownFacts.TractionControl | KnownFacts.LapValidity | KnownFacts.BodyDamage | KnownFacts.Punctures;

    private protected override ReadOnlySpan<byte> SessionTable => _memory.Bytes.Slice(SessionStart, SessionAt.Bytes);

    private protected override ReadOnlySpan<byte> TimingTable => _memory.Bytes.Slice(TimingStart, Rows * RowAt.Bytes);

    private protected override ReadOnlySpan<byte> InstrumentTable => _memory.Bytes.Slice(InstrumentStart, Rows * CarAt.Bytes);

    private protected override int InstrumentRows => Math.Min(_memory.Bytes[InstrumentCount], (byte)Rows);

    private protected override bool TryOpen()
    {
        if (_memory.IsOpen) return _memory.Bytes.Length >= Size;
        if (_now() < _nextLook) return false;
        if (_memory.TryOpen())
        {
            _gate.TryOpen();
            (_waitingSince, Problem) = (double.NaN, _memory.Bytes.Length >= Size ? null : UnknownForm);
            return Problem is null;
        }
        _nextLook = _now() + LookEverySeconds;
        if (double.IsNaN(_waitingSince)) _waitingSince = _now();
        // While it starts the game has no memory to show either.
        if (_now() - _waitingSince > SilentSeconds) Problem = "Le Mans Ultimate runs, but it sends no data. In LMU, switch on Settings, Gameplay, Enable Plugins. Then start LMU again.";
        return false;
    }

    public override void Close()
    {
        base.Close();
        _memory.Close();
        _gate.Close();
        _names?.Keep(Info.GameBuild);
        (_waitingSince, _shutSince, _nextLook) = (double.NaN, double.NaN, double.NegativeInfinity);
    }

    /// <summary>Read twice, twice the same, and nobody was at the lock: whole.</summary>
    private protected override bool TryCopy(ReadOnlySpan<byte> from, Span<byte> to)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            from.CopyTo(to);
            Interlocked.MemoryBarrier();
            if (from.SequenceEqual(to) && IsGateOpen()) return true;
        }
        return false;
    }

    /// <summary>Other programs take the lock to read. If one of them died with it, it stays shut for ever: then it means nothing any more.</summary>
    private bool IsGateOpen()
    {
        if (!_gate.IsOpen || BinaryPrimitives.ReadInt32LittleEndian(_gate.Bytes[4..]) == 0)
        {
            _shutSince = double.NaN;
            return true;
        }
        if (double.IsNaN(_shutSince)) _shutSince = _now();
        return _now() - _shutSince > StuckSeconds;
    }

    private protected override ReadOnlySpan<byte> CarOf(ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments) => instruments.IsEmpty ? default : Raw.Text(instruments, CarAt.Model, 30);

    /// <summary>The model, the same for every livery. The game cuts long ones: "Aston Martin Vantage AMR LMGT" can be a GT3 or a GTE.</summary>
    private protected override string CarNameOf(Grid.Entry entry)
    {
        var name = entry.Model.ToString().TrimEnd('.');
        if (name.EndsWith("LMGT", StringComparison.Ordinal)) name += entry.Class.Is("GTE"u8) ? "E" : "3";
        _names?.Learn(entry.Vehicle.ToString(), name);
        return name;
    }

    private protected override int SpeedOf(string className) => className switch
    {
        "Hyper" => 100, "LMP2" => 80, "LMP2_ELMS" => 75, "LMP3" => 70, "Innovative" => 65, "GTE" => 60, "GT3" => 50, _ => 0,
    };

    /// <summary>14200 is 1.4.2, 15020 is 1.5.0.2.</summary>
    private protected override string GameBuild
    {
        get
        {
            var version = BinaryPrimitives.ReadInt32LittleEndian(_memory.Bytes[Version..]);
            if (version < 10_000) return "";
            var build = $"{version / 10_000}.{version / 1000 % 10}.{version / 100 % 10}";
            return version % 100 == 0 ? build : $"{build}.{version / 10 % 10}{(version % 10 == 0 ? "" : $".{version % 10}")}";
        }
    }

    /// <summary>The time left is exact, the end in the table is rounded to the next fifth of a second.</summary>
    private protected override double EndOf(ReadOnlySpan<byte> session, double clock) => Raw.Single(session, SessionAt.TimeLeft) is > 0 and var left ? clock + left : base.EndOf(session, clock);

    private protected override double TimeOfDay(ReadOnlySpan<byte> session, double clock) => Raw.Single(session, SessionAt.TimeOfDay) is > 0 and var time ? time : base.TimeOfDay(session, clock);

    /// <summary>0 green to 4 saturated.</summary>
    private protected override float Rubber(ReadOnlySpan<byte> session) => session[SessionAt.Rubber] is <= 4 and var step ? step / 4f : float.NaN;

    private protected override char MarkOf(ReadOnlySpan<byte> car, int wheel) => Raw.Text(car, CarAt.FrontCompoundName, 18).IsEmpty ? TyreMark.Unknown
        : MarkOf(car[CarAt.Wheels + (wheel * WheelAt.Bytes) + WheelAt.Compound]) is not TyreMark.Unknown and var mark ? mark : base.MarkOf(car, wheel);

    internal static char MarkOf(int compound) => compound switch { 0 => 'S', 1 => 'M', 2 => 'H', 3 => 'W', _ => TyreMark.Unknown };

    private protected override void TakeMoreOf(ref CarSample sample, Grid.Entry entry, ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments)
    {
        entry.Changed |= entry.Model.Take(Raw.Text(instruments, CarAt.Model, 30));
        entry.IsPaceCar = instruments[CarAt.ClassCode] == 8;
        TakeFuel(ref sample, entry, Raw.Number(instruments, CarAt.Fuel) > 0 ? float.NaN : timing[RowAt.FuelShare] / 255f);
        sample.EnergyFraction = Energy(entry, instruments);
        if (Raw.Flag(instruments, CarAt.LapInvalid)) sample.Flags |= CarFlags.LapInvalid;
        var steps = SessionCopy[SessionAt.StepsPerPoint];
        sample.TrackLimitPoints = steps == 0 ? float.NaN : instruments[CarAt.LimitSteps] / (float)steps;
    }

    /// <summary>A car without virtual energy reads 0 all the time, which looks like an empty one.</summary>
    private static float Energy(Grid.Entry entry, ReadOnlySpan<byte> instruments)
    {
        var energy = Raw.Single(instruments, CarAt.Energy);
        entry.HasEnergy |= energy > 0;
        return entry.HasEnergy ? Math.Clamp(energy, 0, 1) : float.NaN;
    }

    private protected override void FillMore(Frame frame, Grid.Entry entry, ReadOnlySpan<byte> instruments)
    {
        frame.PlayerCar.EnergyFraction = frame.Player.EnergyFraction = Energy(entry, instruments);
        // Without a best lap to compare with it says 0, which reads like "dead level".
        if (!float.IsNaN(frame.PlayerCar.BestLap) && Raw.Number(instruments, CarAt.DeltaBest) is > -100 and < 100 and var delta) frame.Player.DeltaToBest = delta;
    }

    private protected override void SessionChanged(bool sameSession, bool sameEvent, bool sameCar)
    {
        _results.Forget();
        if (!sameSession) _page?.Begin(sameEvent);
        if (!sameCar) _setup.Forget();
    }

    /// <summary>The text of events stands in the memory for one update only.</summary>
    private protected override bool TryCopyMore()
    {
        _textLength = (int)Math.Clamp(BinaryPrimitives.ReadInt64LittleEndian(_memory.Bytes[TextLength..]), 0, TextBytes);
        return TryCopy(_memory.Bytes.Slice(TextStart, _textLength), _text.AsSpan(0, _textLength));
    }

    private protected override void TakeMore(bool standing)
    {
        _results.Read(_text.AsSpan(0, _textLength));
        var rules = (SessionCopy[SessionAt.FixedSetup] << 16) | (SessionCopy[SessionAt.StepsPerPenalty] << 8) | SessionCopy[SessionAt.StepsPerPoint];
        if (rules != _rules) FactsChanged();
        _rules = rules;
        var car = Info.PlayerCar.Path;
        if (_page?.Look(LmuPage.PartOf(SessionNumber), standing && !Driving, car) == true) FactsChanged();
        if (_setup.Look(Driving, Raw.Text(_memory.Bytes, UserFolder, 260), car)) FactsChanged();
    }

    private protected override RaceInfo Complete(RaceInfo info, ReadOnlySpan<byte> session)
    {
        if (UserData.Length == 0) UserData = Raw.Decode(Raw.Text(_memory.Bytes, UserFolder, 260));
        var steps = session[SessionAt.StepsPerPoint];
        var plan = (Plan: _page?.Plan, Start: Began, Seconds: Lasts);
        if (!plan.Equals(_forecastOf)) (_forecastOf, _forecast) = (plan, plan.Plan is not null && plan.Seconds > 0 ? plan.Plan.At(plan.Start, plan.Seconds) : []);
        return info with
        {
            // The game has no caution for the whole track; the makers' own guide says so.
            Rules = new EventRules
            {
                FixedSetup = Raw.Flag(session, SessionAt.FixedSetup),
                TrackLimitAt = steps == 0 || session[SessionAt.StepsPerPenalty] == 0 ? float.NaN : session[SessionAt.StepsPerPenalty] / (float)steps,
            },
            PlayerCar = info.PlayerCar with { Wheelbase = _library?.Find(info.PlayerCar.Path)?.Wheelbase ?? float.NaN },
            Setup = _setup.Sheet, Forecast = _forecast, PitTimes = _page?.Stops,
        };
    }
}
