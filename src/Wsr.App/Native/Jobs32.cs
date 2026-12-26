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
    /// <summary>Behind whoever is at the ordinary place, and behind everybody.</summary>
    public const uint BelowNormal = 0x4000, Idle = 0x40;
    /// <summary>The ordinary place.</summary>
    public const uint Normal = 0x20;
    private nint _job;

    public Job(uint priority = BelowNormal)
    {
        _job = CreateJobObject(0, null);
        if (_job == 0 || !Rank(priority)) throw new Win32Exception();
    }

    /// <summary>The place of everything in it when others want the processor too.</summary>
    public unsafe bool Rank(uint priority)
    {
        const int extendedLimits = 9;
        const uint endWithJob = 0x2000, withPriority = 0x20;
        return SetInformationJobObject(_job, extendedLimits, new JobLimits { Flags = endWithJob | withPriority, Priority = priority }, (uint)sizeof(JobLimits)) != 0;
    }

    public void Add(nint process)
    {
        const uint moment = 2000;
        // if (AssignProcessToJobObject(_job, process) == 0) throw new Win32Exception();  // 261226-110601 CLA
        if (AssignProcessToJobObject(_job, process) != 0) return;  // 261226-110601 CLA
        var reason = Marshal.GetLastPInvokeError();
        // One that has said what it had to say and is about to go gets a "no" from Windows too, a little before it counts as gone. There is nothing left to hold.
        if (Kernel32.WaitForSingleObject(process, moment) != 0) throw new Win32Exception(reason);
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
