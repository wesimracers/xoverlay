using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Tools;
using Wsr.Core.Util;

namespace Wsr.App;

internal static class Program
{
    /// <summary>Clipboard, file dialogs and voices of Windows need a thread of this kind.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Shell32.OleInitialize(0);
        return args switch
        {
            ["--bench", var folder] => Bench.Run(folder),
            ["--check", var folder, .. var address] => SelfCheck.Run(folder, address.FirstOrDefault() ?? ""),
            ["--sound", var folder] => SoundCheck.Run(folder),
            _ => Start(args),
        };
    }

    private static int Start(string[] args)
    {
        using var single = new Mutex(true, "wesimracers.running", out var first);
        if (!first)
        {
            User32.PostMessage(User32.FindWindow(AppHost.WindowClass, null), AppHost.OpenMessage, 0, 0);
            return 0;
        }
        var folder = FolderFor(args);
        Log.Open(Path.Combine(folder, "logs"));
        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
        {
            Log.Error("crash", crash.ExceptionObject as Exception ?? new InvalidOperationException("unknown"));
            Log.Flush();
        };
        Log.Info($"wesimracers {typeof(AppHost).Assembly.GetName().Version} on Windows {Environment.OSVersion.Version}");
        using var app = new AppHost(folder, demo: args.Contains("--demo"));
        return app.Run(openWindow: app.FirstStart || args.Contains("--open"));
    }

    /// <summary>Where everything is kept: a chosen folder, beside the program when "portable.txt" lies there, or the usual place of this Windows user.</summary>
    private static string FolderFor(string[] args)
    {
        if (args is ["--data", var chosen, ..]) return chosen;
        var beside = AppContext.BaseDirectory;
        return File.Exists(Path.Combine(beside, "portable.txt")) ? Path.Combine(beside, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");
    }
}
