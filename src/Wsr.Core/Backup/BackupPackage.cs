using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <param name="Entry">Its name in the zip.</param>
/// <param name="Sha">SHA-256 of what is in it.</param>
public sealed record BackupLine(string At, string Path, string Entry, long Size, DateTime Written, string Sha);

/// <summary>What a package holds. It lies in the package itself, so that a backup says what it is without this app.</summary>
public sealed record BackupNote
{
    /// <summary>Of the way it is written. A package of a later kind is not touched.</summary>
    public int Kind { get; set; } = 1;
    public string Program { get; set; } = "";
    public string Name { get; set; } = "";
    public string Pc { get; set; } = "";
    public DateTime Made { get; set; }
    public string By { get; set; } = "";
    public IReadOnlyList<BackupLine> Files { get; set; } = [];
    /// <summary>Files that another program did not let go of.</summary>
    public IReadOnlyList<string> Missed { get; set; } = [];
}

/// <summary>One program in one ordinary zip: everybody can open it, also without this app.</summary>
public static class BackupPackage
{
    public const string NoteName = "what-is-in-it.json";
    private const int Newest = 1;

    /// <returns>The note, with the files that were really read.</returns>
    public static BackupNote Write(Stream target, BackupNote note, IEnumerable<BackupItem> files, CancellationToken stop)
    {
        var (lines, missed, names) = (new List<BackupLine>(), new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { NoteName });
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        var room = new byte[1 << 16];
        foreach (var file in files)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                // Games and drivers keep their files open. Reading beside them is allowed nearly always.
                using var source = new FileStream(file.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var name = $"{BackupList.InWords(file.At)}/{file.Path}";
                for (var more = 2; !names.Add(name); more++) name = $"{BackupList.InWords(file.At)} {more}/{file.Path}";
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = file.Written.Year is >= 1980 and < 2107 ? new DateTimeOffset(file.Written, TimeSpan.Zero) : new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var into = entry.Open();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long size = 0;
                for (int count; (count = source.Read(room)) > 0; size += count)
                {
                    stop.ThrowIfCancellationRequested();
                    hash.AppendData(room, 0, count);
                    into.Write(room, 0, count);
                }
                lines.Add(new BackupLine(file.At, file.Path, name, size, file.Written, Convert.ToHexStringLower(hash.GetHashAndReset())));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // An entry that was begun and not finished counts for nothing: the note does not name it.
                missed.Add($"{BackupList.InWords(file.At)}/{file.Path}");
            }
        }
        note = note with { Files = lines, Missed = missed };
        using (var into = zip.CreateEntry(NoteName, CompressionLevel.Optimal).Open()) JsonSerializer.Serialize(into, note, BackupJson.Default.BackupNote);
        return note;
    }

    /// <summary>Null when it is no package of ours, or one that only a later version can read.</summary>
    public static BackupNote? ReadNote(ZipArchive zip)
    {
        try
        {
            using var stream = zip.GetEntry(NoteName)?.Open();
            return stream is null || JsonSerializer.Deserialize(stream, BackupJson.Default.BackupNote) is not { Kind: <= Newest and > 0 } note ? null : note;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or IOException)
        {
            Log.Error("reading a backup", error);
            return null;
        }
    }

    /// <summary>Writes one file out of the package beside its place and lets it change places with the old one, once it is whole.</summary>
    /// <exception cref="InvalidDataException">The package is damaged. Nothing has changed.</exception>
    public static void Take(ZipArchive zip, BackupLine line, string target)
    {
        var entry = zip.GetEntry(line.Entry) ?? throw new InvalidDataException($"{line.Entry} is missing in the backup.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var fresh = target + ".wsr-new";
        try
        {
            using (var source = entry.Open())
            using (var into = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var (room, size) = (new byte[1 << 16], 0L);
                for (int count; (count = source.Read(room)) > 0;)
                {
                    // Whoever has changed the backup may let a small file grow without an end.
                    if ((size += count) > line.Size) break;
                    hash.AppendData(room, 0, count);
                    into.Write(room, 0, count);
                }
                if (size != line.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != line.Sha) throw new InvalidDataException($"{line.Entry} is damaged in the backup.");
                into.Flush(flushToDisk: true);
            }
            File.SetLastWriteTimeUtc(fresh, line.Written);
            SafeFile.Patiently(() => File.Move(fresh, target, overwrite: true));
        }
        finally
        {
            if (File.Exists(fresh)) File.Delete(fresh);
        }
    }

    public static string ShaOf(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
