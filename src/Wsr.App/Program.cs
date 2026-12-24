using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Tools;
using Wsr.Core.Util;

return args switch
{
    ["--bench", var folder] => Bench.Run(folder),
    _ => Start(args),
};

static int Start(string[] args)
{
    using var single = new Mutex(true, "wesimracers.running", out var first);
    if (!first)
    {
        User32.PostMessage(User32.FindWindow(AppHost.WindowClass, null), AppHost.OpenMessage, 0, 0);
        return 0;
    }
    var folder = args is ["--data", var chosen, ..] ? chosen
        : File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")) ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");
    Log.Open(Path.Combine(folder, "logs"));
    AppDomain.CurrentDomain.UnhandledException += (_, crash) => Log.Error("crash", crash.ExceptionObject as Exception ?? new InvalidOperationException("unknown"));
    User32.SetProcessDpiAwarenessContext(-4);
    Log.Info($"wesimracers {typeof(AppHost).Assembly.GetName().Version} on Windows {Environment.OSVersion.Version}");
    using var app = new AppHost(folder, demo: args.Contains("--demo"));
    return app.Run(openWindow: app.FirstStart || args.Contains("--open"));
}
