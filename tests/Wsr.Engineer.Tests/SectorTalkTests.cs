using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;
using Wsr.Engineer.Tests.FactTests;

namespace Wsr.Engineer.Tests;

/// <summary>"The Sectors: I could visualize what tyre was faster, and in what sectors I am weaker than everyone, where I am ok or faster."</summary>
public sealed class SectorTalkTests
{
    private const int Me = 6;
    /// <summary>He and his class are on wets, and the road dries slowly. Three of the others try slicks.</summary>
    private static readonly DemoScript Damp = DirectorRace.Calm with
    {
        Weather = [new(0, 4, 0.1f), new(300, 3, 0)], Player = Me,
        Plants = [.. new[] { 7, 8, 9 }.Select(static car => new Plant(PlantKind.ChangesTyres, 200 + (car * 5), 9000, car))],
    };

    /// <summary>The road is dry at the beginning and at the end of the lap and wet in the middle: slicks win a second in the one and lose it in the other.</summary>
    private static void DriesInParts(Frame frame)
    {
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref var one = ref frame.Cars[car];
            if (one.Tyre != 'W' && one.InWorld && !one.OnPitRoad) one.LapFraction += 0.012f * MathF.Sin(2 * MathF.PI * one.LapFraction);
        }
    }

    [Fact]
    public void The_sector_that_is_ready_for_slicks_is_called_once_with_the_one_that_is_not()
    {
        var race = new DirectorRace(Damp) { Game = DriesInParts };
        // What the whole lap says is not the question here: it is not known yet.
        race.Modules = state =>
        {
            if (state.Weather.Crossover.Active) Planted.Set(state.Weather, nameof(WeatherTrend.Crossover), state.Weather.Crossover with { Better = TyreKind.Unknown, Trust = Trust.Estimated });
        };
        Assert.True(race.Until(() => race.Times("tyres.sectors") > 0, 1500, 0.25), race.Story());
        var call = race.Line.Heard.First(static heard => heard.Call.Name == "tyres.sectors");
        Assert.Matches("(?i)slicks.*sector (one|two|three)", call.Text);
        Assert.Matches("(?i)not yet in sector (one|two|three)|the rest", call.Text);
        race.Run(400);
        Assert.InRange(race.Times("tyres.sectors"), 1, 3);
    }

    /// <summary>He is quicker than the others at the beginning and at the end of the lap and slower in between.</summary>
    [Fact]
    public void How_he_stands_in_every_sector_is_in_what_the_ai_gets_and_in_his_own_answer()
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 3000 })
        {
            Game = static frame => frame.PlayerCar.LapFraction += frame.PlayerCar.InWorld && !frame.PlayerCar.OnPitRoad ? 0.012f * MathF.Sin(2 * MathF.PI * frame.PlayerCar.LapFraction) : 0,
        };
        race.To(8, 0.1f);
        var sheet = RacePicture.Whole(race.Race, FactsRace.Rules);
        var stands = Enumerable.Range(1, 3).Select(sector => sheet.Text($"sector_{sector}.he_is")).ToList();
        Assert.True(stands.Contains("strong") && stands.Contains("weak"), string.Join(" ", stands));
        foreach (var (number, stand) in stands.Index())
        {
            var block = $"sector_{number + 1}";
            Assert.Equal(stand == "weak", sheet.Has(block + ".lost_to_the_middle_of_the_class_s") && sheet.Value(block + ".lost_to_the_middle_of_the_class_s") >= 0.1);
            Assert.InRange(sheet.Value(block + ".place"), 1, sheet.Value(block + ".of"));
            Assert.InRange(sheet.Value(block + ".usual_s"), 5, 90);
        }
        var said = new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("answer.sectors", RacePicture.For("answer.sectors", race.Race, FactsRace.Rules))?.Text;
        Assert.Matches($"(?i)strong in sector .+(weak|weak one).*", said);
        Assert.Contains(Named(stands.IndexOf("weak")), said, StringComparison.OrdinalIgnoreCase);

        static string Named(int number) => $"sector {new[] { "one", "two", "three" }[number]}";
    }
}
