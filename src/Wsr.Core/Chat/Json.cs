using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Core.Chat;

/// <summary>
/// Reads the answers of chat services field by field. A missing or strange field becomes empty instead of an error: these
/// services change details all the time, and one new detail must not silence the chat in the middle of a race.
/// </summary>
internal static class Json
{
    private const int LongestAnswer = 4 << 20;

    /// <summary>Nothing (every field empty) when it is not JSON at all.</summary>
    public static JsonElement Parse(ReadOnlySpan<byte> text)
    {
        try
        {
            return JsonElement.Parse(text);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public static async Task<JsonElement> JsonAsync(this WebAnswer answer, CancellationToken stop) => Parse((await answer.ReadAllAsync(stop, LongestAnswer).ConfigureAwait(false)).Span);

    /// <summary>One call with a short answer.</summary>
    public static async Task<(int Status, JsonElement Body)> JsonAsync(this IWeb web, WebCall call, CancellationToken stop)
    {
        using var answer = await web.SendAsync(call, stop).ConfigureAwait(false);
        return (answer.Status, await answer.JsonAsync(stop).ConfigureAwait(false));
    }

    /// <summary>
    /// The objects of an answer that keeps growing, each as soon as it is complete. YouTube sends one list bit by bit but does
    /// not promise it, so whatever stands between the objects is skipped: brackets, commas, line ends.
    /// </summary>
    public static async IAsyncEnumerable<JsonElement> PiecesAsync(Stream body, [EnumeratorCancellation] CancellationToken stop)
    {
        var buffer = new byte[16384];
        int length = 0, at = 0, start = 0, depth = 0;
        bool inText = false, escaped = false;
        while (true)
        {
            for (; at < length; at++)
            {
                var letter = buffer[at];
                if (inText)
                {
                    if (escaped) escaped = false;
                    else if (letter == '\\') escaped = true;
                    else if (letter == '"') inText = false;
                }
                else if (letter == '"' && depth > 0) inText = true;
                else if (letter == '{' && depth++ == 0) start = at;
                else if (letter == '}' && depth > 0 && --depth == 0) yield return Parse(buffer.AsSpan(start, at + 1 - start));
            }
            if (depth == 0) start = length;
            buffer.AsSpan(start, length - start).CopyTo(buffer);
            (length, at, start) = (length - start, at - start, 0);
            if (length == LongestAnswer) throw new WebFault(WebFaultKind.TooLarge, "One piece of the answer is too large.");
            if (length == buffer.Length) Array.Resize(ref buffer, length * 2);
            var read = await body.ReadAsync(buffer.AsMemory(length), stop).ConfigureAwait(false);
            if (read == 0) yield break;
            length += read;
        }
    }

    public static JsonElement Get(this JsonElement json, string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : default;

    /// <summary>Numbers come back as their digits: some services write ids in both ways.</summary>
    public static string Text(this JsonElement json, string name)
    {
        var value = json.Get(name);
        try
        {
            return value.ValueKind switch { JsonValueKind.String => value.GetString()!, JsonValueKind.Number => value.GetRawText(), _ => "" };
        }
        catch (InvalidOperationException)
        {
            // Half of an emoji: valid JSON, but no text.
            return "";
        }
    }

    public static double Number(this JsonElement json, string name) => double.TryParse(json.Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;

    public static bool Flag(this JsonElement json, string name) => json.Get(name).ValueKind == JsonValueKind.True;

    public static IEnumerable<JsonElement> Items(this JsonElement json, string name) => List(json.Get(name));

    /// <summary>The entries of a list, none when it is something else.</summary>
    public static IEnumerable<JsonElement> List(JsonElement json) => json.ValueKind == JsonValueKind.Array ? json.EnumerateArray() : [];

    public static byte[] Write(Action<Utf8JsonWriter> fields)
    {
        var bytes = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(bytes))
        {
            writer.WriteStartObject();
            fields(writer);
            writer.WriteEndObject();
        }
        return bytes.WrittenSpan.ToArray();
    }

    /// <summary>Field names and values in turn, as a web form.</summary>
    public static WebCall Form(string address, params ReadOnlySpan<string> fields)
    {
        var body = new StringBuilder();
        for (var i = 0; i < fields.Length; i += 2) body.Append(i == 0 ? "" : "&").Append(fields[i]).Append('=').Append(Uri.EscapeDataString(fields[i + 1]));
        return new WebCall("POST", address) { ContentType = "application/x-www-form-urlencoded", Body = Encoding.ASCII.GetBytes(body.ToString()) };
    }
}
