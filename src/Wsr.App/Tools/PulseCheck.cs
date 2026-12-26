using System.Diagnostics;
using Wsr.App.Pulse;
using Wsr.Core.Pulse;

namespace Wsr.App.Tools;

/// <summary>
/// Tries the strap of whoever sits at this PC. Started with --pulse and a folder for the result: it searches, takes the strap
/// with the strongest signal and listens to it. What it writes tells nobody who he is: no name and no address of any device.
/// </summary>
internal static class PulseCheck
{
    private const int SearchFor = 20, ListenFor = 30, ConnectWithin = 45, Tries = 2;

    /// <returns>0 = a pulse has arrived.</returns>
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        using var report = new StreamWriter(Path.Combine(folder, "pulse.txt")) { AutoFlush = true };
        report.WriteLine($"wesimracers {Program.FullVersion}, Windows {Environment.OSVersion.Version}");
        try
        {
            return CheckAsync(report).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            report.WriteLine($"PROBLEM  {error.GetType().Name}: {error.Message}");
            return 1;
        }
    }

    private static async Task<int> CheckAsync(StreamWriter report)
    {
        var (straps, watch) = (new WindowsStraps(), Stopwatch.StartNew());
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            var state = await straps.StateAsync(soon.Token).ConfigureAwait(false);
            report.WriteLine($"Bluetooth: {state switch { BluetoothState.On => "there and on", BluetoothState.Off => "there and switched off", _ => "none in this PC" }}, asked in {Seconds(watch)}");
            if (state != BluetoothState.On) return 1;
        }
        var found = await SearchAsync(straps, report).ConfigureAwait(false);
        if (found is null) return 1;
        for (var i = 1; i <= Tries; i++)
        {
            if (await ListenAsync(straps, found, report, i).ConfigureAwait(false)) return 0;
            await Task.Delay(2000).ConfigureAwait(false);
        }
        return 1;
    }

    private sealed class Sight(double after)
    {
        public double After { get; } = after;
        public Strap Strap { get; set; } = null!;
        public int Strongest { get; set; } = int.MinValue;
        public int Times { get; set; }
    }

    private static async Task<Strap?> SearchAsync(WindowsStraps straps, StreamWriter report)
    {
        var (all, watch) = (new Dictionary<ulong, Sight>(), Stopwatch.StartNew());
        using (var enough = new CancellationTokenSource(TimeSpan.FromSeconds(SearchFor)))
        {
            try
            {
                await straps.SearchAsync(thorough: true, (strap, signal) =>
                {
                    lock (all)
                    {
                        if (!all.TryGetValue(strap.Address, out var sight)) all[strap.Address] = sight = new Sight(watch.Elapsed.TotalSeconds);
                        if (sight.Strap is null || strap.Name.Length > 0) sight.Strap = strap;
                        (sight.Strongest, sight.Times) = (Math.Max(sight.Strongest, signal), sight.Times + 1);
                    }
                }, enough.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (StrapException error)
            {
                report.WriteLine($"PROBLEM  after {Seconds(watch)}: {error.Message}");
                return null;
            }
        }
        lock (all)
        {
            report.WriteLine($"searched {Seconds(watch)}: {straps.Devices} devices of all kinds around, {all.Count} of them with a pulse");
            foreach (var sight in all.Values.OrderByDescending(sight => sight.Strongest))
                report.WriteLine($"strap: {sight.Strongest} dBm, first seen after {sight.After:F1} s, {sight.Times} times, {(sight.Strap.Name.Length > 0 ? "with" : "without")} a name, {KindOf(sight.Strap)} address");
            if (all.Count == 0) report.WriteLine("PROBLEM  no strap shows itself. It talks to one device at a time: close Pulsoid, or what else holds it on the phone. An Amazfit needs \"Heart rate push\" in the app Zepp. It must be worn.");
            return all.Values.MaxBy(sight => sight.Strongest)?.Strap;
        }
    }

    private static string KindOf(Strap strap) => !strap.IsRandom ? "a public" : strap.Address >> 46 == 3 ? "a lasting" : "a changing";

    private static async Task<bool> ListenAsync(WindowsStraps straps, Strap strap, StreamWriter report, int number)
    {
        var (watch, beats) = (Stopwatch.StartNew(), new List<(double At, HeartMeasurement Said)>());
        var (connected, strange) = (double.NaN, 0);
        using var enough = new CancellationTokenSource(TimeSpan.FromSeconds(ConnectWithin));
        try
        {
            await straps.ListenAsync(strap, () =>
            {
                connected = watch.Elapsed.TotalSeconds;
                enough.CancelAfter(TimeSpan.FromSeconds(ListenFor));
            }, message =>
            {
                lock (beats)
                {
                    if (HeartMeasurement.Read(message) is { } said) beats.Add((watch.Elapsed.TotalSeconds, said));
                    else strange++;
                }
            }, enough.Token).ConfigureAwait(false);
            report.WriteLine($"try {number}: the line was lost after {Seconds(watch)}");
        }
        catch (OperationCanceledException)
        {
            if (double.IsNaN(connected)) report.WriteLine($"PROBLEM  try {number}: no line within {Seconds(watch)}");
        }
        catch (StrapException error)
        {
            report.WriteLine($"PROBLEM  try {number}, after {Seconds(watch)}: {error.Message}");
        }
        if (double.IsNaN(connected)) return false;
        lock (beats)
        {
            report.WriteLine($"try {number}: connected in {connected:F1} s, {beats.Count} messages in {watch.Elapsed.TotalSeconds - connected:F0} s, {strange} strange ones{(beats.Count > 0 ? $", the first after {beats[0].At - connected:F1} s" : "")}");
            if (beats.Count == 0) return false;
            // Second by second, "--" where nothing came. A star: the strap says that it feels no skin.
            var last = (int)(beats[^1].At - connected);
            report.WriteLine($"beats: {string.Join(' ', Enumerable.Range(0, last + 1).Select(second => beats.FindLast(beat => (int)Math.Max(0, beat.At - connected) == second) is { At: > 0, Said: var said } ? $"{said.Beats}{(said.Contact == SkinContact.None ? "*" : "")}" : "--"))}");
            report.WriteLine($"skin: {string.Join(", ", beats.GroupBy(beat => beat.Said.Contact).Select(group => $"{group.Key switch { SkinContact.Good => "felt", SkinContact.None => "not felt", _ => "it does not say" }} {group.Count()} times"))}");
            var isPulse = beats.Exists(beat => beat.Said.IsPulse);
            report.WriteLine(isPulse ? "OK  the pulse arrives" : "PROBLEM  no pulse in any message");
            return isPulse;
        }
    }

    private static string Seconds(Stopwatch watch) => $"{watch.Elapsed.TotalSeconds:F1} s";
}
