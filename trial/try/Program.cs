using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Wsr.App.Native;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
var (folder, clips, threads, nth) = (args[0], args[1], int.Parse(args[2]), int.Parse(args[3]));
double Mem(string k) => File.ReadLines("/proc/self/status").First(l => l.StartsWith(k)).Split(' ', StringSplitOptions.RemoveEmptyEntries)[1] is var s ? double.Parse(s.Split('\t')[^1]) / 1024 : 0;
var clock = Stopwatch.StartNew();
var model = new Onnx(folder, threads);
var writer = new WordWriter(model, File.ReadLines(Path.Combine(folder, "vocab.txt")));
Console.WriteLine($"loaded in {clock.Elapsed.TotalSeconds:0.0} s, {Mem("VmRSS"):0} MB");
using var output = args.Length > 4 ? new StreamWriter(args[4]) { AutoFlush = true } : null;
var i = 0;
if (clips.EndsWith(".tsv", StringComparison.Ordinal))
{
    var all = File.ReadAllBytes(Path.ChangeExtension(clips, ".raw"));
    foreach (var row in File.ReadLines(clips).Select(line => line.Split('\t')))
    {
        if (i++ % nth != 0) continue;
        var pcm = all.AsSpan(int.Parse(row[1]) * 2, int.Parse(row[2]) * 2);
        var sound = MemoryMarshal.Cast<byte, short>(pcm).ToArray().Select(s => s / 32768f).ToArray();
        clock.Restart();
        var (text, likely, other) = Noise.MayBeSpeech(pcm) ? writer.Hear(sound, row[3][..2]) : ("(gate)", [], "");
        output!.WriteLine($"{{\"id\":{JsonSerializer.Serialize(row[0])},\"lang\":\"{row[3]}\",\"label\":{JsonSerializer.Serialize(row[4])},\"kind\":\"{row[5]}\",\"heard\":{JsonSerializer.Serialize(text)},\"second\":{JsonSerializer.Serialize(other)},\"sure\":{Noise.CertaintyOf(likely):0.000},\"sec\":{sound.Length / 16000.0:0.00},\"took\":{clock.Elapsed.TotalSeconds:0.000}}}");
    }
    Console.WriteLine($"{i} rows, memory {Mem("VmRSS"):0} MB, most {Mem("VmHWM"):0} MB");
    return;
}
foreach (var file in Directory.GetFiles(clips, "*.wav").Order())
{
    if (i++ % nth != 0) continue;
    var (pcm, rate) = Wav.Read(File.ReadAllBytes(file));
    var sound = MemoryMarshal.Cast<byte, short>(pcm.Span).ToArray().Select(s => s / 32768f).ToArray();
    clock.Restart();
    var cpu = Process.GetCurrentProcess().TotalProcessorTime;
    var (text, likely, other) = writer.Hear(sound, args[5]);
    var took = clock.Elapsed.TotalSeconds;
    var line = $"{{\"file\":{JsonSerializer.Serialize(Path.GetFileNameWithoutExtension(file))},\"heard\":{JsonSerializer.Serialize(text)},\"second\":{JsonSerializer.Serialize(other)},\"sure\":{Noise.CertaintyOf(likely):0.000},\"sec\":{sound.Length / 16000.0:0.00},\"took\":{took:0.000},\"cpu\":{(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:0.000}}}";
    if (output is null) Console.WriteLine(line); else output.WriteLine(line);
}
Console.WriteLine($"memory {Mem("VmRSS"):0} MB, most {Mem("VmHWM"):0} MB");
