using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the driver normally has set, and the switch he has forgotten.</summary>
public sealed class CockpitSwitchTests
{
    /// <summary>A race of one-minute laps in which the player turns the traction control.</summary>
    private sealed class Evening
    {
        public readonly LapsStage Stage;
        public readonly List<InCarControl> Asked = [];
        public float Traction = 4, Balance = 53, Hybrid = float.NaN;

        public Evening(IKnowledge? knowledge = null, char tyre = 'D', string car = "car")
        {
            Stage = new LapsStage(1, at: -0.3, knowledge: knowledge);
            Stage.Info = Stage.Info with { PlayerCar = new PlayerCarInfo { Path = car } };
            Stage.Cars[0].Tyre = tyre;
            Stage.Cockpit = player => (player.Controls[(int)InCarControl.TractionControl], player.Controls[(int)InCarControl.BrakeBias], player.Controls[(int)InCarControl.HybridMode], player.Speed) = (Traction, Balance, Hybrid, Stage.Cars[0].Stands ? 0 : 60);
            Run(12);
            Stage.Phase = SessionPhase.Racing;
        }

        public CockpitBook Book => Stage.Race.Cockpit;

        public void Run(double seconds) => Stage.Run(seconds, () =>
        {
            if (Book.Forgotten != InCarControl.Count && (Asked.Count == 0 || Asked[^1] != Book.Forgotten)) Asked.Add(Book.Forgotten);
        });

        public void Laps(int count) => Run(count * 60);

        public void Stop(Action? inTheBox = null)
        {
            Run((Math.Floor(Stage.Cars[0].Distance) + 0.6 - Stage.Cars[0].Distance) * 60);
            Stage.Stop(0, 30, inTheBox);
            Run(5);
        }
    }

    [Fact]
    public void The_usual_value_is_known_after_eight_clean_laps_dry_and_wet_apart()
    {
        var evening = new Evening();
        evening.Laps(8);
        Assert.False(evening.Book.Usual(InCarControl.TractionControl, TyreKind.Dry).IsKnown);
        evening.Laps(3);
        Assert.Equal(Reading.Measured(4), evening.Book.Usual(InCarControl.TractionControl, TyreKind.Dry));
        Assert.Equal(Reading.Unknown, evening.Book.Usual(InCarControl.TractionControl, TyreKind.Wet));
        Assert.Equal(Reading.Unknown, evening.Book.Usual(InCarControl.WeightJacker, TyreKind.Dry));
        // This car has no ABS: there is nothing to know.
        Assert.Equal(Reading.Unknown, evening.Book.Usual(InCarControl.Abs, TyreKind.Dry));
    }

    [Fact]
    public void A_forgotten_switch_is_asked_about_once_after_a_full_lap()
    {
        var evening = new Evening();
        evening.Laps(11);
        // The rain comes: wets, and more traction control for it.
        evening.Stop(() => evening.Stage.Cars[0].Tyre = 'W');
        evening.Traction = 7;
        evening.Laps(4);
        Assert.Empty(evening.Asked);        // nobody knows what he uses in the wet
        evening.Stop(() => evening.Stage.Cars[0].Tyre = 'D');
        evening.Run(40);
        Assert.Empty(evening.Asked);
        evening.Laps(2);
        Assert.Equal([InCarControl.TractionControl], evening.Asked);
        evening.Laps(3);
        evening.Stop();
        evening.Laps(3);
        Assert.Single(evening.Asked);
    }

    /// <summary>The mode that charges the battery behind the safety car costs a second a lap when it stays on.</summary>
    [Fact]
    public void A_hybrid_mode_that_stays_on_after_a_stop_is_asked_about()
    {
        var evening = new Evening { Hybrid = 2 };
        evening.Laps(11);
        evening.Hybrid = 3;
        evening.Stop();
        evening.Laps(2);
        Assert.Equal([InCarControl.HybridMode], evening.Asked);
    }

    [Fact]
    public void What_the_driver_has_just_turned_himself_is_his_will()
    {
        var evening = new Evening();
        evening.Laps(11);
        evening.Stop();
        evening.Traction = 6;
        evening.Laps(4);
        Assert.Empty(evening.Asked);
    }

    /// <summary>That a car has come in is only sure some seconds after the pit entry. Many drivers turn everything right behind the line.</summary>
    [Fact]
    public void What_he_turns_in_the_first_seconds_in_the_lane_is_his_will_too()
    {
        var evening = new Evening();
        evening.Laps(11);
        var (cockpit, ticks) = (evening.Stage.Cockpit!, 0);
        evening.Stage.Cockpit = player =>
        {
            if (evening.Stage.Cars[0].OnPitRoad && ++ticks == 20) evening.Traction = 6;
            cockpit(player);
        };
        evening.Stop();
        evening.Laps(4);
        Assert.Equal(6, evening.Traction);
        Assert.Empty(evening.Asked);
    }

    [Fact]
    public void A_mixture_for_the_yellow_that_stays_after_it_is_noticed()
    {
        var evening = new Evening();
        evening.Laps(11);
        evening.Stage.Flags = TrackFlags.Caution;
        evening.Run(20);
        evening.Traction = 1;
        evening.Run(60);
        evening.Stage.Flags = TrackFlags.None;
        evening.Laps(4);
        Assert.Equal([InCarControl.TractionControl], evening.Asked);
    }

    [Fact]
    public void Whoever_moves_the_brake_balance_all_the_time_is_not_asked()
    {
        var evening = new Evening();
        for (var lap = 0; lap < 12; lap++)
        {
            evening.Balance = 52 + (lap % 5 * 0.5f);
            evening.Laps(1);
        }
        evening.Balance = 54;
        evening.Run(20);
        evening.Stop();
        evening.Laps(3);
        Assert.Empty(evening.Asked);
    }

    [Fact]
    public void The_habit_is_there_again_on_the_next_evening()
    {
        var shelf = new KeptKnowledge();
        var first = new Evening(shelf);
        first.Laps(11);
        first.Stage.Race.Keep();
        Assert.Contains(shelf.Texts.Keys, key => key is { Topic: "cockpit", Track: "stage", Car: "car" });
        var second = new Evening(shelf) { Traction = 8 };
        Assert.Equal(4, second.Book.Usual(InCarControl.TractionControl, TyreKind.Dry).Value);
        second.Laps(3);
        Assert.Empty(second.Asked);         // there was neither a stop nor a yellow
        second.Stop();
        second.Laps(2);
        Assert.Equal([InCarControl.TractionControl], second.Asked);
    }

    /// <summary>LMU does not say which car it is before the driver sits in it. The laps until then must not take the place of everything that was known.</summary>
    [Fact]
    public void A_car_that_is_known_only_later_still_brings_the_habit_along()
    {
        var shelf = new KeptKnowledge();
        var key = new KnowledgeKey("cockpit", Sim.IRacing, "stage", "car");
        shelf.Save(key, new CockpitDocument(new() { ["TractionControl"] = [.. Enumerable.Repeat(4f, 30)] }, []), CockpitJson.Default.CockpitDocument);
        var evening = new Evening(shelf, car: "") { Traction = 5 };
        evening.Laps(4);
        Assert.Equal(Reading.Unknown, evening.Book.Usual(InCarControl.TractionControl, TyreKind.Dry));
        evening.Stage.Info = evening.Stage.Info with { Version = 2, PlayerCar = new PlayerCarInfo { Path = "car" } };
        evening.Laps(4);
        Assert.Equal(4, evening.Book.Usual(InCarControl.TractionControl, TyreKind.Dry).Value);
        evening.Stage.Race.Keep();
        var kept = shelf.Load(key, CockpitJson.Default.CockpitDocument)!.Dry["TractionControl"];
        Assert.Equal((30, 5f), (kept.Count(value => value == 4), kept[^1]));
    }

    [Fact]
    public void A_big_update_of_the_game_or_a_strange_file_does_no_harm()
    {
        var shelf = new KeptKnowledge();
        var key = new KnowledgeKey("cockpit", Sim.IRacing, "stage", "car");
        shelf.Save(key, new CockpitDocument(new() { ["TractionControl"] = [.. Enumerable.Repeat(4f, 500)], ["Nonsense"] = [1] }, []), CockpitJson.Default.CockpitDocument);
        Assert.Equal(4, new Evening(shelf).Book.Usual(InCarControl.TractionControl, TyreKind.Dry).Value);
        // The steps of the switch may mean something else now.
        shelf.Save(key, shelf.Load(key, CockpitJson.Default.CockpitDocument)! with { GameBuild = "2019.12.01.01" }, CockpitJson.Default.CockpitDocument);
        Assert.Equal(Reading.Unknown, new Evening(shelf).Book.Usual(InCarControl.TractionControl, TyreKind.Dry));
    }
}
