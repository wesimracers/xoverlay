using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Wsr.Core.Util;

/// <summary>JSON that people can read and that stays small: one line per fact, and one per entry of a list. Letters stand there as they are, not as numbers.</summary>
public static class ReadableJson
{
    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="json">One object.</param>
    public static byte[] From(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        var text = new ArrayBufferWriter<byte>(json.Length + (json.Length / 4));
        using var writer = new Utf8JsonWriter(text, Plain);
        text.Write("{"u8);
        var next = "\n  \""u8;
        foreach (var fact in document.RootElement.EnumerateObject())
        {
            text.Write(next);
            next = ",\n  \""u8;
            text.Write(JsonEncodedText.Encode(fact.Name).EncodedUtf8Bytes);
            text.Write("\": "u8);
            if (fact.Value.ValueKind == JsonValueKind.Array && fact.Value.GetArrayLength() > 0 && fact.Value[0].ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                var start = "[\n    "u8;
                foreach (var entry in fact.Value.EnumerateArray())
                {
                    text.Write(start);
                    start = ",\n    "u8;
                    Write(entry);
                }
                text.Write("\n  ]"u8);
            }
            else Write(fact.Value);
        }
        text.Write("\n}\n"u8);
        return text.WrittenSpan.ToArray();

        void Write(JsonElement value)
        {
            writer.Reset();
            value.WriteTo(writer);
            writer.Flush();
        }
    }
}
