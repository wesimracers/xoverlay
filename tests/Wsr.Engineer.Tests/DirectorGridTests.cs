using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Tests;

/// <summary>What he says before the race while something can still be done about it.</summary>
public sealed class DirectorGridTests
{
    /// <param name="setup">Name of the file on the car.</param>
    private static DirectorRace BeforeTheStart(string setup, byte wetness = 1, SessionPhase phase = SessionPhase.WarmUp, bool isFixed = false)
    {
        var race = new DirectorRace();
        race.Info = race.Info with { PlayerCar = race.Info.PlayerCar with { RebuiltIn = "2026.12" }, Setup = new SetupSheet(race.Info.PlayerCar.Path, setup, 1, new Dictionary<string, string>()), Rules = race.Info.Rules with { FixedSetup = isFixed } };
        race.Game = frame => (frame.Phase, frame.Weather.Wetness, frame.Weather.Rain) = (phase, wetness, 0);
        return race.Run(60);
    }

    [Theory]
    [InlineData("Monza_Q1.sto", 1, "That's your qualifying setup. Load another one while you can.")]
    [InlineData("Spa_R_Wet.sto", 1, "The track is dry. This setup isn't made for that.")]
    [InlineData("R_261222_dry.sto", 5, "The track is wet. This setup isn't made for that.")]
    [InlineData("R_261124.sto", 1, "Your setup is older than the last change to this car.")]
    public void The_wrong_setup_is_said_once(string setup, byte wetness, string words)
    {
        var race = BeforeTheStart(setup, wetness);
        var said = Assert.Single(race.Line.Heard, heard => heard.Call.Name == "check.setup");
        // Short, or with what he can still do about it.
        Assert.StartsWith(words[..words.IndexOf('.')], said.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(setup, race.Story(), StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_is_said_when_it_fits_when_nobody_can_choose_and_when_it_is_too_late()
    {
        Assert.Equal(0, BeforeTheStart("Monza_R1.sto").Times("check.setup"));
        Assert.Equal(0, BeforeTheStart("Monza_Q1.sto", isFixed: true).Times("check.setup"));
        Assert.Equal(0, BeforeTheStart("Monza_Q1.sto", phase: SessionPhase.Formation).Times("check.setup"));
    }

    /// <summary>In a recorded race he started with 39 litres where the others had 50. What was missing took six seconds at the stop.</summary>
    [Theory]
    [InlineData(0.6f, float.NaN, 1)]
    [InlineData(0.97f, float.NaN, 0)]
    // The virtual energy ends before the fuel: more of it would only be weight.
    [InlineData(0.6f, 5, 0)]
    public void A_tank_that_is_not_full_is_told_before_a_race_with_a_stop(float share, float energyLaps, int times)
    {
        var race = new DirectorRace();
        race.Modules = state =>
        {
            Planted.Set(state.Energy, nameof(ResourcePlan.Available), !float.IsNaN(energyLaps));
            Planted.Set(state.Energy, nameof(ResourcePlan.LapsLeft), energyLaps);
        };
        race.Game = frame => (frame.Phase, frame.Player.Speed, frame.Player.FuelLitres) = (SessionPhase.WarmUp, 0, share * race.Info.PlayerCar.TankLitres);
        race.Run(60);
        Assert.True(times == race.Times("check.tank"), race.Story());
        if (times > 0) Assert.StartsWith("The tank isn't full, only ", race.Line.Heard.Single(heard => heard.Call.Name == "check.tank").Text);
    }

    /// <summary>In five of eleven recorded races he had a contact in the first lap. That costs places, and it is no bad luck any more.</summary>
    [Theory]
    [InlineData("1011", "Leave room on the opening lap. It went wrong there in three of your last four races.")]
    [InlineData("101", null)]
    [InlineData("0000000111", null)]
    public void To_whom_the_first_lap_often_goes_wrong_he_says_it_on_the_grid(string races, string? words)
    {
        var known = DirectorRace.Known;
        known.Save(new KnowledgeKey("first-laps", new DirectorRace().Info.Sim), new FirstLapsDocument([.. races.Select(race => race == '1')], ""), IncidentJson.Default.FirstLapsDocument);
        var race = new DirectorRace(knowledge: known) { Game = static frame => (frame.Phase, frame.Player.Speed) = (SessionPhase.WarmUp, 0) };
        race.Run(60);
        Assert.Equal(words, race.Line.Heard.SingleOrDefault(heard => heard.Call.Name == "check.first-lap").Text);
    }
}
