using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.App.Workshop;
using Wsr.Core.Settings;
using Wsr.Core.Update;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The program's place in Windows: a folder, an entry in the Start menu, one in the list of installed apps, and the start
/// with Windows. All of it belongs to this Windows user alone, so nobody is ever asked for administrator rights.
/// </summary>
/// <param name="name">Name of the entries. Tests use another one.</param>
internal sealed unsafe class Installation(string folder, string name)
{
    private const string Apps = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\", AtSignIn = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>What the user has switched on and off in the Task Manager. The first byte is odd for "off".</summary>
    private const string TaskManager = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static readonly Installation Usual = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "wesimracers"), "wesimracers");

    public string Program { get; } = Path.Combine(folder, "wesimracers.exe");

    private string Link => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{name}.lnk");

    /// <summary>Null when nothing is installed.</summary>
    public Version? Version
    {
        get
        {
            using var entry = Registry.CurrentUser.OpenSubKey(Apps + name);
            return File.Exists(Program) && Version.TryParse(entry?.GetValue("DisplayVersion") as string, out var version) ? version : null;
        }
    }

    public bool Is(string program) => Path.GetFullPath(program).Equals(Path.GetFullPath(Program), StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies a program file here. One that is here already becomes the previous version.</summary>
    public void Put(string program, Version version)
    {
        Directory.CreateDirectory(folder);
        var file = new ProgramFile(Program);
        File.Copy(program, file.Next, overwrite: true);
        if (File.Exists(Program)) file.TakeNext();
        else File.Move(file.Next, Program);
        Register(version);
        try
        {
            PutLink();
        }
        catch (ExternalException error)
        {
            // It is installed all the same, and Windows' search finds the file.
            Log.Error("the entry in the Start menu", error);
        }
    }

    /// <summary>For the list of installed apps. Also after every update, because other tools compare the version.</summary>
    public void Register(Version version)
    {
        using var entry = Registry.CurrentUser.CreateSubKey(Apps + name);
        entry.SetValue("DisplayName", name);
        entry.SetValue("DisplayVersion", version.ToString());
        entry.SetValue("Publisher", "wesimracers contributors");
        entry.SetValue("DisplayIcon", Program);
        entry.SetValue("InstallLocation", folder);
        entry.SetValue("UninstallString", $"\"{Program}\" --uninstall");
        entry.SetValue("QuietUninstallString", $"\"{Program}\" --uninstall --silent");
        // entry.SetValue("URLInfoAbout", "https://github.com/wesimracers/xoverlay");  // 261226-224151 CLA
        entry.SetValue("URLInfoAbout", "https://github.com/wesimracers/overlay");  // 261226-224151 CLA
        entry.SetValue("EstimatedSize", (int)(new FileInfo(Program).Length / 1024));
        entry.SetValue("NoModify", 1);
        entry.SetValue("NoRepair", 1);
    }

    private void PutLink()
    {
        Guid shellLink = new("00021401-0000-0000-C000-000000000046"), linkFace = new("000214F9-0000-0000-C000-000000000046"), fileFace = new("0000010B-0000-0000-C000-000000000046");
        nint link = Com.Create(shellLink, linkFace), file = 0;
        try
        {
            fixed (char* program = Program, home = folder, about = "Overlays, buttons and a race engineer", path = Link)
            {
                Com.Check(((delegate* unmanaged<nint, char*, int>)Com.Method(link, 20))(link, program));
                Com.Check(((delegate* unmanaged<nint, char*, int>)Com.Method(link, 9))(link, home));
                Com.Check(((delegate* unmanaged<nint, char*, int>)Com.Method(link, 7))(link, about));
                file = Com.Query(link, fileFace);
                Com.Check(((delegate* unmanaged<nint, char*, int, int>)Com.Method(file, 6))(file, path, 1));
            }
        }
        finally
        {
            Com.Release(ref file);
            Com.Release(ref link);
        }
    }

    /// <summary>The usual entry that the Task Manager shows under "Startup apps", where it can be switched off too.</summary>
    public bool StartsWithWindows
    {
        get
        {
            using var list = Registry.CurrentUser.OpenSubKey(AtSignIn);
            using var choices = Registry.CurrentUser.OpenSubKey(TaskManager);
            return list?.GetValue(name) is string && !(choices?.GetValue(name) is byte[] { Length: > 0 } choice && choice[0] % 2 == 1);
        }
    }

    /// <param name="program">What to start when nothing is installed.</param>
    public void StartWithWindows(bool on, string program)
    {
        var wanted = on ? $"\"{(Version is null ? program : Program)}\" {Wsr.App.Program.Background}" : null;
        using var list = Registry.CurrentUser.CreateSubKey(AtSignIn);
        if (wanted is null) list.DeleteValue(name, throwOnMissingValue: false);
        else if (list.GetValue(name) as string != wanted) list.SetValue(name, wanted);
        using var choices = Registry.CurrentUser.OpenSubKey(TaskManager, writable: true);
        choices?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <summary>Everything that <see cref="Put"/> and <see cref="StartWithWindows"/> have made. The data is not touched.</summary>
    public void Remove()
    {
        StartWithWindows(false, "");
        File.Delete(Link);
        Registry.CurrentUser.DeleteSubKey(Apps + name, throwOnMissingSubKey: false);
        if (!Directory.Exists(folder)) return;
        var file = new ProgramFile(Program);
        file.CleanUp();
        File.Delete(file.Previous);
        // A running program cannot delete itself, but it can move on its own drive. Windows tidies up that folder by itself.
        var bin = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp")).FullName;
        if (File.Exists(Program)) File.Move(Program, Path.Combine(bin, $"wesimracers-removed-{Guid.NewGuid():N}.exe"));
        // Whatever else lies there was not made by us.
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}

/// <summary>"--install" and "--uninstall", for the page, for Windows' list of installed apps and for package managers.</summary>
internal static class Setup
{
    private const uint Question = 0x23, Message = 0x40;
    private const int Yes = 6, No = 7;
    private const string DoesNotClose = "wesimracers is running and does not close. Close it beside the Windows clock and try again.";

    /// <param name="silent">For package managers: no window, no question. An app that was running runs again afterwards.</param>
    public static int Install(bool silent)
    {
        if (Program.AnyGameRuns) return Failed(silent, "A game is running. Install wesimracers after the race.");
        var ran = User32.FindWindow(AppHost.WindowClass, null) != 0;
        if (!Program.CloseTheOther()) return Failed(silent, DoesNotClose);
        var place = Installation.Usual;
        try
        {
            if (!place.Is(Environment.ProcessPath!)) place.Put(Environment.ProcessPath!, Program.Version);
            if (ran || !silent) Process.Start(place.Program, silent ? Program.Background : "").Dispose();
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return Failed(silent, $"wesimracers could not be installed. {error.Message}");
        }
    }

    /// <param name="own">The user's own folder.</param>
    /// <param name="usual">The place that Windows gives the app. Another one when he has chosen a folder for everything.</param>
    // public static int Remove(string own, bool silent, bool deleteData)  // 261227-120102 CLA
    public static int Remove(string own, string usual, bool silent, bool deleteData)  // 261227-120102 CLA
    {
        if (!silent)
        {
            // The buttons speak the language of Windows, so the question does not name them.
            const string keep = "Keep your settings, laps, races and sign-ins on this PC for the next time?\n\nOtherwise they are deleted for good.";
            var answer = User32.MessageBox(0, keep, "Remove wesimracers", Question);
            if (answer is not (Yes or No)) return 1;
            deleteData = answer == No;
        }
        if (!Program.CloseTheOther()) return Failed(silent, DoesNotClose);
        var isElsewhere = !Program.StaysInItsFolder && !Wsr.Core.Settings.DataFolder.Same(own, usual);
        try
        {
            Installation.Usual.Remove();
            // They belong to the program and not to his data.
            foreach (var ears in new[] { EarsService.Folder, EarsService.Former }.Select(name => Path.Combine(own, name)).Where(Directory.Exists)) SafeFile.Patiently(() => Directory.Delete(ears, recursive: true));
            BuildTools.Leave(Path.Combine(own, BuildTools.Place));
            if (deleteData)
            {
                // The keys that he has typed in must not go on working for the others.
                DataHome.Logins(new SecretStore(own)).Leave();
                if (DataHome.People(DataHome.Shared) is not null) Folders.Leave(DataHome.Shared, DataHome.Me);
                // The app that has just ended may still hold its log for a moment. A folder that he has chosen himself may hold more than ours by now: that one he deletes with his own hand.
                // The note that names it stays too, so that a new install finds his files again.
                // if (Directory.Exists(own)) SafeFile.Patiently(() => Directory.Delete(own, recursive: true));  // 261227-120102 CLA
                if (Directory.Exists(own) && !isElsewhere) SafeFile.Patiently(() => Directory.Delete(own, recursive: true));  // 261227-120102 CLA
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Failed(silent, $"Not everything could be removed. {error.Message}");
        }
        // if (!silent) User32.MessageBox(0, deleteData ? "wesimracers and its data are removed." : "wesimracers is removed. Your data is still on this PC.", "Remove wesimracers", Message);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        if (!silent) User32.MessageBox(0, !deleteData ? "wesimracers is removed. Your data is still on this PC." : isElsewhere ? $"wesimracers is removed. Your data lies in a folder of your own choice, so it is still there:\n{own}\nDelete that folder yourself when you do not need it any more." : "wesimracers and its data are removed.", "Remove wesimracers", Message);
        return 0;
    }

    private static int Failed(bool silent, string why)
    {
        if (!silent) User32.MessageBox(0, why, "wesimracers", 0x30);
        return 1;
    }
}
