using System.Buffers.Binary;
using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// rFactor 2, through the free plugin of "The Iron Wolf": the game itself shows nothing. The plugin has a block of memory for
/// each table and counts a number up before and after it writes, so that a reader can tell a whole copy from a torn one.
/// </summary>
public sealed class RFactor2Reader : EngineReader
{
    /// <summary>What the plugin calls its blocks.</summary>
    public const string InstrumentMemory = "$rFactor2SMMP_Telemetry$", TimingMemory = "$rFactor2SMMP_Scoring$", RulesMemory = "$rFactor2SMMP_Rules$";

    // Every block: number before writing (0), number after writing (4), a hint we do not need (8).
    private const int Before = 0, After = 4, InstrumentCount = 12 /* int */, InstrumentStart = 16, SessionStart = 12, TimingStart = 560, Rows = 128;
    // Race control, inside its block.
    private const int RulesBytes = 45_272, Stage = 20 /* int */, SafetyCarExists = 46 /* bool */, SafetyCarActive = 47 /* bool */, CautionBegins = 3, Caution = 4;
    private const int Attempts = 3;
    private const double LookEverySeconds = 1, SilentSeconds = 60;
    /// <summary>Weaker impacts are kerbs and bumps.</summary>
    private const float SmallestContact = 100;
    private readonly IGameMemory _instruments, _timing, _rules;
    private readonly ICarLibrary? _library;
    private readonly Func<double> _now;
    private double _nextLook = double.NegativeInfinity, _waitingSince = double.NaN, _impact = double.NaN;
    private bool _hasSafetyCar;

    /// <param name="now">Our own steady clock in seconds.</param>
    /// <param name="library">Knows the wheelbase of the cars.</param>
    public RFactor2Reader(IGameMemory instruments, IGameMemory timing, IGameMemory rules, Func<double> now, ICarLibrary? library = null) =>
        (_instruments, _timing, _rules, _now, _library) = (instruments, timing, rules, now, library);

    public override Sim Sim => Sim.RFactor2;

    public override IReadOnlyList<string> ProcessNames { get; } = ["rFactor2"];

    public override nint NewsEvent => Driving ? _timing.NewsEvent : 0;

    private protected override KnownFacts Known => KnownFacts.BodyDamage | KnownFacts.Punctures;

    private protected override ReadOnlySpan<byte> SessionTable => _timing.Bytes.Slice(SessionStart, SessionAt.Bytes);

    private protected override ReadOnlySpan<byte> TimingTable => _timing.Bytes.Slice(TimingStart, Rows * RowAt.Bytes);

    private protected override ReadOnlySpan<byte> InstrumentTable => _instruments.Bytes.Slice(InstrumentStart, Rows * CarAt.Bytes);

    private protected override int InstrumentRows => Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(_instruments.Bytes[InstrumentCount..]), 0, Rows);

    private protected override bool TryOpen()
    {
        if (_timing.IsOpen && _instruments.IsOpen) return true;
        if (_now() < _nextLook) return false;
        _nextLook = _now() + LookEverySeconds;
        if (_timing.TryOpen() && _instruments.TryOpen())
        {
            _rules.TryOpen();
            var whole = _timing.Bytes.Length >= TimingStart + (Rows * RowAt.Bytes) && _instruments.Bytes.Length >= InstrumentStart + (Rows * CarAt.Bytes);
            (_waitingSince, Problem) = (double.NaN, whole ? null : UnknownForm);
            if (!whole) CloseMemory();
            return whole;
        }
        if (double.IsNaN(_waitingSince)) _waitingSince = _now();
        if (_now() - _waitingSince > SilentSeconds)
            Problem = "rFactor 2 needs a small free plugin to talk to us: put rFactor2SharedMemoryMapPlugin64.dll into its folder Bin64\\Plugins, "
                + "switch it on in the game under Settings, Plugins, and start the game again.";
        return false;
    }

    public override void Close()
    {
        base.Close();
        CloseMemory();
        (_waitingSince, _nextLook) = (double.NaN, double.NegativeInfinity);
    }

    private void CloseMemory()
    {
        _instruments.Close();
        _timing.Close();
        _rules.Close();
    }

    private protected override bool TryCopy(ReadOnlySpan<byte> from, Span<byte> to)
    {
        var block = _instruments.Bytes.Overlaps(from) ? _instruments.Bytes : _timing.Bytes;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var after = Number(block, After);
            var before = Number(block, Before);
            if (before != after) continue;
            from.CopyTo(to);
            Interlocked.MemoryBarrier();
            if (Number(block, Before) == before) return true;
        }
        return false;
    }

    private static uint Number(ReadOnlySpan<byte> block, int at)
    {
        Interlocked.MemoryBarrier();
        return BinaryPrimitives.ReadUInt32LittleEndian(block[at..]);
    }

    private protected override ReadOnlySpan<byte> CarOf(ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments) => Raw.Text(timing, RowAt.Vehicle, 64);

    /// <summary>There is no name of the model, only that of the entry.</summary>
    private protected override string CarNameOf(Grid.Entry entry) => TakeApart(entry.Vehicle.ToString()).Team;

    private protected override int SpeedOf(string className) => ByBestLaps;

    private protected override string GameBuild => "";

    /// <summary>A safety car also leads the field to a rolling start: that is no caution.</summary>
    private protected override bool Neutralised => HasRules && (Raw.Flag(_rules.Bytes, SafetyCarActive) || Raw.Int(_rules.Bytes, Stage) is CautionBegins or Caution);

    private bool HasRules => _rules.IsOpen && _rules.Bytes.Length >= RulesBytes;

    private protected override void TakeMore(bool standing)
    {
        if (!HasRules || Raw.Flag(_rules.Bytes, SafetyCarExists) == _hasSafetyCar) return;
        _hasSafetyCar = !_hasSafetyCar;
        FactsChanged();
    }

    private protected override void SessionChanged(bool sameSession, bool sameEvent, bool sameCar) => _impact = double.NaN;

    /// <summary>The plugin passes no texts on, so contacts of the player's own car come from its instruments.</summary>
    private protected override void FillMore(Frame frame, Grid.Entry entry, ReadOnlySpan<byte> instruments)
    {
        var impact = Raw.Double(instruments, CarAt.ImpactClock);
        var isNew = impact > _impact;
        _impact = impact;
        if (isNew && Raw.Number(instruments, CarAt.ImpactStrength) is >= SmallestContact and var strength) frame.Report(new GameReport(GameReportKind.Contact, frame.PlayerIndex, Touching, strength));
    }

    private protected override RaceInfo Complete(RaceInfo info, ReadOnlySpan<byte> session) => info with
    {
        Rules = new EventRules { FullCourseCautions = _hasSafetyCar }, PlayerCar = info.PlayerCar with { Wheelbase = _library?.Find(info.PlayerCar.Path)?.Wheelbase ?? float.NaN },
    };
}
