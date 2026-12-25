using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Wsr.App.Native;

namespace Wsr.App.Workshop;

/// <summary>Runs a program without a window. It lies in a box behind all other programs that Windows empties when the app ends, with everything that it has started itself.</summary>
internal static class HiddenProgram
{
    /// <summary>It was ended, because it took too long or has said nothing for so long.</summary>
    public const int CutOff = -1;

    /// <param name="input">What it gets to read.</param>
    /// <param name="line">Takes every line that it writes, one after the other.</param>
    /// <param name="silence">The longest time without a line.</param>
    /// <returns>How it ended.</returns>
    /// <exception cref="Win32Exception">Windows does not let it start.</exception>
    public static async Task<int> RunAsync(ProcessStartInfo start, string input, Action<string> line, TimeSpan patience, TimeSpan silence, uint priority, CancellationToken stop)
    {
        (start.UseShellExecute, start.CreateNoWindow, start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError) = (false, true, true, true, true);
        (start.StandardInputEncoding, start.StandardOutputEncoding, start.StandardErrorEncoding) = (new UTF8Encoding(false), Encoding.UTF8, Encoding.UTF8);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var quiet = new CancellationTokenSource(silence);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, quiet.Token);
        limit.CancelAfter(patience);
        using var box = new Job(priority);
        using var process = new Process { StartInfo = start };
        var (gate, isOver) = (new Lock(), false);
        void Take(object sender, DataReceivedEventArgs data)
        {
            if (data.Data is not { } text) return;
            lock (gate)
            {
                // Its last lines can still be on their way when it was ended.
                if (isOver) return;
                quiet.CancelAfter(silence);
                line(text);
            }
        }
        process.OutputDataReceived += Take;
        process.ErrorDataReceived += Take;
        process.Start();
        box.Add(process.Handle);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), either.Token).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It has ended before it has read everything. How, stands in its last lines.
            }
            await process.WaitForExitAsync(either.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return CutOff;
        }
        finally
        {
            lock (gate) isOver = true;
        }
    }
}
