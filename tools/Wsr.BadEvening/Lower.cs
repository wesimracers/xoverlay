using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Starts a program with the rights that it has at home, where the driver is no administrator until Windows asks him: this tool itself has all rights.</summary>
internal static class Lower
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Label { public nint Sid; public uint Attributes; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2;
        public nint Reserved3, In, Out, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public int Id, ThreadId; }

    [DllImport("advapi32", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32", SetLastError = true)] private static extern bool CreateRestrictedToken(nint token, uint flags, uint disables, nint disabled, uint deletes, nint deleted, uint restricts, nint restricted, out nint fresh);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool ConvertStringSidToSidW(string text, out nint sid);
    [DllImport("advapi32", SetLastError = true)] private static extern int GetLengthSid(nint sid);
    [DllImport("advapi32", SetLastError = true)] private static extern bool SetTokenInformation(nint token, int kind, ref Label label, int size);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CreateProcessAsUserW(nint token, string? program, StringBuilder command, nint processRights, nint threadRights, bool inherits, uint flags, nint surroundings, string? folder, ref StartupInfo start, out ProcessInfo info);

    public static Process Start(string program, params string[] args)
    {
        const uint duplicate = 2, assign = 1, query = 8, change = 0x80, asUserAccountControlDoes = 4;
        const int integrity = 25;
        const uint isLevel = 0x20;
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, duplicate | assign | query | change, out var mine)) throw new InvalidOperationException($"OpenProcessToken {Marshal.GetLastWin32Error()}");
        if (!CreateRestrictedToken(mine, asUserAccountControlDoes, 0, 0, 0, 0, 0, 0, out var his)) throw new InvalidOperationException($"CreateRestrictedToken {Marshal.GetLastWin32Error()}");
        ConvertStringSidToSidW("S-1-16-8192", out var medium);
        var label = new Label { Sid = medium, Attributes = isLevel };
        if (!SetTokenInformation(his, integrity, ref label, Marshal.SizeOf<Label>() + GetLengthSid(medium))) throw new InvalidOperationException($"SetTokenInformation {Marshal.GetLastWin32Error()}");
        var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var command = new StringBuilder($"\"{program}\" {string.Join(' ', args.Select(arg => $"\"{arg}\""))}");
        if (!CreateProcessAsUserW(his, null, command, 0, 0, false, 0, 0, null, ref start, out var info)) throw new InvalidOperationException($"CreateProcessAsUser {Marshal.GetLastWin32Error()}");
        return Process.GetProcessById(info.Id);
    }
}
