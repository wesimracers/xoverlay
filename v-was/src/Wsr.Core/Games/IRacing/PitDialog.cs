using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Games.IRacing;

/// <summary>What iRacing shows for the next stop.</summary>
/// <param name="CanSend">A message during the service can stop the filling, and one sent in the box of a race makes the crew begin once more.</param>
/// <param name="Tyre">The game's number of the compound.</param>
public readonly record struct PitState(bool CanSend, PitService Services, float Fuel, int Tyre)
{
    /// <summary>Null when iRacing is not there or says nothing.</summary>
    public static PitState? Of(RaceState race)
    {
        if (!race.Live || race.Frame.Sim != Sim.IRacing) return null;
        var player = race.Frame.Player;
        return new PitState(player.Driving && !player.PitServiceActive && !(player.InPitStall && race.Session.IsRace), player.PitRequest, player.PitFuelRequest, player.PitTyreRequest);
    }
}

/// <summary>
/// Sets one order for the next stop, step by step: one message, then look until the game shows it, then the next one. So
/// "done" means that the game has it, not that it was sent.
/// </summary>
/// <param name="litres">Fuel to add, 0 = none, null = as it is.</param>
/// <param name="services">Everything that shall be on; the rest goes off. Null = as it is. Fuel goes by the litres when there are any.</param>
/// <param name="tyre">The game's number of the compound, null = as it is.</param>
/// <param name="look">What the game shows now, null when it is gone.</param>
/// <param name="pause">Waits for about one new row.</param>
/// <param name="about">The services that the order is about: all others stay as the game has them, whatever stands in <paramref name="services"/>.</param>
public sealed class PitDialog(float? litres, PitService? services, int? tyre, Func<Task<PitState?>> look, Action<GameMessage> send, Func<Task> pause, PitService about = PitDialog.Everything)
{
    public const PitService Everything = PitService.AllTyres | PitService.Fuel | PitService.Windscreen | PitService.FastRepair;

    private const int Looks = 15, Tries = 2;
    /// <summary>More than any order needs. On a car that changes only all four tyres, an order for one would go on for ever.</summary>
    private const int MostMessages = 20;
    /// <summary>The game keeps fuel in steps of its own, on some cars a whole gallon. So much more than ordered is still right.</summary>
    private const int MostExtra = 8;
    private const float Rounding = 0.05f;
    private float _fuelBefore = float.NaN;
    private int _extra;

    public async Task<PitOrderResult> RunAsync(CancellationToken stop)
    {
        var (failed, sent, isSure) = (0, 0, false);
        PitService? begun = null;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            if (await look().ConfigureAwait(false) is not { CanSend: true } before) return PitOrderResult.NotNow;
            begun ??= before.Services & PitService.AllTyres;
            if (Next(before) is not { } message)
            {
                // With its automatic fuel the game soon puts its own amount in place of ours.
                if (isSure || litres is null || (before.Services & PitService.AutoFuel) == 0) return PitOrderResult.Done;
                isSure = true;
                for (var i = 0; i < Looks * 2; i++) await pause().ConfigureAwait(false);
                continue;
            }
            if (isSure || failed == Tries || sent++ == MostMessages) return PitOrderResult.NotAccepted;
            send(message);
            var now = before;
            for (var i = 0; i < Looks && Next(now) == message && !IsRoundedDown(now, before); i++)
            {
                await pause().ConfigureAwait(false);
                if (await look().ConfigureAwait(false) is not { CanSend: true } newer) return PitOrderResult.NotNow;
                now = newer;
            }
            // One switch of this car turns more wheels than that one.
            if (IsWheel(message) && (now.Services & ~before.Services & ~services & PitService.AllTyres) != 0)
            {
                await new PitDialog(null, begun, null, look, send, pause, PitService.AllTyres).RunAsync(stop).ConfigureAwait(false);
                return PitOrderResult.NotThoseTyres;
            }
            if (message == Filling) _fuelBefore = before.Fuel;
            if (Next(now) != message) failed = 0;
            else if (message == Filling && IsOn(now) && now.Fuel < litres && _extra < MostExtra) _extra++;
            else failed++;
        }
    }

    private GameMessage Filling => GameMessage.ForPit(PitCommand.Fuel, (int)MathF.Ceiling((litres ?? 0) - Rounding) + _extra);

    private static bool IsWheel(GameMessage message)
    {
        for (var wheel = 0u; wheel < 4; wheel++)
            if (message == GameMessage.ForPit(PitCommand.LeftFront + wheel)) return true;
        return false;
    }

    private static bool IsOn(in PitState state) => (state.Services & PitService.Fuel) != 0;

    /// <summary>The game has answered with less than we asked for: the next step up is a litre or more away.</summary>
    private bool IsRoundedDown(in PitState now, in PitState before) => IsOn(now) && now.Fuel != before.Fuel && now.Fuel < litres - Rounding;

    /// <summary>The next message on the way from what the game shows to what is wanted, null when it is there.</summary>
    private GameMessage? Next(in PitState state)
    {
        var shown = state.Services;
        if (tyre is { } kind && state.Tyre != kind) return GameMessage.ForPit(PitCommand.TyreKind, kind);
        if (services is { } ordered)
        {
            var wanted = (ordered & about) | (shown & ~about);
            if ((shown & ~wanted & PitService.AllTyres) != 0) return GameMessage.ForPit(PitCommand.NoTyres);
            for (var wheel = 0; wheel < 4; wheel++)
                if ((wanted & ~shown & (PitService)(1 << wheel)) != 0) return GameMessage.ForPit(PitCommand.LeftFront + (uint)wheel);
            if (((wanted ^ shown) & PitService.Windscreen) != 0) return GameMessage.ForPit((wanted & PitService.Windscreen) != 0 ? PitCommand.Windscreen : PitCommand.NoWindscreen);
            if (((wanted ^ shown) & PitService.FastRepair) != 0) return GameMessage.ForPit((wanted & PitService.FastRepair) != 0 ? PitCommand.FastRepair : PitCommand.NoFastRepair);
        }
        var isOn = IsOn(state);
        if (litres is { } least and > 0)
            return isOn && state.Fuel >= least - Rounding && state.Fuel <= least + (state.Fuel == _fuelBefore || float.IsNaN(_fuelBefore) ? 1 : MostExtra) ? null : Filling;
        // An amount of 0 would mean "as much as before" to the game, so "no fuel" has a message of its own.
        var shall = litres is null && (services is null || (about & PitService.Fuel) == 0 ? isOn : (services & PitService.Fuel) != 0);
        return shall == isOn ? null : GameMessage.ForPit(shall ? PitCommand.Fuel : PitCommand.NoFuel);
    }
}
