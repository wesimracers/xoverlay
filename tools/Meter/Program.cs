// Throw-away measuring tool of the performance audit. Never committed.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

internal static unsafe class Program
{
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int kind, byte* buffer, int size, out int needed);
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, int inherit, uint id);
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenThread(uint access, int inherit, uint id);
    [DllImport("kernel32")] static extern int CloseHandle(nint handle);
    [DllImport("kernel32")] static extern int GetThreadDescription(nint thread, out char* text);
    [DllImport("kernel32")] static extern int GetProcessIoCounters(nint process, out Io io);
    [DllImport("kernel32")] static extern int GetProcessHandleCount(nint process, out uint count);
    [DllImport("user32")] static extern uint GetGuiResources(nint process, uint kind);
    [DllImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")] static extern int GetProcessMemoryInfo(nint process, byte* memory, uint size);
    [DllImport("kernel32")] static extern int GetProcessTimes(nint process, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32")] static extern int QueryProcessCycleTime(nint process, out ulong cycles);
    [DllImport("ntdll")] static extern int NtQueryInformationThread(nint thread, int kind, out nint value, int size, nint needed);

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32")] static extern int PostMessageW(nint window, uint message, nuint w, nint l);

    [DllImport("user32")] static extern int IsWindowVisible(nint window);
    [DllImport("user32")] static extern int ShowWindow(nint window, int how);

    /// <summary>From the click to the window, and what the start costs.</summary>
    static int StartTime(string exe, string folder, int times)
    {
        for (var i = 0; i < times; i++)
        {
            var from = Stopwatch.GetTimestamp();
            using var process = Process.Start(new ProcessStartInfo(exe, ["--data", folder, "--no-sound"]) { UseShellExecute = false })!;
            var begun = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            nint found = 0;
            for (var isThere = false; !isThere && Stopwatch.GetElapsedTime(from).TotalSeconds < 20;)
            {
                found = 0;
                while (!isThere && (found = FindWindowEx(0, found, "wesimracers.window", null)) != 0)
                {
                    GetWindowThreadProcessId(found, out var owner);
                    isThere = owner == process.Id && IsWindowVisible(found) != 0;
                }
                Thread.SpinWait(500);
            }
            var shown = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            Thread.Sleep(3000);
            process.Refresh();
            Console.WriteLine($"   start {i + 1}: process there after {begun:F0} ms, window after {shown:F0} ms; processor time in the first 3 s {process.TotalProcessorTime.TotalMilliseconds:F0} ms, private {process.PrivateMemorySize64 / 1048576.0:F1} MB");
            while ((found = FindWindowEx(0, found, "wesimracers.host", null)) != 0)
            {
                GetWindowThreadProcessId(found, out var owner);
                if (owner == process.Id) PostMessageW(found, 0x8000 + 4, 0, 0);
            }
            from = Stopwatch.GetTimestamp();
            if (!process.WaitForExit(1200))
            {
                Console.WriteLine($"   still there: {string.Join(", ", (Threads((uint)process.Id, out _) ?? []).Select(t => $"thread {t.Id} state {t.State} reason {t.Reason} switches {t.Switches}"))}");
                try { Profiler.Stacks((uint)process.Id, Path.GetDirectoryName(Path.GetFullPath(exe))!, (Threads((uint)process.Id, out _) ?? []).Select(t => (uint)t.Id)); } catch (Exception error) { Console.WriteLine($"   no stacks: {error.Message}"); }
            }
            if (!process.WaitForExit(15000)) { Console.WriteLine("   it did not end"); process.Kill(); }
            else Console.WriteLine($"   ended after {Stopwatch.GetElapsedTime(from).TotalMilliseconds:F0} ms");
        }
        return 0;
    }

    static nint WindowOf(uint process, string kind)
    {
        nint found = 0;
        while ((found = FindWindowEx(0, found, kind, null)) != 0)
        {
            GetWindowThreadProcessId(found, out var owner);
            if (owner == process) return found;
        }
        return 0;
    }

    /// <summary>Opens the settings window and closes it again, many times.</summary>
    static int OpenAndClose(uint process, int times)
    {
        var host = WindowOf(process, "wesimracers.host");
        var failed = 0;
        for (var i = 0; i < times; i++)
        {
            PostMessageW(host, 0x8000 + 3, 0, 0);
            nint window = 0;
            for (var wait = 0; wait < 200 && (window = WindowOf(process, "wesimracers.window")) == 0; wait++) Thread.Sleep(10);
            if (window == 0) { failed++; continue; }
            Thread.Sleep(120);
            PostMessageW(window, 0x10, 0, 0);
            for (var wait = 0; wait < 200 && WindowOf(process, "wesimracers.window") != 0; wait++) Thread.Sleep(10);
        }
        Console.WriteLine($"   opened and closed {times} times, failed {failed}");
        return 0;
    }

    /// <summary>A game that leaves the processor no pause: so many threads of ordinary priority.</summary>
    static int Burn(int threads, double seconds)
    {
        var watch = Stopwatch.StartNew();
        var all = Enumerable.Range(0, threads).Select(_ => new Thread(() => { var x = 1.0; while (watch.Elapsed.TotalSeconds < seconds) for (var i = 0; i < 200000; i++) x = Math.Sqrt(x + i); })).ToList();
        all.ForEach(t => t.Start());
        all.ForEach(t => t.Join());
        return 0;
    }

    static double _x;
    static void Work(long rounds) { var x = 1.0; for (long i = 0; i < rounds; i++) x = Math.Sqrt(x + i); _x = x; }

    /// <summary>A heavy game: sixty pictures per second, for each of them so many threads work so long, and the picture is there when the last one is done.</summary>
    static int Game(int threads, double milliseconds, double seconds, string label)
    {
        timeBeginPeriod(1);
        Work(3_000_000);
        var from = Stopwatch.GetTimestamp();
        Work(30_000_000);
        var rounds = (long)(30_000_000 * milliseconds / Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        var (go, done) = (new SemaphoreSlim(0), new CountdownEvent(threads - 1));
        var over = false;
        var helpers = Enumerable.Range(1, threads - 1).Select(_ => new Thread(() => { while (true) { go.Wait(); if (over) return; Work(rounds); done.Signal(); } }) { IsBackground = true }).ToList();
        helpers.ForEach(t => t.Start());
        var took = new List<double>((int)(seconds * 61));
        var watch = Stopwatch.StartNew();
        for (var i = 0; watch.Elapsed.TotalSeconds < seconds; i++)
        {
            while (watch.Elapsed.TotalSeconds * 60 < i) if ((i / 60.0) - watch.Elapsed.TotalSeconds > 0.002) Thread.Sleep(1); else Thread.SpinWait(50);
            var began = Stopwatch.GetTimestamp();
            done.Reset();
            go.Release(threads - 1);
            Work(rounds);
            done.Wait();
            took.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        over = true;
        go.Release(threads - 1);
        took.RemoveRange(0, Math.Min(60, took.Count));
        var sorted = took.Order().ToArray();
        double At(double share) => sorted[(int)Math.Min(sorted.Length - 1, sorted.Length * share)];
        Console.WriteLine($"   game {label,-34} {threads} threads, {milliseconds} ms: {sorted.Length} pictures, middle {At(0.5):F1}, 90 % {At(0.9):F1}, 99 % {At(0.99):F1}, 99.9 % {At(0.999):F1}, worst {sorted[^1]:F1} ms; later than the middle by 4 ms: {took.Count(t => t > At(0.5) + 4) * 1000.0 / took.Count:F1} of 1000, by 10 ms: {took.Count(t => t > At(0.5) + 10) * 1000.0 / took.Count:F1}");
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct MouseIn { public int Type, Pad; public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint count, MouseIn* inputs, int size);
    [DllImport("user32")] static extern int GetCursorPos(out Spot at);
    record struct Spot(int X, int Y);
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);

    [DllImport("user32")] static extern int SetCursorPos(int x, int y);

    /// <summary>A hand that moves a quick mouse, a thousand reports per second, over the middle of the screen.</summary>
    static int Wiggle(double seconds)
    {
        timeBeginPeriod(1);
        var watch = Stopwatch.StartNew();
        SetCursorPos(960, 500);
        for (var i = 0; watch.Elapsed.TotalSeconds < seconds; i++)
        {
            while (watch.Elapsed.TotalMilliseconds < i) Thread.SpinWait(50);
            var (dx, dy) = ((int)Math.Round(6 * Math.Cos(i / 60.0)), (int)Math.Round(4 * Math.Sin(i / 60.0)));
            var input = new MouseIn { Type = 0, X = dx, Y = dy, Flags = 1 };
            SendInput(1, &input, sizeof(MouseIn));
        }
        return 0;
    }

    /// <summary>How long until the pointer has moved: Windows waits for every hook before.</summary>
    static int Mouse(double seconds, string label)
    {
        timeBeginPeriod(1);
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
        var took = new List<double>();
        var watch = Stopwatch.StartNew();
        var way = 3;
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            way = -way;
            GetCursorPos(out var before);
            var input = new MouseIn { Type = 0, X = way, Y = 0, Flags = 1 };
            var from = Stopwatch.GetTimestamp();
            if (SendInput(1, &input, sizeof(MouseIn)) != 1) { Console.WriteLine($"SendInput refused {Marshal.GetLastWin32Error()}"); return 1; }
            var now = before;
            while (now == before && Stopwatch.GetElapsedTime(from).TotalMilliseconds < 1000) GetCursorPos(out now);
            took.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            Thread.Sleep(2);
        }
        took.Sort();
        Console.WriteLine($"   mouse {label}: {took.Count} moves, middle {took[took.Count / 2]:F3} ms, 99 % within {took[took.Count * 99 / 100]:F2}, 99.9 % {took[(int)(took.Count * 0.999)]:F2}, worst {took[^1]:F1} ms, over 5 ms: {took.Count(t => t > 5)}, over 20 ms: {took.Count(t => t > 20)}");
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Io { public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes; }

    record struct ThreadTimes(uint Id, long Kernel, long User, uint Switches, int Priority, int State, int Reason);

    static byte* _buffer = (byte*)NativeMemory.Alloc(8 << 20);

    // SYSTEM_PROCESS_INFORMATION, 64 bit
    static List<ThreadTimes>? Threads(uint process, out uint faults)
    {
        faults = 0;
        if (NtQuerySystemInformation(5, _buffer, 8 << 20, out _) != 0) return null;
        for (var at = _buffer; ;)
        {
            var next = *(uint*)at;
            var count = *(uint*)(at + 4);
            var id = *(long*)(at + 0x50);
            if (id == process)
            {
                faults = *(uint*)(at + 0x80);
                var list = new List<ThreadTimes>();
                for (var i = 0; i < count; i++)
                {
                    var t = at + 0x100 + (i * 0x50);
                    // Kernel, User, Create : long; WaitTime: uint; StartAddress; ClientId(2); Priority, BasePriority; ContextSwitches; State; WaitReason
                    list.Add(new((uint)*(long*)(t + 0x30), *(long*)t, *(long*)(t + 8), *(uint*)(t + 0x40), *(int*)(t + 0x38), *(int*)(t + 0x44), *(int*)(t + 0x48)));
                }
                return list;
            }
            if (next == 0) return null;
            at += next;
        }
    }

    static readonly Dictionary<uint, string> Names = [];

    static string NameOf(uint thread)
    {
        if (Names.TryGetValue(thread, out var name) && name.Length > 0 && !name.StartsWith('@')) return name;
        var handle = OpenThread(0x0800, 0, thread);
        if (handle == 0) return Names[thread] = "@gone";
        var text = "";
        if (GetThreadDescription(handle, out var chars) >= 0 && chars != null) text = new string(chars);
        if (text.Length == 0)
        {
            var full = OpenThread(0x0040, 0, thread);
            if (full != 0 && NtQueryInformationThread(full, 9, out var start, sizeof(nint), 0) == 0) text = "@" + ModuleOf(start);
            CloseHandle(full);
        }
        CloseHandle(handle);
        return Names[thread] = text;
    }

    static Process _target = null!;

    static string ModuleOf(nint address)
    {
        try
        {
            foreach (ProcessModule module in _target.Modules)
                if (address >= module.BaseAddress && address < module.BaseAddress + module.ModuleMemorySize) return $"{module.ModuleName}+{address - module.BaseAddress:X}";
        }
        catch (Exception) { }
        return address.ToString("X");
    }

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args[0] == "profile") return Profiler.Run(uint.Parse(args[1]), double.Parse(args[2]), args[3], args.Length > 4 ? args[4] : "", args.Length > 5 ? int.Parse(args[5]) : 40);
        if (args[0] == "quit")
        {
            // The host window of this process gets the message with which a newer version ends an older one: WM_APP + 4.
            nint found = 0;
            while ((found = FindWindowEx(0, found, "wesimracers.host", null)) != 0)
            {
                GetWindowThreadProcessId(found, out var owner);
                if (owner == uint.Parse(args[1])) { PostMessageW(found, 0x8000 + 4, 0, 0); return 0; }
            }
            return 1;
        }
        if (args[0] == "hog") return HeavyGame.Hog(args[1], double.Parse(args[2]));
        if (args[0] == "quantum") return HeavyGame.Quantum(int.Parse(args[1]));
        if (args[0] == "openclose") return OpenAndClose(uint.Parse(args[1]), int.Parse(args[2]));
        if (args[0] == "minimize")
        {
            nint found = 0;
            while ((found = FindWindowEx(0, found, "wesimracers.window", null)) != 0)
            {
                GetWindowThreadProcessId(found, out var owner);
                if (owner == uint.Parse(args[1])) return ShowWindow(found, 6);
            }
            return 1;
        }
        if (args[0] == "start") return StartTime(args[1], args[2], int.Parse(args[3]));
        if (args[0] == "wiggle") return Wiggle(double.Parse(args[1]));
        if (args[0] == "burn") return Burn(int.Parse(args[1]), double.Parse(args[2]));
        if (args[0] == "web") return Viewer.Web(args[1], double.Parse(args[2]));
        if (args[0] == "game") return HeavyGame.Run(int.Parse(args[1]), double.Parse(args[2]), double.Parse(args[3]), args[4], args.Length > 5 ? int.Parse(args[5]) : 0);
        if (args[0] == "mouse") return Mouse(double.Parse(args[1]), args[2]);
        // meter <pid> <seconds> <label> [every]
        var id = uint.Parse(args[0]);
        var seconds = double.Parse(args[1]);
        var label = args[2];
        var detail = args.Length > 3 && args[3] == "detail";
        _target = Process.GetProcessById((int)id);
        var handle = OpenProcess(0x0400 | 0x1000 | 0x0010, 0, id);
        if (handle == 0) { Console.WriteLine("cannot open"); return 1; }
        var first = Sample(id, handle);
        var last = first;
        var cyclesBefore = CyclesOf(first.Threads!);
        double worstSecond = 0;
        var watch = Stopwatch.StartNew();
        var line = 0;
        var peakPrivate = 0.0;
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(1000);
            var now = Sample(id, handle);
            if (now.Threads is null) { Console.WriteLine($"{label}: process has ended"); return 1; }
            var share = (now.Cpu - last.Cpu) / 1e4 / (now.At - last.At);
            worstSecond = Math.Max(worstSecond, share);
            peakPrivate = Math.Max(peakPrivate, now.PrivateMb);
            if (detail && ++line % 10 == 0) Console.WriteLine($"{label} {watch.Elapsed.TotalSeconds,5:F0}s: {share * 1000,7:F2} ms/s, private {now.PrivateMb:F1} MB, private ws {now.PrivateWsMb:F1} MB, ws {now.WsMb:F1} MB, {now.Threads!.Count} threads, {now.Handles} handles, gdi {now.Gdi} user {now.User}, wrote {(now.Io.WriteBytes - last.Io.WriteBytes) / 1024.0:F1} KB in {now.Io.Writes - last.Io.Writes}");
            last = now;
        }
        var time = last.At - first.At;       // milliseconds
        var cpu = (last.Cpu - first.Cpu) / 1e4 / time * 1000;
        Console.WriteLine($"== {label}: {cpu:F2} ms/s = {cpu / 10 / Environment.ProcessorCount:F3} % of {Environment.ProcessorCount} cores; worst second {worstSecond * 1000:F1} ms; cycles {(last.Cycles - first.Cycles) / time / 1000:F2} M/s; private {last.PrivateMb:F1} (peak {peakPrivate:F1}) MB, private ws {last.PrivateWsMb:F1} MB, ws {last.WsMb:F1} MB; {last.Threads!.Count} threads, {last.Handles} handles, gdi {last.Gdi} user {last.User}; writes {(last.Io.WriteBytes - first.Io.WriteBytes) / 1024.0 / time * 1000:F2} KB/s in {(last.Io.Writes - first.Io.Writes) / time * 1000:F2}/s; reads {(last.Io.Reads - first.Io.Reads) / time * 1000:F2}/s; others {(last.Io.Others - first.Io.Others) / time * 1000:F2}/s; faults {(last.Faults - first.Faults) / time * 1000:F1}/s");
        var before = first.Threads!.ToDictionary(t => t.Id);
        var cyclesAfter = CyclesOf(last.Threads);
        foreach (var t in last.Threads.OrderByDescending(t => t.Kernel + t.User - (before.TryGetValue(t.Id, out var b) ? b.Kernel + b.User : 0)))
        {
            before.TryGetValue(t.Id, out var b);
            var (kernel, user, switches) = ((t.Kernel - b.Kernel) / 1e4 / time * 1000, (t.User - b.User) / 1e4 / time * 1000, (t.Switches - b.Switches) / time * 1000);
            var mega = (cyclesAfter.GetValueOrDefault(t.Id) - (double)cyclesBefore.GetValueOrDefault(t.Id)) / time / 1000;
            if (kernel + user > 0.001 || switches > 0.05) Console.WriteLine($"   {NameOf(t.Id),-32} user {user,7:F3} kernel {kernel,7:F3} ms/s  {mega,7:F2} Mcycles/s  switches {switches,7:F1}/s  prio {t.Priority}");
            else Console.WriteLine($"   {NameOf(t.Id),-32} asleep  prio {t.Priority}");
        }
        return 0;
    }

    [DllImport("kernel32")] static extern int QueryThreadCycleTime(nint thread, out ulong cycles);

    static Dictionary<uint, ulong> CyclesOf(List<ThreadTimes> threads)
    {
        var all = new Dictionary<uint, ulong>();
        foreach (var thread in threads)
        {
            var handle = OpenThread(0x0800, 0, thread.Id);
            if (handle == 0) continue;
            if (QueryThreadCycleTime(handle, out var cycles) != 0) all[thread.Id] = cycles;
            CloseHandle(handle);
        }
        return all;
    }

    record Reading(double At, long Cpu, ulong Cycles, List<ThreadTimes>? Threads, uint Faults, Io Io, uint Handles, uint Gdi, uint User, double PrivateMb, double PrivateWsMb, double WsMb);

    static Reading Sample(uint id, nint handle)
    {
        var threads = Threads(id, out var faults);
        GetProcessTimes(handle, out _, out _, out var kernel, out var user);
        QueryProcessCycleTime(handle, out var cycles);
        GetProcessIoCounters(handle, out var io);
        GetProcessHandleCount(handle, out var handles);
        var memory = stackalloc byte[96];
        new Span<byte>(memory, 96).Clear();
        *(uint*)memory = 96;
        GetProcessMemoryInfo(handle, memory, 96);
        // cb, faults, peak ws, ws, quota x4, pagefile, peak pagefile, private usage, private ws, shared commit
        var m = (ulong*)(memory + 8);
        return new(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, kernel + user, cycles, threads, faults, io, handles, GetGuiResources(handle, 0), GetGuiResources(handle, 1), m[8] / 1048576.0, m[9] / 1048576.0, m[1] / 1048576.0);
    }
}
