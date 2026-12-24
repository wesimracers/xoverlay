using System.Diagnostics;
using Wsr.App.Guard;
using Wsr.App.Native;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

[Collection(Alone.Name)]
public sealed class TemporaryTests
{
    [Fact]
    public void Look()
    {
        Exception? failed = null;
        var thread = new Thread(() => { try { Run(); } catch (Exception e) { failed = e; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failed is not null) throw new InvalidOperationException(failed.ToString());
    }

    private static void Run()
    {
        var source = Path.GetFullPath(AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wsr.App.Tests"), Path.Combine("tools", "Wsr.Strangers"), StringComparison.Ordinal));
        var game = Path.Combine(source, "WsrFakeGame.exe");
        File.Copy(Path.Combine(source, "Wsr.Strangers.exe"), game, true);
        var folder = Directory.CreateTempSubdirectory("wsr-temp").FullName;
        using var guard = new QuietRace(action => action(), folder);
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });
        var running = Process.Start(game, "game 60");
        Pump(() => Foreground() == running.Id, 6);
        var report = new List<string> { $"game in front: {Foreground() == running.Id}" };
        // the firewall asks
        var tool = Process.Start(new ProcessStartInfo(Path.GetFullPath(Environment.GetEnvironmentVariable("RACETOOL")!)) { UseShellExecute = false, CreateNoWindow = true })!;
        Pump(() => false, 12);
        report.Add("firewall question visible: " + string.Join(", ", Visible().Where(w => w.StartsWith("PickerHost", StringComparison.Ordinal))));
        report.Add("list: " + string.Join("; ", guard.Interruptions.Select(i => $"{i.Program} {i.Result} '{i.Window}'")));
        // the older question
        var old = Process.Start("rundll32.exe", $"C:\\Windows\\system32\\FirewallControlPanel.dll,ShowNotificationDialog /configure /ETOnly 0 /OnProfiles 6 /OtherAllowed 0 /OtherBlocked 0 /OtherEdgeAllowed 0 /NewBlocked 4 \"{Path.GetFullPath(Environment.GetEnvironmentVariable("RACETOOL")!)}\"");
        Pump(() => false, 6);
        report.Add("old question visible: " + string.Join(", ", Visible().Where(w => w.StartsWith("rundll32", StringComparison.Ordinal))));
        report.Add("list: " + string.Join("; ", guard.Interruptions.Select(i => $"{i.Program} {i.Result} '{i.Window}'")));
        // Windows Security itself
        Process.Start(new ProcessStartInfo("windowsdefender:") { UseShellExecute = true })?.Dispose();
        Pump(() => false, 12);
        report.Add("security app visible: " + string.Join(", ", Visible().Where(w => w.Contains("ApplicationFrameWindow", StringComparison.Ordinal))));
        report.Add("list: " + string.Join("; ", guard.Interruptions.Select(i => $"{i.Program} {i.Result} '{i.Window}'")));
        File.WriteAllLines(Environment.GetEnvironmentVariable("REPORT")!, report);
        foreach (var p in new[] { running, tool, old }) if (p is { HasExited: false }) p.Kill();
    }

    private static int Foreground()
    {
        User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out var process);
        return (int)process;
    }

    private static void Pump(Func<bool> until, double seconds)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds && !until(); Thread.Sleep(5))
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    private static unsafe List<string> Visible()
    {
        var all = new List<string>();
        for (var window = User32.FindWindowEx(0, 0, null!, null); window != 0; window = User32.FindWindowEx(0, window, null!, null))
        {
            if (!User32.IsWindowVisible(window)) continue;
            User32.GetWindowThreadProcessId(window, out var process);
            var text = stackalloc char[200];
            var c = new string(text, 0, User32.GetClassName(window, text, 200));
            var t = new string(text, 0, User32.GetWindowText(window, text, 200));
            all.Add($"{Path.GetFileNameWithoutExtension(Programs.PathOf(process))} | {c} | {t}");
        }
        return all;
    }
}
