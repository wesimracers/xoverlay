using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Wsr.Engineer.Ai;

/// <summary>
/// JSON to and from the services. Reading trusts nobody: something missing or of another type is empty, never an
/// exception.
/// </summary>
internal static class AiJson
{
    /// <summary>
    /// Accents and signs stay as they are, so Portuguese and Spanish do not grow to three times their size on the way. That is
    /// safe here: nothing of it ever becomes part of a web page.
    /// </summary>
    public static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ReadOnlyMemory<byte> Write(Action<Utf8JsonWriter> content)
    {
        var bytes = new ArrayBufferWriter<byte>(1024);
        using (var json = new Utf8JsonWriter(bytes, Plain)) content(json);
        return bytes.WrittenMemory;
    }

    /// <summary>
    /// False also for broken letters, such as half an emoji. .NET takes them without a word and fails only when somebody
    /// wants to have the text, or to send it back with the next question.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> json, out JsonElement root)
    {
        root = default;
        try
        {
            if (!Utf8.IsValid(json)) return false;
            var whole = JsonElement.Parse(json);
            if (json.IndexOf(@"\u"u8) >= 0) Write(whole.WriteTo);
            root = whole;
            return true;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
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
            // Half a letter, for example half an emoji.
            return "";
        }
    }

    public static long Number(this JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : 0;

    /// <summary>What a model has filled in: it writes 5, 5.0, "5" or "5%". NaN when it is no number, and for "2,5", which must not become 25.</summary>
    public static double Amount(this JsonElement from, string name) => from.At(name) switch
    {
        { ValueKind: JsonValueKind.Number } value when value.TryGetDouble(out var number) => number,
        { ValueKind: JsonValueKind.String } value when double.TryParse(value.GetString().AsSpan().TrimEnd(" %"), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
        _ => double.NaN,
    };

    public static IEnumerable<JsonElement> List(this JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    /// <summary>One piece of text, for Claude and Gemini.</summary>
    public static void WriteText(this Utf8JsonWriter json, string text)
    {
        json.WriteStartObject();
        json.WriteString("type", "text");
        json.WriteString("text", text);
        json.WriteEndObject();
    }

    /// <summary>The answer has to be JSON of this form, for OpenAI and Grok.</summary>
    public static void WriteFormat(this Utf8JsonWriter json, JsonElement schema)
    {
        json.WriteStartObject("format");
        json.WriteString("type", "json_schema");
        json.WriteString("name", "answer");
        json.WriteBoolean("strict", true);
        json.WritePropertyName("schema");
        schema.WriteTo(json);
        json.WriteEndObject();
    }

    /// <summary>Look-ups in the form that all but Claude want.</summary>
    public static void WriteTools(this Utf8JsonWriter json, IReadOnlyList<ToolSpec> tools, bool strict = false)
    {
        json.WriteStartArray("tools");
        foreach (var tool in tools)
        {
            json.WriteStartObject();
            json.WriteString("type", "function");
            json.WriteString("name", tool.Name);
            json.WriteString("description", tool.Description);
            if (strict) json.WriteBoolean("strict", true);
            json.WritePropertyName("parameters");
            tool.Schema.WriteTo(json);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }
}
