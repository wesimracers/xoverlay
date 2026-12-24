using System.ComponentModel;
using System.Diagnostics;
using Wsr.Core.Util;

namespace Wsr.Core.Manuals;

/// <summary>Reads a PDF in a short process of its own: this program once more, with "--read-manual in.pdf out.txt". See <see cref="PdfText.Run"/>.</summary>
public static class PdfProcess
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    public static async Task<PdfOutcome> ReadAsync(string pdf, string text)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(Environment.ProcessPath!, ["--read-manual", pdf, text]) { UseShellExecute = false, CreateNoWindow = true } };
        // At most 512 MB, whatever is in the file. A manual needs 25.
        process.StartInfo.Environment["DOTNET_GCHeapHardLimit"] = "20000000";
        using var patience = new CancellationTokenSource(Patience);
        try
        {
            process.Start();
            await process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
            return process.ExitCode is >= 0 and <= (int)PdfOutcome.Failed ? (PdfOutcome)process.ExitCode : PdfOutcome.Failed;
        }
        catch (OperationCanceledException)
        {
            process.Kill();
        }
        catch (Win32Exception error)
        {
            Log.Error("starting to read a manual", error);
        }
        return PdfOutcome.Failed;
    }
}
