using System.Buffers.Binary;
using System.IO.Compression;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>A new file in the downloads.</summary>
/// <param name="State">Its size and time: with another one it is another file.</param>
/// <param name="Parcels">The setups and lap files in it, none when it holds nothing of the kind.</param>
/// <param name="IsCut">There is more in it than could be read.</param>
internal sealed record Download(string File, string State, IReadOnlyList<Parcel> Parcels, bool IsCut);

/// <summary>
/// Finds new setups in the Windows folder "Downloads", also in zips. A file counts when the browser has finished it: its name
/// has no ending of an unfinished one, it does not grow any more and nobody writes to it. The downloads are only read.
/// </summary>
internal sealed class DownloadBox(string folder, SorterBook book, TimeProvider time)
{
    private const string Mark = ":Zone.Identifier";
    /// <summary>A file that still cannot be read then is not looked at again before something happens in the folder.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);
    /// <summary>What was new at the last look, and how it was then.</summary>
    private Dictionary<string, string> _before = [];

    /// <summary>Something was still on its way at the last look: look again in a moment.</summary>
    public bool HasMore { get; private set; }

    /// <summary>What is new and finished, the oldest first and one after the other: a zip can hold a hundred megabytes, and nobody needs all of them at once.</summary>
    public IEnumerable<Download> Look()
    {
        HasMore = false;
        // On a drive that is not connected just now: nothing in there is gone, and nothing will be new when it comes back.
        if (!Directory.Exists(folder)) yield break;
        var (there, onlyInCloud) = (new Dictionary<string, string>(), new HashSet<string>());
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles().Where(file => (Parcel.IsWanted(file.Name) || Parcel.IsZip(file.Name)) && file.LinkTarget is null).OrderBy(file => file.LastWriteTimeUtc))
        {
            there[file.Name] = $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
            if (SetupPlaces.IsOnlyInCloud(file)) onlyInCloud.Add(file.Name);
        }
        // The first time everything is old: he has not asked us to sort what has piled up over the years.
        if (book.Seen is null || book.SeenIn != folder) (book.Seen, book.SeenIn) = (new(there), folder);
        foreach (var gone in book.Seen.Keys.Where(name => !there.ContainsKey(name)).ToArray()) book.Seen.Remove(gone);
        var (fresh, before) = (there.Where(file => !onlyInCloud.Contains(file.Key) && book.Seen.GetValueOrDefault(file.Key) != file.Value).ToList(), _before);
        _before = new(fresh);
        foreach (var (name, state) in fresh)
        {
            if (before.GetValueOrDefault(name) != state) HasMore = true;
            else if (!state.StartsWith("0 ", StringComparison.Ordinal) && Open(name, state) is { } download) yield return download;
            else HasMore |= time.GetUtcNow() - File.GetLastWriteTimeUtc(Path.Combine(folder, name)) < Patience;
        }
    }

    /// <summary>It has been dealt with and will not be looked at again.</summary>
    public void Done(Download download) => book.Seen![download.File] = download.State;

    /// <summary>Everything that lies there counts as new, whatever its age.</summary>
    public void Forget() => (book.Seen, book.SeenIn) = ([], folder);

    /// <summary>Null when it cannot be read now: the browser or a virus scanner still has it.</summary>
    private Download? Open(string name, string state)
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
            if (Parcel.IsZip(name))
            {
                var inside = Unpack(file, Path.GetFileNameWithoutExtension(name), shop, out var isCut);
                return new Download(name, state, inside, isCut);
            }
            if (file.Length > Parcel.LargestFile || Parcel.CleanName(name, fromBrowser: true) is not { Length: > 0 } clean) return new Download(name, state, [], IsCut: false);
            var content = new byte[file.Length];
            file.ReadExactly(content);
            return new Download(name, state, [new Parcel(clean, content, zip.Length > 0 ? [Path.GetFileNameWithoutExtension(zip)] : [], shop, shop, File.GetLastWriteTimeUtc(path))], IsCut: false);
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
    /// <param name="shop">Where it is from, empty when unknown.</param>
    /// <param name="isCut">It holds more setups than came out: it is damaged, locked with a password or far too large.</param>
    internal static List<Parcel> Unpack(Stream file, string name, string shop, out bool isCut)
    {
        const int mostFolders = 8;
        var (parcels, wanted, done, sum) = (new List<Parcel>(), default(List<ZipArchiveEntry>), 0, 0);
        try
        {
            if (HasEndlessList(file)) throw new InvalidDataException();
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            wanted = [.. zip.Entries.Where(entry => Parcel.IsWanted(entry.FullName))];
            for (var room = new byte[Parcel.LargestFile + 1]; done < Math.Min(wanted.Count, Parcel.MostFiles); done++)
            {
                var way = wanted[done].FullName.Split('/', '\\');
                // A Mac puts a second file of its own beside every file.
                if (way.Contains("__MACOSX") || way[^1].StartsWith("._", StringComparison.Ordinal) || Parcel.CleanName(way[^1], fromBrowser: false) is not { Length: > 0 } clean) continue;
                if (wanted[done].IsEncrypted) break;
                using var packed = wanted[done].Open();
                var length = packed.ReadAtLeast(room, room.Length, throwOnEndOfStream: false);
                if ((sum += length) > Parcel.LargestSum) break;
                if (length <= Parcel.LargestFile) parcels.Add(new Parcel(clean, room[..length], [.. way[..^1].Reverse().Take(mostFolders), name], shop, $"zip {name}", wanted[done].LastWriteTime.UtcDateTime));
            }
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
        {
            // What came out before is good.
            Log.Warn($"a zip could not be read to its end: {error.GetType().Name}");
        }
        isCut = wanted is null ? shop.Length > 0 : done < wanted.Count;
        return parcels;
    }

    /// <summary>A zip with a million files is no pack of setups, and only reading their names would fill the memory. The list stands at its end, and there stands where it begins.</summary>
    private static bool HasEndlessList(Stream file)
    {
        const int end = 22, longestRemark = 65_535, longestList = 8 << 20;
        var tail = new byte[Math.Min(file.Length, end + longestRemark)];
        file.Seek(-tail.Length, SeekOrigin.End);
        file.ReadExactly(tail);
        file.Position = 0;
        return tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8) is >= 0 and var at && at + end <= tail.Length && file.Length - BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 16)) is < 0 or > longestList;
    }
}
