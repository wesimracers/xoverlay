using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Engineer.Tests;

namespace Wsr.Lab;

/// <summary>Plays test evenings with a car whose best setup is planted and a driver who feels it, and prints everything that is said: to be read like a driver would hear it.</summary>
internal static class GarageEvenings
{
    /// <param name="which">"quick", "buttons", "sure", "trouble", "lmu", "bought", "useless", "keeps"; "" = all.</param>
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

    private static IEnumerable<(string Name, string About, Func<string> Play)> All(string language)
    {
        yield return ("quick", "45 minutes, the car pushes on the way out. The best rear wing is 5, it stands on 7.", () => Evening(language, Wing, driver: stage => new GarageDriver(stage)));
        yield return ("buttons", "The same with buttons alone.", () => Evening(language, Wing, hears: false, driver: stage => new GarageDriver(stage) { ByButtons = true }));
        yield return ("sure", "Two hours for one change that shall be proven.", () => Evening(language, Wing, driver: stage => new GarageDriver(stage) { Minutes = 120, Offer = "One, properly." }, minutes: 180));
        yield return ("trouble", "He forgets a change, turns more than was asked for and loses a lap.", () => Evening(language, Bar, driver: stage => new GarageDriver(stage) { Minutes = 90, Trouble = new() { [1] = "slow lap", [2] = "forgets", [4] = "more" } }, minutes: 120));
        yield return ("lmu", "LMU shows a new setup only after he has left the garage.", () => Evening(language, Bar, Sim.LeMansUltimate, driver: stage => new GarageDriver(stage)));
        yield return ("bought", "A bought setup: nothing about it may be said.", () => Evening(language, Bar, driver: stage => new GarageDriver(stage) { Origin = "I bought it.", Minutes = 60 }));
        yield return ("useless", "Whatever he changes, it does not help: his line is the cause.", () => Evening(language, static _ => new CarTruth(0, 0.6f, Where: FeelingPhase.Exit), driver: stage => new GarageDriver(stage) { Minutes = 200 }, minutes: 260));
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

    private static string Evening(string language, Func<IReadOnlyDictionary<string, string>, CarTruth> truth, Sim sim = Sim.IRacing, bool hears = true, Func<GarageStage, GarageDriver>? driver = null, double minutes = 90)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), sim, set: settings =>
        {
            settings.Engineer.Language = language;
            settings.Buttons.Always.Add(new Mapping { Input = "Key:F1", Action = new() { Kind = ActionKind.App, Command = "next-test-step" } });
        }, car: "bmwm4gt3", cars: new CarLibrary(), hears: hears) { Truth = truth };
        return (driver?.Invoke(stage) ?? new GarageDriver(stage)).Evening(minutes).Talk;
    }
}
