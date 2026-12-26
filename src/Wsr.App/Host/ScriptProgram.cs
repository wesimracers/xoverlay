using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Wsr.App.Native;
using Wsr.Core.Scripts;

namespace Wsr.App.Host;

/// <summary>Starts the driver's scripts with what Windows has for them, and his programs as a double click would. They have his rights: whatever needs more asks him itself.</summary>
internal sealed class ScriptProgram : IScriptRunner
{
    /// <summary>Bytes of what a script writes: its last lines say what came of it. And milliseconds for them after its end: what it has started may hold on to them for ever.</summary>
    private const int LongestSaid = 8192, LongestGoodbye = 1000;

    public async Task<ScriptEnd> RunAsync(ScriptEntry script, string file, CancellationToken stop)
    {
        var kind = ScriptFile.KindOf(file);
        // These stay and wait for keys. Whoever writes them says in them what a second start does.
        if (kind == ScriptKind.AutoHotkey) return Open(file, script.Arguments) is { Length: > 0 } problem ? new ScriptEnd(-1, "", problem) : new ScriptEnd(0, "");
        if (Command(kind, file, script) is not var (program, arguments)) return new ScriptEnd(-1, "", "Python is not installed on this PC, and this script needs it.");
        var isHidden = !script.ShowsWindow;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = isHidden, WorkingDirectory = Path.GetDirectoryName(file)!, RedirectStandardInput = isHidden, RedirectStandardOutput = isHidden, RedirectStandardError = isHidden,
                Environment = { ["PYTHONUTF8"] = "1", ["PYTHONUNBUFFERED"] = "1" },
            },
        };
        // Whoever has started us from PowerShell 7 would hand its modules to the older one, which cannot use them.
        process.StartInfo.Environment.Remove("PSModulePath");
        using var leash = new Leash();
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return new ScriptEnd(-1, "", "Windows did not let it start. A virus scanner may be the reason.");
        }
        leash.Add(process);
        // Nobody waits for it, and it may still be at work when a game starts. What it starts itself gets the same.
        if (script.When is ScriptWhen.OnceADay or ScriptWhen.OnceAWeek) Calm(process);
        List<Task<string>> said = [];
        if (isHidden)
        {
            // A question that nobody sees would wait for ever.
            process.StandardInput.Close();
            said = [ReadAsync(process.StandardOutput.BaseStream), ReadAsync(process.StandardError.BaseStream)];
        }
        try
        {
            await process.WaitForExitAsync(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            leash.EndAll();
            throw;
        }
        await Task.WhenAny(Task.WhenAll(said), Task.Delay(LongestGoodbye, CancellationToken.None)).ConfigureAwait(false);
        return new ScriptEnd(process.ExitCode, string.Join('\n', said.Where(static part => part.IsCompletedSuccessfully).Select(static part => part.Result.Trim()).Where(static part => part.Length > 0)));
    }

    private static void Calm(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // Over already.
        }
    }

    /// <summary>The program for a script, and all that stands behind it. Null when it is not installed.</summary>
    private static (string Program, string Arguments)? Command(ScriptKind kind, string file, ScriptEntry script)
    {
        var (system, more) = (Environment.SystemDirectory, script.Arguments.Length > 0 ? " " + script.Arguments : "");
        return kind switch
        {
            // "RemoteSigned" is what most people set: his copy has no mark of a download, so it runs.
            ScriptKind.PowerShell => (Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe"), $"-NoLogo -NoProfile{(script.ShowsWindow ? "" : " -NonInteractive")} -ExecutionPolicy RemoteSigned -File \"{file}\"{more}"),
            ScriptKind.WindowsHost => (Path.Combine(system, script.ShowsWindow ? "wscript.exe" : "cscript.exe"), $"//nologo \"{file}\"{more}"),
            ScriptKind.Python => AddOnProgram.Command("Python", file) is var (python, words) ? (python, $"{string.Concat(words[..^1].Select(static word => word + " "))}\"{file}\"{more}") : null,
            _ => (Path.Combine(system, "cmd.exe"), $"/d /s /c \"\"{file}\"{more}\""),
        };
    }

    public string Start(ScriptEntry program) => Open(program.File, program.Arguments);

    private static string Open(string file, string arguments)
    {
        const int notThere = 2, nobodyOpensIt = 1155, saidNo = 1223;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file)! });
            return "";
        }
        catch (Win32Exception error)
        {
            return error.NativeErrorCode switch
            {
                notThere => $"{Path.GetFileName(file)} is not there any more.",
                nobodyOpensIt => "Nothing on this PC opens this kind of file.",
                saidNo => "Windows asked for your permission and got a no.",
                _ => "Windows did not let it start. A virus scanner may be the reason.",
            };
        }
    }

    /// <summary>Another Windows user of this PC may have the same one open. That one is of no use to him.</summary>
    public bool Runs(string program)
    {
        // Nobody can tell what a shortcut or a link of Steam leads to.
        if (!program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        using var me = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program));
        try
        {
            return Array.Exists(all, process => process.SessionId == me.SessionId);
        }
        finally
        {
            foreach (var process in all) process.Dispose();
        }
    }

    private static async Task<string> ReadAsync(Stream from)
    {
        var (room, all) = (new byte[4096], new List<byte>());
        try
        {
            for (int count; (count = await from.ReadAsync(room).ConfigureAwait(false)) > 0;)
            {
                all.AddRange(room.AsSpan(0, count));
                if (all.Count > 2 * LongestSaid) all.RemoveRange(0, all.Count - LongestSaid);
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // It has ended in the middle of a word.
        }
        return AsText([.. all]);
    }

    /// <summary>Newer programs write UTF-8. Those of Windows write as the old command line of his country did, and "não" would be "n‡o".</summary>
    private static string AsText(byte[] said)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(said).ReplaceLineEndings("\n");
        }
        catch (DecoderFallbackException)
        {
            return Leash.OfTheCommandLine(said).ReplaceLineEndings("\n");
        }
    }
}
