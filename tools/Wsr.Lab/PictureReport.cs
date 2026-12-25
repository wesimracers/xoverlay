using System.Diagnostics;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Tests.FactTests;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>Prints what the engineer knows at one moment of an invented race or of a recording: the picture the AI gets, and what the fixed calls would say.</summary>
internal static class PictureReport
{
    /// <param name="scene">A race of the overlays, or a scene of the exam such as "G2".</param>
    /// <param name="show">Any of "picture", "calls", "lookups".</param>
    public static int Run(string scene, string recording, double seconds, string show, string language, bool names)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var (race, rules) = Moment(scene, recording, seconds, names);
        if (show.Contains("picture", StringComparison.Ordinal)) Picture(race, rules);
        if (show.Contains("calls", StringComparison.Ordinal)) Calls(race, rules, Languages.Parse(language));
        if (show.Contains("lookups", StringComparison.Ordinal)) LookUp(race, rules);
        return 0;
    }

    /// <summary>The race at that moment, and what may be told of it.</summary>
    internal static (RaceState Race, PictureRules Rules) Moment(string scene, string recording, double seconds, bool names)
    {
        var rules = new PictureRules(new Units(true, true), names, BoughtSetups: false);
        if (recording.Length > 0) return (Play(recording, seconds), rules);
        return char.IsAsciiLetterUpper(scene[0]) ? (ExamScenes.Get(scene).Race, ExamScenes.Get(scene).Rules with { Names = names }) : (Play(OverlaySheet.Script(scene), seconds), rules);
    }

    private static RaceState Play(DemoScript script, double seconds)
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script), new Frame());
        simulator.RunUntil(seconds - 240, 0.5, frame, _ => race.Update(frame, simulator.Info));
        simulator.RunUntil(seconds, 1 / 20.0, frame, _ => race.Update(frame, simulator.Info));
        return race;
    }

    private static RaceState Play(string recording, double seconds)
    {
        if (recording.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            var race = new RaceState(NoKnowledge.Instance);
            foreach (var (frame, info) in new OldRecording(recording).Read())
            {
                race.Update(frame, info);
                if (frame.SessionTime >= seconds) break;
            }
            return race;
        }
        using var replay = new ReplayReader(recording);
        var state = new RaceState(replay.Knowledge);
        var picture = new Frame();
        while (replay.Read(picture) != Core.Games.ReadResult.NoGame && picture.SessionTime < seconds) state.Update(picture, replay.Info);
        return state;
    }

    private static void Picture(RaceState race, PictureRules rules)
    {
        for (var i = 0; i < 200; i++) RacePicture.Whole(race, rules);
        var clock = Stopwatch.StartNew();
        const int times = 200;
        for (var i = 0; i < times; i++) RacePicture.Whole(race, rules);
        var cost = clock.Elapsed.TotalMicroseconds / times;
        var sheet = RacePicture.Whole(race, rules);
        var json = sheet.ForTalk();
        // One line per block, as it is easier to read; the AI gets it in one.
        Console.WriteLine(json.Replace("},\"", "},\n\"", StringComparison.Ordinal).Replace("],\"", "],\n\"", StringComparison.Ordinal));
        Console.WriteLine($"\n{sheet.Facts.Count} facts, {json.Length} characters, {cost:F0} microseconds, {race.Frame.CarCount} cars");
        var seldom = RacePicture.Seldom(race, rules).ForTalk();
        Console.WriteLine($"\nWhat hardly changes, {seldom.Length} characters:\n{seldom}");
    }

    /// <summary>One typical question for every look-up, and some that make no sense.</summary>
    private static void LookUp(RaceState race, PictureRules rules)
    {
        (string Name, string Input)[] questions =
        [
            ("get_car", """{"car":"me"}"""), ("get_car", """{"car":"behind"}"""), ("get_car", """{"car":"P3"}"""), ("get_car", """{"car":"GT3"}"""), ("get_car", """{"car":"99999"}"""),
            ("get_field", """{"class":"mine","from_place":0,"count":3}"""), ("get_field", """{"class":"all","from_place":1,"count":5}"""), ("list_laps", """{"car":"me","count":5}"""),
            ("list_stops", """{"car":"me"}"""), ("compare_cars", """{"car_a":"me","car_b":"behind","laps":10}"""), ("compare_cars", """{"car_a":"P1","car_b":"P2","laps":10}"""),
            ("get_driving", """{"corner":0}"""), ("get_driving", """{"corner":5}"""), ("compare_target", """{"corner":0}"""), ("compare_target", """{"corner":5}"""), ("test_plan", """{"stop_in_laps":2,"tyres":"keep","fuel":-1}"""), ("test_plan", """{"stop_in_laps":300,"tyres":"best","fuel":-1}"""),
            ("get_weather", """{"minutes_ahead":30}"""), ("get_settings", """{"which":"all"}"""), ("list_events", """{"minutes":10,"about":"my_class"}"""), ("press_button", "{}"),
        ];
        foreach (var (name, input) in questions)
        {
            var clock = Stopwatch.StartNew();
            var answer = Lookups.AnswerAsync(new ToolCall("1", name, input), race, rules, CancellationToken.None);
            var cost = clock.Elapsed.TotalMicroseconds;
            var json = answer.GetAwaiter().GetResult().ForTalk();
            Console.WriteLine($"\n{name} {input}  ({cost:F0} us, {json.Length} characters)\n{json}");
        }
    }

    private static void Calls(RaceState race, PictureRules rules, Language language)
    {
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        foreach (var call in Phrases.Calls)
            if (phrases.Say(call, RacePicture.For(call, race, rules)) is { } line) Console.WriteLine($"{call,-20} {line.Text}");
    }
}
