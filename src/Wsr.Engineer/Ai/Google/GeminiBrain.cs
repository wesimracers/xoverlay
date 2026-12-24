using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.Google;

/// <summary>Gemini through the Interactions service, which keeps nothing: every call carries the whole conversation as a list of steps.</summary>
internal sealed class GeminiBrain(IWeb web, ICredentials credentials, ISpending spending) : WebBrain("google", Home, web, credentials, spending)
{
    public const string Home = "https://generativelanguage.googleapis.com/v1beta";
    /// <summary>Models for other things than talking about a race. Those of the second generation do not know the levels of thinking.</summary>
    private static readonly string[] Others = ["gemini-2", "image", "omni", "banana", "tts", "live", "audio", "transcribe", "embedding", "robotics", "computer", "decision", "customtools"];

    public override IReadOnlyList<string> Recommended(bool quick) => quick ? ["gemini-helium", "gemini-3.5-flash-lite"] : ["gemini-4-neon", "gemini-4-carbon"];

    protected override string ModelsAddress => Home + "/models?pageSize=1000";

    protected override string AnswersAddress => Home + "/interactions?alt=sse";

    public static WebHeader[] HeadersFor(string key) => [new("x-goog-api-key", key), new("Api-Revision", "2026-05-20")];

    protected override WebHeader[] Headers(string key) => HeadersFor(key);

    protected override IEnumerable<string> ModelsIn(JsonElement root) => root.List("models").Select(model => model.Text("name").Replace("models/", "", StringComparison.Ordinal))
        .Where(id => id.StartsWith("gemini-", StringComparison.Ordinal) && !Others.Any(id.Contains));

    protected override StreamedAnswer Begin() => new Answer();

    protected override void WriteRequest(Utf8JsonWriter json, BrainRequest request, Action history)
    {
        json.WriteString("model", request.Model);
        json.WriteBoolean("store", false);
        json.WriteBoolean("stream", true);
        json.WriteString("system_instruction", $"{request.Rules}\n\n{Marks}");
        json.WriteStartObject("generation_config");
        json.WriteString("thinking_level", LevelOf(request.Model, request.Depth));
        json.WriteNumber("max_output_tokens", request.MaxOutputTokens + RoomToThink(request.Depth));
        if (!request.MayLookUp) json.WriteString("tool_choice", "none");
        json.WriteEndObject();
        if (request.AnswerSchema is { } schema)
        {
            json.WriteStartObject("response_format");
            json.WriteString("type", "text");
            json.WriteString("mime_type", "application/json");
            json.WritePropertyName("schema");
            schema.WriteTo(json);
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
        }
        json.WriteStartArray("input");
        history();
        json.WriteEndArray();
    }

    protected override void WriteWhole(Utf8JsonWriter json, JsonElement raw)
    {
        foreach (var step in raw.EnumerateArray()) step.WriteTo(json);
    }

    /// <summary>Its look-ups are left out here and come as data: Gemini refuses look-ups without its own signature.</summary>
    protected override void WriteTold(Utf8JsonWriter json, string text, IReadOnlyList<ToolCall> calls)
    {
        if (HasText(text)) WriteTexts(json, "model_output", [text]);
    }

    /// <summary>Our own rules are marked text too. The step meant for them is a preview, and the quick models do not know it.</summary>
    protected override void WriteBetween(Utf8JsonWriter json, Between between)
    {
        if (!between.Told)
        {
            foreach (var result in between.Results)
            {
                json.WriteStartObject();
                json.WriteString("type", "function_result");
                json.WriteString("name", result.Name);
                json.WriteString("call_id", result.CallId);
                if (result.IsError) json.WriteBoolean("is_error", true);
                json.WriteStartArray("result");
                WriteText(json, result.ResultJson);
                json.WriteEndArray();
                json.WriteEndObject();
            }
        }
        string[] texts = [.. between.Data, .. between.Notes.Select(note => $"APP: {note}"), .. between.Words.Select(words => $"DRIVER: {words}")];
        if (texts.Length > 0) WriteTexts(json, "user_input", texts);
        else if (between.Asked.Count == 0) WriteTexts(json, "user_input", [Silence]);
    }

    private static string LevelOf(string model, ThinkDepth depth) => depth switch
    {
        ThinkDepth.High => "high",
        ThinkDepth.Medium => "medium",
        // The other models cannot go below "low".
        ThinkDepth.Off when model.Contains("flash-lite", StringComparison.Ordinal) || model.Contains("helium", StringComparison.Ordinal) => "minimal",
        _ => "low",
    };

    private static void WriteTexts(Utf8JsonWriter json, string kind, IEnumerable<string> texts)
    {
        json.WriteStartObject();
        json.WriteString("type", kind);
        json.WriteStartArray("content");
        foreach (var text in texts) WriteText(json, text);
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteText(Utf8JsonWriter json, string text)
    {
        json.WriteStartObject();
        json.WriteString("type", "text");
        json.WriteString("text", text);
        json.WriteEndObject();
    }

    private sealed class Answer : StreamedAnswer
    {
        private readonly SortedDictionary<long, GrowingPart> _steps = [];

        public override void Read(JsonElement entry)
        {
            switch (entry.Text("event_type"))
            {
                case "step.start" when entry.At("step").ValueKind == JsonValueKind.Object:
                    var started = new GrowingPart(entry.At("step"));
                    _steps[entry.Number("index")] = started;
                    foreach (var content in started.Start.List("content")) Say(started, content.Text("text"));
                    break;
                case "step.delta" when _steps.TryGetValue(entry.Number("index"), out var step):
                    var delta = entry.At("delta");
                    switch (delta.Text("type"))
                    {
                        case "text": Say(step, delta.Text("text")); break;
                        case "arguments_delta": step.Grow("arguments", delta.Text("arguments")); break;
                        case "thought_signature": step.Grow("signature", delta.Text("signature")); break;
                        case "thought_summary" when delta.At("content").ValueKind == JsonValueKind.Object: step.Grow("summary", delta.At("content")); break;
                    }
                    break;
                case "interaction.completed":
                    Over = true;
                    Count(entry.At("interaction").At("usage"));
                    End(entry.At("interaction").Text("status"));
                    break;
                case "error":
                    var error = AiFaults.From(entry, "google");
                    if (error.Error.Kind != AiErrorKind.Refused) throw error;
                    (Reason, Over) = (StopReason.Refused, true);
                    break;
            }
        }

        private void Say(GrowingPart step, string words)
        {
            if (step.Kind != "model_output") return;
            step.Grow("text", words);
            Text.Append(words);
        }

        private void End(string status)
        {
            Calls.AddRange(_steps.Values.Where(step => step.Kind == "function_call").Select(step => new ToolCall(step.Start.Text("id"), step.Start.Text("name"), step.InputOf("arguments"))));
            Reason = status switch
            {
                "completed" or "requires_action" => Calls.Count > 0 ? StopReason.NeedsTools : StopReason.Finished,
                "failed" or "cancelled" => throw AiFaults.New(AiErrorKind.Unknown, "google", status),
                _ => StopReason.CutOff,
            };
        }

        /// <summary>Cached tokens are part of the input as Google counts, hidden thinking is not part of the output.</summary>
        private void Count(JsonElement usage)
        {
            if (usage.ValueKind != JsonValueKind.Object) return;
            var cached = usage.Number("total_cached_tokens");
            Counted = new AiUsage("", "", FreshTokens: Math.Max(0, usage.Number("total_input_tokens") - cached) + usage.Number("total_tool_use_tokens"), CachedTokens: cached,
                OutputTokens: usage.Number("total_output_tokens") + usage.Number("total_thought_tokens"));
        }

        protected override void WriteWhole(Utf8JsonWriter json)
        {
            json.WriteStartArray();
            foreach (var step in _steps.Values)
            {
                if (step.Kind != "model_output") step.Write(json, "arguments");
                else if (HasText(step.TextOf("text"))) WriteTexts(json, "model_output", [step.TextOf("text")]);
            }
            json.WriteEndArray();
        }
    }
}
