using System.Text;
using System.Text.Json;

namespace Wsr.Core.Util;

/// <summary>JSON that people can read and that stays small: one line per fact, and one per entry of a list.</summary>
public static class ReadableJson
{
    /// <param name="json">One object.</param>
    public static byte[] From(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        var text = new StringBuilder("{");
        foreach (var fact in document.RootElement.EnumerateObject())
        {
            text.Append(text.Length > 1 ? ",\n  \"" : "\n  \"").Append(JsonEncodedText.Encode(fact.Name)).Append("\": ");
            if (fact.Value.ValueKind == JsonValueKind.Array && fact.Value.GetArrayLength() > 0 && fact.Value[0].ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                foreach (var entry in fact.Value.EnumerateArray()) text.Append(text[^1] == ' ' ? "[\n    " : ",\n    ").Append(entry.GetRawText());
                text.Append("\n  ]");
            }
            else text.Append(fact.Value.GetRawText());
        }
        return Encoding.UTF8.GetBytes(text.Append("\n}\n").ToString());
    }
}
