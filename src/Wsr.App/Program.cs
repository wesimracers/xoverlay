using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Wsr.App.Clips;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.App.Tools;
using Wsr.App.Windows;
using Wsr.Core.Backup;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Settings;
using Wsr.Core.Update;
using Wsr.Core.Util;

namespace Wsr.App;

internal static class Program
{
    /// <summary>Comes with the start of Windows: only the icon beside the clock, no window.</summary>
    public const string Background = "--background";
    private const string After = "--after", Hello = "--hello", Data = "--data", Only = "wesimracers.running";
    private const int HelloAnswer = 77;
    /// <summary>Milliseconds. An app that ends still writes down what it has learned, and disks can be slow.</summary>
    private const int LongestEnd = 20_000;

    /// <summary>"1.4.0", or "1.4.0.2" for the second program that the workshop has made out of it on this PC: newer than what everybody has, older than the next update.</summary>
    public static Version Version { get; } = typeof(Program).Assembly.GetName().Version is { } full ? VersionOf(full.Major, full.Minor, full.Build, full.Revision) : new Version(0, 0, 0);

    /// <summary>The name that the source has on GitHub, 40 letters. Empty for a program that was built from something else.</summary>
    public static string Commit { get; } = CommitIn(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "");

    /// <summary>"1.4.0+3f2a1bc": the version and the beginning of the name that its source has on GitHub.</summary>
    public static string FullVersion { get; } = Shortened(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "");

    private static string Shortened(string version) => version.IndexOf('+') is >= 0 and var plus && version.Length > plus + 8 ? version[..(plus + 8)] : version;

    /// <summary>With what this program asks Google for the backup: a release brings it along, because its rules forbid it in public source. Null = whoever wants it makes one for himself.</summary>
    public static (string Id, string Secret)? GoogleClient { get; } =
        typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(static note => note.Key == "GoogleClient")?.Value?.Split('|') is [{ Length: > 0 } id, { Length: > 0 } secret] ? (id, secret) : null;

    /// <summary>A file "portable.txt" lies beside the program: then everything stays there.</summary>
    public static bool IsPortable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));

    /// <summary>Started with a folder of its own for a test: it touches nothing else on this PC.</summary>
    public static bool IsTest => TestFolder.Length > 0;

    private static string[] TestFolder { get; } = [.. Environment.GetCommandLineArgs().SkipWhile(arg => arg != Data).Take(2)];

    /// <summary>Nothing of it may show up anywhere else on this PC: not in Windows' lists, not in the folder that several users share.</summary>
    public static bool StaysInItsFolder => IsPortable || IsTest;

    public static CrashWatch Crash { get; private set; } = null!;

    /// <summary>Clipboard, file dialogs and voices of Windows need a thread of this kind.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // After a crash Windows may send a picture of our memory to Microsoft. The part with the keys stays out of it, whatever this was started for.
        const uint withoutOurMemory = 1;
        Kernel32.WerSetFlags(withoutOurMemory);
        // The helpers that hear and film stay for hours without ever asking for messages, so they must not have a window, not even one of Windows' own.
        // if (args is not [EarsHelper.Command]) Shell32.OleInitialize(0);  // 261226-110601 CLA
        if (args is not ([EarsHelper.Command] or [ClipHelper.Command, _])) Shell32.OleInitialize(0);  // 261226-110601 CLA
        var result = args switch
        {
            [EarsHelper.Command] => EarsHelper.Run(),
            [ClipHelper.Command, var order] => ClipHelper.Run(order),
            [Hello] => HelloAnswer,
            ["--check", var folder, .. var address] => SelfCheck.Run(folder, address.FirstOrDefault() ?? ""),
            ["--sound", var folder] => SoundCheck.Run(folder),
            ["--pulse", var folder] => PulseCheck.Run(folder),
            // For a script that puts another version in the place of the one that runs. Windows' own "taskkill" reaches only programs with an open window.
            ["--close"] => CloseTheOther() ? 0 : 1,
            ["--install", ..] => Setup.Install(args.Contains("--silent")),
            // ["--uninstall", ..] => Setup.Remove(OwnFolder, args.Contains("--silent"), args.Contains("--delete-data")),  // 261227-120102 CLA
            ["--uninstall", ..] => Setup.Remove(OwnFolder, UsualFolder, args.Contains("--silent"), args.Contains("--delete-data")),  // 261227-120102 CLA
            ["--try-shop", var folder, ..] => TryShop.Run(folder, OwnFolder),
            ["--workshop", var folder, var wish] => WorkshopTry.Run(folder, OwnFolder, wish),
            ["--talk", var folder, .. var more] => EngineerTry.Talk(folder, OwnFolder, more, static () => new Net.WinHttpWeb()),
            ["--hear", var folder, ..] => EngineerTry.Hear(folder, OwnFolder),
            ["--read-manual", var pdf, var text] => Core.Manuals.PdfText.Run(pdf, text),
            _ => Start(args),
        };
        // Everything is saved. On the usual way out Windows' own voices often wait five seconds for a thread that is gone already, and so long
        // would Windows wait that shuts down, or the next copy after an update or a restart.
        Kernel32.TerminateProcess(Kernel32.GetCurrentProcess(), result);
        return result;
    }

    private static int Start(string[] args)
    {
        if (uint.TryParse(args.SkipWhile(arg => arg != After).ElementAtOrDefault(1), out var before)) Programs.WaitForEnd(before, LongestEnd);
        if (HandsOver(args)) return 0;
        using var only = Enter();
        if (only is null) return 0;
        if (!StaysInItsFolder && !TakeFolder()) return 0;
        Log.Open(Path.Combine(OwnFolder, "logs"));
        Log.Info($"wesimracers {FullVersion} on Windows {Environment.OSVersion.Version}");
        if (GoesBack(withWindow: !args.Contains(Background))) return 0;
        if (IsTest) IRacingFolder.Place = Path.Combine(OwnFolder, "Documents", "iRacing");
        Crash = new CrashWatch(OwnFolder, Version.ToString());
        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
        {
            Input.KeySender.LastWords();
            var error = crash.ExceptionObject as Exception ?? new InvalidOperationException("unknown");
            Crash.Fell(error);
            Log.Error("crash", error);
            // What his workshop has made falls over at every start. He has not even started it himself, so he does not have to do it again and again.
            if (Version.Revision > 0) GivesUp();
            Log.Flush();
        };
        Crash.Begin();
        using var trial = OnTrial();
        var folders = StaysInItsFolder ? new Folders(OwnFolder, OwnFolder) : Folders.Open(OwnFolder, DataHome.Shared, DataHome.Me, Version);
        // What he has brought back from his backup takes its place before anything of it is open.
        BackupDesk.Finish(folders.Own, new BackupPlaces(new UserFolders(IsTest ? OwnFolder : ""), folders, IsTest ? OwnFolder : ""));
        // Or he has put his settings there himself.
        BackupDesk.TakeByHand(folders.Own, folders.Data);
        int result;
        using (var app = new AppHost(folders, demo: args.Contains("--demo"), replay: args.SkipWhile(arg => arg != "--replay").ElementAtOrDefault(1),
            sound: args.Contains("--no-sound") ? new NoSound(args.SkipWhile(arg => arg != "--spoken").ElementAtOrDefault(1)) : new CoreAudio()))
        {
            result = app.Run(openWindow: app.FirstStart || !args.Contains(Background));
            Crash.End();
        }
        Log.Info("ended");
        Log.Flush();
        return result;
    }

    /// <summary>The place that Windows gives the app for this user. The note about a folder of his own choice always lies here.</summary>
    public static string UsualFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");

    /// <summary>Always this Windows user's alone: beside the program when it is portable, otherwise the usual place, or the folder that he has chosen for everything.</summary>
    // private static string OwnFolder { get; } = TestFolder is [_, var chosen] ? chosen  // 261227-120102 CLA
    private static string OwnFolder { get; set; } = TestFolder is [_, var chosen] ? chosen  // 261227-120102 CLA
        : IsPortable ? Path.Combine(AppContext.BaseDirectory, "data")
        // : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");  // 261227-120102 CLA
        // removed  261227-120102 CLA
        : DataFolder.Load(UsualFolder).Now(UsualFolder);

    /// <summary>
    /// A move to another folder ends here, before any file is open. And a folder of his own that is not there is waited for: with
    /// the usual place in its stead the app would begin as on its first day, and two sets of files would go their own ways.
    /// </summary>
    /// <returns>False when he has closed the app instead.</returns>
    private static bool TakeFolder()
    {
        const uint retryOrCancel = 0x35;
        const int retry = 4, sleepsFor = 10;
        OwnFolder = DataFolder.Finish(UsualFolder, DateTime.Now);
        for (var waited = 0; !DataFolder.Same(OwnFolder, UsualFolder) && !Directory.Exists(OwnFolder); waited++)
        {
            Thread.Sleep(1000);
            // A disk that sleeps needs a moment, and during a race nobody is asked anything.
            if (waited < sleepsFor || AnyGameRuns) continue;
            var words = $"wesimracers keeps its files in\n{OwnFolder}\nand that folder is not there. Connect its disk and choose Retry.\n\nTo go back to the usual place, delete the file\n{Path.Combine(UsualFolder, DataFolder.FileName)}";
            if (User32.MessageBox(0, words, "wesimracers", retryOrCancel) != retry) return false;
            waited = 0;
        }
        return true;
    }

    // ---- more than one copy ----

    /// <summary>
    /// The file from the downloads was started again although the program is installed by now. The installed one takes over:
    /// it may be newer, and an old version would drop settings that it does not know.
    /// </summary>
    private static bool HandsOver(string[] args)
    {
        var place = Installation.Usual;
        if (StaysInItsFolder || place.Is(Environment.ProcessPath!) || place.Version is not { } installed) return false;
        if (installed.IsOlderThan(Version) || (installed == Version && Shortened(FileVersionInfo.GetVersionInfo(place.Program).ProductVersion ?? "") != FullVersion)) return false;
        return Run(place.Program, args);
    }

    /// <summary>One app per Windows session. A second start shows the window of the first. Only a newer version takes over, and never during a game.</summary>
    private static Mutex? Enter()
    {
        var only = new Mutex(true, Only, out var first);
        if (first) return only;
        User32.GetWindowThreadProcessId(User32.FindWindow(AppHost.WindowClass, null), out var process);
        if (VersionOf(Programs.PathOf(process)) is { } other && other.IsOlderThan(Version) && !AnyGameRuns && Close(only)) return only;
        User32.AllowSetForegroundWindow(process);
        // One that is just ending does not listen any more. Then this one takes its place, or he would sit there without any.
        for (var began = Environment.TickCount64; Environment.TickCount64 - began < LongestEnd;)
        {
            if (User32.SendMessageTimeout(User32.FindWindow(AppHost.WindowClass, null), AppHost.OpenMessage, 0, 0, 0, 500, out var opens) != 0 && opens != 0) break;
            if (HasEnded(only, 100)) return only;
        }
        only.Dispose();
        return null;
    }

    /// <summary>For the moments before the settings are read.</summary>
    public static bool AnyGameRuns => Programs.Runs(new ShieldSettings().Games);

    /// <summary>What Windows shows as the version of a program file. Null when there is no such file.</summary>
    public static Version? VersionOf(string program)
    {
        if (!File.Exists(program)) return null;
        var info = FileVersionInfo.GetVersionInfo(program);
        return VersionOf(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
    }

    private static Version VersionOf(int major, int minor, int build, int own) => own > 0 ? new Version(major, minor, build, own) : new Version(major, minor, build);

    internal static string CommitIn(string version)
    {
        var name = version[(version.IndexOf('+') + 1)..];
        if (name.IndexOf('.') is > 0 and var end) name = name[..end];
        return name.Length == 40 && name.All(char.IsAsciiHexDigitLower) ? name : "";
    }

    /// <summary>True when no other copy runs in this Windows session any more.</summary>
    public static bool CloseTheOther()
    {
        using var only = new Mutex(true, Only, out var first);
        return first || Close(only);
    }

    private static bool Close(Mutex only)
    {
        User32.PostMessage(User32.FindWindow(AppHost.WindowClass, null), AppHost.QuitMessage, 0, 0);
        return HasEnded(only, LongestEnd);
    }

    private static bool HasEnded(Mutex only, int milliseconds)
    {
        try
        {
            return only.WaitOne(milliseconds);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    // ---- another version ----

    /// <summary>A version that was just put in place may hang, and then nobody can open the app any more. It asks itself whether it answers, and makes room when it does not.</summary>
    private static Timer? OnTrial()
    {
        const int first = 20_000, again = 10_000, patience = 4;
        if (UpdateMemory.Load(OwnFolder).Trying != Version) return null;
        var asked = 0;
        Timer? timer = null;
        return timer = new Timer(_ =>
        {
            if (User32.SendMessageTimeout(User32.FindWindow(AppHost.WindowClass, null), User32.WM_NULL, 0, 0, 0, again / 2, out var _) != 0)
            {
                timer?.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }
            if (++asked != patience) return;
            Log.Warn($"{Version} does not answer");
            GivesUp();
            Log.Flush();
            Kernel32.TerminateProcess(Kernel32.GetCurrentProcess(), 1);
        }, null, first, again);
    }

    /// <summary>The next start brings the version before back, and it comes by itself. A version that is not on trial, or has already given up, does nothing here.</summary>
    private static void GivesUp()
    {
        try
        {
            if (UpdateMemory.Load(OwnFolder).GivesUp(Version)) StartAfterThis(Environment.ProcessPath!, withWindow: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("giving up", error);
        }
    }

    /// <summary>A new version that has failed twice makes room for the one before.</summary>
    private static bool GoesBack(bool withWindow)
    {
        var program = new ProgramFile(Environment.ProcessPath!);
        try
        {
            var memory = UpdateMemory.Load(OwnFolder);
            if (!memory.FailsAgain(Version) || !File.Exists(program.Previous)) return false;
            program.TakePrevious(keep: false);
            memory.GoesBack(Version, didNotStart: true);
            Log.Warn($"{Version} did not start twice, the version before is back");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("going back to the version before", error);
            return false;
        }
        return StartAfterThis(program.Path, withWindow);
    }

    /// <summary>Whether Windows lets this program file run at all: it starts, says hello and ends.</summary>
    public static bool CanStart(string program)
    {
        const int patience = 20000;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, [Hello]) { UseShellExecute = false })!;
            if (process.WaitForExit(patience)) return process.ExitCode == HelloAnswer;
            process.Kill();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            Log.Error("trying the new version", error);
        }
        return false;
    }

    /// <summary>Starts a program file that waits until this one has ended. False when Windows does not allow it.</summary>
    /// <param name="withWindow">False = only the icon beside the clock: he may be in a game.</param>
    public static bool StartAfterThis(string program, bool withWindow) => Run(program, [After, Environment.ProcessId.ToString(), .. withWindow ? [] : new[] { Background }, .. TestFolder]);

    private static bool Run(string program, IEnumerable<string> args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false })!.Dispose();
            return true;
        }
        catch (Win32Exception error)
        {
            Log.Error("starting the program", error);
            return false;
        }
    }
}
