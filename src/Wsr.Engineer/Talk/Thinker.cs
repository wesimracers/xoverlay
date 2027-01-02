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
    /// <summary>Everything he said was wrong, twice.</summary>
    Nothing,
    /// <summary>The service does not want to answer that.</summary>
    Refused,
}

/// <summary>One question on its way through the AI.</summary>
/// <param name="Question">What the driver has said, as the app understands it.</param>
/// <param name="Say">Takes a sentence that has passed the check.</param>
/// <param name="Forecast">Learns that a forecast was noted, and what stood there before. On the race thread.</param>
internal sealed record Inquiry(Story Story, string Question, Action<Checked> Say, Action<RaceState, IReadOnlyList<RainPoint>> Forecast, CancellationToken Stop)
{
    /// <summary>What the recogniser has written down, before the app put it right. Empty = the same.</summary>
    public string AsHeard { get; init; } = "";

    /// <summary>What it may have been instead, as the recogniser wrote it. Empty = it has no other guess.</summary>
    public string Other { get; init; } = "";

    /// <summary>How sure the recogniser was, 0 to 1. NaN when it does not say.</summary>
    public float Certainty { get; init; } = float.NaN;

    /// <summary>Learns that a setting is about to change, with an empty text, and then what has changed, see <see cref="AppTools.Told"/>.</summary>
    public Action<string> Changes { get; init; } = static _ => { };

    /// <summary>Learns of every sentence that the AI has written what the check made of it. Without a text the driver never hears it.</summary>
    public Action<string, Checked> Judged { get; init; } = static (_, _) => { };
}

/// <summary>
/// Gets an answer from the AI the driver has chosen. It sees the race of now and all that was said, and looks up what else it needs. Every sentence is checked as
/// soon as it is complete: one that the facts prove wrong is put right or left out, and the rest is spoken.
/// </summary>
/// <param name="direct">Handles what needs no AI, as if the driver had said it in the words we know. On the race thread.</param>
internal sealed class Thinker(RadioSetup setup, IRaceAccess race, Func<Heard, RaceState, bool> direct, SpeakingTime time, TimeProvider clock)
{
    /// <summary>How often he may look things up for one question, each time as many as he wants.</summary>
    private const int Rounds = 4;
    /// <summary>In tokens. How long he talks is in his rules, this only ends what never ends.</summary>
    private const int LongestDriving = 900, LongestStanding = 2_500, OneSentence = 200;
    /// <summary>The same in seconds of speech.</summary>
    private const float MostDriving = 40, MostStanding = 150;
    /// <summary>Seconds after which the line to a service has gone cold.</summary>
    private const double ColdAfter = 90;
    /// <summary>Seconds. So long a question waits at most until the service has read what comes with every question.</summary>
    private const double LongestWait = 4;
    /// <summary>Nothing is wrong with the sentence, he has only talked long enough.</summary>
    private static readonly Checked TooMuch = new("", [], []);

    private readonly Language _language = Languages.Parse(setup.Settings.Language);
    private readonly string _aside = Guid.NewGuid().ToString("N");
    /// <summary>For a model that its service does not have any more another one of the same service.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Provider, string Model), string> _instead = new();
    private long _used;
    private volatile Task _warming = Task.CompletedTask;

    /// <summary>What the driver should know about his AI. Empty = it is the one he has chosen.</summary>
    public string Note { get; private set; } = "";

    public bool CanThink => setup.Parts.Deep.Part is not null || setup.Parts.Quick.Part is not null;

    // private string TheRules => field ??= Rules.For(setup.Settings, setup.Knows.HasHands);  // 261226-201731 CLA
    private string TheRules => field ??= Rules.For(setup.Settings, setup.Knows.HasHands, setup.Knows.Handbook());  // 261226-201731 CLA
    private string TheEnding => field ??= Rules.Ending(setup.Settings);
    private IReadOnlyList<ToolSpec> Tools => field ??= [.. setup.Knows.LookUps, .. setup.Knows.IsOver ? [] : new[] { Forms.Remind, Forms.Forecast, Forms.Stop }, .. setup.Knows.HasGarage ? [Forms.Setup] : Array.Empty<ToolSpec>()];

    /// <summary>Who answers, and who when that one cannot: his brain, or the other one while he drives.</summary>
    private IEnumerable<Chosen<IBrain>> Brains(bool driving) =>
        (driving ? new[] { setup.Parts.Quick, setup.Parts.Deep } : [setup.Parts.Deep, setup.Parts.Quick]).Where(brain => brain.Part is not null)
        .Select(brain => _instead.TryGetValue((brain.Part!.Provider, brain.Model), out var other) ? brain with { Model = other } : brain);

    /// <summary>The usual model of the same service, when it does not have the chosen one any more. Null when there is none.</summary>
    private async Task<Chosen<IBrain>?> InsteadOfAsync(Chosen<IBrain> gone, CancellationToken stop)
    {
        var (part, offered) = (gone.Part!, (IReadOnlyList<string>)[]);
        try
        {
            offered = await part.ListModelsAsync(stop);
        }
        catch (AiException)
        {
            // Then those the app knows have to do.
        }
        var known = part.Recommended(quick: false);
        if ((offered.Count > 0 ? known.Where(offered.Contains).Concat(offered) : known).FirstOrDefault(model => model != gone.Model) is not { } other) return null;
        _instead[(part.Provider, gone.Model)] = other;
        Note = $"{AiFaults.NameOf(part.Provider)} does not have {ModelTraits.Of(part.Provider, gone.Model).Name} any more. {ModelTraits.Of(part.Provider, other).Name} answers until you choose another model on his page.";
        return gone with { Model = other };
    }

    private static bool IsDriving(RaceState race) => race is { Live: true, Frame.Player.Driving: true };

    /// <summary>He goes on in another language. The language stands behind the rules, so what the service reads or has read for the one before counts for this one too.</summary>
    public void GoesOnFrom(Thinker before) => (_used, _warming) = (before._used, before._warming);

    /// <summary>The driver has begun to talk: the line is opened, and the service reads what comes again with every question.</summary>
    public async Task WarmUpAsync(Story story, CancellationToken stop)
    {
        if (!CanThink || (_used != 0 && clock.GetElapsedTime(_used).TotalSeconds < ColdAfter)) return;
        _used = clock.GetTimestamp();
        var (driving, background, carSheet) = await race.AskAsync(race => (IsDriving(race), setup.Knows.Background(race, setup.Rules), setup.Knows.CarSheet(race)), stop);
        var brain = Brains(driving).First();
        var warming = brain.Part!.WarmUpAsync(Request(brain, story.Items, story.Items.Count, AsText(background, carSheet), OneSentence, story.Key, mayLookUp: true), stop).AsTask();
        _warming = warming;
        await warming;
    }

    /// <summary>
    /// The first question of an hour. When it goes out while the service still reads the rules for it, the service reads them a second time, no quicker, and he pays for both: 16 cents
    /// in place of 8, seen in the first trial with a real key.
    /// </summary>
    private async Task WarmedAsync(CancellationToken stop)
    {
        if (_warming.IsCompleted) return;
        // What goes wrong there is told there. Here only the end of it counts.
        await Task.WhenAny(_warming, Task.Delay(TimeSpan.FromSeconds(LongestWait), clock, stop));
        stop.ThrowIfCancellationRequested();
    }

    /// <summary>What seldom changes, for the AI: a line for the facts of here and today, one for what is known about his car, and one for what he wants him to know.</summary>
    private string AsText(FactSheet? facts, string carSheet) => string.Join('\n', ((string[])[facts?.ForTalk() ?? "", carSheet, AsJson(setup.Knows.Notes())]).Where(part => part.Length > 0));

    private static string AsJson(IReadOnlyList<string> notes) => notes.Count == 0 ? "" : Encoding.UTF8.GetString(AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteStartArray("his_notes");
        foreach (var note in notes) json.WriteStringValue(note);
        json.WriteEndArray();
        json.WriteEndObject();
    }).Span);

    private BrainRequest Request(Chosen<IBrain> brain, IReadOnlyList<BrainItem> history, int lasting, string background, int most, string key, bool mayLookUp) =>
        new(brain.Model, brain.Manner, TheRules, Tools, history, most, key, MayLookUp: mayLookUp) { Ending = TheEnding, Background = background, Lasting = lasting, IsWaitedFor = true };

    /// <exception cref="AiException">The services do not work. Sentences may have been given out before.</exception>
    public async Task<Outcome> AnswerAsync(Inquiry inquiry)
    {
        await WarmedAsync(inquiry.Stop);
        var (known, background, carSheet, driving) = await race.AskAsync(race => (setup.Knows.Picture(race, setup.Rules), setup.Knows.Background(race, setup.Rules), setup.Knows.CarSheet(race), IsDriving(race)), inquiry.Stop);
        var picture = new FactSheet(default, sendNames: false).Block("driver").Word("is", driving ? "driving" : "standing");
        if (inquiry.Certainty is >= 0 and <= 1) picture.Add("words_heard_sure", inquiry.Certainty, FactKind.Share);
        if (inquiry.AsHeard.Length > 0 && inquiry.AsHeard != inquiry.Question) picture.Read("app_reads_it_as", inquiry.Question, 400);
        if (inquiry.Other.Length > 0) picture.Read("or_he_said", inquiry.Other, 400);
        foreach (var fact in known.Facts) picture.Take(fact);
        if (known.StaysHere) picture.KeepHere();
        var earlier = inquiry.Story.Items;
        var question = new DriverSaid(inquiry.AsHeard.Length > 0 ? inquiry.AsHeard : inquiry.Question);
        inquiry.Story.Asked(question.Text);
        BrainItem[] history = [.. earlier, new RaceFacts(picture.ForTalk()), question];
        if (background is not null) known.Join(background);

        var said = false;
        var watched = inquiry with
        {
            Say = sentence =>
            {
                said = true;
                inquiry.Say(sentence);
            },
        };
        var brains = Brains(driving).ToList();
        var isReplaced = false;
        for (var turn = 0; ; turn++)
        {
            try
            {
                return await RunAsync(brains[turn], watched, history, earlier.Count, AsText(background, carSheet), known, driving);
            }
            catch (AiException error) when (!said && error.Error.NoModel && !isReplaced)
            {
                isReplaced = true;
                if (await InsteadOfAsync(brains[turn], inquiry.Stop) is { } other) brains.Insert(turn + 1, other);
                else if (turn + 1 == brains.Count) throw;
            }
            // Another company may still work. The same one has the same trouble.
            catch (AiException) when (!said && turn + 1 < brains.Count && brains[turn + 1].Part!.Provider != brains[turn].Part!.Provider)
            {
            }
        }
    }

    private async Task<Outcome> RunAsync(Chosen<IBrain> brain, Inquiry inquiry, IReadOnlyList<BrainItem> history, int lasting, string background, FactSheet known, bool driving)
    {
        // What he looks up and what he thinks about it is for this one question. Only the words that were spoken stay.
        List<BrainItem> talk = [.. history];
        var written = new StringBuilder();
        var (rounds, isSecond, length) = (0, false, 0f);
        while (true)
        {
            var (check, stream) = (new SentenceCheck(_language, known, inquiry.Question), new SentenceStream());
            var (sentences, wrong, isAnswerWrong) = (0, new List<(string Sentence, string Why)>(), false);
            BrainDone? done = null;
            var request = Request(brain, talk, lasting, background, driving ? LongestDriving : LongestStanding, inquiry.Story.Key, mayLookUp: !isSecond && rounds < Rounds);
            await foreach (var news in brain.Part!.RunAsync(request, inquiry.Stop))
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
                inquiry.Story.TakeBack();
                return written.Length > 0 ? Outcome.Answered : Outcome.Refused;
            }
            if (done.Reason == StopReason.NeedsTools && done.Turn.Calls.Count > 0 && rounds++ <= Rounds)
            {
                var (answers, isNoted) = await LookUpAsync(done.Turn.Calls, known, inquiry);
                if (isNoted) return Outcome.Noted;
                talk.AddRange([done.Turn, .. answers]);
                continue;
            }
            // The first sentence is the answer. When that was wrong he says it once more, while the driver already hears the rest.
            if (!isSecond && (isAnswerWrong || (wrong.Count > 0 && written.Length == 0)))
            {
                isSecond = true;
                talk.AddRange([done.Turn, Story.Data(("not_spoken", string.Join(' ', wrong.Select(one => one.Sentence))), ("because", string.Join(' ', wrong.Select(one => one.Why))), ("he_has_heard", written.ToString()))]);
                continue;
            }
            if (written.Length == 0) return Outcome.Nothing;
            inquiry.Story.Add(new EngineerSaid(written.ToString()));
            return Outcome.Answered;

            void Take(string sentence)
            {
                if (sentence.Length == 0) return;
                if (length > (driving ? MostDriving : MostStanding))
                {
                    inquiry.Judged(sentence, TooMuch);
                    return;
                }
                var result = check.Check(sentence, brief: driving);
                inquiry.Judged(sentence, result);
                if (result.Problems.Count > 0) wrong.Add((sentence, result.Complaint));
                isAnswerWrong |= sentences++ == 0 && result is { Text.Length: 0, Problems.Count: > 0 };
                if (!result.Text.Any(char.IsLetter)) return;
                length += time.Seconds(result.Text);
                written.Append(written.Length > 0 ? " " : "").Append(result.Problems.Count > 0 ? result.Text : sentence);
                inquiry.Say(result);
            }
        }
    }

    /// <summary>A look-up on its way, or a form, with what is wrong about it.</summary>
    private readonly record struct Begun(ToolCall Call, string Complaint, Task<FactSheet>? Sheet);

    /// <summary>All look-ups of one round see the same moment of the race.</summary>
    /// <returns>The answers, and whether there was nothing but forms that were taken.</returns>
    private async Task<(List<BrainItem> Answers, bool IsNoted)> LookUpAsync(IReadOnlyList<ToolCall> calls, FactSheet known, Inquiry inquiry)
    {
        if (calls.Any(static call => call.Name == AppTools.Change)) inquiry.Changes("");
        var begun = await race.AskAsync(race => calls.Select(call => call.Name is Forms.RemindName or Forms.ForecastName or Forms.SetupName or Forms.StopName || (call.Name == Lookups.CompareTarget && Lookups.IsForUs(race))
            ? new Begun(call, Fill(call, race, inquiry), null) : new Begun(call, "", setup.Knows.LookUpAsync(AppTools.InHisWords(call, inquiry.Question), race, setup.Rules, inquiry.Stop))).ToList(), inquiry.Stop);
        List<BrainItem> answers = [];
        foreach (var (call, complaint, looking) in begun)
        {
            if (looking is null)
            {
                answers.Add(new ToolAnswered(call.Id, call.Name, complaint.Length == 0 ? """{"noted":"yes"}""" : Story.Data(("noted", "no"), ("why", complaint)).Json, IsError: complaint.Length > 0));
                continue;
            }
            // var sheet = await looking;  // 261227-120102 CLA
            var sheet = await looking.WaitAsync(inquiry.Stop);  // 261227-120102 CLA
            if (AppTools.Told(call, sheet) is { Length: > 0 } changed) inquiry.Changes(changed);
            answers.Add(new ToolAnswered(call.Id, call.Name, sheet.ForTalk(), IsError: false));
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
            default: return "There is no such look-up.";
        }
    }

    /// <summary>His own words for one of the fixed calls. Null when nobody finds any in time, or none that say the same.</summary>
    /// <param name="room">Seconds there are to speak.</param>
    public async Task<Line?> RewordAsync(Call call, Line line, float room, CancellationToken stop)
    {
        if (Brains(driving: true).FirstOrDefault() is not { } brain) return null;
        using var patience = new Patience(6, clock, stop);
        try
        {
            BrainItem[] history = [Story.Data(("say_this", line.Text)), new RaceFacts(call.Facts.ToJson())];
            var text = new StringBuilder();
            await foreach (var news in brain.Part!.RunAsync(Request(brain, history, 0, "", OneSentence, _aside, mayLookUp: false), patience.Token))
                if (news is BrainText words) text.Append(words.Delta);
            // It stands for one of ours, so nothing may be in it that the facts do not show.
            var result = new SentenceCheck(_language, call.Facts, isOurs: true).Check(text.ToString().Trim(), brief: true);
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
}
