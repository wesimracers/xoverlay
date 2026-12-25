using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Samples the stacks of threads of another process and prints a call tree and the longest bursts of work.</summary>
internal static unsafe class Profiler
{
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, int inherit, uint id);
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenThread(uint access, int inherit, uint id);
    [DllImport("kernel32")] static extern uint SuspendThread(nint thread);
    [DllImport("kernel32")] static extern uint ResumeThread(nint thread);
    [DllImport("kernel32", SetLastError = true)] static extern int GetThreadContext(nint thread, byte* context);
    [DllImport("kernel32")] static extern int GetThreadDescription(nint thread, out char* text);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint LoadLibraryW(string name);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern nint GetProcAddress(nint library, string name);
    [DllImport("kernel32")] static extern int GetThreadTimes(nint thread, out long created, out long exit, out long kernel, out long user);
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("dbghelp", CharSet = CharSet.Unicode, SetLastError = true)] static extern int SymInitializeW(nint process, string path, int invade);
    [DllImport("dbghelp")] static extern uint SymSetOptions(uint options);
    [DllImport("dbghelp", SetLastError = true)] static extern int SymFromAddrW(nint process, ulong address, out ulong displacement, byte* info);
    [DllImport("dbghelp")] static extern int StackWalk64(uint machine, nint process, nint thread, byte* frame, byte* context, nint read, nint table, nint module, nint translate);
    [DllImport("dbghelp", SetLastError = true)] static extern int SymGetLineFromAddrW64(nint process, ulong address, out uint displacement, Line* line);

    [StructLayout(LayoutKind.Sequential)] struct Line { public uint Size; public nint Key; public uint Number; public char* File; public ulong Address; }

    sealed class Watched(nint handle, string name)
    {
        public readonly nint Handle = handle;
        public readonly string Name = name;
        public readonly List<(double At, ulong[] Stack)> Samples = [];
        public readonly List<(double From, double To, int First, int Last)> Bursts = [];
        public double Since = -1, LastRun;
        public int First;
        public long Cpu;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint K32GetMappedFileNameW(nint process, ulong address, char* name, uint size);

    /// <summary>Where every thread stands right now, waiting or not. Works also while the process is ending.</summary>
    public static void Stacks(uint id, string folder, IEnumerable<uint> threads)
    {
        var process = OpenProcess(0x1FFFFF, 0, id);
        Console.WriteLine($"     process {process:X}, {Marshal.GetLastWin32Error()}");
        SymSetOptions(0x2 | 0x4 | 0x10);
        Console.WriteLine($"     symbols {SymInitializeW(process, folder, 1)}, {Marshal.GetLastWin32Error()}");
        var (walkTable, walkModule) = (GetProcAddress(LoadLibraryW("dbghelp.dll"), "SymFunctionTableAccess64"), GetProcAddress(LoadLibraryW("dbghelp.dll"), "SymGetModuleBase64"));
        var context = (byte*)NativeMemory.AlignedAlloc(1232, 64);
        var frame = stackalloc byte[264];
        var file = stackalloc char[300];
        foreach (var thread in threads)
        {
            var handle = OpenThread(0x0002 | 0x0008 | 0x0040 | 0x0800, 0, thread);
            if (handle == 0) { Console.WriteLine($"     thread {thread}: no access, {Marshal.GetLastWin32Error()}"); continue; }
            var stopped = SuspendThread(handle);
            new Span<byte>(context, 1232).Clear();
            *(uint*)(context + 0x30) = 0x10000B;
            Console.WriteLine($"     thread {thread}, suspend {(int)stopped}");
            if (GetThreadContext(handle, context) != 0)
            {
                new Span<byte>(frame, 264).Clear();
                *(ulong*)frame = *(ulong*)(context + 0xF8); *(uint*)(frame + 12) = 3;
                *(ulong*)(frame + 32) = *(ulong*)(context + 0xA0); *(uint*)(frame + 44) = 3;
                *(ulong*)(frame + 48) = *(ulong*)(context + 0x98); *(uint*)(frame + 60) = 3;
                for (var i = 0; i < 40 && StackWalk64(0x8664, process, handle, frame, context, 0, walkTable, walkModule, 0) != 0 && *(ulong*)frame != 0; i++)
                {
                    var at = *(ulong*)frame;
                    var length = K32GetMappedFileNameW(process, at, file, 300);
                    Console.WriteLine($"         {(length > 0 ? Path.GetFileName(new string(file, 0, (int)length)) : "?")}!{NameOf(process, at)}");
                }
            }
            else Console.WriteLine($"     no context, {Marshal.GetLastWin32Error()}");
            ResumeThread(handle);
        }
    }

    public static int Run(uint id, double seconds, string wanted, string file, int perMille)
    {
        timeBeginPeriod(1);
        using var output = file.Length > 0 ? new StreamWriter(file) : new StreamWriter(Console.OpenStandardOutput());
        var process = OpenProcess(0x1FFFFF, 0, id);
        var target = Process.GetProcessById((int)id);
        SymSetOptions(0x2 | 0x4 | 0x10);
        if (SymInitializeW(process, Path.GetDirectoryName(target.MainModule!.FileName)!, 1) == 0) output.WriteLine($"no symbols: {Marshal.GetLastWin32Error()}");
        var (walkTable, walkModule) = (GetProcAddress(LoadLibraryW("dbghelp.dll"), "SymFunctionTableAccess64"), GetProcAddress(LoadLibraryW("dbghelp.dll"), "SymGetModuleBase64"));
        var waits = new List<ulong>();
        foreach (var (library, name) in new[] { ("ntdll.dll", "NtWaitForSingleObject"), ("ntdll.dll", "NtWaitForMultipleObjects"), ("ntdll.dll", "NtWaitForAlertByThreadId"), ("ntdll.dll", "NtDelayExecution"), ("ntdll.dll", "NtRemoveIoCompletion"), ("ntdll.dll", "NtRemoveIoCompletionEx"), ("ntdll.dll", "NtWaitForWorkViaWorkerFactory"), ("ntdll.dll", "NtSignalAndWaitForSingleObject"), ("ntdll.dll", "NtAlpcSendWaitReceivePort"), ("win32u.dll", "NtUserMsgWaitForMultipleObjectsEx"), ("win32u.dll", "NtUserGetMessage"), ("win32u.dll", "NtUserWaitMessage") })
            if (GetProcAddress(LoadLibraryW(library), name) is not 0 and var address) waits.Add((ulong)address);
        var threads = new List<Watched>();
        foreach (ProcessThread thread in target.Threads)
        {
            var handle = OpenThread(0x0002 | 0x0008 | 0x0040 | 0x0800, 0, (uint)thread.Id);
            if (handle == 0) continue;
            var name = GetThreadDescription(handle, out var chars) >= 0 && chars != null ? new string(chars) : "";
            if (name.Length == 0) name = $"thread {thread.Id}";
            if (wanted == "*" || wanted.Split(',').Contains(name)) threads.Add(new Watched(handle, name));
        }
        output.WriteLine($"watching {string.Join(", ", threads.Select(t => t.Name))}");
        foreach (var t in threads) { GetThreadTimes(t.Handle, out _, out _, out var k, out var u); t.Cpu = k + u; }
        var raw = NativeMemory.AlignedAlloc(1232, 64);
        var context = (byte*)raw;
        var frame = stackalloc byte[264];
        var stack = new ulong[64];
        var watch = Stopwatch.StartNew();
        long samples = 0;
        var next = 0.0;
        const double every = 0.0001;
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            while (watch.Elapsed.TotalSeconds < next) Thread.SpinWait(20);
            next = watch.Elapsed.TotalSeconds + every;
            samples++;
            foreach (var t in threads)
            {
                if (SuspendThread(t.Handle) == uint.MaxValue) continue;
                new Span<byte>(context, 1232).Clear();
                *(uint*)(context + 0x30) = 0x10000B;     // CONTEXT_FULL
                var count = 0;
                var at = watch.Elapsed.TotalSeconds;
                if (GetThreadContext(t.Handle, context) != 0)
                {
                    var ip = *(ulong*)(context + 0xF8);
                    var isWaiting = false;
                    foreach (var wait in waits) if (ip >= wait && ip < wait + 0x20) isWaiting = true;
                    if (!isWaiting)
                    {
                        new Span<byte>(frame, 264).Clear();
                        // STACKFRAME64: AddrPC, AddrReturn, AddrFrame, AddrStack: ADDRESS64 { offset, segment, mode }
                        *(ulong*)frame = ip; *(uint*)(frame + 12) = 3;
                        *(ulong*)(frame + 32) = *(ulong*)(context + 0xA0); *(uint*)(frame + 44) = 3;
                        *(ulong*)(frame + 48) = *(ulong*)(context + 0x98); *(uint*)(frame + 60) = 3;
                        while (count < stack.Length && StackWalk64(0x8664, process, t.Handle, frame, context, 0, walkTable, walkModule, 0) != 0 && *(ulong*)frame != 0) stack[count++] = *(ulong*)frame;
                    }
                }
                ResumeThread(t.Handle);
                if (count > 0)
                {
                    if (t.Since < 0) (t.Since, t.First) = (at, t.Samples.Count);
                    t.LastRun = at;
                    t.Samples.Add((at, stack[..count]));
                }
                else if (t.Since >= 0)
                {
                    if (t.LastRun - t.Since > 0.0003) t.Bursts.Add((t.Since, t.LastRun, t.First, t.Samples.Count));
                    t.Since = -1;
                }
            }
        }
        output.WriteLine($"{samples} rounds in {seconds} s");
        foreach (var t in threads)
        {
            GetThreadTimes(t.Handle, out _, out _, out var k, out var u);
            output.WriteLine();
            output.WriteLine($"######## {t.Name}: {t.Samples.Count} samples running = {t.Samples.Count / (double)samples * 100:F2} % of one core; Windows says {(k + u - t.Cpu) / 1e7 / seconds * 100:F2} %");
            if (t.Samples.Count < 20) continue;
            var root = new Node("");
            var self = new Dictionary<string, int>();
            var inclusive = new Dictionary<string, int>();
            foreach (var (_, found) in t.Samples)
            {
                var node = root;
                root.Count++;
                var seen = new HashSet<string>();
                for (var i = found.Length - 1; i >= 0; i--)
                {
                    var name = NameOf(process, i == 0 ? found[i] : found[i] - 1);
                    node = node.Child(name);
                    node.Count++;
                    if (seen.Add(name)) inclusive[name] = inclusive.GetValueOrDefault(name) + 1;
                    if (i == 0) self[name] = self.GetValueOrDefault(name) + 1;
                }
            }
            output.WriteLine("--- tree");
            Print(output, root, 0, t.Samples.Count * perMille / 1000);
            output.WriteLine("--- by itself");
            foreach (var (name, count) in self.OrderByDescending(p => p.Value).Take(45)) output.WriteLine($"{count * 100.0 / t.Samples.Count,6:F2} %  {name}");
            output.WriteLine("--- with all it calls");
            foreach (var (name, count) in inclusive.OrderByDescending(p => p.Value).Take(90)) output.WriteLine($"{count * 100.0 / t.Samples.Count,6:F2} %  {name}");
            output.WriteLine("--- longest bursts");
            foreach (var burst in t.Bursts.OrderByDescending(b => b.To - b.From).Take(12))
            {
                output.WriteLine($"* {(burst.To - burst.From) * 1000:F2} ms at {burst.From:F3} s, {burst.Last - burst.First} samples");
                var part = new Node("");
                for (var s = burst.First; s < burst.Last; s++)
                {
                    var node = part;
                    part.Count++;
                    var found = t.Samples[s].Stack;
                    for (var i = found.Length - 1; i >= 0; i--) { node = node.Child(NameOf(process, i == 0 ? found[i] : found[i] - 1)); node.Count++; }
                }
                Print(output, part, 1, Math.Max(1, part.Count / 8));
            }
            var lengths = t.Bursts.Select(b => b.To - b.From).OrderBy(x => x).ToArray();
            if (lengths.Length > 0) output.WriteLine($"bursts over 0.3 ms: {lengths.Length} in {seconds:F0} s, over 1 ms: {lengths.Count(x => x > 0.001)}, over 2 ms: {lengths.Count(x => x > 0.002)}, over 5 ms: {lengths.Count(x => x > 0.005)}");
        }
        return 0;
    }

    sealed class Node(string name)
    {
        public readonly string Name = name;
        public int Count;
        public readonly Dictionary<string, Node> Children = [];
        public Node Child(string name) { if (!Children.TryGetValue(name, out var child)) Children[name] = child = new Node(name); return child; }
    }

    static void Print(TextWriter output, Node node, int depth, int least)
    {
        foreach (var child in node.Children.Values.OrderByDescending(c => c.Count))
        {
            if (child.Count < Math.Max(1, least)) continue;
            output.WriteLine($"{child.Count,6} {new string(' ', depth)}{child.Name}");
            Print(output, child, depth + 1, least);
        }
    }

    static readonly Dictionary<ulong, string> Known = [];

    static string NameOf(nint process, ulong address)
    {
        if (Known.TryGetValue(address, out var name)) return name;
        var info = stackalloc byte[88 + 1024];
        new Span<byte>(info, 88 + 1024).Clear();
        *(uint*)info = 88;
        *(uint*)(info + 80) = 512;
        name = SymFromAddrW(process, address, out _, info) != 0 ? new string((char*)(info + 84)) : address.ToString("X");
        name = name.Replace("Wsr_Core_Wsr_Core_", "C.").Replace("Wsr_Engineer_Wsr_Engineer_", "E.").Replace("wesimracers_Wsr_App_", "A.").Replace("S_P_CoreLib_", "Lib.");
        if (name.Length > 170) name = name[..170];
        return Known[address] = name;
    }
}
