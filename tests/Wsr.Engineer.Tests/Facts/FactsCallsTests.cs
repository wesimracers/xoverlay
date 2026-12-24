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
    private static readonly Dictionary<Language, Phrases[]> Voices = Enum.GetValues<Language>().ToDictionary(language => language,
        language => Enum.GetValues<Character>().Select(character => new Phrases(language, character, new SpeakingTime(language))).ToArray());

    /// <summary>What happened in a race: every call that was said, and everything that went wrong.</summary>
    private sealed class Story
    {
        public Dictionary<string, List<string>> Said { get; } = [];
        public List<string> Wrong { get; } = [];
        public Dictionary<string, int> Silent { get; } = [];
    }

    private static Story Play(FactsRace play, double until, double step = 0.25)
    {
        var story = new Story();
        var next = 0.0;
        play.To(until, step, news => { foreach (var (call, subject) in Due(play.Race, news)) Speak(play, story, call, subject, expected: true); }, () =>
        {
            if (play.Race.Now < next) return;
            next = play.Race.Now + 5;
            foreach (var (call, subject) in Now(play.Race)) Speak(play, story, call, subject, expected: true);
            foreach (var call in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal))) Speak(play, story, call, new CallSubject(-1), expected: true);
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

    private static void Speak(FactsRace play, Story story, string call, CallSubject subject, bool expected)
    {
        var sheet = play.For(call, subject);
        var lines = new Dictionary<Language, string>();
        foreach (var (language, characters) in Voices)
            foreach (var phrases in characters)
                foreach (var room in new[] { 0, float.PositiveInfinity })
                {
                    if (phrases.Say(call, sheet, room) is not { } line)
                    {
                        if (expected && room == 0) story.Silent[call] = story.Silent.GetValueOrDefault(call) + 1;
                        continue;
                    }
                    lines[language] = line.Text;
                    var check = new SentenceCheck(language, sheet).Check(line.Text, brief: room == 0);
                    if (!check.Ok) story.Wrong.Add($"{call} {language.Code()} \"{line.Text}\" {check.Complaint} <- {sheet.ToJson()}");
                }
        if (lines.Count == 0) return;
        if (lines.Count < Voices.Count) story.Wrong.Add($"{call}: not in every language, {string.Join(" / ", lines.Values)}");
        if (!story.Said.TryGetValue(call, out var said)) story.Said[call] = said = [];
        if (said.Count < 4) said.Add($"{play.Race.Now,6:0} s  {string.Join("  /  ", lines.Values)}");
    }

    private static void Show(string name, Story story)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is not { Length: > 0 } folder) return;
        var text = new StringBuilder();
        foreach (var (call, said) in story.Said.OrderBy(one => one.Key, StringComparer.Ordinal)) text.AppendLine($"## {call}   (silent {story.Silent.GetValueOrDefault(call)})").AppendLine(string.Join('\n', said));
        text.AppendLine().AppendLine("## silent");
        foreach (var (call, times) in story.Silent.Where(one => !story.Said.ContainsKey(one.Key))) text.AppendLine($"{call} {times}");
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
