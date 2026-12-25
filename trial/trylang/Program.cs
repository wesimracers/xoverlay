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
var writer = new AllWriter(model, File.ReadLines(Path.Combine(folder, "vocab.txt")));
string[] languages = ["unklang", "en", "pt", "es"];
var of = typeof(LocalEars).Assembly.GetType("Wsr.Engineer.Ears.SoundPicture")!.GetMethod("Of")!.CreateDelegate<Picture>();
using var output = new StreamWriter(args[4]) { AutoFlush = true };
var i = 0;
IEnumerable<(string Id, string Lang, string Label, byte[] Pcm)> Rows()
{
    if (!clips.EndsWith(".tsv", StringComparison.Ordinal)) { foreach (var file in Directory.GetFiles(clips, "*.wav").Order()) yield return (Path.GetFileNameWithoutExtension(file), "", "", Wav.Read(File.ReadAllBytes(file)).Pcm.ToArray()); yield break; }
    var all = File.ReadAllBytes(Path.ChangeExtension(clips, ".raw"));
    foreach (var row in File.ReadLines(clips).Select(line => line.Split('\t'))) yield return (row[0], row[3], row[4], all.AsSpan(int.Parse(row[1]) * 2, int.Parse(row[2]) * 2).ToArray());
}
foreach (var (id, lang, label, pcm) in Rows())
{
    if (i++ % nth != 0 || !Noise.MayBeSpeech(pcm)) continue;
    var sound = MemoryMarshal.Cast<byte, short>(pcm).ToArray().Select(s => s / 32768f).ToArray();
    var picture = of(sound, out var steps);
    var got = writer.HearAll(sound, picture, steps, languages);
    output.WriteLine($"{{\"id\":{JsonSerializer.Serialize(id)},\"lang\":\"{lang}\",\"label\":{JsonSerializer.Serialize(label)},\"sec\":{sound.Length / 16000.0:0.00},{string.Join(',', languages.Select((l, n) => $"\"{l}\":[{JsonSerializer.Serialize(got[n].Text)},{got[n].Certainty:0.000}]"))}}}");
}
Console.WriteLine($"{i} rows");

delegate float[] Picture(ReadOnlySpan<float> sound, out int steps);
