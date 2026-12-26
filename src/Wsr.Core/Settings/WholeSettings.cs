using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wsr.Core.Backup;
using Wsr.Core.Knowledge;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>A file that stands in settings.json too, and what of it.</summary>
/// <param name="Name">What it is called there.</param>
/// <param name="At">As in the backup: "{own}" or "{data}".</param>
/// <param name="Only">Names of what he has chosen himself. Empty = all of it. The rest is what the app remembers about this PC.</param>
internal sealed record SettingsPart(string Name, string At, string Path, bool IsText = false, params string[] Only);

/// <summary>
/// settings.json in the own folder of this Windows user holds everything that he has chosen, so that he can copy it by hand and needs nothing else. What he sets on the pages stands in it as ever. What the app keeps in files of
/// its own, because it works with them alone, stands under "own": his scripts, his backup, his downloads, his marked drivers, what his engineer shall know. Those files stay what counts here. Only when he has put another
/// settings.json there himself, it is the other way round, see <see cref="BroughtByHand"/>. For the thread of the window.
/// </summary>
public sealed class WholeSettings(string own, string data)
{
    public const string FileName = "settings.json", Own = "own";
    /// <summary>Milliseconds between two looks whether one of the other files is a new one. / So many versions of the file are remembered: an update that goes back brings one of before.</summary>
    private const long LookEvery = 5000;
    private const int Remembered = 8;
    internal static readonly SettingsPart[] Parts =
    [
        new("scripts", "{own}", "scripts/scripts.json"),
        new("shops", "{own}", "shops.json", false, "Wish", "CarWords", "TrackWords", "NewCars"),
        new("backup", "{own}", BackupBook.FileName, false, "to", "folder", "at-the-end", "without", "off", "also", "own", "not-again", "without-keys"),
        new("markedDrivers", "{data}", "drivers.json"),
        new("myCars", "{data}", "my-cars.json"),
        new("engineerShallKnow", "{own}", DriverBook.FileName, IsText: true),
        new("textForTheAi", "{own}", $"{AiBook.Folder}/{AiBook.FileName}", IsText: true),
    ];
    private readonly Dictionary<string, DateTime?> _seen = [];
    /// <summary>What stood in the file the last time. One that another program holds for a moment does not vanish from it.</summary>
    private readonly Dictionary<string, JsonNode> _known = [];
    private long _lookedAt = long.MinValue;

    /// <summary>The one that he copies.</summary>
    public string File => Path.Combine(own, FileName);

    /// <summary>He shares his settings with other Windows users, so what counts lies elsewhere, and this one is his complete copy.</summary>
    public bool IsCopy => !own.Equals(data, StringComparison.OrdinalIgnoreCase);

    private string PlaceOf(SettingsPart part) => Path.Combine([part.At == "{data}" ? data : own, .. part.Path.Split('/')]);

    /// <summary>One of the other files has changed since they were written into this one. Cheap enough to ask every second.</summary>
    public bool HasNews()
    {
        var now = Environment.TickCount64;
        if (_lookedAt != long.MinValue && now - _lookedAt < LookEvery) return false;
        _lookedAt = now;
        return Array.Exists(Parts, part => !_seen.TryGetValue(part.Name, out var seen) || seen != SafeFile.WrittenAt(PlaceOf(part)));
    }

    /// <summary>These settings with everything else that he has chosen.</summary>
    public byte[] With(byte[] settings)
    {
        var rest = new JsonObject();
        foreach (var part in Parts)
        {
            _seen[part.Name] = SafeFile.WrittenAt(PlaceOf(part));
            if (Taken(part) is { } node) rest[part.Name] = node;
        }
        var whole = JsonNode.Parse(settings)!.AsObject();
        whole.Remove(Own);
        whole[Own] = rest;
        return Bytes(whole);
    }

    private JsonNode? Taken(SettingsPart part)
    {
        var file = PlaceOf(part);
        try
        {
            if (!System.IO.File.Exists(file))
            {
                _known.Remove(part.Name);
                return null;
            }
            byte[] content = [];
            SafeFile.Patiently(() => content = ReadBeside(file), milliseconds: 200);
            if (content is [0xEF, 0xBB, 0xBF, ..]) content = content[3..];
            JsonNode? node = part.IsText ? HisOwn(part, Encoding.UTF8.GetString(content)) : Chosen(JsonNode.Parse(content), part.Only);
            if (node is null) _known.Remove(part.Name);
            else _known[part.Name] = node;
            return node?.DeepClone();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Log.Error($"{part.Name} for {FileName}", error);
            return _known.GetValueOrDefault(part.Name)?.DeepClone();
        }
    }

    /// <summary>The text that comes with the app is no choice of his, and with the next version there is another one.</summary>
    private static JsonValue? HisOwn(SettingsPart part, string text)
    {
        text = text.ReplaceLineEndings("\n").Trim();
        return text.Length == 0 || (part.Path.EndsWith(AiBook.FileName, StringComparison.Ordinal) && AiBook.ForTheAi(text) == AiBook.ForTheAi(AiBook.Original)) ? null : JsonValue.Create(text);
    }

    private static JsonNode? Chosen(JsonNode? all, string[] only)
    {
        if (only.Length == 0) return all;
        var some = new JsonObject();
        foreach (var name in only)
            if (all is JsonObject has && has[name] is { } value) some[name] = value.DeepClone();
        return some.Count == 0 ? null : some;
    }

    private static byte[] ReadBeside(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[stream.Length];
        stream.ReadExactly(content);
        return content;
    }

    private static byte[] Bytes(JsonNode node)
    {
        using var target = new MemoryStream();
        using (var writer = new Utf8JsonWriter(target, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) node.WriteTo(writer);
        return target.ToArray();
    }

    /// <summary>Puts the complete file in its place, and remembers that it was the app that did.</summary>
    /// <param name="settings">Without the rest.</param>
    public void Write(byte[] settings)
    {
        var file = With(settings);
        Remember(file);
        if (!System.IO.File.Exists(File) || !System.IO.File.ReadAllBytes(File).AsSpan().SequenceEqual(file)) SafeFile.Write(File, file);
    }

    // ---- one that he has put there himself ----

    private static string PrintOf(byte[] file) => Convert.ToHexStringLower(SHA256.HashData(file))[..32];

    private void Remember(byte[] file)
    {
        var (place, print) = (DataPlace.Load(own), PrintOf(file));
        if (place.Wrote is [var last, ..] && last == print) return;
        place.Wrote = [print, .. place.Wrote.Where(one => one != print).Take(Remembered - 1)];
        place.Save(own);
    }

    /// <summary>The file as it is now is known: a backup has just been brought back, or taken back, and everything in it has found its place already.</summary>
    public void Remember()
    {
        if (System.IO.File.Exists(File)) Remember(System.IO.File.ReadAllBytes(File));
    }

    /// <summary>A complete file that this app has not written here: he has copied it from another PC, or from his stick. Null when there is none.</summary>
    public byte[]? BroughtByHand()
    {
        try
        {
            if (!System.IO.File.Exists(File) || System.IO.File.ReadAllBytes(File) is not { } file || DataPlace.Load(own).Wrote.Contains(PrintOf(file))) return null;
            return RestOf(file) is null ? null : file;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error($"looking at {FileName}", error);
            return null;
        }
    }

    /// <summary>People change it by hand.</summary>
    private static readonly JsonDocumentOptions AsHeWrites = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static JsonObject? RestOf(byte[] file)
    {
        try
        {
            if (file is [0xEF, 0xBB, 0xBF, ..]) file = file[3..];
            return (JsonNode.Parse(file, documentOptions: AsHeWrites) as JsonObject)?[Own] as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The other files out of a complete settings.json. What the app remembers beside his choices stays as it is on this PC.</summary>
    /// <returns>The place of each, and what it holds then. Without the backup: where that goes, only he decides.</returns>
    internal IEnumerable<(SettingsPart Part, string File, byte[] Content)> FilesIn(byte[] file)
    {
        if (RestOf(file) is not { } rest) yield break;
        foreach (var part in Parts)
        {
            if (part.Path == BackupBook.FileName || rest[part.Name] is not { } node) continue;
            byte[]? content = null;
            try
            {
                content = part.IsText ? Encoding.UTF8.GetBytes(node.GetValue<string>().ReplaceLineEndings() + Environment.NewLine) : node is JsonObject or JsonArray ? Bytes(Merged(node, part)) : null;
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or JsonException or FormatException)
            {
                Log.Error($"{part.Name} out of {FileName}", error);
            }
            if (content is not null) yield return (part, PlaceOf(part), content);
        }
    }

    private JsonNode Merged(JsonNode chosen, SettingsPart part)
    {
        if (part.Only.Length == 0) return chosen;
        var now = System.IO.File.Exists(PlaceOf(part)) ? JsonNode.Parse(ReadBeside(PlaceOf(part))) as JsonObject ?? [] : [];
        foreach (var name in part.Only)
            if (chosen is JsonObject has && has[name] is { } value) now[name] = value.DeepClone();
        return now;
    }

    /// <summary>What he had chosen for his backup. Null when nothing stands there.</summary>
    internal static BackupBook? BackupIn(byte[] file)
    {
        try
        {
            return RestOf(file)?["backup"] is JsonObject backup ? JsonSerializer.Deserialize(Bytes(backup), BackupJson.Default.BackupBook) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>For others who shall not see what is his alone.</summary>
    public static byte[] WithoutRest(byte[] file)
    {
        if (RestOf(file) is null) return file;
        var whole = JsonNode.Parse(file is [0xEF, 0xBB, 0xBF, ..] ? file[3..] : file, documentOptions: AsHeWrites)!.AsObject();
        whole.Remove(Own);
        return Bytes(whole);
    }
}
