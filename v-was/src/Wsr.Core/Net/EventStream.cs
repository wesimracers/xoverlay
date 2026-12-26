using System.Runtime.CompilerServices;
using System.Text;

namespace Wsr.Core.Net;

/// <summary>Reads streamed answers of web services ("text/event-stream") entry by entry, as they arrive. Only what is in them counts, not how the service calls them.</summary>
public static class EventStream
{
    private const string Data = "data:";

    public static async IAsyncEnumerable<string> ReadAsync(Stream body, [EnumeratorCancellation] CancellationToken stop)
    {
        using var reader = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(stop).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length > 0) yield return data.ToString();
                data.Clear();
            }
            else if (line.StartsWith(Data, StringComparison.Ordinal))
            {
                if (data.Length > 0) data.Append('\n');
                data.Append(line.AsSpan(Data.Length + (line.AsSpan(Data.Length).StartsWith(' ') ? 1 : 0)));
            }
        }
        if (data.Length > 0) yield return data.ToString();
    }

}
