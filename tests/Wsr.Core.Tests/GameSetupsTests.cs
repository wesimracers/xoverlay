using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;

namespace Wsr.Core.Tests;

/// <summary>"I was loading setup per setup of ringmeister in each car to know what cars have TC=3."</summary>
public sealed class GameSetupsTests
{
    private static readonly DateTimeOffset Evening = new(2026, 12, 26, 19, 0, 0, TimeSpan.Zero);
    private readonly SetupNotes _notes = new();
    private GameSetups Setups => new(_notes, new CarLibrary());

    private sealed class SetupNotes : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _all = [];
        public T? Load<T>(KnowledgeKey key, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument =>
            _all.TryGetValue(key, out var found) ? System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize((T)found, type), type) : null;
        public void Save<T>(KnowledgeKey key, T document, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument => _all[key] = document;
    }

    private static RaceInfo Loaded(string car, string name, string file, string tc, string build = "2026.12.16.02", SetupOrigin origin = SetupOrigin.Game, bool isChanged = false) => new()
    {
        Sim = Sim.IRacing, GameBuild = build, PlayerCar = new PlayerCarInfo { Path = car, Name = name, SetupModified = isChanged },
        Setup = new SetupSheet(car, file, 1, new Dictionary<string, string>
        {
            ["Chassis/InCarAdjustments/TcSetting"] = $"{tc} (TC)", ["Chassis/InCarAdjustments/AbsSetting"] = "4 (ABS)", ["Chassis/InCarAdjustments/BrakePressureBias"] = "51.5%",
            ["TiresAero/AeroBalanceCalc/WingSetting"] = "7 degrees", ["Chassis/LeftFront/SpringRate"] = "220 N/mm", ["Chassis/RightFront/SpringRate"] = "220 N/mm", ["Chassis/LeftFront/CornerWeight"] = "3500 N", ["Chassis/RightFront/CornerWeight"] = "3500 N",
            ["Chassis/LeftRear/CornerWeight"] = "3500 N", ["Chassis/RightRear/CornerWeight"] = "3500 N",
        }) { Origin = origin },
    };

    [Fact]
    public void Cars_stand_beside_each_other_with_what_he_asks_for()
    {
        var setups = Setups;
        setups.Keep(Loaded("bmwm4gt3", "BMW M4 GT3 EVO", "ringmeister.sto", "3"), Evening);
        setups.Keep(Loaded("acuransxevo22gt3", "Acura NSX GT3 EVO 22", "<ringmeister.sto>", "4"), Evening);
        setups.Keep(Loaded("ferrari296gt3", "Ferrari 296 GT3", "daytona_fixed.sto", "5"), Evening);
        setups.Keep(Loaded("ferrari296gt3", "Ferrari 296 GT3", "fixed.sto", "4", origin: SetupOrigin.Series), Evening);
        // Another start of the app knows them too.
        setups = Setups;
        Assert.Equal([("ringmeister", 2), ("daytona_fixed", 1), ("fixed", 1)], setups.Names());
        var table = setups.Table("Ringmeister.sto", "TC");
        Assert.Equal(["4", "3"], table.OrderBy(static row => row.Car, StringComparer.Ordinal).Select(static row => Assert.Single(row.Values).Value));
        Assert.All(table, static row => Assert.Equal(("GT3", false), (row.Class, row.IsOlder)));
        // The whole name before a part of another one, and a part when there is nothing better.
        Assert.Equal("4", Assert.Single(setups.Table("fixed", "traction control")).Values[0].Value);
        Assert.Equal("5", Assert.Single(setups.Table("daytona", "tc")).Values[0].Value);
        Assert.Contains("BMW", Assert.Single(setups.Table("ringmeister", "tc", "bmw")).Car, StringComparison.Ordinal);
        Assert.Empty(setups.Table("ringmeister", "tc", "LMP2"));
        // Without a wish it is what is turned in the car, and the same on both sides stands there once.
        Assert.Equal(["traction-control", "abs", "brake-bias"], setups.Table("fixed")[0].Values.Take(3).Select(static value => value.Id));
        Assert.Equal("220 N/mm", Assert.Single(setups.Table("fixed", "front spring")[0].Values).Value);
    }

    [Fact]
    public void Only_what_came_with_the_game_and_was_not_touched_is_kept_and_the_newest_wins()
    {
        var setups = Setups;
        setups.Keep(Loaded("bmwm4gt3", "BMW", "mine.sto", "1", origin: SetupOrigin.Unknown), Evening);
        setups.Keep(Loaded("bmwm4gt3", "BMW", "fixed.sto", "1", isChanged: true), Evening);
        setups.Keep(Loaded("bmwm4gt3", "BMW", @"MON\R_261222.sto", "1"), Evening);
        Assert.Empty(setups.Names());

        // iRacing changes them with its updates.
        setups.Keep(Loaded("bmwm4gt3", "BMW", "fixed.sto", "5", build: "2026.11.02.01"), Evening.AddDays(-30));
        setups.Keep(Loaded("acuransxevo22gt3", "Acura", "fixed.sto", "4"), Evening);
        Assert.Equal([false, true], setups.Table("fixed").OrderBy(static row => row.IsOlder).Select(static row => row.IsOlder));
        setups.Keep(Loaded("bmwm4gt3", "BMW", "fixed.sto", "3"), Evening);
        // An old file that is read later does not bring the old values back.
        setups.Keep(Loaded("bmwm4gt3", "BMW", "fixed.sto", "5", build: "2026.11.02.01"), Evening.AddDays(-20));
        var row = Assert.Single(setups.Table("fixed", "tc", "bmw"));
        Assert.Equal(("3", false), (row.Values[0].Value, row.IsOlder));
        Assert.False(setups.FilesAreRead);
        setups.HaveReadFiles();
        Assert.True(Setups.FilesAreRead);
        Assert.Equal(2, Setups.Table("fixed").Count);
    }
}
