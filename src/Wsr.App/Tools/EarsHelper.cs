using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.App.Native;
using Wsr.Engineer.Ears;

namespace Wsr.App.Tools;

/// <summary>
/// The program as a helper that hears, started with --ears in the folder of the files: sound comes in, text goes out, one question after
/// the other, until the app hangs up. It opens no window, writes no file and knows neither settings nor internet.
/// </summary>
internal static partial class EarsHelper
{
    public const string Command = "--ears";
    private const int Threads = 2;

    public static int Run()
    {
        EndQuietly();
        // Windows shows the pointer with an hourglass until a new program asks for messages, also over a game.
        User32.PeekMessage(out _, 0, 0, 0, 0);
        YieldMemory();
        var folder = Environment.CurrentDirectory;
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        IReadOnlyList<FileStream> held;
        IRecogniser ears;
        try
        {
            var isFormer = File.Exists(Path.Combine(folder, EarsParts.Engine));
            held = EarsParts.Hold(folder, (isFormer ? EarsParts.Former : EarsParts.All).SelectMany(download => download.Kept), out var wrong);
            if (wrong.Length > 0)
            {
                EarsLine.Write(output, EarsLine.Damaged, Encoding.UTF8.GetBytes(wrong));
                return 1;
            }
            ears = isFormer ? new Sherpa(folder, Threads) : new WordWriter(new Onnx(folder, Threads), File.ReadLines(Path.Combine(folder, EarsParts.Vocabulary)));
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or EntryPointNotFoundException or IOException or UnauthorizedAccessException)
        {
            EarsLine.Write(output, EarsLine.Broken, Encoding.UTF8.GetBytes(error.Message));
            return 1;
        }
        EarsLine.Write(output, EarsLine.Ready, []);
        while (EarsLine.Read(input) is { Kind: EarsLine.Sound, Content: var question })
        {
            var (language, sound) = (Encoding.ASCII.GetString(question.AsSpan(0, 2)), SamplesOf(question.AsSpan(2)));
            var heard = Noise.PartsOf(sound).Select(part => ears.Hear(sound.AsSpan(part), language)).ToArray();
            var other = heard.Any(part => part.Other.Length > 0) ? string.Join(' ', heard.Select(part => part.Other.Length > 0 ? part.Other : part.Text)) : "";
            EarsLine.Write(output, EarsLine.Text, EarsLine.Pack(Noise.CertaintyOf([.. heard.SelectMany(part => part.Likely)]), string.Join(' ', heard.Select(part => part.Text)), other));
        }
        GC.KeepAlive(held);
        return 0;
    }

    private static float[] SamplesOf(ReadOnlySpan<byte> pcm)
    {
        var sound = MemoryMarshal.Cast<byte, short>(pcm);
        var samples = new float[sound.Length];
        for (var i = 0; i < samples.Length; i++) samples[i] = sound[i] / 32768f;
        return samples;
    }

    /// <summary>Should it fall over, it is simply gone: no window of Windows over the game, no picture of our memory on the drive or on its way to Microsoft.</summary>
    // private static void EndQuietly()  // 261226-110601 CLA
    internal static void EndQuietly()  // 261226-110601 CLA
    {
        const uint noQuestions = 1 | 2, withoutOurMemory = 1, withoutWindow = 0x20;
        SetErrorMode(noQuestions);
        Kernel32.WerSetFlags(withoutOurMemory | withoutWindow);
    }

    /// <summary>When memory gets short, Windows takes it from us first and not from the game. Then the next answer takes a moment longer.</summary>
    private static unsafe void YieldMemory()
    {
        const int memoryPriority = 0;
        var low = 2u;
        SetProcessInformation(Kernel32.GetCurrentProcess(), memoryPriority, &low, sizeof(uint));
    }

    [LibraryImport("kernel32")]
    private static partial uint SetErrorMode(uint mode);

    [LibraryImport("kernel32")]
    private static unsafe partial int SetProcessInformation(nint process, int kind, void* information, uint size);
}
