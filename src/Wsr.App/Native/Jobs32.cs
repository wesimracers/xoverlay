using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Wsr.App.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct JobLimits
{
    public long TimeOfProcess, TimeOfJob;
    public uint Flags;
    public nuint SmallestSet, LargestSet;
    public uint Processes;
    public nuint Affinity;
    public uint Priority, Scheduling;
    /// <summary>Six counters of what was read and written.</summary>
    public ulong Reads, Writes, Others, BytesRead, BytesWritten, BytesOther;
    public nuint MemoryOfProcess, MemoryOfJob, MostOfProcess, MostOfJob;
}

/// <summary>
/// Holds a program and everything that it starts. When this goes, by our wish or because our own program ends, Windows ends
/// all of them: nothing foreign can stay behind and disturb a race.
/// </summary>
internal sealed partial class Job : IDisposable
{
    private nint _job;

    public unsafe Job()
    {
        const int extendedLimits = 9;
        const uint endWithJob = 0x2000, priority = 0x20, belowNormal = 0x4000;
        _job = CreateJobObject(0, null);
        var limits = new JobLimits { Flags = endWithJob | priority, Priority = belowNormal };
        if (_job == 0 || SetInformationJobObject(_job, extendedLimits, limits, (uint)sizeof(JobLimits)) == 0) throw new Win32Exception();
    }

    public void Add(nint process)
    {
        if (AssignProcessToJobObject(_job, process) == 0) throw new Win32Exception();
    }

    public void Dispose()
    {
        if (_job == 0) return;
        TerminateJobObject(_job, 1);
        CloseHandle(_job);
        _job = 0;
    }

    [LibraryImport("kernel32", EntryPoint = "CreateJobObjectW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateJobObject(nint security, string? name);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int SetInformationJobObject(nint job, int kind, in JobLimits limits, uint size);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32")]
    private static partial int TerminateJobObject(nint job, uint code);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);
}
