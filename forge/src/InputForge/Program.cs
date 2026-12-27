using InputForge.Platform;
using InputForge.UI;

namespace InputForge;

internal static class Program
{
    private const string MutexName = @"Local\InputForge.SingleInstance";
    private const string ShowEventName = @"Local\InputForge.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        bool startHidden = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        bool restarted = args.Contains("--restarted", StringComparer.OrdinalIgnoreCase);

        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // A restart (e.g. "Restart as administrator") waits for the old instance to exit.
            bool acquired = false;
            if (restarted)
            {
                try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (AbandonedMutexException) { acquired = true; }
            }
            if (!acquired)
            {
                try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { /* old instance has no window yet */ }
                return;
            }
        }

        var configDir = ResolveConfigDirectory();
        Log.Init(configDir);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Error("UI error", e.Exception);
            MessageBox.Show(e.Exception.Message, "InputForge error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal error", e.ExceptionObject as Exception);

        ApplicationConfiguration.Initialize();

        using var host = new AppHost(configDir);
        startHidden |= host.Config.StartMinimized;
        using var form = new MainForm(host, startHidden);
        _ = form.Handle; // create the window so background events can be marshalled to it
        host.Start();
        form.OnHostStarted();

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
        {
            try { form.BeginInvoke(form.ShowMain); } catch { /* closing */ }
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        try
        {
            Application.Run(form);
        }
        finally
        {
            wait.Unregister(null);
            try { mutex.ReleaseMutex(); } catch { /* not owned */ }
        }
    }

    /// <summary>Portable mode when config.json or portable.txt sits next to the exe; otherwise %APPDATA%\InputForge.</summary>
    private static string ResolveConfigDirectory()
    {
        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, "config.json")) || File.Exists(Path.Combine(exeDir, "portable.txt")))
            return exeDir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InputForge");
    }
}
