using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.App.Input;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.App.Tools;
using Wsr.Core.Clips;

namespace Wsr.App.Clips;

/// <summary>
/// The program as a helper that films, started with --clip and a <see cref="ClipOrder"/>, until the app hangs up. It has a process of its own because it works with drivers of the graphics card: should one of them fall, the overlays
/// and the engineer do not notice. It opens no window and knows neither settings nor internet.
/// </summary>
internal static class ClipHelper
{
    public const string Command = "--clip";

    public static int Run(string order)
    {
        EarsHelper.EndQuietly();
        // Windows shows the pointer with an hourglass until a new program asks for messages, also over a game.
        User32.PeekMessage(out _, 0, 0, 0, 0);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var gate = new Lock();
        void Say(string word, string what)
        {
            try
            {
                lock (gate) output.WriteLine($"{word} {what.ReplaceLineEndings(" ")}");
            }
            catch (IOException)
            {
                // The app is gone, and we follow in a moment.
            }
        }
        var asked = new ConcurrentQueue<string>();
        using var isOver = new CancellationTokenSource();
        new Thread(() => Listen(asked, isOver)) { IsBackground = true, Name = "app" }.Start();
        // The first thread of this program is one of those that have to ask for messages.
        var result = 1;
        var film = new Thread(() => result = Work(ClipOrder.Parse(order), asked, Say, isOver.Token)) { Name = "film", Priority = ThreadPriority.AboveNormal };
        film.Start();
        film.Join();
        return result;
    }

    private static int Work(ClipOrder order, ConcurrentQueue<string> asked, Action<string, string> say, CancellationToken stop)
    {
        try
        {
            using var recorder = new ClipRecorder(order, say);
            Film(recorder, asked, say, stop);
            return 0;
        }
        catch (NewFilmException error)
        {
            say(ClipOrder.Again, error.Message);
        }
        catch (Exception error) when (error is ExternalException or DllNotFoundException or EntryPointNotFoundException or OutOfMemoryException)
        {
            say(ClipOrder.Wrong, error is DllNotFoundException ? "Windows has no parts for films. The editions N need the \"Media Feature Pack\" from the optional features of Windows." : error.Message);
        }
        return 1;
    }

    private static void Listen(ConcurrentQueue<string> asked, CancellationTokenSource isOver)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        while (input.ReadLine() is { } line)
            if (line.StartsWith(ClipOrder.Save + " ", StringComparison.Ordinal)) asked.Enqueue(line[(ClipOrder.Save.Length + 1)..]);
        isOver.Cancel();
    }

    /// <summary>Wakes for every picture, to the thousandth of a second. The usual clock of Windows is too coarse: the film would stutter.</summary>
    internal static void Film(ClipRecorder recorder, ConcurrentQueue<string> asked, Action<string, string> say, CancellationToken stop)
    {
        const uint highResolution = 2, allRights = 0x1F0003, longest = 1000;
        var timer = InputApi.CreateTimer(0, 0, highResolution, allRights);
        if (timer == 0) timer = InputApi.CreateTimer(0, 0, 0, allRights);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                InputApi.SetWaitableTimer(timer, -Math.Max(1, recorder.Due - CoreAudio.SoundTap.Now), 0, 0, 0, 0);
                _ = InputApi.WaitForSingleObject(timer, longest);
                recorder.Step();
                while (asked.TryDequeue(out var path))
                    if (!recorder.Save(path)) say(ClipOrder.Note, "The last one is still on its way.");
            }
        }
        finally
        {
            InputApi.CloseHandle(timer);
        }
    }
}
