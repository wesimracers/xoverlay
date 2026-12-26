using Wsr.Core.Overlays;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Pulse;

/// <summary>
/// Holds the line to the strap that the driver has chosen: finds it at every start, and again whenever it was out of reach.
/// While it is missing it is looked for only for a few seconds now and then, and less and less often: that costs power, and
/// air time that a headset may need.
/// </summary>
internal static class StrapLine
{
    /// <summary>Seconds. An old pulse is a wrong one, so after this time without a beat the number goes.</summary>
    private const double LookFor = 6, ConnectWithin = 40, TooOld = 30, ShortestPause = 5, LongestPause = 300, LookAtBluetooth = 10;

    public const string NoBluetooth = "This PC has no Bluetooth. A small USB adapter is enough.", SwitchedOff = "Bluetooth is switched off. Switch it on in the settings of Windows.",
        OneAtATime = "A strap talks to one device at a time: close Pulsoid, or what else holds it on your phone.";
    private const string Tighter = "Wear it a little tighter.", ByItself = "It is looked for by itself.";

    /// <param name="show">Gets every new value, and <see cref="HeartRate.None"/> when it is too old.</param>
    /// <param name="moved">The strap has a new address.</param>
    public static async Task HoldAsync(IStrapRadio radio, Strap strap, Action<HeartRate> show, Action<Health, string> tell, Action<Strap> moved, TimeProvider time, CancellationToken stop)
    {
        var (pause, wasThere, trouble) = (ShortestPause, false, "");
        tell(Health.Waiting, "Looking for your strap.");
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var heard = false;
                try
                {
                    var state = await radio.StateAsync(stop).ConfigureAwait(false);
                    if (state != BluetoothState.On)
                    {
                        // He may switch it on, or plug an adapter in, at any moment.
                        tell(Health.Attention, state == BluetoothState.Off ? SwitchedOff : NoBluetooth);
                        await SleepAsync(LookAtBluetooth, time, stop).ConfigureAwait(false);
                        continue;
                    }
                    if (await FindAsync(radio, strap, time, stop).ConfigureAwait(false) is { } found)
                    {
                        if (found.Address != strap.Address) moved(strap = found with { Name = strap.Name });
                    }
                    // One that is connected to this PC already does not show itself any more, so it is tried in any case.
                    heard = await ListenAsync(radio, strap, show, tell, time, stop).ConfigureAwait(false);
                }
                catch (Exception error) when (!stop.IsCancellationRequested && error is StrapException or OperationCanceledException)
                {
                    // The same number every five minutes would fill the diary.
                    if (error is StrapException && error.Message != trouble) Log.Warn($"strap: {trouble = error.Message}");
                }
                if (stop.IsCancellationRequested) return;
                wasThere |= heard;
                tell(Health.Waiting, wasThere ? $"The strap is out of reach. {ByItself}" : $"Your strap is not in reach. Wear it. {OneAtATime} {ByItself}");
                if (heard) pause = ShortestPause;
                await SleepAsync(pause, time, stop).ConfigureAwait(false);
                pause = Math.Min(pause * 2, LongestPause);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        finally
        {
            show(HeartRate.None);
        }
    }

    private static async Task SleepAsync(double seconds, TimeProvider time, CancellationToken stop) => await Task.Delay(TimeSpan.FromSeconds(seconds), time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    /// <summary>Ends as soon as it is there.</summary>
    private static async Task<Strap?> FindAsync(IStrapRadio radio, Strap strap, TimeProvider time, CancellationToken stop)
    {
        using var enough = new CancellationTokenSource(TimeSpan.FromSeconds(LookFor), time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, enough.Token);
        Strap? found = null;
        try
        {
            await radio.SearchAsync(thorough: strap.Changes, (other, _) =>
            {
                if (!strap.IsTheSameAs(other) || Interlocked.CompareExchange(ref found, other, null) is not null) return;
                enough.CancelAfter(TimeSpan.Zero);
            }, either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
        }
        return found;
    }

    /// <returns>True when it has sent something.</returns>
    private static async Task<bool> ListenAsync(IStrapRadio radio, Strap strap, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop)
    {
        var heard = false;
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(ConnectWithin), time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, patience.Token);
        // Some say nothing while nobody wears them, and the line stays.
        await using var old = time.CreateTimer(_ =>
        {
            show(HeartRate.None);
            tell(Health.Waiting, "Connected, but the strap sends nothing. Is it on your arm?");
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            await radio.ListenAsync(strap, Connected, Heard, either.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (heard && !stop.IsCancellationRequested && error is StrapException or OperationCanceledException)
        {
            // Lost in the middle of a talk: out of reach, like any other time.
        }
        return heard;

        void Connected()
        {
            patience.CancelAfter(Timeout.InfiniteTimeSpan);
            old.Change(TimeSpan.FromSeconds(TooOld), Timeout.InfiniteTimeSpan);
            tell(Health.Waiting, "Connected. Waiting for the first beat.");
        }

        void Heard(byte[] message)
        {
            if (HeartMeasurement.Read(message) is not { } measured) return;
            heard = true;
            old.Change(TimeSpan.FromSeconds(TooOld), Timeout.InfiniteTimeSpan);
            show(measured.IsPulse ? new HeartRate(measured.Beats, time.GetTimestamp() / (double)time.TimestampFrequency) : HeartRate.None);
            if (measured.Contact == SkinContact.None) tell(Health.Waiting, $"{(measured.IsPulse ? "The strap feels no skin, so the number may be wrong." : "Connected, but the strap feels no skin.")} {Tighter}");
            else if (measured.IsPulse) tell(Health.Good, "Connected to your strap.");
            else tell(Health.Waiting, $"Connected, but the strap finds no pulse. {Tighter}");
        }
    }
}
