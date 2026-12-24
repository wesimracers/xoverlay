using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>Puts one streamed answer together, entry by entry. Entries it does not know or cannot read are left out.</summary>
internal sealed class OpenAiReply
{
    private readonly StringBuilder _text = new();
    private readonly List<JsonElement> _items = [];
    private readonly List<ToolCall> _calls = [];
    /// <summary>Messages like "I will look that up": spoken before every look-up they would only be in the way.</summary>
    private readonly HashSet<int> _asides = [];
    private bool _refused;

    /// <summary>Null while more is coming.</summary>
    public StopReason? End { get; private set; }
    /// <summary>Without provider and model; null when OpenAI sent no numbers.</summary>
    public AiUsage? Used { get; private set; }
    public int Length => _text.Length;

    public void Cut() => End ??= StopReason.CutOff;

    /// <summary>Returns the new words of the visible answer, empty when there are none.</summary>
    /// <exception cref="AiException">The service gave up on the answer.</exception>
    public string Read(string entry, bool plan)
    {
        try
        {
            using var document = JsonDocument.Parse(entry);
            return Read(document.RootElement, plan);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private string Read(JsonElement entry, bool plan)
    {
        switch (entry.Text("type"))
        {
            case "response.output_text.delta" when !_asides.Contains(Place(entry)):
                var words = entry.Text("delta");
                _text.Append(words);
                return words;
            case "response.output_item.added":
                if (entry.Inner("item").Text("phase") == "commentary") _asides.Add(Place(entry));
                break;
            case "response.output_item.done" when entry.Inner("item").ValueKind == JsonValueKind.Object:
                var item = entry.Inner("item").Clone();
                _items.Add(item);
                if (item.Text("type") == "function_call") _calls.Add(new ToolCall(item.Text("call_id"), item.Text("name"), Json.ObjectOrEmpty(item.Text("arguments"))));
                break;
            case "response.refusal.delta":
                _refused = true;
                break;
            case "response.completed":
                Count(entry);
                End = _refused ? StopReason.Refused : _calls.Count > 0 ? StopReason.NeedsTools : StopReason.Finished;
                break;
            case "response.incomplete":
                Count(entry);
                End = _refused || entry.Inner("response").Inner("incomplete_details").Text("reason") == "content_filter" ? StopReason.Refused : StopReason.CutOff;
                break;
            case "response.failed":
                Count(entry);
                throw OpenAiCalls.Failed(OpenAiErrors.From(OpenAiErrors.Read(entry.Inner("response")), 0, plan));
            case "error":
                throw OpenAiCalls.Failed(OpenAiErrors.From(OpenAiErrors.Read(entry), 0, plan));
        }
        return "";
    }

    /// <summary>
    /// What goes into the history. An unfinished answer keeps only its words: a thought without its end, or a look-up nobody
    /// will answer, would make OpenAI refuse every later question.
    /// </summary>
    public BrainTurn Turn(BrainRequest request) => End is StopReason.Finished or StopReason.NeedsTools
        ? new BrainTurn(request.CacheKey, request.Model, _text.ToString(), _calls, Items())
        : new BrainTurn(request.CacheKey, request.Model, _text.ToString(), [], default);

    private JsonElement Items()
    {
        var bytes = new ArrayBufferWriter<byte>(4096);
        using (var json = new Utf8JsonWriter(bytes, Json.Plain))
        {
            json.WriteStartArray();
            foreach (var item in _items) item.WriteTo(json);
            json.WriteEndArray();
        }
        return JsonElement.Parse(bytes.WrittenSpan);
    }

    private static int Place(JsonElement entry) => (int)entry.Number("output_index");

    /// <summary>Cached and newly cached input is already inside OpenAI's number for the input, and thinking inside the output.</summary>
    private void Count(JsonElement entry)
    {
        var usage = entry.Inner("response").Inner("usage");
        if (usage.ValueKind != JsonValueKind.Object) return;
        var details = usage.Inner("input_tokens_details");
        long cached = details.Number("cached_tokens"), written = details.Number("cache_write_tokens");
        Used = new AiUsage("", "", Math.Max(0, usage.Number("input_tokens") - cached - written), cached, written, usage.Number("output_tokens"));
    }
}
