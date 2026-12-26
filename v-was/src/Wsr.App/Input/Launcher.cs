using System.ComponentModel;
using System.Diagnostics;
using Wsr.App.Guard;
using Wsr.Core.Buttons;
using Wsr.Core.Util;

namespace Wsr.App.Input;

/// <summary>Starts programs and opens files, folders and web pages for a button. On a thread of its own, because Windows may take seconds for a slow disk or network.</summary>
internal static class Launcher
{
    /// <param name="say">Gets a sentence for the driver when it did not work, and nothing when it did. Called on the other thread.</param>
    public static void Start(ButtonAction action, Action<string> say)
    {
        var thread = new Thread(() => Run(action, say)) { Name = "launch", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static void Run(ButtonAction action, Action<string> say)
    {
        const int fileMissing = 2, folderMissing = 3, cancelledByUser = 1223;
        try
        {
            var path = Environment.ExpandEnvironmentVariables(action.Path.Trim().Trim('"'));
            QuietRace.DriverStarts();
            // What has only a name is looked for in this folder first. It must not be the one from which the app was started, often the downloads.
            var folder = action.Folder.Length > 0 ? Environment.ExpandEnvironmentVariables(action.Folder) : Path.IsPathRooted(path) && File.Exists(path) ? Path.GetDirectoryName(path) : Environment.SystemDirectory;
            Process.Start(new ProcessStartInfo(path, Environment.ExpandEnvironmentVariables(action.Arguments)) { UseShellExecute = true, WorkingDirectory = folder })?.Dispose();
            say("");
        }
        catch (Exception error)
        {
            var code = (error as Win32Exception)?.NativeErrorCode ?? 0;
            if (code == cancelledByUser) return;
            Log.Warn($"starting something for a button failed: {error.GetType().Name} {code}");
            say($"\"{ButtonWords.Does(action, [])}\" did not work: {(code is fileMissing or folderMissing ? "the file is not there any more" : "Windows refused it")}.");
        }
    }
}
