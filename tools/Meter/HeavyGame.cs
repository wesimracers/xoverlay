using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// A heavy game: sixty pictures per second, for each of them so many threads work so long, and the picture is there when the last one is done.
/// For every picture it knows how long a thread of it stood still although it wanted to work (by the cycles it got), and how much each thread of
/// our app has used in the same moment. A neighbour on the same real machine, who takes time from all of us, does not count as standing still.
/// </summary>
internal static unsafe class HeavyGame
{
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32")] static extern int QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32")] static extern nint GetCurrentThread();
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenThread(uint access, int inherit, uint id);
    [DllImport("kernel32")] static extern int GetThreadDescription(nint thread, out char* text);

    static double _x;
    static void Work(long rounds) { var x = 1.0; for (long i = 0; i < rounds; i++) x = Math.Sqrt(x + i); _x = x; }
    static ulong Mine() { QueryThreadCycleTime(GetCurrentThread(), out var cycles); return cycles; }

    sealed class Ours(string name, nint handle, int pictures)
    {
        public readonly string Name = name;
        public readonly nint Handle = handle;
        public ulong Before;
        public readonly float[] Used = new float[pictures];
    }

    [DllImport("kernel32")] static extern int SetThreadPriorityBoost(nint thread, int never);
    [DllImport("kernel32")] static extern int SetThreadInformation(nint thread, int kind, uint* information, uint size);
    [DllImport("ntdll")] static extern int NtSetSystemInformation(int kind, int* information, int size);

    /// <summary>One thread that has a lot to do: for a second, then a second of rest, and so on.</summary>
    public static int Hog(string how, double seconds)
    {
        var watch = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            if (how.Contains("noboost")) SetThreadPriorityBoost(GetCurrentThread(), 1);
            if (how.Contains("eco")) { var wish = stackalloc uint[] { 1, 1, 1 }; SetThreadInformation(GetCurrentThread(), 3, wish, 12); }
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                var began = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(began).TotalSeconds < 1)
                {
                    Work(150_000);
                    if (how.Contains("yields")) Thread.Yield();
                }
                Thread.Sleep(1000);
            }
        }) { Priority = how.Contains("lowest") ? ThreadPriority.Lowest : how.Contains("below") ? ThreadPriority.BelowNormal : ThreadPriority.Normal };
        thread.Start();
        thread.Join();
        return 0;
    }

    /// <summary>How long a thread may stay on a core: 38 is what a Windows for people has, 2 what this one had.</summary>
    public static int Quantum(int separation)
    {
        var status = NtSetSystemInformation(39, &separation, 4);
        Console.WriteLine($"   priority separation {separation}: {status:X}");
        return 0;
    }

    public static int Run(int threads, double milliseconds, double seconds, string label, int app)
    {
        timeBeginPeriod(1);
        Work(3_000_000);
        // How many cycles a millisecond has, and how much work fits into one: the best of many short looks.
        double perMs = 0, roundsPerMs = 0;
        for (var i = 0; i < 40; i++)
        {
            var (from, cycles) = (Stopwatch.GetTimestamp(), Mine());
            Work(1_000_000);
            var (wall, used) = (Stopwatch.GetElapsedTime(from).TotalMilliseconds, Mine() - cycles);
            perMs = Math.Max(perMs, used / wall);
            roundsPerMs = Math.Max(roundsPerMs, 1_000_000 / (used / perMs));
        }
        var rounds = (long)(roundsPerMs * milliseconds);
        var most = (int)(seconds * 60) + 10;
        var ours = new List<Ours>();
        if (app > 0)
            foreach (ProcessThread thread in Process.GetProcessById(app).Threads)
            {
                var handle = OpenThread(0x0800 | 0x0040, 0, (uint)thread.Id);
                if (handle == 0) continue;
                var name = GetThreadDescription(handle, out var chars) >= 0 && chars != null ? new string(chars) : "";
                ours.Add(new Ours(name.Length > 0 ? name : $"thread {thread.Id}", handle, most));
            }
        var (go, done) = (new SemaphoreSlim(0), new CountdownEvent(threads - 1));
        var over = false;
        long began = 0;
        var lost = new double[threads];
        var helpers = Enumerable.Range(1, threads - 1).Select(which => new Thread(() =>
        {
            while (true)
            {
                go.Wait();
                if (over) return;
                One(which);
                done.Signal();
            }
        }) { IsBackground = true }).ToList();
        void One(int which)
        {
            var cycles = Mine();
            Work(rounds);
            lost[which] = Stopwatch.GetElapsedTime(Volatile.Read(ref began)).TotalMilliseconds - ((Mine() - cycles) / perMs);
        }
        helpers.ForEach(t => t.Start());
        var (took, stood) = (new List<double>(most), new List<double>(most));
        var watch = Stopwatch.StartNew();
        var picture = 0;
        for (var i = 0; watch.Elapsed.TotalSeconds < seconds && picture < most; i++)
        {
            while (watch.Elapsed.TotalSeconds * 60 < i) if ((i / 60.0) - watch.Elapsed.TotalSeconds > 0.002) Thread.Sleep(1); else Thread.SpinWait(50);
            foreach (var one in ours) QueryThreadCycleTime(one.Handle, out one.Before);
            done.Reset();
            Volatile.Write(ref began, Stopwatch.GetTimestamp());
            go.Release(threads - 1);
            One(0);
            done.Wait();
            took.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            stood.Add(lost.Max());
            foreach (var one in ours) { QueryThreadCycleTime(one.Handle, out var now); one.Used[picture] = (float)((now - one.Before) / perMs); }
            picture++;
        }
        over = true;
        go.Release(threads - 1);
        const int start = 60;
        var (times, still) = (took.Skip(start).Order().ToArray(), stood.Skip(start).Order().ToArray());
        double At(double[] of, double share) => of[(int)Math.Min(of.Length - 1, of.Length * share)];
        string Over(double[] of, double limit) => $"{of.Count(t => t > limit) * 1000.0 / of.Length:F1}";
        Console.WriteLine($"   game {label,-20} {threads} x {milliseconds} ms: {times.Length} pictures, middle {At(times, 0.5):F1}, 99 % {At(times, 0.99):F1}, worst {times[^1]:F1} ms; stood still middle {At(still, 0.5):F2}, 90 % {At(still, 0.9):F2}, 99 % {At(still, 0.99):F2}, 99.9 % {At(still, 0.999):F2}, worst {still[^1]:F1} ms, of 1000 over 1: {Over(still, 1)}, over 2: {Over(still, 2)}, over 4: {Over(still, 4)}, over 10: {Over(still, 10)}");
        foreach (var one in ours)
        {
            var used = one.Used.Take(picture).Skip(start).ToArray();
            if (used.Max() < 0.05) continue;
            Console.WriteLine($"        {one.Name,-16} {used.Sum() / watch.Elapsed.TotalSeconds:F2} ms/s inside pictures, worst {used.Max():F2} ms, of 1000 over 0.5: {Of(used, 0.5f)}, over 1: {Of(used, 1)}, over 2: {Of(used, 2)}, over 4: {Of(used, 4)}, over 10: {Of(used, 10)}; the pictures with the longest stop: {string.Join(", ", stood.Select((ms, at) => (ms, at)).Skip(start).OrderByDescending(p => p.ms).Take(6).Select(p => $"{p.ms:F1} ms with {one.Used[p.at]:F2}"))}");
        }
        return 0;
        static string Of(float[] of, float limit) => $"{of.Count(t => t > limit) * 1000.0 / of.Length:F1}";
    }
}
