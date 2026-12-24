using System.IO.Compression;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>A new file in the downloads.</summary>
/// <param name="State">Its size and time: with another one it is another file.</param>
/// <param name="Parcels">The setups and lap files in it, none when it holds nothing of the kind.</param>
internal sealed record Download(string File, string State, IReadOnlyList<Parcel> Parcels);

/// <summary>
/// Finds new setups in the Windows folder "Downloads", also in zips. A file counts when the browser has finished it: its name
/// has no ending of an unfinished one, it does not grow any more and nobody writes to it. The downloads are only read.
/// </summary>
internal sealed class DownloadBox(string folder, SorterBook book, TimeProvider time)
{
    private const int MostEntries = 400, LargestSum = 60 << 20, MostAtOnce = 60 << 20;
    private const string Mark = ":Zone.Identifier";
    /// <summary>A file that still cannot be read then is not looked at again before something happens in the folder.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);
    /// <summary>What was new at the last look, and how it was then.</summary>
    private Dictionary<string, string> _before = [];

    /// <param name="inPortions">Whoever sorts what has piled up over the years gets a part of it, and the rest with the next look.</param>
    /// <returns>What is new and finished, and whether something is still on its way: then look again in a moment.</returns>
    public (IReadOnlyList<Download> New, bool More) Look(bool inPortions)
    {
        var there = new Dictionary<string, string>();
        if (Directory.Exists(folder))
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles().Where(file => Parcel.IsWanted(file.Name) || IsZip(file.Name)))
                if (!SetupPlaces.IsOnlyInCloud(file) && file.LinkTarget is null) there[file.Name] = $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
        // The first time everything is old: he has not asked us to sort what has piled up over the years.
        book.Seen ??= there;
        foreach (var gone in book.Seen.Keys.Where(name => !there.ContainsKey(name)).ToArray()) book.Seen.Remove(gone);
        var fresh = there.Where(file => book.Seen.GetValueOrDefault(file.Key) != file.Value).ToDictionary();
        var (found, more, sum) = (new List<Download>(), false, 0L);
        foreach (var (name, state) in fresh)
        {
            if (_before.GetValueOrDefault(name) != state || (inPortions && sum > MostAtOnce)) more = true;
            else if (!state.StartsWith("0 ", StringComparison.Ordinal) && Open(name) is { } parcels)
            {
                found.Add(new Download(name, state, parcels));
                sum += parcels.Sum(parcel => (long)parcel.Content.Length);
            }
            else more |= time.GetUtcNow() - File.GetLastWriteTimeUtc(Path.Combine(folder, name)) < Patience;
        }
        _before = fresh;
        return (found, more);
    }

    /// <summary>It has been dealt with and will not be looked at again.</summary>
    public void Done(Download download) => book.Seen![download.File] = download.State;

    /// <summary>Everything that lies there counts as new, whatever its age.</summary>
    public void Forget() => book.Seen = [];

    private static bool IsZip(string name) => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Null when it cannot be read now: the browser or a virus scanner still has it.</summary>
    private List<Parcel>? Open(string name)
    {
        var path = Path.Combine(folder, name);
        // Firefox puts an empty file under the final name and writes beside it.
        if (File.Exists($"{path}.part")) return null;
        try
        {
            // Fails while somebody is writing.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var (shop, zip) = SetupShops.OfMark(MarkOf(path));
            // Explorer writes only the zip it has unpacked beside its files, and the zip knows more.
            if (zip.Length > 0) shop = SetupShops.OfMark(MarkOf(zip)).Shop;
            if (IsZip(name)) return Unpack(file, Path.GetFileNameWithoutExtension(name), shop);
            if (file.Length > Parcel.LargestFile || Parcel.CleanName(name, fromBrowser: true) is not { Length: > 0 } clean) return [];
            var content = new byte[file.Length];
            file.ReadExactly(content);
            return [new Parcel(clean, content, zip.Length > 0 ? [Path.GetFileNameWithoutExtension(zip)] : [], shop, shop, File.GetLastWriteTimeUtc(path))];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string MarkOf(string path)
    {
        const int longest = 16_384;
        try
        {
            using var mark = new StreamReader(new FileStream(path + Mark, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var text = new char[longest];
            return new string(text, 0, mark.ReadBlock(text));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A download in a private window has none, and drives of other kinds cannot keep it.
            return "";
        }
    }

    /// <summary>The setups and lap files in a zip. Names and sizes in it are only claims: what counts is what really comes out.</summary>
    /// <param name="name">Of the zip, without its ending.</param>
    internal static List<Parcel> Unpack(Stream file, string name, string shop)
    {
        var parcels = new List<Parcel>();
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var (room, sum) = (new byte[Parcel.LargestFile + 1], 0);
            foreach (var entry in zip.Entries.Where(entry => Parcel.IsWanted(entry.FullName)).Take(MostEntries))
            {
                var way = entry.FullName.Split('/', '\\');
                // A Mac puts a second file of its own beside every file.
                if (way.Contains("__MACOSX") || way[^1].StartsWith("._", StringComparison.Ordinal) || Parcel.CleanName(way[^1], fromBrowser: false) is not { Length: > 0 } clean) continue;
                using var packed = entry.Open();
                var length = packed.ReadAtLeast(room, room.Length, throwOnEndOfStream: false);
                sum += length;
                if (sum > LargestSum) break;
                if (length <= Parcel.LargestFile) parcels.Add(new Parcel(clean, room[..length], [.. way[..^1].Reverse(), name], shop, $"zip {name}", entry.LastWriteTime.UtcDateTime));
            }
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
        {
            // Damaged, or locked with a password. What came out before is good.
            Log.Warn($"a zip in the downloads could not be read to its end: {error.GetType().Name}");
        }
        return parcels;
    }
}
