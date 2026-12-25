using System.Diagnostics;

internal static class Viewer
{
    /// <summary>OBS and a tablet: opens the live connections of these pages and reads what comes.</summary>
    public static int Web(string pages, double seconds)
    {
        long letters = 0, bytes = 0;
        var watch = Stopwatch.StartNew();
        var all = pages.Split(';').Select(page => Task.Run(async () =>
        {
            using var socket = new System.Net.WebSockets.ClientWebSocket();
            socket.Options.SetRequestHeader("Origin", "http://127.0.0.1:8765");
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:8765/{page}/live"), default);
            var buffer = new byte[1 << 20];
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                var got = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), default);
                Interlocked.Add(ref bytes, got.Count);
                if (got.EndOfMessage) Interlocked.Increment(ref letters);
            }
        })).ToArray();
        try { Task.WaitAll(all); } catch (Exception error) { Console.WriteLine($"   pages: {error.InnerException?.Message ?? error.Message}"); }
        Console.WriteLine($"   pages: {letters / seconds:F1} letters per second, {bytes / 1024.0 / seconds:F1} KB/s");
        return 0;
    }
}
