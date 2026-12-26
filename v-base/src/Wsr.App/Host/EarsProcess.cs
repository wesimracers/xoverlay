using System.ComponentModel;
using System.Diagnostics;
using Wsr.App.Native;
using Wsr.App.Tools;
using Wsr.Engineer.Ears;

namespace Wsr.App.Host;

/// <summary>
/// The helper that hears: this program once more, without a window and behind everybody else. It lies in a box that Windows empties when we go,
/// however that happens. And should we go in the moment before it is in there, it finds its input closed and ends by itself.
/// </summary>
internal sealed class EarsProcess : IEarsHelper
{
    private readonly Job _box = new(Job.Idle);
    private readonly Process _process;

    /// <param name="folder">Of the files.</param>
    /// <param name="program">Another one than this, for tests.</param>
    public EarsProcess(string folder, string? program = null)
    {
        _process = new Process
        {
            StartInfo = new ProcessStartInfo(program ?? Environment.ProcessPath!, [EarsHelper.Command]) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true },
        };
        try
        {
            _process.Start();
            _box.Add(_process.Handle);
        }
        catch (Win32Exception)
        {
            Dispose();
            throw;
        }
        (Input, Output) = (_process.StandardInput.BaseStream, _process.StandardOutput.BaseStream);
    }

    public Stream Input { get; }
    public Stream Output { get; }

    public (TimeSpan Processor, float Memory) Cost
    {
        get
        {
            try
            {
                return (Usage.WorkedBy(_process.Handle) ?? _process.TotalProcessorTime, Usage.MemoryOf(_process.Handle));
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                return default;
            }
        }
    }

    public void Hurry(bool on) => _box.Rank(on ? Job.BelowNormal : Job.Idle);

    /// <summary>First it ends: then nobody of us can hang in a pipe any more.</summary>
    public void Dispose()
    {
        _box.Dispose();
        try
        {
            Input?.Dispose();
        }
        catch (IOException)
        {
            // The last thing we wanted to tell it has nobody to hear it.
        }
        Output?.Dispose();
        _process.Dispose();
    }
}
