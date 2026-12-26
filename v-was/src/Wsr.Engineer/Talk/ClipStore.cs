using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Sentences that cannot wait, in the voices of the services, as sound files on this PC: each is made once, because each costs something.
/// They hold no numbers and no names.
/// </summary>
/// <param name="folder">Of this Windows user.</param>
public sealed class ClipStore(string folder, IWorker worker)
{
    /// <summary>Some voices in some languages. The oldest make room.</summary>
    private const int Most = 200;

    /// <param name="key">Voice, language and words: whatever is different sounds different.</param>
    internal Task<Clip?> ReadAsync(string key, string text, CancellationToken stop) => worker.RunAsync(() => SafeFile.Read(PathOf(key), file =>
    {
        var (sound, rate) = Wav.Read(file);
        return new Clip(text, sound.ToArray(), rate, Spare: false);
    }), stop);

    internal void Keep(string key, Clip clip) => worker.Run(() =>
    {
        SafeFile.Write(PathOf(key), Wav.Write(MemoryMarshal.Cast<byte, short>(clip.Sound), clip.Rate), keepOld: false);
        foreach (var old in new DirectoryInfo(folder).GetFiles("*.wav").OrderByDescending(file => file.LastWriteTimeUtc).Skip(Most)) old.Delete();
    });

    private string PathOf(string key) => Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + ".wav");
}
