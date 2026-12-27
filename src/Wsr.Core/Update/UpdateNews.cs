using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wsr.Core.Update;

/// <summary>
/// The newest version and where it lies: the file "update.txt" of every release, written by the signing tool. Nothing in it
/// counts before <see cref="UpdateSeal"/> has opened it.
/// </summary>
/// <param name="Published">The moment of signing. It rises with every signing, so an older list is recognised.</param>
/// <param name="Expires">From then on the list proves nothing: somebody could be holding back a newer one.</param>
/// <param name="Sha256">Fingerprint of the program file, 64 letters.</param>
/// <param name="Notes">What is new, one line each.</param>
public sealed record UpdateNews(Version Version, DateTimeOffset Published, DateTimeOffset Expires, Version MinWindows, string Url, long Size, string Sha256, IReadOnlyList<string> Notes)
{
    /// <summary>GitHub always leads this address to the newest release that is published.</summary>
    // public const string Address = "https://github.com/wesimracers/xoverlay/releases/latest/download/update.txt";  // 261226-224151 CLA
    public const string Address = "https://github.com/wesimracers/overlay/releases/latest/download/update.txt";  // 261226-224151 CLA
    /// <summary>Programs are fetched from here only, whatever a list says.</summary>
    // public const string Downloads = "https://github.com/wesimracers/xoverlay/releases/download/";  // 261226-224151 CLA
    public const string Downloads = "https://github.com/wesimracers/overlay/releases/download/";  // 261226-224151 CLA
    private const long MostBytes = 50 << 20;

    /// <summary>Null when the text is not such a list, or when it names a file that we would not fetch.</summary>
    public static UpdateNews? Read(ReadOnlySpan<byte> json)
    {
        try
        {
            var news = JsonSerializer.Deserialize(json, UpdateJson.Default.UpdateNews);
            return news is { Size: > 0 and <= MostBytes, Sha256.Length: 64 } && news.Url.StartsWith(Downloads, StringComparison.Ordinal) ? news : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, IncludeFields = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(UpdateNews))]
[JsonSerializable(typeof(UpdateMemory))]
public sealed partial class UpdateJson : JsonSerializerContext;
