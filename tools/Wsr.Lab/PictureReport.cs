using System.Diagnostics;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>Prints what the engineer knows at one moment of an invented race or of a recording: the picture the AI gets, and what the fixed calls would say.</summary>
internal static class PictureReport
{
    /// <param name="show">Any of "picture", "calls".</param>
    public static int Run(string scene, string recording, double seconds, string show, string language, bool names)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var race = recording.Length > 0 ? Play(recording, seconds) : Play(OverlaySheet.Script(scene), seconds);
        var rules = new PictureRules(new Units(true, true), names, BoughtSetups: false);
        if (show.Contains("picture", StringComparison.Ordinal)) Picture(race, rules);
        if (show.Contains("calls", StringComparison.Ordinal)) Calls(race, rules, Languages.Parse(language));
        return 0;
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
        var json = sheet.ToJson();
        // One line per block, as it is easier to read; the AI gets it in one.
        Console.WriteLine(json.Replace("},\"", "},\n\"", StringComparison.Ordinal).Replace("],\"", "],\n\"", StringComparison.Ordinal));
        Console.WriteLine($"\n{sheet.Facts.Count} facts, {json.Length} characters, {cost:F0} microseconds, {race.Frame.CarCount} cars");
    }

    private static void Calls(RaceState race, PictureRules rules, Language language)
    {
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        foreach (var call in Phrases.Calls)
            if (phrases.Say(call, RacePicture.For(call, race, rules)) is { } line) Console.WriteLine($"{call,-20} {line.Text}");
    }
}
