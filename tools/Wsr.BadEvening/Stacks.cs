using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.BadEvening;

/// <summary>What every thread of another program is doing at this moment, with names from its symbol file.</summary>
internal static unsafe partial class Stacks
{
    private const int ContextBytes = 1232, FrameBytes = 264, FlagsAt = 48, RspAt = 152, RbpAt = 160, RipAt = 248;

    [LibraryImport("kernel32")] private static partial nint OpenThread(uint rights, int inherit, uint id);
    [LibraryImport("kernel32")] private static partial uint SuspendThread(nint thread);
    [LibraryImport("kernel32")] private static partial uint ResumeThread(nint thread);
    [LibraryImport("kernel32")] private static partial int GetThreadContext(nint thread, void* context);
    [LibraryImport("kernel32")] private static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32")] private static partial int GetThreadDescription(nint thread, out char* text);
    [LibraryImport("kernel32", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string name);
    [LibraryImport("kernel32", StringMarshalling = StringMarshalling.Utf8)] private static partial nint GetProcAddress(nint module, string name);
    [LibraryImport("dbghelp", EntryPoint = "SymInitializeW", StringMarshalling = StringMarshalling.Utf16)] private static partial int SymInitialize(nint process, string? path, int invade);
    [LibraryImport("dbghelp")] private static partial int SymCleanup(nint process);
    [LibraryImport("dbghelp")] private static partial uint SymSetOptions(uint options);
    [LibraryImport("dbghelp")] private static partial int StackWalk64(uint machine, nint process, nint thread, void* frame, void* context, nint read, nint table, nint module, nint translate);
    [LibraryImport("dbghelp")] private static partial int SymFromAddr(nint process, ulong address, out ulong apart, void* symbol);
    [LibraryImport("dbghelp")] private static partial ulong SymGetModuleBase64(nint process, ulong address);

    public static string Of(Process process, string symbols)
    {
        const uint undecorated = 2, deferred = 4, rights = 0x4A, amd64 = 0x8664, full = 0x10000B;
        var text = new StringBuilder();
        SymSetOptions(undecorated | deferred);
        if (SymInitialize(process.Handle, symbols, 1) == 0) return $"no symbols: {Marshal.GetLastPInvokeError()}";
        NativeLibrary.TryLoad("dbghelp", out var help);
        var (table, module) = (NativeLibrary.GetExport(help, "SymFunctionTableAccess64"), NativeLibrary.GetExport(help, "SymGetModuleBase64"));
        var context = (byte*)NativeMemory.AlignedAlloc(ContextBytes, 16);
        var frame = (byte*)NativeMemory.AllocZeroed(FrameBytes);
        var symbol = (byte*)NativeMemory.AllocZeroed(88 + 2048);
        process.Refresh();
        foreach (ProcessThread one in process.Threads)
        {
            var thread = OpenThread(rights | 0x800, 0, (uint)one.Id);
            if (thread == 0) continue;
            GetThreadDescription(thread, out var name);
            text.AppendLine($"thread {one.Id} \"{(name == null ? "" : new string(name))}\"");
            SuspendThread(thread);
            NativeMemory.Clear(context, ContextBytes);
            *(uint*)(context + FlagsAt) = full;
            if (GetThreadContext(thread, context) != 0)
            {
                NativeMemory.Clear(frame, FrameBytes);
                Put(frame, *(ulong*)(context + RipAt));
                Put(frame + 32, *(ulong*)(context + RbpAt));
                Put(frame + 48, *(ulong*)(context + RspAt));
                for (var depth = 0; depth < 40 && StackWalk64(amd64, process.Handle, thread, frame, context, 0, table, module, 0) != 0; depth++)
                {
                    var at = *(ulong*)frame;
                    if (at == 0) break;
                    *(uint*)symbol = 88;
                    *(uint*)(symbol + 80) = 2000;
                    var found = SymFromAddr(process.Handle, at, out var apart, symbol) != 0;
                    text.AppendLine($"    {(found ? $"{Marshal.PtrToStringAnsi((nint)(symbol + 84))} + 0x{apart:x}" : $"0x{at:x}")}");
                }
            }
            ResumeThread(thread);
            CloseHandle(thread);
        }
        SymCleanup(process.Handle);
        return text.ToString();

        // ADDRESS64: offset, segment, mode (3 = flat).
        static void Put(byte* place, ulong address)
        {
            *(ulong*)place = address;
            *(uint*)(place + 12) = 3;
        }
    }
}
