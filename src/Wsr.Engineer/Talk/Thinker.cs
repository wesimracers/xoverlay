using System.Text;
using Wsr.Core.Race;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

internal enum Outcome : byte
{
    Answered,
    /// <summary>A form was filled in. Whoever keeps it reads it back.</summary>
    Noted,
    /// <summary>There was nothing he could say that the facts show.</summary>
    Nothing,
}

/// <summary>One question on its way through the brains.</summary>
/// <param name="Say">Takes a sentence that has passed the check.</param>
/// <param name="PassedOn">The brain that takes its time has it now, or has it from the beginning.</param>
/// <param name="Forecast">Learns that a forecast was noted, and what stood there before. On the race thread.</param>
internal sealed record Inquiry(Story Story, string Question, Action<Checked> Say, Action PassedOn, Action<RaceState, IReadOnlyList<RainPoint>> Forecast, CancellationToken Stop)
{
    /// <summary>Learns that a setting is about to change, with an empty text, and then what has changed, see <see cref="AppTools.Told"/>.</summary>
    public Action<string> Changes { get; init; } = static _ => { };
}

/// <summary>
/// Gets an answer from the brains and lets through only what the facts show. The quick one answers or passes the question on;
/// both can look things up. A sentence that is wrong is never spoken: he gets one chance to say it right.
/// </summary>
/// <param name="direct">Handles what needs no brain, as if the driver had said it in the words we know. On the race thread.</param>
internal sealed class Thinker(RadioSetup setup, IRaceAccess race, Func<Heard, RaceState, bool> direct, SpeakingTime time, TimeProvider clock)
{
    public const string PassOn = "think_longer";
    private const int QuickRounds = 2, DeepRounds = 4;
    /// <summary>Looking for a setting and changing it are two rounds already, and the first value may not be possible.</summary>
    private readonly int _quickRounds = QuickRounds + (setup.Knows.HasHands ? 1 : 0);
    /// <summary>Seconds of speech. Somebody who drives cannot listen longer, whatever the brain thinks.</summary>
    private const float MostWhileDriving = 9, MostStanding = 45;
    /// <summary>Seconds after which the line to a service has gone cold.</summary>
    private const double ColdAfter = 90;

    private static readonly ToolSpec PassOnTool = new(PassOn, "Hands the question to a colleague who can think longer. He answers the driver himself.",
        System.Text.Json.JsonElement.Parse("""{"type":"object","properties":{"about":{"type":"string","description":"In a few English words: what has to be thought about."}},"required":["about"],"additionalProperties":false}"""));

    private readonly Language _language = Languages.Parse(setup.Settings.Language);
    private readonly bool _canPassOn = setup.Parts is { Quick.Part: not null, Deep.Part: not null };
    private readonly string _aside = Guid.NewGuid().ToString("N");
    private long _used;

    public bool CanThink => setup.Parts.Quick.Part is not null || setup.Parts.Deep.Part is not null;

    private string QuickRules => field ??= Rules.For(setup.Settings, deep: false, _canPassOn, setup.Knows.HasHands);
    private string DeepRules => field ??= Rules.For(setup.Settings, deep: true, canPassOn: false, setup.Knows.HasHands);
    private IReadOnlyList<ToolSpec> QuickTools => field ??= [.. DeepTools, .. _canPassOn ? [PassOnTool] : Array.Empty<ToolSpec>()];
    private IReadOnlyList<ToolSpec> DeepTools => field ??= [.. setup.Knows.LookUps, .. setup.Knows.IsOver ? [] : new[] { Forms.Remind, Forms.Forecast, Forms.Stop }, .. setup.Knows.HasGarage ? [Forms.Setup] : Array.Empty<ToolSpec>()];

    /// <summary>The driver has begun to talk: whoever will answer can get ready.</summary>
    public async Task WarmUpAsync(Story story, CancellationToken stop)
    {
        if (setup.Parts.Quick is not { Part: { } brain, Model: var model } || (_used != 0 && clock.GetElapsedTime(_used).TotalSeconds < ColdAfter)) return;
        _used = clock.GetTimestamp();
        await brain.WarmUpAsync(new BrainRequest(model, ThinkDepth.Off, QuickRules, QuickTools, [], 100, story.Key), stop);
    }

    /// <exception cref="AiException">The services do not work. Sentences may have been given out before.</exception>
    public async Task<Outcome> AnswerAsync(Inquiry inquiry)
    {
        var (facts, driving) = await race.AskAsync(race => (setup.Knows.Picture(race, setup.Rules), race is { Live: true, Frame.Player.Driving: true }), inquiry.Stop);
        inquiry.Story.Asked(inquiry.Question, facts.ToJson(), driving);
        var (quick, deep) = (setup.Parts.Quick, setup.Parts.Deep);
        var said = false;
        var watched = inquiry with
        {
            Say = sentence =>
            {
                said = true;
                inquiry.Say(sentence);
            },
        };
        var passedOn = false;
        if (quick.Part is not null)
        {
            try
            {
                if (await RunAsync(quick, isDeep: false, watched, facts, driving, _canPassOn) is { } outcome) return outcome;
                passedOn = true;
            }
            // Another company may still work. The same one has the same trouble.
            catch (AiException) when (!said && deep.Part is not null && deep.Part.Provider != quick.Part.Provider)
            {
            }
        }
        inquiry.PassedOn();
        try
        {
            return await RunAsync(deep, isDeep: true, watched, facts, driving, canPassOn: false) ?? Outcome.Nothing;
        }
        catch (AiException) when (passedOn && !said)
        {
            return await RunAsync(quick, isDeep: false, watched, facts, driving, canPassOn: false) ?? Outcome.Nothing;
        }
    }

    /// <returns>Null when he passes the question on.</returns>
    private async Task<Outcome?> RunAsync(Chosen<IBrain> brain, bool isDeep, Inquiry inquiry, FactSheet known, bool driving, bool canPassOn)
    {
        var (story, stop) = (inquiry.Story, inquiry.Stop);
        var (rounds, repaired) = (0, false);
        var written = new StringBuilder();
        var length = 0f;
        // An answer that was not spoken and what was wrong with it. It does not stay in the story.
        List<BrainItem> refused = [];
        while (true)
        {
            var check = new SentenceCheck(_language, known, inquiry.Question);
            var stream = new SentenceStream();
            (string Sentence, string Why)? wrong = null;
            BrainDone? done = null;
            var request = new BrainRequest(brain.Model, isDeep ? driving ? ThinkDepth.Low : ThinkDepth.Medium : ThinkDepth.Off, isDeep ? DeepRules : QuickRules, isDeep ? DeepTools : QuickTools,
                [.. story.Items, .. refused], (driving, isDeep) switch { (true, false) => 120, (true, true) => 160, (false, false) => 400, _ => 600 },
                isDeep ? story.Key + "d" : story.Key, MayLookUp: !repaired && rounds < (isDeep ? DeepRounds : _quickRounds));
            await foreach (var news in brain.Part!.RunAsync(request, stop))
            {
                if (news is BrainText { Delta: var words }) foreach (var sentence in stream.Add(words)) Take(sentence);
                else if (news is BrainDone end) done = end;
            }
            _used = clock.GetTimestamp();
            if (done is null) throw AiFaults.New(AiErrorKind.Network, brain.Part!.Provider, "cut_off");
            // What was cut off for its length ends in the middle of a sentence.
            if (done.Reason != StopReason.CutOff) Take(stream.End());

            if (done.Reason == StopReason.Refused)
            {
                story.TakeBack();
                return Ended();
            }
            if (done.Reason == StopReason.NeedsTools && done.Turn.Calls.Count > 0)
            {
                if (canPassOn && done.Turn.Calls.Any(call => call.Name == PassOn)) return null;
                if (rounds++ > DeepRounds) return Ended();
                var (answers, isNoted) = await LookUpAsync(done.Turn.Calls, known, inquiry);
                story.Add([done.Turn, .. answers]);
                if (isNoted) return Outcome.Noted;
                continue;
            }
            if (wrong is not var (refusedWords, why) || repaired)
            {
                // What was refused does not stay in the story, or he would build on it.
                story.Add(repaired || wrong is not null ? new EngineerSaid(written.ToString()) : done.Turn);
                return Ended();
            }
            repaired = true;
            refused = [done.Turn, Story.Data(("not_spoken", refusedWords), ("because", why), ("he_has_heard", written.ToString())), new OperatorNote(Rules.Repair)];

            void Take(string sentence)
            {
                // What follows a wrong sentence may rest on it.
                if (sentence.Length == 0 || wrong is not null || length > (driving ? MostWhileDriving : MostStanding)) return;
                var result = check.Check(sentence, brief: driving);
                if (!result.Ok) wrong = (sentence, result.Complaint);
                if (!result.Ok || !result.Text.Any(char.IsLetter)) return;
                length += time.Seconds(result.Text);
                written.Append(written.Length > 0 ? " " : "").Append(sentence);
                inquiry.Say(result);
            }
        }

        Outcome Ended() => written.Length > 0 ? Outcome.Answered : Outcome.Nothing;
    }

    /// <summary>A look-up on its way, or a form, with what is wrong about it.</summary>
    private readonly record struct Begun(ToolCall Call, string Complaint, Task<FactSheet>? Sheet);

    /// <summary>All look-ups of one round see the same moment of the race.</summary>
    /// <returns>The answers, and whether there was nothing but forms that were taken.</returns>
    private async Task<(List<BrainItem> Answers, bool IsNoted)> LookUpAsync(IReadOnlyList<ToolCall> calls, FactSheet known, Inquiry inquiry)
    {
        if (calls.Any(static call => call.Name == AppTools.Change)) inquiry.Changes("");
<<<<<<< HEAD
        var begun = await race.AskAsync(race => calls.Select(call => call.Name is Forms.RemindName or Forms.ForecastName or Forms.SetupName or Forms.StopName or PassOn || (call.Name == Lookups.CompareTarget && Lookups.IsForUs(race))
            ? new Begun(call, Fill(call, race, inquiry), null) : new Begun(call, "", setup.Knows.LookUpAsync(call, race, setup.Rules, inquiry.Stop))).ToList(), inquiry.Stop);
=======
        var begun = await race.AskAsync(race => calls.Select(call => call.Name is Forms.RemindName or Forms.ForecastName or Forms.SetupName or PassOn || (call.Name == Lookups.CompareTarget && Lookups.IsForUs(race))
            ? new Begun(call, Fill(call, race, inquiry), null) : new Begun(call, "", setup.Knows.LookUpAsync(AppTools.InHisWords(call, inquiry.Question), race, setup.Rules, inquiry.Stop))).ToList(), inquiry.Stop);
>>>>>>> 601cc3243069b7817a3e10c26c95e7b6d7f47c00
        List<BrainItem> answers = [];
        foreach (var (call, complaint, looking) in begun)
        {
            if (looking is null)
            {
                answers.Add(new ToolAnswered(call.Id, call.Name, complaint.Length == 0 ? """{"noted":"yes"}""" : Story.Data(("noted", "no"), ("why", complaint)).Json, IsError: complaint.Length > 0));
                continue;
            }
            var sheet = await looking;
            if (AppTools.Told(call, sheet) is { Length: > 0 } changed) inquiry.Changes(changed);
            answers.Add(new ToolAnswered(call.Id, call.Name, sheet.ToJson(), IsError: false));
            known.Join(sheet);
        }
        return (answers, begun.TrueForAll(one => one.Sheet is null && one.Complaint.Length == 0));
    }

    /// <returns>What is wrong with the form. Empty = it was taken.</returns>
    private string Fill(ToolCall call, RaceState race, Inquiry inquiry)
    {
        switch (call.Name)
        {
            case Forms.RemindName:
                if (Forms.EndingFrom(call.ArgumentsJson) is { } ending) return direct(ending, race) ? "" : "This cannot be done now.";
                if (Forms.OrderFrom(call.ArgumentsJson, out var why) is not { } order) return why;
                return direct(new Heard(HeardKind.Order, order.Topic, order), race) ? "" : "This cannot be noted now.";
            case Forms.ForecastName:
                if (Forms.ForecastFrom(call.ArgumentsJson, race.Frame.SessionTime, out why) is not { } forecast) return why;
                var before = race.Weather.Forecast;
                race.Weather.Take(forecast);
                inquiry.Forecast(race, before);
                return "";
            case Forms.SetupName:
                if (Forms.SetupFrom(call.ArgumentsJson, inquiry.Question, _language, setup.Knows.Words(), out why) is not { } words) return why;
                return direct(new Heard(HeardKind.Unsure) { Car = words }, race) ? "" : "The app cannot do anything with that now. Answer him yourself, with get_setup.";
            case Forms.StopName:
                if (Forms.StopFrom(call.ArgumentsJson, out why) is not { } wish) return why;
                return direct(new Heard(HeardKind.PitOrder) { Wish = wish }, race) ? "" : "This cannot be ordered now.";
            // A lap that this brain may not see: he hears it from the app itself, in the voice of Windows.
            case Lookups.CompareTarget:
                var corner = Lookups.CornerIn(call, race);
                return direct(new Heard(HeardKind.Question, corner.Kind != PlaceKind.Unknown ? "target-corner" : "losing-time") { Corner = corner.Turn, At = corner.Fraction, IsLast = true }, race) ? "" : "This cannot be compared now.";
            default: return "Nobody else is there. Answer with what the data shows.";
        }
    }

    /// <summary>His own words for one of the fixed calls. Null when nobody finds any in time, or none that say the same.</summary>
    /// <param name="room">Seconds there are to speak.</param>
    public async Task<Line?> RewordAsync(Call call, Line line, float room, CancellationToken stop)
    {
        if (setup.Parts.Quick is not { Part: { } brain, Model: var model }) return null;
        using var patience = new Patience(5, clock, stop);
        try
        {
            BrainItem[] history = [new RaceFacts(call.Facts.ToJson()), Story.Data(("say_this", line.Text)), new OperatorNote(Rules.InHisOwnWords)];
            var text = new StringBuilder();
            await foreach (var news in brain.RunAsync(new BrainRequest(model, ThinkDepth.Off, QuickRules, QuickTools, history, 80, _aside, MayLookUp: false), patience.Token))
                if (news is BrainText words) text.Append(words.Delta);
            var result = new SentenceCheck(_language, call.Facts).Check(text.ToString().Trim(), brief: true);
            var seconds = time.Seconds(result.Text);
            var isWhole = line.Facts.All(fact => result.Facts.Any(said => said.Path == fact.Path));
            return result.Ok && isWhole && result.Text.Length > 0 && seconds <= Math.Min(room, line.Seconds + 1) ? line with { Text = result.Text, Facts = result.Facts, Seconds = seconds } : null;
        }
        catch (AiException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>What a long conversation comes down to. Empty when nobody can write it.</summary>
    public async Task<string> SummariseAsync(Story story, CancellationToken stop)
    {
        if (setup.Parts.Quick is not { Part: { } brain, Model: var model }) return "";
        using var patience = new Patience(20, clock, stop);
        try
        {
            var text = new StringBuilder();
            await foreach (var news in brain.RunAsync(new BrainRequest(model, ThinkDepth.Off, Rules.Summary, [], [Story.Data(("conversation", story.Dialogue))], 300, story.Key + "s"), patience.Token))
                if (news is BrainText words) text.Append(words.Delta);
            return text.ToString().Trim();
        }
        catch (AiException)
        {
            return "";
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return "";
        }
    }
}
