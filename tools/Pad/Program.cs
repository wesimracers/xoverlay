// Throw-away: pretends to be some controllers that report as often as a real wheel does.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;

internal static class Program
{
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);

    // pad <controllers> <reports per second> <seconds>
    static int Main(string[] args)
    {
        timeBeginPeriod(1);
        var (count, rate, seconds) = (int.Parse(args[0]), double.Parse(args[1]), double.Parse(args[2]));
        using var client = new ViGEmClient();
        var pads = Enumerable.Range(0, count).Select(_ => client.CreateDualShock4Controller()).ToList();
        foreach (var pad in pads)
        {
            pad.AutoSubmitReport = false;
            pad.Connect();
        }
        Console.WriteLine($"{count} controllers, {rate} reports per second");
        var watch = Stopwatch.StartNew();
        for (long i = 0; watch.Elapsed.TotalSeconds < seconds; i++)
        {
            while (watch.Elapsed.TotalSeconds * rate < i) if (rate > 2000 || (i / rate) - watch.Elapsed.TotalSeconds < 0.0015) Thread.SpinWait(50); else Thread.Sleep(1);
            foreach (var pad in pads)
            {
                pad.SetAxisValue(DualShock4Axis.LeftThumbX, (byte)(128 + (100 * Math.Sin(i / 97.0))));
                pad.SetAxisValue(DualShock4Axis.LeftThumbY, (byte)(i % 251));
                pad.SetButtonState(DualShock4Button.Cross, i / rate % 2 < 0.1);
                pad.SubmitReport();
            }
        }
        foreach (var pad in pads) pad.Disconnect();
        return 0;
    }
}
