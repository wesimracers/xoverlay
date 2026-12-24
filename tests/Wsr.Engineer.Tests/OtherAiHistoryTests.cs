using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// Each service refuses a conversation that does not come back exactly as it wants it, and then the engineer is silent for
/// the rest of the race. So a whole evening is played against strict stand-ins that check every documented rule.
/// </summary>
public sealed class OtherAiHistoryTests
{
    private readonly FakeWeb _web = new();
    private readonly OtherAiTill _till = new();

    [Theory]
    [InlineData("anthropic")]
    [InlineData("google")]
    [InlineData("xai")]
    public async Task Two_hundred_questions_keep_every_rule(string provider)
    {
        var (brain, service, model) = Open(provider);

        var history = await PlayAsync(brain, model, questions: 200);

        Assert.Empty(service.Complaints);
        Assert.True(service.ThinkingChecked > 5000, $"only {service.ThinkingChecked} pieces of thinking came back");
        Assert.True(history.OfType<BrainTurn>().Count(turn => turn.Calls.Count > 0) > 50);
        Assert.Equal(service.Accepted, _till.Usages.Count);
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("google")]
    [InlineData("xai")]
    public async Task A_conversation_the_service_refuses_goes_on_without_its_thinking(string provider)
    {
        var (brain, service, model) = Open(provider);
        var history = await PlayAsync(brain, model, questions: 8);
        service.Forget();
        history.Add(new DriverSaid("and now?"));

        var (text, done) = await brain.RunAsync(OtherAi.Ask(model, history, mayLookUp: false));

        Assert.NotEmpty(text);
        Assert.Single(service.Complaints);
        // The old answers are never tried again, the new one comes back whole.
        var before = service.ThinkingChecked;
        history.AddRange([done.Turn, new DriverSaid("and then?")]);
        await brain.RunAsync(OtherAi.Ask(model, history));
        Assert.Single(service.Complaints);
        Assert.Equal(before + 1, service.ThinkingChecked);
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("google")]
    [InlineData("xai")]
    public async Task A_conversation_goes_on_with_another_service(string provider)
    {
        var (first, _, firstModel) = Open(provider == "xai" ? "google" : "xai");
        var history = await PlayAsync(first, firstModel, questions: 20);
        var (second, service, model) = Open(provider);
        history.Add(new DriverSaid("Still there?"));

        var (text, _) = await second.RunAsync(OtherAi.Ask(model, history));

        Assert.NotEmpty(text);
        Assert.Empty(service.Complaints);
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("google")]
    [InlineData("xai")]
    public async Task A_look_up_without_an_answer_does_not_break_the_conversation(string provider)
    {
        var (brain, service, model) = Open(provider);
        var history = await PlayAsync(brain, model, questions: 2);
        BrainDone done;
        do (_, done) = await brain.RunAsync(OtherAi.Ask(model, [.. history, new DriverSaid("Look it up.")]));
        while (done.Reason != StopReason.NeedsTools);

        // The app was closed in the middle of the look-up.
        await brain.RunAsync(OtherAi.Ask(model, [.. history, new DriverSaid("Look it up."), done.Turn, new DriverSaid("Hello?")]));

        Assert.Empty(service.Complaints);
    }

    private (IBrain Brain, StrictService Service, string Model) Open(string provider)
    {
        StrictService service = provider switch { "anthropic" => new StrictClaude(), "google" => new StrictGemini(), _ => new StrictGrok() };
        var (address, model) = OtherAi.Of(provider);
        for (var i = 0; i < 600; i++) _web.On(address, service.Answer);
        return (OtherAi.Brain(provider, _web, _till), service, model);
    }

    /// <summary>
    /// A long evening with everything that happens to a conversation: pressed again before the answer came, cut off while
    /// speaking, new rules, another model for one answer, calls nobody has asked for.
    /// </summary>
    private static async Task<List<BrainItem>> PlayAsync(IBrain brain, string model, int questions)
    {
        var history = new List<BrainItem>();
        for (var i = 1; i <= questions; i++)
        {
            history.Add(new RaceFacts($$$"""{"lap":{{{i}}},"ahead":{"name":"{{{OtherAi.Trap}}}","gap_s":{{{i % 9}}}.5}}"""));
            if (i % 7 == 0) history.Add(new OperatorNote($"From now on: level {i}."));
            if (i % 10 != 0) history.Add(new DriverSaid($"question {i}"));
            if (i % 9 == 0)
            {
                // The first pieces of the answer were there already. They are thrown away.
                await foreach (var _ in brain.RunAsync(OtherAi.Ask(model, history), default)) break;
                continue;
            }
            if (i % 17 == 0)
            {
                history.Add(new BrainTurn("race-1", "somebody-else", "One moment.", [new ToolCall($"call:{i}", "get_car", i % 2 == 0 ? """{"car":"7"}""" : "{broken")], JsonElement.Parse("""[{"type":"foreign"}]""")));
                history.Add(new ToolAnswered($"call:{i}", "get_car", $$"""{"name":"{{OtherAi.Trap}}"}""", false));
            }
            for (var round = 0; ; round++)
            {
                var (text, done) = await brain.RunAsync(OtherAi.Ask(model, [.. history], mayLookUp: round < 2));
                if (done.Reason == StopReason.NeedsTools)
                {
                    Assert.True(round < 2);
                    history.Add(done.Turn);
                    // The results come back in any order.
                    history.AddRange(done.Turn.Calls.Reverse().Select(call => new ToolAnswered(call.Id, call.Name, $$"""{"name":"{{OtherAi.Trap}}","call":"{{call.Id}}"}""", call.Id.EndsWith('3'))));
                    continue;
                }
                history.Add(i % 13 == 0 ? new EngineerSaid(text[..(text.Length / 2)]) : done.Turn);
                break;
            }
            if (i % 23 == 0) history.Add(new EngineerSaid("Car 31 has pitted."));
        }
        return history;
    }

    /// <summary>Looks at every conversation, and answers with status 400 when a rule is broken.</summary>
    private abstract class StrictService
    {
        private readonly Dictionary<string, string> _known = [];
        private int _answers;

        public List<string> Complaints { get; } = [];
        /// <summary>How many pieces of hidden thinking came back as they had to.</summary>
        public int ThinkingChecked { get; protected set; }
        public int Accepted { get; private set; }

        public WebAnswer Answer(WebCall call)
        {
            var request = JsonElement.Parse(call.Body.Span);
            try
            {
                Check(request);
            }
            catch (InvalidOperationException error)
            {
                Complaints.Add(error.Message);
                return FakeWeb.Reply(400, $$$"""{"error":{"code":"invalid_request","type":"invalid_request_error","message":"{{{error.Message}}}"}}""");
            }
            Accepted++;
            var number = ++_answers;
            return OtherAi.Stream(Say(number, !MayLookUp(request) ? 0 : number % 15 == 0 ? 3 : number % 3 == 0 ? 1 : 0));
        }

        /// <summary>From now on it does not know its own answers any more, as after a change on its side.</summary>
        public abstract void Forget();

        /// <summary>The same JSON, in whatever order. Looked at closely only once, the whole conversation comes back with every question.</summary>
        protected bool IsSame(JsonElement json, string made) => _known.TryGetValue(json.GetRawText(), out var known) ? known == made : (_known[json.GetRawText()] = OtherAi.Same(json)) == made;

        protected abstract void Check(JsonElement request);

        protected abstract bool MayLookUp(JsonElement request);

        protected abstract IEnumerable<string> Say(int number, int calls);

        protected static void Rule(bool kept, string rule)
        {
            if (!kept) throw new InvalidOperationException(rule);
        }
    }

    /// <summary>Claude signs its thinking together with everything before it: one changed word, and the signature is void.</summary>
    private sealed class StrictClaude : StrictService
    {
        private readonly Dictionary<string, (int Before, string Previous)> _signatures = [];
        private int _before;
        private string _last = "";

        public override void Forget() => _signatures.Clear();

        protected override bool MayLookUp(JsonElement request) => !request.TryGetProperty("tool_choice", out var choice) || choice.GetProperty("type").GetString() != "none";

        protected override IEnumerable<string> Say(int number, int calls)
        {
            _signatures[$"signature-{number}"] = (HashCode.Combine(_before, "assistant"), _last);
            yield return """{"type":"message_start","message":{"usage":{"input_tokens":10,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1}}}""";
            yield return """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""";
            yield return $$$"""{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"signature-{{{number}}}"}}""";
            yield return """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}""";
            yield return $$$"""{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"{{{(calls > 0 ? "\\n\\n" : $"Answer {number}, all fine.")}}}"}}""";
            for (var i = 0; i < calls; i++)
                yield return $$$$"""{"type":"content_block_start","index":{{{{i + 2}}}},"content_block":{"type":"tool_use","id":"toolu_{{{{number}}}}_{{{{i}}}}","name":"get_car","input":{}}}""";
            yield return $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{(calls > 0 ? "tool_use" : "end_turn")}}}"},"usage":{"output_tokens":7}}""";
            yield return """{"type":"message_stop"}""";
        }

        protected override void Check(JsonElement request)
        {
            (_before, _last) = (HashCode.Combine(request.GetProperty("system").GetRawText(), request.GetProperty("tools").GetRawText()), "");
            foreach (var field in new[] { "temperature", "top_p", "top_k" }) Rule(!request.TryGetProperty(field, out _), $"{field} is not supported");
            Rule(request.GetRawText().Split("cache_control").Length - 1 <= 4, "at most 4 cache marks");
            var names = request.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToHashSet();
            var open = new List<string>();
            var role = "";
            foreach (var message in request.GetProperty("messages").EnumerateArray())
            {
                var previous = role;
                role = message.GetProperty("role").GetString()!;
                Rule(previous.Length > 0 || role == "user", "the first message must be from the user");
                Rule(role != previous, "two messages of the same role in a row");
                Rule(role != "system" || previous == "user", "a system message must follow a user message");
                Rule(previous != "system" || role == "assistant", "a system message must be followed by an assistant message");
                Rule(open.Count == 0 || role == "user", "tool_use ids were found without tool_result blocks immediately after");
                _before = HashCode.Combine(_before, role);
                var kind = "";
                foreach (var block in message.GetProperty("content").EnumerateArray())
                {
                    var before = kind;
                    kind = block.GetProperty("type").GetString()!;
                    switch (kind)
                    {
                        case "text":
                            Rule(!string.IsNullOrWhiteSpace(block.GetProperty("text").GetString()), "text content blocks must contain non-whitespace text");
                            Rule(!block.GetProperty("text").GetString()!.Contains(OtherAi.Trap, StringComparison.Ordinal), "a stranger speaks as the driver");
                            break;
                        case "tool_use":
                            Rule(block.GetProperty("id").GetString()!.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-'), "tool_use.id: string should match pattern");
                            Rule(names.Contains(block.GetProperty("name").GetString()), "unknown tool");
                            Rule(block.GetProperty("input").ValueKind == JsonValueKind.Object, "input must be an object");
                            open.Add(block.GetProperty("id").GetString()!);
                            break;
                        case "tool_result":
                            Rule(before is "" or "tool_result", "tool_result blocks must come first");
                            Rule(open.Remove(block.GetProperty("tool_use_id").GetString()!), "unexpected tool_use_id");
                            break;
                        case "thinking":
                            var signature = block.GetProperty("signature").GetString()!;
                            Rule(_signatures.TryGetValue(signature, out var made) && made == (_before, _last), "Invalid signature in thinking block. The block is bound to a different conversation");
                            _last = signature;
                            ThinkingChecked++;
                            continue;
                    }
                    _before = HashCode.Combine(_before, block.GetRawText());
                }
                Rule(kind.Length > 0, "content must not be empty");
                Rule(role != "assistant" || kind != "thinking", "the final block in an assistant message cannot be thinking");
                Rule(role != "user" || open.Count == 0, "tool_use ids were found without tool_result blocks immediately after");
            }
            Rule(role != "assistant", "the conversation must end with a user message");
        }
    }

    /// <summary>Gemini wants every step of its answers back as it was, all of them or none, and accepts no look-up it has not signed.</summary>
    private sealed class StrictGemini : StrictService
    {
        private readonly Dictionary<string, (string Step, string Next)> _signed = [];

        public override void Forget() => _signed.Clear();

        protected override bool MayLookUp(JsonElement request) => !request.GetProperty("generation_config").TryGetProperty("tool_choice", out var choice) || choice.GetString() != "none";

        protected override IEnumerable<string> Say(int number, int calls)
        {
            string Call(int i) => $$$"""{"id":"call{{{number}}}{{{i}}}","signature":"call-{{{number}}}-{{{i}}}","type":"function_call","name":"get_car","arguments":{"car":"{{{i}}}"}}""";
            _signed[$"thought-{number}"] = (OtherAi.Same(JsonElement.Parse($$"""{"type":"thought","signature":"thought-{{number}}"}""")), calls > 0 ? "function_call" : "model_output");
            for (var i = 0; i < calls; i++) _signed[$"call-{number}-{i}"] = (OtherAi.Same(JsonElement.Parse(Call(i))), i < calls - 1 ? "function_call" : "function_result");

            yield return """{"interaction":{"id":"v1_a","status":"in_progress","object":"interaction"},"event_type":"interaction.created"}""";
            yield return """{"index":0,"step":{"type":"thought"},"event_type":"step.start"}""";
            yield return $$$"""{"index":0,"delta":{"signature":"thought-{{{number}}}","type":"thought_signature"},"event_type":"step.delta"}""";
            for (var i = 0; i < calls; i++)
            {
                yield return $$"""{"index":{{i + 1}},"step":{{Call(i).Replace($$"""{"car":"{{i}}"}""", "{}", StringComparison.Ordinal)}},"event_type":"step.start"}""";
                yield return $$$"""{"index":{{{i + 1}}},"delta":{"arguments":"{\"car\":","type":"arguments_delta"},"event_type":"step.delta"}""";
                yield return $$$"""{"index":{{{i + 1}}},"delta":{"arguments":"\"{{{i}}}\"}","type":"arguments_delta"},"event_type":"step.delta"}""";
            }
            if (calls == 0)
            {
                yield return """{"index":1,"step":{"type":"model_output"},"event_type":"step.start"}""";
                yield return $$$"""{"index":1,"delta":{"text":"Answer {{{number}}}, all fine.","type":"text"},"event_type":"step.delta"}""";
            }
            yield return $$$"""{"interaction":{"status":"{{{(calls > 0 ? "requires_action" : "completed")}}}","usage":{"total_input_tokens":10,"total_output_tokens":5}},"event_type":"interaction.completed"}""";
            yield return "[DONE]";
        }

        protected override void Check(JsonElement request)
        {
            Rule(!request.GetProperty("store").GetBoolean(), "nothing may be stored");
            Rule(!request.GetProperty("system_instruction").GetString()!.Contains(OtherAi.Trap, StringComparison.Ordinal), "a stranger gives the rules");
            var open = new Dictionary<string, string>();
            var (before, expected) = ("", "");
            foreach (var step in request.GetProperty("input").EnumerateArray())
            {
                var kind = step.GetProperty("type").GetString()!;
                Rule(before.Length > 0 || kind == "user_input", "the first step must be user_input");
                Rule(expected.Length == 0 || kind == expected, "a step without the one that came after it");
                expected = "";
                Rule(open.Count == 0 || kind is "function_call" or "function_result", "a function_call without its function_result");
                switch (kind)
                {
                    case "user_input" or "model_output":
                        var texts = step.GetProperty("content").EnumerateArray().Select(content => content.GetProperty("text").GetString()!).ToList();
                        Rule(texts.Count > 0 && !texts.Any(string.IsNullOrWhiteSpace), "empty text");
                        Rule(kind == "model_output" || texts.TrueForAll(text => text.StartsWith("RACE DATA", StringComparison.Ordinal) || !text.Contains(OtherAi.Trap, StringComparison.Ordinal)), "a stranger speaks as the driver");
                        break;
                    case "thought" or "function_call":
                        Rule(step.TryGetProperty("signature", out var signature) && _signed.TryGetValue(signature.GetString()!, out var made) && IsSame(step, made.Step), "a step without a valid signature");
                        expected = _signed[signature.GetString()!].Next;
                        if (kind == "thought") ThinkingChecked++;
                        else open.Add(step.GetProperty("id").GetString()!, step.GetProperty("name").GetString()!);
                        break;
                    case "function_result":
                        Rule(open.Remove(step.GetProperty("call_id").GetString()!, out var name) && name == step.GetProperty("name").GetString(), "function_result without its function_call");
                        break;
                    default: throw new InvalidOperationException($"unknown step {kind}");
                }
                before = kind;
            }
            Rule(before is "user_input" or "function_result", "the last step must be user_input or function_result");
        }
    }

    /// <summary>Grok wants its thinking back in front of what came after it, and one output for each of its calls.</summary>
    private sealed class StrictGrok : StrictService
    {
        private readonly Dictionary<string, (string Item, string Next)> _made = [];

        public override void Forget() => _made.Clear();

        protected override bool MayLookUp(JsonElement request) => !request.TryGetProperty("tool_choice", out var choice) || choice.GetString() != "none";

        protected override IEnumerable<string> Say(int number, int calls)
        {
            List<string> items = [$$"""{"type":"reasoning","id":"rs_{{number}}","summary":[],"encrypted_content":"secret-{{number}}","status":"completed"}"""];
            for (var i = 0; i < calls; i++) items.Add($$$"""{"type":"function_call","id":"fc_{{{number}}}_{{{i}}}","call_id":"call-{{{number}}}-{{{i}}}","name":"get_car","arguments":"{\"car\":\"{{{i}}}\"}","status":"completed"}""");
            if (calls == 0) items.Add($$$"""{"type":"message","id":"msg_{{{number}}}","role":"assistant","status":"completed","content":[{"type":"output_text","text":"Answer {{{number}}}, all fine.","annotations":[]}]}""");
            for (var i = 0; i < items.Count; i++)
            {
                var item = JsonElement.Parse(items[i]);
                _made[item.GetProperty("id").GetString()!] = (OtherAi.Same(item), i + 1 < items.Count ? JsonElement.Parse(items[i + 1]).GetProperty("id").GetString()! : "");
            }

            yield return """{"sequence_number":0,"type":"response.created","response":{"id":"r","status":"in_progress","output":[]}}""";
            if (calls == 0) yield return $$"""{"sequence_number":4,"type":"response.output_text.delta","delta":"Answer {{number}}, all fine.","output_index":1}""";
            foreach (var item in items) yield return $$"""{"type":"response.output_item.done","item":{{item}}}""";
            yield return $$$$"""{"type":"response.completed","response":{"id":"r","status":"completed","output":[{{{{string.Join(',', items)}}}}],"usage":{"input_tokens":10,"output_tokens":5,"total_tokens":15}}}""";
        }

        protected override void Check(JsonElement request)
        {
            Rule(!request.GetProperty("store").GetBoolean(), "nothing may be stored");
            var open = new HashSet<string>();
            var expected = "";
            var last = "";
            var first = true;
            foreach (var item in request.GetProperty("input").EnumerateArray())
            {
                var kind = item.TryGetProperty("type", out var type) ? type.GetString()! : "";
                Rule(!first || item.GetProperty("role").GetString() == "system", "the rules come first");
                first = false;
                if (kind == "function_call_output")
                {
                    Rule(expected.Length == 0, "reasoning without the item that came after it");
                    Rule(open.Remove(item.GetProperty("call_id").GetString()!), "No tool call found for function call output");
                }
                else if (kind.Length > 0)
                {
                    var id = item.GetProperty("id").GetString()!;
                    Rule(_made.TryGetValue(id, out var made) && IsSame(item, made.Item), "an item is not as it was");
                    Rule(expected.Length == 0 || expected == id, "reasoning without the item that came after it");
                    expected = made.Next;
                    if (kind == "reasoning") ThinkingChecked++;
                    if (kind == "function_call") open.Add(item.GetProperty("call_id").GetString()!);
                }
                else
                {
                    var text = item.GetProperty("content").GetString()!;
                    Rule(expected.Length == 0, "reasoning without the item that came after it");
                    Rule(open.Count == 0, "No tool output found for function call");
                    Rule(item.GetProperty("role").GetString() is "system" or "user" or "assistant", "unknown role");
                    Rule(!string.IsNullOrWhiteSpace(text), "empty text");
                    Rule(!text.Contains(OtherAi.Trap, StringComparison.Ordinal) || (item.GetProperty("role").GetString() == "user" && text.StartsWith("RACE DATA", StringComparison.Ordinal)), "a stranger speaks as the driver");
                }
                last = kind.Length > 0 ? kind : item.GetProperty("role").GetString()!;
            }
            Rule(open.Count == 0, "No tool output found for function call");
            Rule(last is "user" or "system" or "function_call_output", "the last item must be new");
        }
    }
}
