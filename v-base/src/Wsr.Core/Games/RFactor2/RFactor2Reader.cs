using System.Buffers.Binary;
using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// rFactor 2, through the free plugin of "The Iron Wolf": the game itself shows nothing. The plugin has a block of memory for
/// each table and counts a number up before and after it writes, so that a reader can tell a whole copy from a torn one.
/// </summary>
public sealed class RFactor2Reader(IGameMemory instrumentMemory, IGameMemory timingMemory, IGameMemory rulesMemory, Func<double> now, ICarLibrary? library = null) : EngineReader(now, library)
{
    /// <summary>What the plugin calls its blocks.</summary>
    public const string InstrumentMemory = "$rFactor2SMMP_Telemetry$", TimingMemory = "$rFactor2SMMP_Scoring$", RulesMemory = "$rFactor2SMMP_Rules$";

    // Every block: number before writing (0), number after writing (4), a hint we do not need (8).
    private const int Before = 0, After = 4, InstrumentCount = 12 /* int */, InstrumentStart = 16, SessionStart = 12, TimingStart = 560, Rows = 128;
    // Race control, inside its block.
    private const int RulesBytes = 45_272, Stage = 20 /* int */, SafetyCarExists = 46 /* bool */, SafetyCarActive = 47 /* bool */, CautionBegins = 3, Caution = 4;
    /// <summary>Weaker impacts are kerbs and bumps.</summary>
    private const float SmallestContact = 100;
    private double _impact = double.NaN;
    private bool _hasSafetyCar;

    public override Sim Sim => Sim.RFactor2;

    public override IReadOnlyList<string> ProcessNames { get; } = ["rFactor2"];

    public override IReadOnlyList<(string Name, IGameMemory Memory)> Blocks => field ??= [(InstrumentMemory, instrumentMemory), (TimingMemory, timingMemory), (RulesMemory, rulesMemory)];

    public override nint NewsEvent => Driving ? timingMemory.NewsEvent : 0;

    private protected override KnownFacts Known => KnownFacts.BodyDamage | KnownFacts.Punctures;

    private protected override ReadOnlySpan<byte> SessionTable => timingMemory.Bytes.Slice(SessionStart, SessionAt.Bytes);

    private protected override ReadOnlySpan<byte> TimingTable => timingMemory.Bytes.Slice(TimingStart, Rows * RowAt.Bytes);

    private protected override ReadOnlySpan<byte> InstrumentTable => instrumentMemory.Bytes.Slice(InstrumentStart, Rows * CarAt.Bytes);

    private protected override int InstrumentRows => Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(instrumentMemory.Bytes[InstrumentCount..]), 0, Rows);

    private protected override string WhenSilent => "rFactor 2 needs a small free plugin to talk to us: put rFactor2SharedMemoryMapPlugin64.dll into its folder Bin64\\Plugins, "
        + "switch it on in the game under Settings, Plugins, and start the game again.";

    private protected override bool HasMemory => timingMemory.IsOpen && instrumentMemory.IsOpen && timingMemory.Bytes.Length >= TimingStart + (Rows * RowAt.Bytes) && instrumentMemory.Bytes.Length >= InstrumentStart + (Rows * CarAt.Bytes);

    private protected override bool TryOpenMemory()
    {
        if (!timingMemory.TryOpen() || !instrumentMemory.TryOpen()) return false;
        // Without them only the safety car is missing.
        rulesMemory.TryOpen();
        return true;
    }

    private protected override void CloseMemory()
    {
        instrumentMemory.Close();
        timingMemory.Close();
        rulesMemory.Close();
    }

    private protected override bool TryCopy(ReadOnlySpan<byte> from, Span<byte> to)
    {
        var block = instrumentMemory.Bytes.Overlaps(from) ? instrumentMemory.Bytes : timingMemory.Bytes;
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

    private protected override int? SpeedOf(string className) => null;

    private protected override string GameBuild => "";

    /// <summary>A safety car also leads the field to a rolling start: that is no caution.</summary>
    private protected override bool Neutralised => HasRules && (Raw.Flag(rulesMemory.Bytes, SafetyCarActive) || Raw.Int(rulesMemory.Bytes, Stage) is CautionBegins or Caution);

    private bool HasRules => rulesMemory.IsOpen && rulesMemory.Bytes.Length >= RulesBytes;

    private protected override void TakeMore(bool standing)
    {
        if (!HasRules || Raw.Flag(rulesMemory.Bytes, SafetyCarExists) == _hasSafetyCar) return;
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
        Rules = new EventRules { FullCourseCautions = _hasSafetyCar },
    };
}
