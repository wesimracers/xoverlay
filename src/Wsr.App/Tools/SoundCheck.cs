using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Sound;
using Wsr.Engineer.Audio;

namespace Wsr.App.Tools;

/// <summary>Tries voices, speaker and microphone of the PC it runs on. Started with --sound and a folder for the results.</summary>
internal static class SoundCheck
{
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        using var report = new StreamWriter(Path.Combine(folder, "sound.txt")) { AutoFlush = true };
        var windows = new CoreAudio();
        var (speaker, microphone, voice) = (new Speaker(windows), new Microphone(windows), new LocalVoice(() => new WinRtVoices(), () => new SapiVoices()));
        report.WriteLine($"memory at the start: {Memory():F1} MB");
        _ = (speaker.Devices, microphone.Devices, voice.Voices);
        Thread.Sleep(2000);
        // Never their names: a headset may carry the name of its owner.
        report.WriteLine($"speakers: {Kinds(speaker.Devices)}. Microphones: {Kinds(microphone.Devices)}.");
        foreach (var one in voice.Voices) report.WriteLine($"voice: {one.Name}, {string.Join(' ', one.Languages)}");
        var clip = new byte[Mixer.Rate * 2];
        foreach (var language in (string[])["pt-BR", "pt-PT", "es-ES", "en"])
        {
            var watch = Stopwatch.StartNew();
            try
            {
                clip = voice.SpeakAsync("Box, box. Porsche, Ferrari, Cadillac.", "", "", language, CancellationToken.None).ToBlockingEnumerable().First().ToArray();
                report.WriteLine($"{language}: {clip.Length / 2.0 / Mixer.Rate:F2} s of speech after {watch.ElapsedMilliseconds} ms");
                File.WriteAllBytes(Path.Combine(folder, $"{language}.wav"), Wav.Write(MemoryMarshal.Cast<byte, short>(clip), Mixer.Rate));
            }
            catch (Exception error)
            {
                report.WriteLine($"{language}: {error.Message}");
            }
        }
        report.WriteLine($"memory after the voices: {Memory():F1} MB");
        var recorded = new List<byte>();
        var recording = microphone.Record("", 16000, recorded.AddRange);
        var start = Stopwatch.StartNew();
        speaker.Click(down: true);
        var end = speaker.Play(clip, Mixer.Rate);
        var silent = speaker.WhenSilentAsync(CancellationToken.None);
        while (speaker.Heard == TimeSpan.Zero && !silent.IsCompleted) Thread.Sleep(1);
        var first = start.ElapsedMilliseconds;
        silent.GetAwaiter().GetResult();
        report.WriteLine($"speaker: first word after {first} ms, heard {speaker.Heard.TotalSeconds:F2} of {end.TotalSeconds:F2} s in {start.Elapsed.TotalSeconds:F2} s. {speaker.Problem}");
        recording.Dispose();
        var sound = MemoryMarshal.Cast<byte, short>(CollectionsMarshal.AsSpan(recorded));
        report.WriteLine($"microphone: {sound.Length / 16000.0:F2} s, loudest {Level.Decibels(Level.Peak(sound)):F0} dB. {microphone.Problem}");
        File.WriteAllBytes(Path.Combine(folder, "microphone.wav"), Wav.Write(sound, 16000));
        return 0;
    }

    private static string Kinds(IReadOnlyList<AudioDevice> devices) => $"{devices.Count}, {devices.Count(device => device.Default)} default, {devices.Count(device => device.Bluetooth)} by Bluetooth";

    private static double Memory() => Process.GetCurrentProcess().PrivateMemorySize64 / 1048576.0;
}
