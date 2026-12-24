using Wsr.App.Native;
using Wsr.Core.Doctor;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Notices that the app did not end as it should. A mark lies in the user's own folder while the app runs; when the next
/// start finds it, the reason comes from our own last words, or else from Windows' log. No memory is ever written to a file.
/// </summary>
internal sealed class CrashWatch(string own, string version)
{
    private readonly string _mark = Path.Combine(own, "running"), _file = Path.Combine(own, "crash.json");

    /// <summary>What happened, until the user has read it. Null when all was well, or when nobody knows, for example after a power cut.</summary>
    public Fault? Last { get; private set; }

    /// <summary>The last run did not come to its end, for whatever reason.</summary>
    public bool FellOver { get; private set; }

    public void Begin()
    {
        try
        {
            Directory.CreateDirectory(own);
            FellOver = File.Exists(_mark);
            DateTimeOffset? lastStart = FellOver ? File.GetLastWriteTimeUtc(_mark) : null;
            File.WriteAllText(_mark, version);
            Last = Fault.Load(_file);
            // Windows' log can be slow, and nobody waits for the answer.
            if (Last is null && lastStart is { } since) Task.Run(() => AskWindows(since));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("looking back at the last time", error);
        }
    }

    private void AskWindows(DateTimeOffset since)
    {
        try
        {
            if (WindowsLog.LastCrash(Path.GetFileName(Environment.ProcessPath!), since) is not { } entry || Fault.OfWindows(entry) is not { } fault) return;
            fault.Keep(_file);
            Last = fault;
        }
        catch (Exception error)
        {
            Log.Error("asking Windows about the last time", error);
        }
    }

    /// <summary>The last words of a program that cannot go on.</summary>
    public void Fell(Exception error)
    {
        try
        {
            Fault.Of(error, version).Keep(_file);
        }
        catch (Exception other) when (other is IOException or UnauthorizedAccessException)
        {
            // Then Windows' log has to do.
        }
    }

    public void Forget()
    {
        Last = null;
        File.Delete(_file);
    }

    public void End()
    {
        try
        {
            File.Delete(_mark);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("the mark of a running app", error);
        }
    }
}
