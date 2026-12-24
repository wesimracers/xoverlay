using System.Text.Encodings.Web;
using System.Text.Json;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>Reading answers without trusting them: what is missing or of another kind is simply empty.</summary>
internal static class Json
{
    /// <summary>Accents and signs as they are. That is safe here: nothing of it ever becomes part of a web page.</summary>
    public static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonElement Inner(this JsonElement from, string name) => from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) ? value : default;

    public static string Text(this JsonElement from, string name)
    {
        try
        {
            return from.Inner(name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : "";
        }
        catch (InvalidOperationException)
        {
            // Half a letter, for example half an emoji.
            return "";
        }
    }

    /// <summary>What a model wrote for a look-up. Always an object, so that nobody else has to deal with a broken one.</summary>
    public static string ObjectOrEmpty(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object ? text : "{}";
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    public static long Number(this JsonElement from, string name) => from.Inner(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : 0;
}
