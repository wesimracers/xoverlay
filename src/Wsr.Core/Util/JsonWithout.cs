using System.Buffers;
using System.Text.Json;

namespace Wsr.Core.Util;

/// <summary>Takes one value out of a file that cannot be read because of it.</summary>
public static class JsonWithout
{
    /// <param name="path">As .NET names the place of a fault: "$.buttons.always[2].action.kind", and "$.a['b c']" for a name that is no simple word.</param>
    /// <returns>Null when it is no JSON, or has no such value.</returns>
    public static byte[]? Value(ReadOnlyMemory<byte> json, string? path)
    {
        var way = WayTo(path ?? "");
        if (way.Count == 0) return null;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var rest = new ArrayBufferWriter<byte>(json.Length);
            using var writer = new Utf8JsonWriter(rest);
            if (!Copy(document.RootElement, writer, way, 0)) return null;
            writer.Flush();
            return rest.WrittenSpan.ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<string> WayTo(string path)
    {
        List<string> way = [];
        for (var at = 1; at < path.Length;)
        {
            var (open, close) = path[at] == '.' ? (1, "") : path.AsSpan(at).StartsWith("['") ? (2, "']") : (1, "]");
            var end = close.Length > 0 ? path.IndexOf(close, at, StringComparison.Ordinal) : path.IndexOfAny(['.', '['], at + 1);
            if (end < 0) end = path.Length;
            way.Add(path[(at + open)..end]);
            at = end + close.Length;
        }
        return way;
    }

    /// <param name="at">How far on the way this value is, -1 = beside it.</param>
    /// <returns>The value was in here, and is left out.</returns>
    private static bool Copy(JsonElement value, Utf8JsonWriter to, List<string> way, int at)
    {
        var found = false;
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                to.WriteStartObject();
                foreach (var member in value.EnumerateObject())
                    if (!IsIt(member.Name, out var next))
                    {
                        to.WritePropertyName(member.Name);
                        found |= Copy(member.Value, to, way, next);
                    }
                to.WriteEndObject();
                return found;
            case JsonValueKind.Array:
                to.WriteStartArray();
                foreach (var (number, entry) in value.EnumerateArray().Index())
                    if (!IsIt($"{number}", out var next)) found |= Copy(entry, to, way, next);
                to.WriteEndArray();
                return found;
            default:
                value.WriteTo(to);
                return false;
        }

        bool IsIt(string name, out int next)
        {
            next = at >= 0 && at < way.Count && name == way[at] ? at + 1 : -1;
            var isIt = next == way.Count;
            found |= isIt;
            return isIt;
        }
    }
}
