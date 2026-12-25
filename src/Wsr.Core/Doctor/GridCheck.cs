using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Race;
using Wsr.Core.Shops;

namespace Wsr.Core.Doctor;

/// <summary>The rules under which a car last raced.</summary>
public sealed record LastPitRules(string SeriesTag) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(LastPitRules))]
public sealed partial class GridJson : JsonSerializerContext;

/// <summary>What only the race itself can tell before the green flag: fuel, pit rules and the setup on the car. Belongs to the race thread.</summary>
public sealed class GridCheck(IKnowledge knowledge)
{
    private long _kept = long.MinValue;

    public IReadOnlyList<Finding?> Look(RaceState race, bool metric)
    {
        if (!race.Live || race.Me < 0 || !race.Session.IsRace || race.Session.Racing) return [];
        return
        [
            Tank(race, metric),
            Checks.PitRules(race.Info.Rules.SeriesTag, knowledge.Load(KeyOf(race), GridJson.Default.LastPitRules)?.SeriesTag, stops: race.Fuel.Margin < 0),
            SetupOn(race) is { } setup ? Checks.SetupOnCar(setup, race.Frame.Weather, race.Info.PlayerCar.RebuiltIn) : null,
        ];
    }

    /// <summary>See <see cref="Checks.Tank"/>. Where the virtual energy ends first it decides about the stops, and nobody carries more fuel than goes with it.</summary>
    public static Finding? Tank(RaceState race, bool metric) => race.Fuel is { Limiting: true } fuel ? Checks.Tank(fuel.Level, fuel.Capacity, fuel.PerLap, fuel.Margin, metric) : null;

    /// <summary>What the setup on the car is made for when that is not this race, see <see cref="Checks.MadeFor"/>.</summary>
    public static string WrongSetup(RaceState race) => SetupOn(race) is { } setup ? Checks.MadeFor(setup, race.Frame.Weather, race.Info.PlayerCar.RebuiltIn) : "";

    /// <summary>
    /// What the name of the setup on the car says. Null when that is no business of ours: in a series with a fixed one nobody can
    /// choose, and who has changed it in the garage, for the tank of a race perhaps, knows what is on his car.
    /// </summary>
    private static SetupName? SetupOn(RaceState race) => race.Info.Setup is { } setup && !race.Info.Rules.FixedSetup && !race.Info.PlayerCar.SetupModified ? SetupName.Of(setup.Name) : null;

    /// <summary>After every frame. Once a race is under way its rules are the ones to compare with next time.</summary>
    public void Follow(RaceState race)
    {
        if (!race.Session.IsRace || !race.Session.Racing || race.Frame.SessionId == _kept || race.Info.Sim != Model.Sim.IRacing || race.Info.PlayerCar.Path.Length == 0) return;
        _kept = race.Frame.SessionId;
        knowledge.Save(KeyOf(race), new LastPitRules(race.Info.Rules.SeriesTag) { GameBuild = race.Info.GameBuild, SavedAt = DateTimeOffset.Now }, GridJson.Default.LastPitRules);
    }

    private static KnowledgeKey KeyOf(RaceState race) => new("pit-rules", race.Info.Sim, Car: race.Info.PlayerCar.Path);
}
