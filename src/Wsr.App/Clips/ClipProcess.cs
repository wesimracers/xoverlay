using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Clips;

namespace Wsr.App.Clips;

/// <summary>The other end of the line to the helper that films.</summary>
internal interface IClipHelper : IDisposable
{
    /// <summary>Saves the last seconds there.</summary>
    void Save(string path);

    /// <summary>Lets it end what it has begun. Waits that long at most.</summary>
    void Finish(TimeSpan patience);

    (TimeSpan Processor, float Memory) Cost { get; }
}

/// <summary>
/// The helper that films: this program once more, without a window. It lies in a box that Windows empties when we go, however that happens. It works a few thousandths of every second, but at the right moment, so it has an ordinary place
/// beside the game: behind it the film would stutter just when much happens.
/// </summary>
internal sealed class ClipProcess : IClipHelper
{
    private readonly Job _box = new(Job.Normal);
    private readonly Process _process;

    /// <param name="heard">Every line that it says, on any thread. Null = it is gone.</param>
    /// <param name="program">Another one than this, for tests.</param>
    public ClipProcess(ClipOrder order, Action<string?> heard, string? program = null)
    {
        _process = new Process
        {
            StartInfo = new ProcessStartInfo(program ?? Environment.ProcessPath!, [ClipHelper.Command, order.ToString()])
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            },
        };
        _process.OutputDataReceived += (_, line) => heard(line.Data);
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
        _process.BeginOutputReadLine();
    }

    /// <summary>Of Windows, for a test.</summary>
    internal int Id => _process.Id;

    public void Save(string path)
    {
        try
        {
            _process.StandardInput.WriteLine($"{ClipOrder.Save} {path}");
            _process.StandardInput.Flush();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            // It is gone, and says so on the other line.
        }
    }

    public void Finish(TimeSpan patience)
    {
        try
        {
            // It hears that nobody is there any more, writes its film to the end and goes.
            _process.StandardInput.Close();
            _process.WaitForExit(patience);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            // It is gone already.
        }
    }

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

    public void Dispose()
    {
        _box.Dispose();
        _process.Dispose();
    }
}
