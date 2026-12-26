using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>A setup or lap file on its way into its folder: a download, a file out of a zip, or one that an add-on has brought.</summary>
/// <param name="Name">Clean and with its ending, see <see cref="CleanName"/>.</param>
/// <param name="Around">Names of the folders it lies in and of the zip, the nearest first.</param>
/// <param name="Shop">Id of the shop when Windows or the add-on knows it, else empty.</param>
/// <param name="Bundle">What surely came together has the same one: the path of the zip, or the shop. Empty = nobody knows.</param>
internal sealed record Parcel(string Name, byte[] Content, IReadOnlyList<string> Around, string Shop, string Bundle, DateTime Written)
{
    /// <summary>Real ones have 3 KB for a setup, 160 KB for one of LMU and half a megabyte for a lap of the Nordschleife.</summary>
    public const int LargestFile = 4 << 20;
    /// <summary>In one zip, or in all that an add-on brings: enough for a whole season, and never so much that it fills the memory.</summary>
    public const int MostFiles = 2000, LargestSum = 120 << 20;
    private const int LongestName = 100;
    private static readonly string[] Endings = [".sto", ".blap", ".olap", ".svm"];

    /// <summary>What an add-on knows about it. Empty and null = nothing.</summary>
    public string Car { get; init; } = "";
    public string Track { get; init; } = "";
    public SetupName? Told { get; init; }

    public string Ending => Path.GetExtension(Name).ToLowerInvariant();
    public bool IsLmu => Ending == ".svm";

    public static bool IsWanted(string file) => Endings.Contains(Path.GetExtension(file).ToLowerInvariant());

    public static bool IsZip(string file) => file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A name that is safe on the disk, whoever has written it: only the last part of a path, no signs that Windows does not
    /// allow or that nobody can see, no name of a device, not endless. Empty when nothing is left.
    /// </summary>
    /// <param name="fromBrowser">Then "name (1).sto" is the second download of "name.sto" and gets its name back.</param>
    public static string CleanName(string raw, bool fromBrowser)
    {
        var name = raw[(raw.LastIndexOfAny(['/', '\\']) + 1)..];
        var point = name.LastIndexOf('.');
        if (point < 0) return "";
        var ending = name[point..].ToLowerInvariant();
        var stem = Visible(name[..point].Where(letter => !"<>:\"|?*".Contains(letter)));
        if (fromBrowser && stem.EndsWith(')') && stem.LastIndexOf('(') is > 0 and var open && stem[(open + 1)..^1] is { Length: 1 or 2 } number && number.All(char.IsAsciiDigit)) stem = stem[..open];
        stem = stem.Trim(' ', '.');
        if (stem.Length > LongestName) stem = stem[..LongestName].TrimEnd(' ', '.');
        if (IsDevice(stem.Split('.')[0].TrimEnd())) stem = $"_{stem}";
        return stem.Length == 0 ? "" : stem + ending;
    }

    /// <summary>Windows keeps this name for itself: no file and no folder can have it.</summary>
    internal static bool IsDevice(string name) => name.ToLowerInvariant() is "con" or "prn" or "aux" or "nul" or "conin$" or "conout$" || (name.Length == 4 && name[..3].ToLowerInvariant() is "com" or "lpt" && !char.IsAsciiLetter(name[3]));

    /// <summary>Without signs that nobody can see. One of them turns the letters behind it around, so that a name reads like another one.</summary>
    internal static string Visible(IEnumerable<char> text) =>
        string.Concat(text.Where(letter => char.GetUnicodeCategory(letter) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)));

    /// <summary>What the file itself says about where it belongs. Null when it is damaged or something else with this ending.</summary>
    /// <returns>The car as the game writes it and the game's name of the track, empty where the file does not say it.</returns>
    public (string Car, string Track)? Inside()
    {
        try
        {
            return Ending switch
            {
                ".sto" => IsWholeSetup(Content) ? ("", "") : null,
                ".svm" => SvmFile.Read(Content, "") is { CarPath.Length: > 0 } sheet ? (sheet.CarPath, "") : null,
                _ => BlapFile.Read(AsBestLap(Content)) is var (head, _) ? (head.Car, head.Track) : null,
            };
        }
        catch (Exception error)
        {
            // Anybody can send such a file. Whatever is wrong with it, the others have to go on.
            Log.Warn($"a file with the ending {Ending} cannot be read: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>The number by which the same setup is known again. A shop puts a mark behind it that is another one with every download, and notes do not change how it drives.</summary>
    public string Print => PrintOf(Content);

    public static string PrintOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(HeadOf(content) is { Version: 3 } head && IsWholeSetup(content) ? content.AsSpan(16, head.Values + 32) : content));

    /// <summary>The number of these very bytes: notes and marks count too.</summary>
    public static string WholeOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>iRacing's setups are encrypted. Only the head can be read: version, bytes behind the first eight, bytes of the values, bytes of the notes.</summary>
    private static (uint Version, long Bytes, int Values) HeadOf(ReadOnlySpan<byte> file) => file.Length < 64 ? default
        : (BinaryPrimitives.ReadUInt32LittleEndian(file), BinaryPrimitives.ReadUInt32LittleEndian(file[4..]), (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(file[8..]), int.MaxValue / 2));

    /// <summary>What a shop has written into the notes of an iRacing setup. Empty when there is nothing, or nothing that can be read.</summary>
    public string Notes => Ending == ".sto" && HeadOf(Content) is { Version: 3 } head && IsWholeSetup(Content) && (int)head.Bytes + 8 is var end && (end - head.Values - 48) % 2 == 0
        ? System.Text.Encoding.Unicode.GetString(Content, head.Values + 48, end - head.Values - 48).TrimEnd('\0') : "";

    /// <summary>
    /// The same setup without what somebody has written into its notes. They stand behind the values as text and are the only part that goes: the values stay encrypted and untouched, and so does the mark of
    /// the shop at the end. One whose head and notes do not fit together stays as it is.
    /// </summary>
    public static byte[] WithoutNotes(byte[] setup)
    {
        const int nothing = 2;      // only the 0 that ends a text
        if (HeadOf(setup) is not { Version: 3, Values: >= 16 } head || !IsWholeSetup(setup)) return setup;
        var (from, end) = (head.Values + 48, (int)head.Bytes + 8);
        var length = end - from;
        if (length <= nothing || length % 2 != 0 || length != BinaryPrimitives.ReadUInt32LittleEndian(setup.AsSpan(12)) || setup[end - 1] != 0 || setup[end - 2] != 0) return setup;
        byte[] bare = [.. setup.AsSpan(0, from), 0, 0, .. setup.AsSpan(end)];
        BinaryPrimitives.WriteUInt32LittleEndian(bare.AsSpan(4), (uint)(from + nothing - 8));
        BinaryPrimitives.WriteUInt32LittleEndian(bare.AsSpan(12), nothing);
        return bare;
    }

    /// <summary>A page that says "please sign in", saved under the name of a setup, is none; neither is a download that broke off.</summary>
    private static bool IsWholeSetup(ReadOnlySpan<byte> file)
    {
        const int newestVersion = 50;
        var (version, bytes, values) = HeadOf(file);
        return version is > 0 and <= newestVersion && bytes + 8 <= file.Length && values + 48 <= bytes + 8;
    }

    /// <summary>An optimal lap (.olap) has the same form with another word in front.</summary>
    private static byte[] AsBestLap(byte[] file)
    {
        if (!file.AsSpan().StartsWith("OLAP"u8)) return file;
        var lap = (byte[])file.Clone();
        "BLAP"u8.CopyTo(lap);
        return lap;
    }
}
