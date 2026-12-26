using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Tests;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>Plays test evenings with a car whose best setup is planted and a driver who feels it, and prints everything that is said: to be read like a driver would hear it.</summary>
internal static class GarageEvenings
{
    /// <param name="which">Name of one evening, see <see cref="All"/>; "" = all.</param>
    public static int Run(string which, string language)
    {
        foreach (var (name, about, play) in All(language))
        {
            if (which.Length > 0 && which != name) continue;
            Console.WriteLine($"\n===== {name}: {about}\n");
            Console.WriteLine(play());
        }
        return 0;
    }

    /// <summary>The page that he writes about a real race when there is no AI, one for each session in the recording, and what he says in the garage.</summary>
    public static int Write(string[] recordings, string language)
    {
        var folder = Directory.CreateTempSubdirectory("wsr-lab-").FullName;
        try
        {
            using var memory = new RaceMemory(folder, RunAtOnce.Instance);
            var settings = new AppSettings();
            settings.Engineer.Language = language;
            memory.Apply(settings);
            var race = new RaceState(memory.Knowledge);
            foreach (var (frame, info) in recordings.SelectMany(recording => new OldRecording(recording).Read()))
            {
                memory.Before(race, frame, info);
                race.Update(frame, info);
                memory.After(race);
            }
            race.End();
            // The recording may stop before the flag: then the race is over all the same.
            race.GoSilent();
            using var writer = new SummaryWriter(memory, RunAtOnce.Instance);
            var tongue = Languages.Parse(language);
            var phrases = new Phrases(tongue, settings.Engineer.Character, new SpeakingTime(tongue));
            foreach (var session in memory.Newest(9))
            {
                var numbers = memory.NumbersOf(session);
                Console.WriteLine(numbers is null ? $"{session.Kind}: {session.Laps} laps are too few.\n" : writer.TextAsync(session, numbers, settings, new(null, "", ""), default).GetAwaiter().GetResult());
                if (session.Kind != SessionKind.Race) continue;
                var story = RaceStory.Of(session, numbers, new Units(Metric: true, Celsius: true));
                foreach (var call in new[] { "debrief.result", "race.bill", "debrief.next" })
                    if (phrases.Say(call, story) is { } line) Console.WriteLine($"He says: {line.Text}");
                // The small file for the next race here, with the words that need no AI.
                if (writer.RaceTextAsync(session, numbers, settings, new(null, "", ""), default).GetAwaiter().GetResult() is { } words) memory.KeepRaceText(session, words);
                Console.WriteLine($"\n{memory.RaceOf(session)}\n");
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
        return 0;
    }

    private static IEnumerable<(string Name, string About, Func<string> Play)> All(string language)
    {
        yield return ("lead", "Ordinary practice: he drives, and the engineer begins. The car pushes on the way out, the best rear wing is 5, it stands on 7.", () => Evening(language, Wing, kind: SessionKind.Practice, driver: stage => new GarageDriver(stage) { Tests = false, Contents = new() { [2] = "It's fine now." } }));
        yield return ("lead-buttons", "The same with buttons alone, until there is nothing left to try.", () => Evening(language, Wing, kind: SessionKind.Practice, hears: false, driver: stage => new GarageDriver(stage) { Tests = false, ByButtons = true }));
        yield return ("lead-lmu", "The same in LMU, which shows a new setup only after he has left the garage.", () => Evening(language, Bar, Sim.LeMansUltimate, kind: SessionKind.Practice, driver: stage => new GarageDriver(stage) { Tests = false }));
        yield return ("lead-loose", "The rear steps out. What was measured is in his question.", () => Evening(language, static _ => new CarTruth(0, 0, 0.12f, FeelingPhase.Exit), kind: SessionKind.Practice, driver: stage => new GarageDriver(stage) { Tests = false, Complaint = "The rear steps out." }));
        yield return ("lead-ignored", "He forgets the change twice: then he does not want it.", () => Evening(language, Wing, kind: SessionKind.Practice, driver: stage => new GarageDriver(stage) { Tests = false, Trouble = new() { [2] = "forgets", [3] = "forgets" } }, minutes: 60));
        yield return ("quick", "45 minutes, the car pushes on the way out. The best rear wing is 5, it stands on 7.", () => Evening(language, Wing, driver: stage => new GarageDriver(stage)));
        yield return ("sure", "Two hours for one change that shall be proven.", () => Evening(language, Wing, driver: stage => new GarageDriver(stage) { Minutes = 120, Offer = "One, properly." }, minutes: 180));
        yield return ("trouble", "He forgets a change, turns more than was asked for and loses a lap.", () => Evening(language, Bar, driver: stage => new GarageDriver(stage) { Minutes = 90, Trouble = new() { [1] = "slow lap", [2] = "forgets", [4] = "more" } }, minutes: 120));
        yield return ("lmu", "LMU shows a new setup only after he has left the garage.", () => Evening(language, Bar, Sim.LeMansUltimate, driver: stage => new GarageDriver(stage)));
        yield return ("bought", "A bought setup: nothing about it may be said.", () => Evening(language, Bar, driver: stage => new GarageDriver(stage) { Origin = "I bought it.", Minutes = 60 }));
        yield return ("useless", "Whatever he changes, it does not help: his line is the cause.", () => Evening(language, static _ => new CarTruth(0, 0.6f, Where: FeelingPhase.Exit), driver: stage => new GarageDriver(stage) { Minutes = 200 }, minutes: 260));
        yield return ("prototype", "A GTP car, which hides the heights: the third springs and what goes with them.", () => Evening(language, static _ => new CarTruth(0.2f, 0.4f, Where: FeelingPhase.Middle), driver: stage => new GarageDriver(stage) { Minutes = 60 }, setup: GarageSetups.Prototype(), car: "acuraarx06gtp"));
        yield return ("own", "His own setups against each other.", () => Scripted(language, SessionKind.Testing, stage =>
        [
            "wait 20", "drive 2", "Not now.", "drive 2", "load bar 2", "drive 4", "load bar 4", "drive 2", "Compare my setups.", "I have an hour.", "It's my own.", "wait 15", "Yes.", "wait 40", "drive 5", "wait 60",
        ]));
        yield return ("fixed", "A fixed setup: he says what there is to turn in the cockpit, and two ways through a corner can be tried.", () => Scripted(language, SessionKind.Practice, stage =>
        [
            "wait 20", "What can I change on the car?", "drive 5", "It pushes in turn five.", "drive 1", "Let me try braking ten metres later in turn five.", "drive 12", "wait 60",
        ], isFixed: true));
        yield return ("race", "In a race only the cockpit counts.", () => Scripted(language, SessionKind.Race, stage =>
        [
            "drive 3", "The rear is loose on entry.", "drive 1", "Did that help?", "drive 1", "Let's test the setup.", "drive 1",
        ]));
        yield return ("keeps", "He likes the first change and keeps it, whatever the clock says.", () => Evening(language, Bar, driver: stage => new GarageDriver(stage) { Minutes = 90, Decisions = new() { [1] = "Keep it." } }, minutes: 120));
    }

    /// <summary>Every step of the wing away from 5 costs two tenths, and the car pushes on the way out.</summary>
    private static CarTruth Wing(IReadOnlyDictionary<string, string> values)
    {
        var away = MathF.Abs(GarageStage.NumberOf(values["Chassis/Rear/RearWingAngle"]) - 5);
        return new CarTruth(0.2f * away, 0.4f * away, Where: FeelingPhase.Exit);
    }

    /// <summary>Every step of the front bar away from 2 costs a quarter of a second, and the car pushes on the way out.</summary>
    private static CarTruth Bar(IReadOnlyDictionary<string, string> values)
    {
        var away = MathF.Abs(GarageStage.NumberOf(values["Chassis/FrontBrakes/ArbBlades"]) - 2);
        return new CarTruth(0.25f * away, 0.5f * away, Where: FeelingPhase.Exit);
    }

    private static string Evening(string language, Func<IReadOnlyDictionary<string, string>, CarTruth> truth, Sim sim = Sim.IRacing, bool hears = true, Func<GarageStage, GarageDriver>? driver = null, double minutes = 90, Dictionary<string, string>? setup = null, string car = "bmwm4gt3", SessionKind kind = SessionKind.Testing)
    {
        var stage = new GarageStage(setup ?? GarageSetups.Gt3(), sim, kind, set: settings => settings.Engineer.Language = language, car: car, cars: new CarLibrary(), hears: hears) { Truth = truth };
        return (driver?.Invoke(stage) ?? new GarageDriver(stage)).Evening(minutes).Talk;
    }

    /// <summary>He does what stands here, whatever he is told: "wait 20" seconds, "drive 4" laps, "load bar 2", and everything else he says.</summary>
    private static string Scripted(string language, SessionKind kind, Func<GarageStage, string[]> script, bool isFixed = false)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), kind: kind, set: settings => (settings.Engineer.Language, settings.Engineer.TalkLevel) = (language, TalkLevel.Talkative), car: "bmwm4gt3", cars: new CarLibrary(), isFixed: isFixed)
        {
            Truth = Bar, Dials = static player => (player.Controls[(int)InCarControl.BrakeBias], player.Controls[(int)InCarControl.TractionControl], player.Controls[(int)InCarControl.Abs]) = (52.5f, 4, 5),
        };
        var lines = new List<(double At, string Text)>();
        foreach (var step in script(stage))
        {
            var words = step.Split(' ');
            if (words[0] == "wait") stage.Live(double.Parse(words[1]));
            else if (words[0] == "load") stage.Change(("Chassis/FrontBrakes/ArbBlades", words[2]));
            else if (words[0] == "drive")
            {
                if (!stage.Drives)
                {
                    lines.Add((stage.Now, "(He goes out.)"));
                    stage.GoOut();
                }
                var laps = 0;
                stage.LapEnds = _ => laps++;
                stage.Until(() => laps >= int.Parse(words[1]), 3000);
                stage.LapEnds = null;
                stage.Live(25);
                lines.Add((stage.Now, $"(Laps: {string.Join(", ", stage.Laps.TakeLast(laps).Select(lap => $"{lap:0.0}"))})"));
            }
            else
            {
                if (words[0] is "Forty-five" or "I" && stage.Drives) stage.ComeIn();
                lines.Add((stage.Now, $"Driver:   {step}"));
                if (!stage.Tell(step)) lines.Add((stage.Now, "          (For a brain.)"));
                stage.Live(12);
            }
            if (words[0] == "drive" && kind != SessionKind.Race && Array.IndexOf(script(stage), step) is var at && at + 1 < script(stage).Length && script(stage)[at + 1].StartsWith("wait", StringComparison.Ordinal))
            {
                lines.Add((stage.Now, "(He comes in.)"));
                stage.ComeIn();
            }
        }
        lines.AddRange(stage.Line.Heard.Select(heard => (heard.From, $"Engineer: {heard.Text}")));
        return string.Join('\n', lines.OrderBy(line => line.At).Select(line => $"{(int)line.At / 60,3}:{(int)line.At % 60:00}  {line.Text}"));
    }
}
