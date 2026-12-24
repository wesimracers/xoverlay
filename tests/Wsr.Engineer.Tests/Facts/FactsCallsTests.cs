using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>Whole races, and at every moment the calls that can come up then: each must find its facts and become a true sentence in every language.</summary>
public sealed class FactsCallsTests
{
    private static readonly Language[] Languages = Enum.GetValues<Language>();
    private static readonly Dictionary<Language, Phrases> Voices = Languages.ToDictionary(language => language, language => new Phrases(language, Character.CalmPro, new SpeakingTime(language)));

    /// <summary>What happened in a race: every call that was said, and everything that went wrong.</summary>
    private sealed class Story
    {
        /// <summary>By call and by the case of it that was true.</summary>
        public SortedDictionary<string, List<string>> Said { get; } = new(StringComparer.Ordinal);
        public List<string> Wrong { get; } = [];
        public SortedSet<string> Silent { get; } = new(StringComparer.Ordinal);
    }

    private static Story Play(FactsRace play, double until, double step = 0.25)
    {
        var story = new Story();
        var next = 0.0;
        play.To(until, step, news => { foreach (var (call, subject) in Due(play.Race, news)) Speak(play, story, call, subject); }, () =>
        {
            if (play.Race.Now < next) return;
            next = play.Race.Now + 5;
            foreach (var (call, subject) in Now(play.Race)) Speak(play, story, call, subject);
            foreach (var call in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal))) Speak(play, story, call, new CallSubject(-1));
        });
        return story;
    }

    /// <summary>The calls that an event brings about, as the director asks for them.</summary>
    private static IEnumerable<(string Call, CallSubject Subject)> Due(RaceState race, RaceEvent news)
    {
        var (me, car) = (race.Me, news.Car);
        var isRival = car >= 0 && car != me && race.SameClass(car, me);
        var subject = new CallSubject(car == me ? -1 : car, Event: news);
        return (news.Kind, car == me, isRival) switch
        {
            (RaceEventKind.GreenFlag or RaceEventKind.CautionEnded, _, _) => [("flag.green", subject)],
            (RaceEventKind.LastLap, _, _) => [("flag.last-lap", subject)],
            (RaceEventKind.PlayerFinished, _, _) => [("flag.finish", subject)],
            (RaceEventKind.PositionGained, true, _) => [("place.gained", subject)],
            (RaceEventKind.PositionLost, true, _) => [("place.lost", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.LapCompleted, true, _) when race.Laps[me].Last > 0 => [("lap.time", subject)],
            (RaceEventKind.PersonalBest, true, _) => [("lap.best", subject)],
            (RaceEventKind.ClassBest, true, _) => [("lap.class-best", subject)],
            (RaceEventKind.PaceSlower, true, _) => [("pace.down", subject)],
            (RaceEventKind.PaceFaster, true, _) => [("pace.up", subject)],
            (RaceEventKind.PenaltyGiven, true, _) => [("penalty.given", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.PenaltyServed, true, _) => [("penalty.served", subject)],
            (RaceEventKind.IncidentPoints, true, _) => [("limits.count", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.PitExited, true, _) when news.Before >= 2 => [("stop.out", subject), ("answer.what-did-i-miss", subject)],
            (RaceEventKind.BlueFlag, true, _) => [("flag.blue", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.WetnessChanged, _, _) when race.Weather.Track == TrackTrend.Drying => [("track.drying", subject)],
            (RaceEventKind.WetnessChanged, _, _) when race.Weather.Track == TrackTrend.GettingWetter => [("track.wetter", subject)],
            (RaceEventKind.RainStarted, _, _) => [("rain.start", subject)],
            (RaceEventKind.RainStopped, _, _) => [("rain.stop", subject)],
            (RaceEventKind.DeclaredWet or RaceEventKind.DeclaredDry, _, _) when (race.Frame.Known & KnownFacts.WetDeclared) != 0 => [("weather.declared", subject)],
            (RaceEventKind.TyresAging, true, _) => [("tyres.aging", subject)],
            (RaceEventKind.TankLow, true, _) => [(race.Energy.Limiting ? "energy.low" : "fuel.low", subject)],
            (RaceEventKind.Retired, _, true) => [("rival.retired", subject)],
            (RaceEventKind.PitEntered, _, true) when race.Pits[car].InLane && IsNeighbour(race, car) => [("rival.pits", subject)],
            (RaceEventKind.PitExited, _, true) when news.Before >= 2 && IsNeighbour(race, car) && race.Standings.Mine!.Rows[0].Car != car => [("rival.back", subject)],
            _ => [],
        };
    }

    /// <summary>The calls that a state brings about.</summary>
    private static IEnumerable<(string Call, CallSubject Subject)> Now(RaceState race)
    {
        if (race.Me < 0) yield break;
        var none = new CallSubject(-1);
        if (race.Traffic.FasterBehind is [var faster, ..]) yield return (faster.GroupSize >= 3 ? "traffic.group" : "traffic.faster", new CallSubject(faster.Car));
        if (race.Traffic.SlowerAhead is [var slower, ..]) yield return ("traffic.slower", new CallSubject(slower.Car));
        foreach (var hazard in race.Traffic.Hazards.ToArray())
            if (hazard.Hazard is HazardKind.StoppedCar or HazardKind.SlowCar) yield return (hazard.Hazard == HazardKind.StoppedCar ? "hazard.stopped" : "hazard.slow", new CallSubject(hazard.Car));
        if (race.Traffic.ClosingFast) yield return ("closing.fast", new CallSubject(race.Traffic.ClosingCar));
        if (race.Field.Slippery.Length > 0) yield return ("grip.low", none);
        if (race.Field.Traps.Length > 0) yield return ("trap", none);
        if (race.Incidents.Approaching is not null) yield return ("hotspot", none);
    }

    private static bool IsNeighbour(RaceState race, int car)
    {
        var sheet = RacePicture.Whole(race, FactsRace.Rules);
        var number = race.Info.Driver(car)!.CarNumber;
        return sheet.Text("ahead.car") == number || sheet.Text("behind.car") == number || sheet.Text("leader.car") == number;
    }

    /// <summary>
    /// Every wording whose facts are there, for every language and character, through the same check as the words of an AI. Each
    /// case of a call some times in a race, at different moments.
    /// </summary>
    private static void Speak(FactsRace play, Story story, string call, CallSubject subject)
    {
        const int often = 5;
        const double apart = 120;
        var sheet = play.For(call, subject);
        var cases = Phrases.Find(call).Cases;
        var holds = cases.FindIndex(part => part.Conditions.All(condition => Phrases.Holds(condition, sheet)));
        if (holds < 0)
        {
            story.Silent.Add($"{call} at {play.Race.Now:0}");
            return;
        }
        var name = $"{call} {string.Join(' ', cases[holds].Conditions)}";
        if (!story.Said.TryGetValue(name, out var said)) story.Said[name] = said = [];
        if (said.Count >= often || (said.Count > 0 && play.Race.Now - double.Parse(said[^1].Split(' ')[0]) < apart)) return;
        var lines = Languages.Select(language => Voices[language].Say(call, sheet)?.Text).ToList();
        if (lines.Contains(null)) story.Wrong.Add($"{name}: not in every language, {string.Join(" / ", lines)} <- {sheet.ToJson()}");
        said.Add($"{play.Race.Now:0}  {string.Join("  /  ", lines)}");
        foreach (var language in Languages)
        {
            foreach (var wording in cases[holds].Wordings.Where(wording => Enum.GetValues<Character>().Any(character => Phrases.IsFor(wording, language, character))))
                foreach (var text in new[] { wording.Short, wording.Long }.Distinct().Where(text => SampleFacts.Paths(text).All(path => Phrases.Holds(path, sheet))))
                    if (new SentenceCheck(language, sheet).Check(Voices[language].Agree(text, sheet), brief: text == wording.Short) is { Ok: false } wrong) story.Wrong.Add($"{name}: {text} {wrong.Complaint} <- {sheet.ToJson()}");
        }
    }

    private static void Show(string name, Story story)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is not { Length: > 0 } folder) return;
        var text = new StringBuilder();
        foreach (var (call, said) in story.Said) text.AppendLine($"## {call}").AppendLine(string.Join('\n', said));
        text.AppendLine().AppendLine("## silent").AppendLine(string.Join('\n', story.Silent.Take(200)));
        text.AppendLine().AppendLine("## wrong").AppendLine(string.Join('\n', story.Wrong.Take(200)));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".txt"), text.ToString());
    }

    private static readonly DemoScript Small = DemoScript.Dry with { Field = [(DemoScript.Gtp, 7), (DemoScript.Lmp2, 6), (DemoScript.Gt3, 9)], Player = 3 };

    [Fact]
    public void A_dry_race_in_iRacing()
    {
        var play = new FactsRace(Small with { RaceSeconds = 2700, Incidents = [new(500, 1, IncidentCause.OffTrack), new(900, 4, IncidentCause.CarContact)], Plants = [new(PlantKind.Penalty, 1300, 1400, 3)] });
        var story = Play(play, 2900);
        Show("dry-iracing", story);
        Assert.Empty(story.Wrong);
    }

    [Fact]
    public void A_dry_race_in_LMU()
    {
        var play = new FactsRace(Small with { Sim = Sim.LeMansUltimate, RaceSeconds = 2700, Player = 9, Plants = [new(PlantKind.Penalty, 900, 1000, 9, Place: (int)PenaltyReason.TrackLimits), new(PlantKind.LostTopSpeed, 1200, 9999, 9, Strength: 1.5f)] });
        var story = Play(play, 2900);
        Show("dry-lmu", story);
        Assert.Empty(story.Wrong);
    }

    [Fact]
    public void A_drying_track()
    {
        var story = Play(new FactsRace(DemoScript.Drying with { Field = Small.Field, Player = 3 }), 3600);
        Show("drying", story);
        Assert.Empty(story.Wrong);
    }

    [Fact]
    public void Rain_that_begins_in_rFactor_2()
    {
        var story = Play(new FactsRace(DemoScript.RainBegins with { Sim = Sim.RFactor2, Field = [(DemoScript.Gtp, 7), (DemoScript.Lmp2, 7), (DemoScript.Gt3, 10)], Player = 16 }), 3000);
        Show("rain-rf2", story);
        Assert.Empty(story.Wrong);
    }
}
