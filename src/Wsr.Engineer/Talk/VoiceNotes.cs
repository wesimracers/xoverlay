using Wsr.Core.Model;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Talk;

/// <summary>What the driver has said to himself for the next time.</summary>
/// <param name="Pcm">16 bit, mono.</param>
public sealed record VoiceNote(string File, DateTime At, ReadOnlyMemory<byte> Pcm, int SampleRate);

/// <summary>
/// The driver's own voice, from one evening to the next: the newest three per track and car, as sound files in a folder of this PC. They
/// are never sent, and never part of an export or a report.
/// </summary>
/// <param name="folder">Of this Windows user alone.</param>
public sealed class VoiceNotes(string folder, IWorker worker)
{
    public const int Kept = 3;
    public const float LongestSeconds = 20;
    private const string Day = "yyyyMMdd-HHmmss";

    /// <summary>For the worker: reads the newest note for this track and car, null when there is none.</summary>
    internal VoiceNote? Newest(RaceInfo info)
    {
        if (PlaceOf(info) is not { } place || !Directory.Exists(place)) return null;
        foreach (var file in Files(place))
        {
            try
            {
                var (pcm, rate) = Wav.Read(File.ReadAllBytes(file));
                return new VoiceNote(file, DateTime.ParseExact(Path.GetFileNameWithoutExtension(file), Day, null), pcm, rate);
            }
            catch (Exception error)
            {
                Log.Error("a note of the driver", error);
            }
        }
        return null;
    }

    /// <summary>Keeps it for the next time here in this car. The fourth one takes the place of the oldest.</summary>
    internal void Keep(RaceInfo info, ReadOnlyMemory<byte> pcm, int sampleRate, DateTime now)
    {
        if (PlaceOf(info) is not { } place) return;
        var sound = pcm[..Math.Min(pcm.Length, (int)(LongestSeconds * sampleRate) * 2)].ToArray();
        worker.Run(() =>
        {
            SafeFile.Write(Path.Combine(place, now.ToString(Day) + ".wav"), Wav.Write(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(sound), sampleRate), keepOld: false);
            foreach (var old in Files(place).Skip(Kept).ToList()) File.Delete(old);
        });
    }

    /// <summary>For good.</summary>
    internal void Delete(VoiceNote note) => worker.Run(() => File.Delete(note.File));

    /// <summary>The newest first: the name of a file is its date.</summary>
    private static IOrderedEnumerable<string> Files(string place) => Directory.EnumerateFiles(place, "*.wav").OrderDescending(StringComparer.Ordinal);

    private string? PlaceOf(RaceInfo info) =>
        info is { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 } ? Path.Combine(folder, $"{FileName.Unique(info.Track.Key)}-{FileName.Unique(info.PlayerCar.Path)}") : null;
}
