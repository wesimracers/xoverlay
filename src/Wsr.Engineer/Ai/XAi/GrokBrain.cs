using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.XAi;

/// <summary>Grok through the Responses service, which keeps nothing: every call carries the whole conversation.</summary>
internal sealed class GrokBrain(IWeb web, ICredentials credentials, ISpending spending) : WebBrain("xai", Home, web, credentials, spending)
{
    private const string Home = "https://api.grok.com/v1";
    /// <summary>One US dollar in the unit of the bill.</summary>
    private const decimal Ticks = 10_000_000_000;
    /// <summary>Models for other things than talking about a race, and older ones whose depth of thinking cannot be chosen.</summary>
    private static readonly string[] Others = ["imagine", "image", "video", "voice", "tts", "stt", "embed", "code", "build", "multi-agent", "grok-3", "grok-4-", "grok-4.20"];

    public override IReadOnlyList<string> Recommended(bool quick) => quick ? ["grok-4.3"] : ["grok-4.7"];

    protected override string ModelsAddress => Home + "/models";

    protected override string AnswersAddress => Home + "/responses";

    protected override WebHeader[] Headers(string key) => [new("Authorization", $"Bearer {key}")];

    protected override IEnumerable<string> ModelsIn(JsonElement root) => root.List("data").Select(model => model.Text("id"))
        .Where(id => id.StartsWith("grok-", StringComparison.Ordinal) && id != "grok-4" && !Others.Any(id.Contains));

    protected override StreamedAnswer Begin() => new Answer();

    protected override void WriteRequest(Utf8JsonWriter json, BrainRequest request, Action history)
    {
        // Only 4.3 can answer without thinking, and it knows no "high".
        var light = request.Model.StartsWith("grok-4.3", StringComparison.Ordinal);
        json.WriteString("model", request.Model);
        json.WriteBoolean("store", false);
        json.WriteBoolean("stream", true);
        json.WriteStartObject("reasoning");
        json.WriteString("effort", request.Depth switch { ThinkDepth.Off when light => "none", ThinkDepth.High when !light => "high", ThinkDepth.High or ThinkDepth.Medium => "medium", _ => "low" });
        json.WriteEndObject();
        json.WriteStartArray("include");
        json.WriteStringValue("reasoning.encrypted_content");
        json.WriteEndArray();
        // Without it the next question may land on a computer that has nothing in its cache.
        json.WriteString("prompt_cache_key", request.CacheKey);
        json.WriteNumber("max_output_tokens", request.Depth == ThinkDepth.Off && light ? request.MaxOutputTokens : request.MaxOutputTokens + RoomToThink(request.Depth));
        if (request.AnswerSchema is { } schema)
        {
            json.WriteStartObject("text");
            json.WriteStartObject("format");
            json.WriteString("type", "json_schema");
            json.WriteString("name", "answer");
            json.WriteBoolean("strict", true);
            json.WritePropertyName("schema");
            schema.WriteTo(json);
            json.WriteEndObject();
            json.WriteEndObject();
        }
        if (request.Tools.Count > 0)
        {
            json.WriteStartArray("tools");
            foreach (var tool in request.Tools)
            {
                json.WriteStartObject();
                json.WriteString("type", "function");
                json.WriteString("name", tool.Name);
                json.WriteString("description", tool.Description);
                json.WritePropertyName("parameters");
                tool.Schema.WriteTo(json);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            if (!request.MayLookUp) json.WriteString("tool_choice", "none");
        }
        json.WriteStartArray("input");
        WriteMessage(json, "system", $"{request.Rules}\n\n{Marks}");
        history();
        json.WriteEndArray();
    }

    protected override void WriteWhole(Utf8JsonWriter json, JsonElement raw)
    {
        foreach (var item in raw.EnumerateArray()) item.WriteTo(json);
    }

    /// <summary>Its look-ups are left out here and come as data: whether Grok accepts look-ups it has not made itself is not documented.</summary>
    protected override void WriteTold(Utf8JsonWriter json, string text, IReadOnlyList<ToolCall> calls)
    {
        if (HasText(text)) WriteMessage(json, "assistant", text);
    }

    protected override void WriteBetween(Utf8JsonWriter json, Between between)
    {
        if (!between.Told)
        {
            foreach (var result in between.Results)
            {
                json.WriteStartObject();
                json.WriteString("type", "function_call_output");
                json.WriteString("call_id", result.CallId);
                json.WriteString("output", result.ResultJson);
                json.WriteEndObject();
            }
        }
        foreach (var data in between.Data) WriteMessage(json, "user", data);
        foreach (var note in between.Notes) WriteMessage(json, "system", $"APP: {note}");
        foreach (var words in between.Words) WriteMessage(json, "user", $"DRIVER: {words}");
        if (between.Asked.Count + between.Facts.Count + between.Notes.Count + between.Words.Count == 0) WriteMessage(json, "user", Silence);
    }

    private static void WriteMessage(Utf8JsonWriter json, string role, string text)
    {
        json.WriteStartObject();
        json.WriteString("role", role);
        json.WriteString("content", text);
        json.WriteEndObject();
    }

    private sealed class Answer : StreamedAnswer
    {
        private readonly List<JsonElement> _items = [];
        private bool _refused;

        public override void Read(JsonElement entry)
        {
            switch (entry.Text("type"))
            {
                case "response.output_text.delta": Text.Append(entry.Text("delta")); break;
                case "response.refusal.delta": _refused = true; break;
                case "response.output_item.done" when entry.At("item").ValueKind == JsonValueKind.Object: _items.Add(entry.At("item")); break;
                case "response.completed": End(entry.At("response"), StopReason.Finished); break;
                case "response.incomplete": End(entry.At("response"), entry.At("response").At("incomplete_details").Text("reason") == "content_filter" ? StopReason.Refused : StopReason.CutOff); break;
                case "response.failed":
                    Count(entry.At("response").At("usage"));
                    throw AiFaults.From(entry.At("response"), "xai");
                case "error": throw AiFaults.From(entry, "xai");
            }
        }

        private void End(JsonElement response, StopReason reason)
        {
            Over = true;
            Count(response.At("usage"));
            // The finished answer repeats all of its items. Where it does not, they have come one by one before.
            if (response.List("output").ToList() is { Count: > 0 } all)
            {
                _items.Clear();
                _items.AddRange(all);
            }
            foreach (var item in _items.Where(item => item.Text("type") == "function_call")) Calls.Add(new ToolCall(item.Text("call_id"), item.Text("name"), AiJson.ObjectOrEmpty(item.Text("arguments"))));
            Reason = _refused ? StopReason.Refused : reason == StopReason.Finished && Calls.Count > 0 ? StopReason.NeedsTools : reason;
        }

        /// <summary>
        /// Cached tokens are part of the input. Hidden thinking is sometimes part of the output and sometimes not, but always
        /// part of the total. And Grok says to the last cent what the answer has cost.
        /// </summary>
        private void Count(JsonElement usage)
        {
            if (usage.ValueKind != JsonValueKind.Object) return;
            var input = usage.Number("input_tokens");
            var cached = usage.At("input_tokens_details").Number("cached_tokens");
            Counted = new AiUsage("", "", FreshTokens: Math.Max(0, input - cached), CachedTokens: cached, OutputTokens: Math.Max(usage.Number("output_tokens"), usage.Number("total_tokens") - input),
                CostUsd: usage.At("cost_in_usd_ticks").ValueKind == JsonValueKind.Number ? usage.Number("cost_in_usd_ticks") / Ticks : null);
        }

        protected override void WriteWhole(Utf8JsonWriter json)
        {
            json.WriteStartArray();
            foreach (var item in _items) item.WriteTo(json);
            json.WriteEndArray();
        }
    }
}
