using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Wsr.Engineer.Ai;

/// <summary>
/// JSON to and from the services. Reading trusts nobody: something missing or of another type is empty, never an
/// exception.
/// </summary>
internal static class AiJson
{
    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Accents stay letters, so Portuguese and Spanish do not grow to three times their size on the way.</summary>
    public static ReadOnlyMemory<byte> Write(Action<Utf8JsonWriter> content)
    {
        var bytes = new ArrayBufferWriter<byte>(1024);
        using (var json = new Utf8JsonWriter(bytes, Plain)) content(json);
        return bytes.WrittenMemory;
    }

    public static bool TryParse(ReadOnlySpan<byte> json, out JsonElement root)
    {
        try
        {
            root = JsonElement.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            root = default;
            return false;
        }
    }

    /// <summary>
    /// The input of a look-up as the model wrote it. Always a JSON object, so that nobody else has to deal with a broken
    /// one: the look-up says what is missing, and the model asks again.
    /// </summary>
    public static string ObjectOrEmpty(string text) => TryParse(Encoding.UTF8.GetBytes(text), out var root) && root.ValueKind == JsonValueKind.Object ? text : "{}";

    public static JsonElement At(this JsonElement from, string name) => from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) ? value : default;

    public static string Text(this JsonElement from, string name)
    {
        try
        {
            return from.At(name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : "";
        }
        catch (InvalidOperationException)
        {
            // Half of a character that takes two places: an emoji that was cut in the middle.
            return "";
        }
    }

    public static long Number(this JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : 0;

    public static IEnumerable<JsonElement> List(this JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
}
