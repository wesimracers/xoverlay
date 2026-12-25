using System.Runtime.CompilerServices;
using System.Text;

namespace Wsr.Core.Net;

/// <summary>One entry of a streamed answer ("text/event-stream").</summary>
/// <param name="Name">Empty when the service gives none.</param>
public readonly record struct StreamedEvent(string Name, string Data);

/// <summary>Reads streamed answers of web services entry by entry, as they arrive.</summary>
public static class EventStream
{
    public static async IAsyncEnumerable<StreamedEvent> ReadAsync(Stream body, [EnumeratorCancellation] CancellationToken stop)
    {
        using var reader = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var name = "";
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(stop).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length > 0) yield return new StreamedEvent(name, data.ToString());
                name = "";
                data.Clear();
            }
            else if (Field(line, "data") is { } text)
            {
                if (data.Length > 0) data.Append('\n');
                data.Append(text);
            }
            else if (Field(line, "event") is { } newName)
            {
                name = newName;
            }
        }
        if (data.Length > 0) yield return new StreamedEvent(name, data.ToString());
    }

    private static string? Field(string line, string name)
    {
        if (!line.StartsWith(name, StringComparison.Ordinal) || line.Length <= name.Length || line[name.Length] != ':') return null;
        var from = name.Length + 1;
        return line[(from < line.Length && line[from] == ' ' ? from + 1 : from)..];
    }
}
