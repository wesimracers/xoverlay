using System.Text;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// Questions about a race of another day, typed and answered on a page. Its recording is played through a race state of its own, which takes
/// some seconds, for a race of three hours half a minute: then every look-up that works in a race works here too, for any lap, stop and
/// rival. Without a recording the numbers that were kept have to do. One question at a time.
/// </summary>
public sealed class PastRaceTalk(IRaceArchive archive, TimeProvider? clock = null) : IDisposable
{
    private const string PartName = "get_past_race";
    /// <summary>Four looks a second at a race that is over are enough for gaps, laps and stops.</summary>
    private const double Step = 0.25;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120), KeepsOpen = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    /// <summary>The question before this one, and what ends the present one.</summary>
    private Task _last = Task.CompletedTask;
    private volatile CancellationTokenSource? _stop;
    private volatile Opened? _open;
    private long _usedAt;

    /// <summary>A race that was read again, with what was said about it so far.</summary>
    private sealed record Opened(SessionRecord Session, FactSheet Facts, string? Numbers, RaceState Race, bool IsRecorded) : IRaceAccess
    {
        public Story Story { get; } = new();
        public double Clock => Race.Now;

        public void Follow(Action<RaceState>? everyFrame)
        {
        }

        public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop) => Task.FromResult(question(Race));
    }

    /// <summary>What there is to ask about a race that is over, also from the garage of another one.</summary>
    internal static ToolSpec PartOfIt { get; } = Lookups.Tool(PartName, "A race that is over: its result and where the time went, or its laps, stops and rivals. Not for the race that is running.",
        Lookups.Text("race", "the_last_one, or a part of the name of the track"), Lookups.Choice("about", "", "result", "laps", "stops", "rivals"), ("from_lap", "integer", "Only for laps.", []), ("count", "integer", "1 to 12", []));

    /// <summary>Call it now and then: a race that was read again is large, and nobody needs it when he drives or has asked nothing for a while. A question that is open ends without an answer when he drives.</summary>
    public void Tidy(bool drives)
    {
        if (drives) _ = _stop?.CancelAsync();
        else if (_stop is not null || _clock.GetElapsedTime(_usedAt) < KeepsOpen) return;
        _open = null;
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _stop?.Dispose();
    }

    /// <summary>"How was this race?" from fixed sentences, as something to read. Any thread but that of the race.</summary>
    public string Tell(SessionRecord session, RadioSetup setup)
    {
        var language = Languages.Parse(setup.Settings.Language);
        var facts = RaceStory.Of(session, archive.NumbersOf(session), setup.Rules.Units);
        var phrases = new Phrases(language, setup.Settings.Character, new SpeakingTime(language));
        return string.Join(' ', new[] { "debrief.result", "race.bill", "debrief.next" }.Select(call => phrases.Say(call, facts)?.Text).OfType<string>().Select(text => CardText.Of(text, language)));
    }

    /// <summary>What a brain answers to a question about it, checked like everything he says. The race is over, so he may take his time.</summary>
    /// <exception cref="AiException">The services do not work.</exception>
    /// <exception cref="OperationCanceledException">The driver has begun to drive, or nobody answered.</exception>
    public Task<string> AskAsync(SessionRecord session, string question, RadioSetup setup)
    {
        lock (_gate)
        {
            var answer = AnswerAsync(_last, session, question, setup);
            _last = answer;
            return answer;
        }
    }

    private async Task<string> AnswerAsync(Task before, SessionRecord session, string question, RadioSetup setup)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        // Never disposed while somebody may still end it.
        var stop = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _clock);
        _stop = stop;
        try
        {
            if (_open is not { } race || race.Session.Id != session.Id) _open = race = await Task.Run(() => Open(session, setup.Rules, stop.Token), stop.Token).ConfigureAwait(false);
            // To read a race of many hours again takes its time. Whoever is asked then has to answer soon.
            stop.CancelAfter(Patience);
            var language = Languages.Parse(setup.Settings.Language);
            var known = race;
            var knows = new Knowledge((_, _) => Picture(known), known.IsRecorded ? [PartOfIt, .. Lookups.All] : [PartOfIt],
                (call, state, rules, end) => IsOurs(call) ? Task.FromResult(Part(known.Session, known.Numbers, call, rules)) : Lookups.AnswerAsync(call, state, rules, end)) { IsOver = true };
            var said = new StringBuilder();
            var thinker = new Thinker(setup with { Knows = knows }, known, static (_, _) => false, new SpeakingTime(language), _clock);
            await thinker.AnswerAsync(new Inquiry(known.Story, question, sentence => said.Append(said.Length > 0 ? " " : "").Append(CardText.Of(sentence.Text, language)), static () => { }, static (_, _) => { }, stop.Token)).ConfigureAwait(false);
            return said.Length > 0 ? said.ToString() : new Phrases(language, setup.Settings.Character, new SpeakingTime(language)).Say("radio.unknown", new FactSheet(default, sendNames: false))?.Text ?? "";
        }
        finally
        {
            (_stop, _usedAt) = (null, _clock.GetTimestamp());
        }
    }

    private static FactSheet Picture(Opened race)
    {
        // A fresh sheet for every question: the look-ups are added to it.
        var sheet = new FactSheet(default, sendNames: false);
        foreach (var fact in race.Facts.Facts) sheet.Take(fact);
        // By his number the look-ups tell him from the others.
        if (race.Race.Info.Driver(race.Race.Me) is { } me) sheet.Block("me").Outside("car", me.CarNumber, 6).Outside("class", me.ClassName, 20);
        return sheet.Block("about").Word("this_race", "is over, he asks about it on another day. All data are those of that race.").Word("recording", race.IsRecorded ? "there is one: the look-ups show the race as it was at its end" : "there is none any more: only get_past_race knows it");
    }

    private Opened Open(SessionRecord session, PictureRules rules, CancellationToken stop)
    {
        var numbers = archive.NumbersOf(session);
        var facts = RaceStory.Of(session, numbers, rules.Units);
        if (archive.RecordingOf(session) is { } file)
        {
            try
            {
                using var replay = new ReplayReader(file) { Step = Step };
                var race = new RaceState(replay.Knowledge);
                var frame = new Frame();
                while (!replay.Feed(race, frame, atMost: TimeSpan.FromMilliseconds(200))) stop.ThrowIfCancellationRequested();
                // Nobody sits in the car: he has time for a long answer.
                race.GoSilent();
                return new Opened(session, facts, numbers, race, IsRecorded: race.Info.Drivers.Count > 0);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Error("opening the recording of a race", error);
            }
        }
        return new Opened(session, facts, numbers, new RaceState(NoKnowledge.Instance), IsRecorded: false);
    }

    // ---- the look-up ----

    /// <summary>The race a brain asks for: the last one, or the last one on a track. On the worker, because everything about it is in files.</summary>
    internal static FactSheet Find(IRaceArchive? archive, ToolCall call, PictureRules rules)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked);
        var wanted = asked.Text("race").Replace('_', ' ');
        var races = (archive?.Newest(40) ?? []).Where(session => session.Kind == SessionKind.Race).ToList();
        var race = races.Find(session => wanted.Length > 0 && session.Track.Contains(wanted, StringComparison.OrdinalIgnoreCase)) ?? (wanted.Length == 0 || wanted.Contains("last", StringComparison.OrdinalIgnoreCase) ? races.FirstOrDefault() : null);
        return race is null ? new FactSheet(rules.Units, sendNames: false).Block("race").Word("known", "no such race was kept") : Part(race, archive!.NumbersOf(race), call, rules);
    }

    private static FactSheet Part(SessionRecord race, string? numbers, ToolCall call, PictureRules rules)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked);
        var part = asked.Text("about");
        return part is "laps" or "stops" or "rivals" ? RaceStory.Part(numbers, part, (int)Math.Clamp(asked.Number("from_lap"), 0, 100_000), (int)Math.Clamp(asked.Number("count"), 1, 12), rules.Units) : RaceStory.Of(race, numbers, rules.Units);
    }

    internal static bool IsOurs(ToolCall call) => call.Name == PartName;
}
