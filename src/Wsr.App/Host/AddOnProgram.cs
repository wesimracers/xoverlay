using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Wsr.App.Native;
using Wsr.Core.Shops;

namespace Wsr.App.Host;

/// <summary>
/// Starts an add-on: a foreign program, without a window, slowed down, with everything it starts in one box that Windows empties
/// when we are done with it. What Windows itself has against a downloaded script or program stays in force.
/// </summary>
internal sealed class AddOnProgram : IAddOnRunner
{
    /// <summary>Letters, and milliseconds for the last lines after the end: a program that got away before it was in the box may hold on to them.</summary>
    private const int LongestLine = 2000, LongestGoodbye = 3000;

    public async Task<AddOnEnd> RunAsync(AddOn addOn, string work, byte[] input, Action<string> line, CancellationToken stop)
    {
        const int notInstalled = 9009;
        const string marked = "Windows holds this program back, because it was downloaded. If you trust it, open the properties of the zip, tick \"Unblock\" and unpack it again.";
        var missing = new AddOnEnd(-1, $"{addOn.Runs} is not installed on this PC, and this add-on needs it.");
        var start = Path.Combine(addOn.Folder, addOn.Start);
        if (Command(addOn.Runs, start) is not var (program, arguments)) return missing;
        if (addOn.Runs == "Windows" && IsMarked(start)) return new AddOnEnd(-1, marked);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                // Python writes compiled copies beside its files, and then the add-on would be another one than the driver has allowed.
                Environment = { ["PYTHONDONTWRITEBYTECODE"] = "1", ["PYTHONUTF8"] = "1", ["PYTHONUNBUFFERED"] = "1" },
            },
        };
        // Whoever has started us from PowerShell 7 would hand its modules to the older one, which cannot use them.
        process.StartInfo.Environment.Remove("PSModulePath");
        var isRefused = false;
        try
        {
            stop.ThrowIfCancellationRequested();
            using var box = new Job();
            process.Start();
            Put(process, box);
            // Nobody waits for the giving: a program that never reads its input would let us wait with it, and no game could stop it.
            var talking = Task.WhenAll(Task.Run(() => GiveAsync(process, input), CancellationToken.None), ReadAsync(process.StandardOutput, Hear), ReadAsync(process.StandardError, Hear));
            try
            {
                await process.WaitForExitAsync(stop).ConfigureAwait(false);
            }
            finally
            {
                // What it has started may still hold on to its output, and would let us wait for ever.
                box.Dispose();
                await Task.WhenAny(talking, Task.Delay(LongestGoodbye, CancellationToken.None)).ConfigureAwait(false);
            }
        }
        catch (Win32Exception)
        {
            return new AddOnEnd(-1, "Windows did not let it start. A virus scanner may be the reason.");
        }
        return isRefused ? new AddOnEnd(-1, IsMarked(start) ? marked : "The rules of this PC do not allow PowerShell scripts, and this add-on is one.") : process.ExitCode == notInstalled ? missing : new AddOnEnd(process.ExitCode);

        void Hear(string text)
        {
            isRefused |= addOn.Runs == "PowerShell" && text.Contains("FullyQualifiedErrorId : UnauthorizedAccess", StringComparison.Ordinal);
            line(text);
        }
    }

    private static void Put(Process process, Job box)
    {
        try
        {
            box.Add(process.Handle);
        }
        catch (Win32Exception)
        {
            // It was quicker than we are. Otherwise nobody could stop it, so it does not run at all.
            if (process.HasExited) return;
            process.Kill();
            throw;
        }
    }

    private static async Task GiveAsync(Process process, byte[] input)
    {
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(input).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // It has ended without reading it. Its exit code says more.
        }
    }

    /// <summary>Line by line. One without an end would fill the memory.</summary>
    private static async Task ReadAsync(StreamReader from, Action<string> line)
    {
        var (room, text) = (new char[1024], new StringBuilder());
        try
        {
            for (int count; (count = await from.ReadAsync(room).ConfigureAwait(false)) > 0;)
                foreach (var letter in room[..count])
                {
                    if (letter != '\n' && text.Length < LongestLine) text.Append(letter);
                    if (letter != '\n' || text.Length == 0) continue;
                    line(text.ToString().TrimEnd());
                    text.Clear();
                }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // Nobody waits for it any more.
        }
        if (text.Length > 0) line(text.ToString().TrimEnd());
    }

    /// <summary>With which program a file is started. Null when that is not installed. Never looked for in the present folder: something else could lie there.</summary>
    // private static (string Program, string[] Arguments)? Command(string runs, string file)  // 261226-110601 CLA
    internal static (string Program, string[] Arguments)? Command(string runs, string file)  // 261226-110601 CLA
    {
        const string stores = @"\WindowsApps";
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        switch (runs)
        {
            case "PowerShell":
                // "RemoteSigned" is what most people set: own scripts run, downloaded ones only when the user has unblocked them.
                return (Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", file]);
            case "Python":
                // The one of Windows' store is often only a door to the store, so it comes last.
                return Find("python.exe", place => !place.Contains(stores, StringComparison.OrdinalIgnoreCase)) is { } python ? (python, [file])
                    : File.Exists(Path.Combine(windows, "py.exe")) ? (Path.Combine(windows, "py.exe"), ["-3", file]) : Find("python.exe", _ => true) is { } store ? (store, [file]) : null;
            case "Node":
                var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
                return Find("node.exe", _ => true) is { } node ? (node, [file]) : File.Exists(usual) ? (usual, [file]) : null;
            default:
                return (file, []);
        }

        static string? Find(string program, Func<string, bool> fits) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(place => place.Trim('"')).Where(place => Path.IsPathFullyQualified(place) && fits(place)).Select(place => Path.Combine(place, program)).FirstOrDefault(File.Exists);
    }

    /// <summary>It has come from the internet and nobody has said yet that he trusts it.</summary>
    private static bool IsMarked(string file)
    {
        try
        {
            return File.ReadAllText($"{file}:Zone.Identifier") is var mark && (mark.Contains("ZoneId=3", StringComparison.Ordinal) || mark.Contains("ZoneId=4", StringComparison.Ordinal));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
