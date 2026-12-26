using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Settings for the next stop on their way from a proposal into the game. Nothing is sent before the driver has agreed, and
/// "set" is said only when the game shows it. Any thread; nobody waits.
/// </summary>
/// <param name="canAgree">The driver has a button to say yes with. Without one a proposal would ask for what he cannot do. Who orders something by voice can say yes too.</param>
public sealed class PitDesk(IPitCommands commands, Func<double> clock, Func<bool>? canAgree = null) : IPitDesk, IDisposable
{
    // In seconds.
    /// <summary>A proposal that nobody answers rests on old numbers.</summary>
    private const double LongestWait = 120;
    private const double ShownAfter = 10, SlowestGame = 15;
    private static readonly Stand Empty = new(PitDeskState.Nothing, null, double.NegativeInfinity);
    private readonly CancellationTokenSource _gone = new();
    private Stand _now = Empty;
    private volatile PitOrderResult _result;
    private int _epoch;

    private sealed record Stand(PitDeskState State, PitProposal? Proposal, double Since);

    /// <summary>The state has changed. On the thread that did it.</summary>
    public event Action? Changed;

    public bool TakesOrders => commands.Supported;
    public bool Supported => TakesOrders && canAgree?.Invoke() != false;
    public PitDeskState State => Volatile.Read(ref _now).State;
    public PitProposal? Proposal => Volatile.Read(ref _now).Proposal;
    public PitOrderResult Result => _result;

    public void Propose(PitProposal proposal)
    {
        var now = Volatile.Read(ref _now);
        // What is on its way into the game is not changed any more.
        if (!(proposal.ByVoice ? TakesOrders : Supported) || now.State == PitDeskState.Sent) return;
        Turn(now, new Stand(PitDeskState.Waiting, proposal, now.State == PitDeskState.Waiting && now.Proposal!.Order == proposal.Order ? now.Since : clock()));
    }

    public void Confirm()
    {
        var now = Volatile.Read(ref _now);
        if (now.State != PitDeskState.Waiting) return;
        var sent = new Stand(PitDeskState.Sent, now.Proposal, clock());
        // Only one of two presses may send it.
        if (Turn(now, sent)) _ = SendAsync(sent);
    }

    public void Dismiss()
    {
        var now = Volatile.Read(ref _now);
        if (now.State != PitDeskState.Sent) Turn(now, Empty);
    }

    /// <summary>On the race thread after every frame: clears away what is over.</summary>
    public void Watch(RaceState race)
    {
        var now = Volatile.Read(ref _now);
        var isNew = race.Epoch != _epoch;
        _epoch = race.Epoch;
        if (now.State is PitDeskState.Nothing or PitDeskState.Sent) return;
        var age = clock() - now.Since;
        // In practice he may stand in his box as long as he likes.
        if (isNew || (now.State == PitDeskState.Waiting ? age > LongestWait || (race.Frame.Player.InPitStall && race.Session.IsRace) : age > ShownAfter)) Turn(now, Empty);
    }

    private async Task SendAsync(Stand sent)
    {
        var state = PitDeskState.Failed;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_gone.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(SlowestGame));
            _result = PitOrderResult.NotAccepted;
            _result = await commands.SendAsync(sent.Proposal!.Order, limit.Token);
            if (_result == PitOrderResult.Done) state = PitDeskState.Set;
            else Log.Info($"pit order: {_result}");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Log.Error("pit order", error);
        }
        Turn(sent, sent with { State = state, Since = clock() });
    }

    private bool Turn(Stand from, Stand to)
    {
        if (Interlocked.CompareExchange(ref _now, to, from) != from) return false;
        if (from.State != to.State || from.Proposal != to.Proposal) Changed?.Invoke();
        return true;
    }

    /// <summary>What would be set, for the card, as the game will show it: "62 L, 4 wet tyres".</summary>
    /// <param name="marks">The kinds of tyres this car can have.</param>
    public static string Describe(PitOrder order, IReadOnlyList<char> marks, Units units)
    {
        List<string> parts = [];
        if (order.FuelLitres is { } litres) parts.Add(litres > 0 ? $"{units.Refill(litres):0.#} {units.VolumeUnit}" : "no fuel");
        if (order.Services is { } services)
        {
            var about = order.About;
            var kind = order.TyreIndex is { } index && index >= 0 && index < marks.Count ? marks[index] switch { 'W' => "wet ", 'S' => "soft ", 'M' => "medium ", 'H' => "hard ", _ => "dry " } : "";
            if ((about & PitService.AllTyres) != 0) parts.Add((services & PitService.AllTyres) switch
            {
                PitService.None => "no tyres", PitService.AllTyres => $"4 {kind}tyres",
                PitService.LeftFront | PitService.LeftRear => "left tyres", PitService.RightFront | PitService.RightRear => "right tyres",
                PitService.LeftFront | PitService.RightFront => "front tyres", PitService.LeftRear | PitService.RightRear => "rear tyres", _ => "single tyres",
            });
            if ((about & services & PitService.FastRepair) != 0) parts.Add("fast repair");
            if ((about & services & PitService.Windscreen) != 0) parts.Add("windscreen");
            // The strategist leaves them as they are. When only one thing was ordered, that is what the card has to say.
            if (about != PitDialog.Everything && (about & ~services & PitService.FastRepair) != 0) parts.Add("no fast repair");
            if (about != PitDialog.Everything && (about & ~services & PitService.Windscreen) != 0) parts.Add("no windscreen");
        }
        return string.Join(", ", parts);
    }

    /// <summary>What is on its way is not finished: half an order may stand in the game then, and the driver sees that there.</summary>
    public void Dispose() => _gone.Cancel();
}
