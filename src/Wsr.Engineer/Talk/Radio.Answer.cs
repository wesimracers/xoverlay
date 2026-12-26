using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>From a question to its answer: first without a brain, then with one, and in the end from what this PC knows itself.</summary>
public sealed partial class Radio
{
    // In seconds.
    /// <summary>The driver waits: so long after his question he hears that somebody is at work.</summary>
    private const double OneMoment = 2.5, AnotherMoment = 15;
    /// <summary>From the question to the end of the answer: only for a service that hangs. An AI that shall think hard gets so many times more.</summary>
    private const double LongestAnswer = 30, LongestAnswerStanding = 90;
    private const int ThinksHard = 4;
    private const double RaceAnswers = 2;

    /// <summary>How long the director may wait for a quiet moment before he answers.</summary>
    private const double PromiseHolds = 4;

    /// <summary>The director has taken this question and answers in a moment, over the same line.</summary>
    private (Question Question, double Until)? _promised;
    private volatile TakenDown? _forecast;
    /// <summary>"One moment": made while the driver still talks, so that it is there when it is needed.</summary>
    private (Line Line, Task<Clip?>? Clip)? _moment;

    /// <summary>What stood there before the driver read a forecast aloud, and until when he can take his own back.</summary>
    private sealed record TakenDown(IReadOnlyList<RainPoint> Before, double Until);

    private async Task AnswerAsync(Question question)
    {
        _talk = new LastTalk(question.Text, "", "");
        Show(question.Text, Driver);
        Settle();
        try
        {
            ChangeOver(question.Text);
            var heard = Hearing.Understand(question.Text, _language, _setup.Knows.Words()) with { IsSure = question.IsSure };
            KeepQuestion(question.Text, heard);
            if (await DirectAsync(heard, question)) _story.Asked(question.Text);
            else if (_thinker.CanThink) await ThinkAsync(question);
            else await NearestAsync(question, _setup.Parts.Deep.Missing);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (error is not AiException) Log.Error("answer of the engineer", error);
            // The driver may have gone on to something else.
            if (_question == question) await ApologiseAsync(question, (error as AiException)?.Error);
        }
        finally
        {
            if (_question == question)
            {
                _question = null;
                Settle();
            }
            TakeNext();
        }
    }

    /// <summary>
    /// He answers in the language he is spoken to in, as people do, when he has a voice for it. What he speaks by himself follows as soon as the settings know.
    /// </summary>
    private void ChangeOver(string said)
    {
        if (!_setup.Settings.FollowsLanguage) return;
        var voices = _setup.Parts.Mouth.Part?.Voices ?? [];
        // The voices of a service speak everything, and those of Windows only their own language: they also say whether he means the Portuguese of Brazil.
        if (SpokenLanguage.Of(said, _language).FirstOrDefault(spoken => voices.Count == 0 || voices.Any(voice => AiServices.Speaks(voice, spoken.Code())), _language) is var next && next == _language) return;
        var (settings, thinker) = (_setup.Settings.In(next.Code()), _thinker);
        (_setup, _language, _time, _phrases, _clips, _thinker) = Prepare(_setup with { Settings = settings, Parts = _setup.Parts with { VoiceName = voices.Count == 0 ? _setup.Parts.VoiceName : AiServices.VoiceNameFor(voices, settings) } });
        _thinker.GoesOnFrom(thinker);
        (_moment, _hasChangedOver) = (null, true);
    }

    private async Task ThinkAsync(Question question)
    {
        var (brain, meter) = (_inCar && _setup.Parts.Quick.Part is not null || _setup.Parts.Deep.Part is null ? _setup.Parts.Quick : _setup.Parts.Deep, _setup.Meter);
        using var patience = new Patience((_inCar ? LongestAnswer : LongestAnswerStanding) * (brain.Manner.Effort > Effort.Medium ? ThinksHard : 1), _clock, question.Stop.Token);
        var speech = question.Speech = new Speech(_speaker, _time, question.Since) { Line = Usable(question.Line), Question = question.Id };
        var (spent, first) = (meter.Spent, double.NaN);
        Outcome outcome;
        try
        {
            outcome = await _thinker.AnswerAsync(new Inquiry(_story, question.Text, Tell, ReadBack, patience.Token) { AsHeard = question.AsHeard, Other = question.Other, Certainty = question.Certainty, Changes = Changes, Judged = Judge });
        }
        catch (OperationCanceledException) when (!question.Stop.IsCancellationRequested)
        {
            throw AiFaults.New(AiErrorKind.Timeout, brain.Part!.Provider, "too_slow");
        }
        if (!double.IsNaN(first)) meter.Add(first, meter.Spent - spent);
        speech.IsKnown = true;
        await CompleteAsync(speech);
        if (outcome is Outcome.Nothing or Outcome.Refused && speech.Sentences.Count == 0)
        {
            if (question.Changed.Length > 0) await FixedAsync("radio.copy", question.Changed);
            else if (outcome == Outcome.Refused) await FixedAsync("radio.unknown");
            // There was an answer, only a wrong one. "I don't know" would not be true.
            else if (Hearing.Nearest(question.Text, _language) is not { } topic || !await DirectAsync(new Heard(HeardKind.Question, topic) { IsLast = true }, question)) await FixedAsync("radio.mixed-up");
        }

        void Tell(Checked sentence)
        {
            if (speech.IsOver) return;
            if (double.IsNaN(first)) first = Now - question.Since;
            question.IsAnswered = true;
            speech.Sentences.Add(sentence.Text);
            speech.Facts.AddRange(sentence.Facts);
            Show(speech.Text, Engineer, question.Changed);
            _talk = _talk with { Answer = _card.Text };
            Give(speech, sentence.Text);
        }

        void Changes(string changed) => (question.IsChange, question.Changed) = (true, changed.Length == 0 ? question.Changed : question.Changed.Length == 0 ? changed : $"{question.Changed}. {changed}");
    }

    /// <summary>After a while he hears that somebody is at work, even when nobody knows yet what he has said, and later again in other words.</summary>
    private async Task CalmAsync(double since)
    {
        for (var wait = OneMoment; ; wait = AnotherMoment)
        {
            await Wait(wait);
            while (_onAir is { } other) await other.Over;
            if (_question is not { IsAnswered: false } question || question.Since != since || !_setup.Speaks) return;
            var (line, clip) = _moment ?? MakeMoment();
            _moment = null;
            await FixedAsync(line, ready: clip);
        }
    }

    private (Line Line, Task<Clip?>? Clip) MakeMoment()
    {
        var line = _phrases.Say(Moment, NoFacts)!;
        return (line, _setup is { Speaks: true, WindowsSpeaks: false } && !_clips.Rests ? _clips.MakeAsync(line.Text, _gone.Token) : null);
    }

    /// <summary>Waits until everything that was given is heard.</summary>
    private async Task CompleteAsync(Speech speech)
    {
        speech.Complete = true;
        if (!speech.IsBeginning) speech.End();
        TryToEnd(speech);
        await speech.Over;
    }

    /// <summary>No brain has answered: he says so, and what he knows himself.</summary>
    /// <param name="why">Null = a fault of our own.</param>
    private async Task ApologiseAsync(Question question, AiError? why)
    {
        question.IsAnswered = true;
        // What he has said already was checked and stands for itself.
        if (question.Speech is { Sentences.Count: > 0 } begun)
        {
            await CompleteAsync(begun);
            return;
        }
        question.Speech?.End();
        if (question.Changed.Length > 0)
        {
            await FixedAsync("radio.copy", question.Changed);
            return;
        }
        if (why is { Kind: AiErrorKind.Refused })
        {
            _story.TakeBack();
            await FixedAsync("radio.unknown", why.Message);
            return;
        }
        if (why is not null) await FixedAsync(why.Code == "own_limit" ? "radio.limit" : "radio.offline", why.Message);
        await NearestAsync(question, "", isApologised: why is not null);
    }

    /// <summary>The fixed answer whose words come up in the question, when there is just one.</summary>
    private async Task NearestAsync(Question question, string missing, bool isApologised = false)
    {
        if (_question != question) return;
        if (Hearing.Nearest(question.Text, _language) is { } topic && await DirectAsync(new Heard(HeardKind.Question, topic) { IsLast = true }, question)) return;
        // Often it was only misheard, and then he says it once more.
        if (!isApologised) await FixedAsync(_thinker.CanThink ? "radio.mixed-up" : await IsRacingAsync() ? "radio.not-understood" : "radio.only-usual", missing.Length > 0 ? $"He has heard: \"{question.Text}\" {missing}" : "");
    }

    /// <summary>A game runs. Without one somebody tries whether he is heard, and "I didn't get that" would be the wrong answer to "one, two, three".</summary>
    private async Task<bool> IsRacingAsync()
    {
        try
        {
            return await _race.AskAsync(static race => race.Live, _gone.Token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>On the race thread, which answers within one frame. When it does not, something is badly wrong there, and a brain may still know it.</summary>
    private async Task<bool> DirectAsync(Heard heard, Question question)
    {
        using var patience = new Patience(RaceAnswers, _clock, question.Stop.Token);
        _promised = (question, Now + PromiseHolds);
        try
        {
            if (await _race.AskAsync(race => Direct(heard, race), patience.Token)) return true;
        }
        catch (Exception error) when (!question.Stop.IsCancellationRequested)
        {
            if (error is not OperationCanceledException) Log.Error("answer of the engineer", error);
        }
        _promised = null;
        return false;
    }

    // ---- the forecast he read aloud ----

    /// <summary>Says what was noted. One press of "no" takes it back. On the race thread.</summary>
    private void ReadBack(RaceState race, IReadOnlyList<RainPoint> before)
    {
        _forecast = new TakenDown(before, Now + 15);
        var facts = new FactSheet(_setup.Rules.Units, sendNames: false).Block("weather");
        if (race.Weather.Forecast.FirstOrDefault(point => point.Chance >= 0.2f) is { Chance: > 0 } rain)
            facts.Add("rain_in", (float)Math.Max(60, rain.From - race.Frame.SessionTime), FactKind.Minutes).Add("rain_chance", rain.Chance, FactKind.Share);
        else facts.Word("forecast", "dry");
        Say(new Call(race.Weather.Forecast.Count > 0 ? "forecast.noted" : "radio.copy", facts));
    }

    /// <summary>"No" right after a forecast was read back. False when there is nothing of that kind. On the race thread.</summary>
    public bool TakeBack(RaceState race)
    {
        if (_forecast is not { } taken || Now > taken.Until) return false;
        _forecast = null;
        race.Weather.Take(taken.Before);
        Post(() => Go(() => FixedAsync("radio.copy")));
        return true;
    }
}
