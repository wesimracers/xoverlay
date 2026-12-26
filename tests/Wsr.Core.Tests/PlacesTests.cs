using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>In iRacing the driver has other windows on his screen than in Le Mans Ultimate, so every game keeps its own places.</summary>
public sealed class PlacesTests
{
    private static readonly OverlaySpec Relative = new RelativeOverlay().Spec, Fuel = new FuelOverlay().Spec;

    /// <summary>A driver of iRacing who has arranged his overlays and starts Le Mans Ultimate for the first time.</summary>
    private static AppSettings TwoGames()
    {
        var settings = new AppSettings();
        Assert.True(settings.Meet(Sim.IRacing));
        (settings.EditOverlay(Relative).X, settings.EditOverlay(Relative).Placed, settings.EditOverlay(Fuel).On) = (100, true, true);
        Assert.True(settings.Meet(Sim.LeMansUltimate));
        return settings;
    }

    [Fact]
    public void The_second_game_begins_with_the_same_places_and_then_goes_its_own_way()
    {
        var settings = TwoGames();
        Assert.Equal(100, settings.Overlay(Relative, null, Sim.LeMansUltimate).X);

        settings.Change(Relative, Sim.LeMansUltimate, now => (now.X, now.Y, now.Monitor, now.Width) = (700, 40, "second", 300));
        settings.Change(Fuel, Sim.LeMansUltimate, now => now.On = false);
        settings.Change(Relative, Sim.IRacing, now => now.Y = 9);

        var (first, second) = (settings.Overlay(Relative, null, Sim.IRacing), settings.Overlay(Relative, null, Sim.LeMansUltimate));
        Assert.Equal((100, 9, "", 0), (first.X, first.Y, first.Monitor, first.Width));
        Assert.Equal((700, 40, "second", 300), (second.X, second.Y, second.Monitor, second.Width));
        Assert.Equal((true, false), (settings.Overlay(Fuel, null, Sim.IRacing).On, settings.Overlay(Fuel, null, Sim.LeMansUltimate).On));
    }

    /// <summary>Nobody wants to choose his columns twice.</summary>
    [Fact]
    public void Columns_options_and_looks_are_the_same_in_every_game()
    {
        var settings = TwoGames();
        settings.Change(Relative, Sim.LeMansUltimate, now => (now.Rate, now.X, now.Options["ahead"]) = (2, 5, "4"));
        foreach (var game in (Sim[])[Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2])
            Assert.Equal((2, "4"), (settings.Overlay(Relative, null, game).Rate, settings.Overlay(Relative, null, game).Options["ahead"]));
        Assert.Equal(100, settings.Overlay(Relative).X);
    }

    /// <summary>A table that is made larger in one game would lie over its neighbours in the other.</summary>
    [Fact]
    public void What_is_made_larger_in_one_game_keeps_its_size_in_the_other()
    {
        var settings = TwoGames();
        settings.Change(Relative, Sim.LeMansUltimate, now => now.TextSize = 1.3f);
        settings.Change(Fuel, Sim.IRacing, now => now.TextSize = 0.8f);
        Assert.Equal((Relative.HundredPercent, 1.3f), (settings.Overlay(Relative, null, Sim.IRacing).TextSize, settings.Overlay(Relative, null, Sim.LeMansUltimate).TextSize));
        Assert.Equal((0.8f, Fuel.HundredPercent), (settings.Overlay(Fuel, null, Sim.IRacing).TextSize, settings.Overlay(Fuel, null, Sim.LeMansUltimate).TextSize));
        // The third game begins with a copy of the first one.
        settings.Meet(Sim.RFactor2);
        Assert.Equal(0.8f, settings.Copy().Overlay(Fuel, null, Sim.RFactor2).TextSize);
    }

    [Fact]
    public void Who_wants_the_same_places_everywhere_gets_them_and_finds_the_others_again()
    {
        var settings = TwoGames();
        settings.Change(Relative, Sim.LeMansUltimate, now => now.X = 700);
        settings.SamePlaces = true;
        Assert.Equal(100, settings.Overlay(Relative, null, Sim.LeMansUltimate).X);
        settings.Change(Relative, Sim.LeMansUltimate, now => now.X = 200);
        Assert.Equal(200, settings.Overlay(Relative, null, Sim.IRacing).X);
        settings.SamePlaces = false;
        Assert.Equal((200, 700), (settings.Overlay(Relative, null, Sim.IRacing).X, settings.Overlay(Relative, null, Sim.LeMansUltimate).X));
    }

    /// <summary>Overlay Manager was made for iRacing. Whoever brings it along after a season of Le Mans Ultimate keeps his places there.</summary>
    [Fact]
    public void An_old_setup_of_iRacing_does_not_move_anything_in_another_game()
    {
        var settings = new AppSettings();
        settings.Meet(Sim.LeMansUltimate);
        settings.EditOverlay(Relative).X = 700;
        settings.BeginWith(Sim.IRacing);
        settings.EditOverlay(Relative).X = 100;
        Assert.Equal((100, 700), (settings.Overlay(Relative, null, Sim.IRacing).X, settings.Overlay(Relative, null, Sim.LeMansUltimate).X));
        Assert.False(settings.Meet(Sim.IRacing) || settings.Meet(Sim.LeMansUltimate));
    }

    [Fact]
    public void The_places_survive_the_file_and_every_copy()
    {
        var settings = TwoGames();
        settings.Change(Relative, Sim.LeMansUltimate, now => Placement.Store(now, new Box(2000, 900, 300, 100), new Box(1920, 0, 1920, 1080), "right"));
        var copy = settings.Copy();
        Assert.Equal(("right", Anchor.BottomLeft, 80), (copy.Overlay(Relative, null, Sim.LeMansUltimate).Monitor, copy.Overlay(Relative, null, Sim.LeMansUltimate).Anchor, copy.Overlay(Relative, null, Sim.LeMansUltimate).X));
        Assert.Equal((Sim.IRacing, ""), (copy.FirstGame, copy.Overlay(Relative, null, Sim.IRacing).Monitor));
    }

    /// <summary>A layout for one car stands above both: it has places of its own.</summary>
    [Fact]
    public void A_layout_for_a_car_wins_over_the_places_of_the_game()
    {
        var settings = TwoGames();
        var layout = new LayoutSettings { Name = "Night", Overlays = { ["relative"] = new OverlaySettings { X = 1 } } };
        Assert.Equal((1, true), (settings.Overlay(Relative, layout, Sim.LeMansUltimate).X, settings.Overlay(Fuel, layout, Sim.LeMansUltimate).On));
    }

    /// <summary>A layout that a wheel button switches on in both games.</summary>
    [Fact]
    public void In_a_layout_for_both_games_nothing_moves_in_one_that_was_moved_in_the_other()
    {
        var settings = TwoGames();
        settings.Change(Relative, Sim.LeMansUltimate, now => now.X = 700);
        var layout = new LayoutSettings { Name = "Night" };
        settings.Layouts.Add(layout);
        int X(Sim game) => settings.Overlay(Relative, settings.Layouts[0], game).X;

        settings.Change(Relative, Sim.IRacing, now => (now.X, now.TextSize, now.Rate) = (5, 1.5f, 2), layout);
        Assert.Equal((5, 700), (X(Sim.IRacing), X(Sim.LeMansUltimate)));
        settings.Change(Relative, Sim.LeMansUltimate, now => (now.X, now.On) = (900, false), layout);
        Assert.Equal((5, 900), (X(Sim.IRacing), X(Sim.LeMansUltimate)));
        // What is no place counts in both, and the normal layout knows nothing of all this.
        Assert.Equal((1.5f, 2, true), (settings.Overlay(Relative, layout, Sim.IRacing).TextSize, settings.Overlay(Relative, layout, Sim.LeMansUltimate).Rate, settings.Overlay(Relative, layout, Sim.IRacing).On));
        Assert.Equal((100, 700), (settings.Overlay(Relative, null, Sim.IRacing).X, settings.Overlay(Relative, null, Sim.LeMansUltimate).X));
        // A third game begins where it was moved last, and before any game runs the places are those of the first one.
        settings.Meet(Sim.RFactor2);
        settings = settings.Copy();
        Assert.Equal((900, 5), (X(Sim.RFactor2), X(Sim.None)));

        settings.SamePlaces = true;
        settings.Change(Relative, Sim.IRacing, now => now.X = 40, settings.Layouts[0]);
        Assert.Equal((40, 40), (X(Sim.IRacing), X(Sim.LeMansUltimate)));
        settings.SamePlaces = false;
        Assert.Equal((5, 900), (X(Sim.IRacing), X(Sim.LeMansUltimate)));
        settings.Layouts[0].Forget(Relative.Id);
        Assert.Equal((100, 700), (X(Sim.IRacing), X(Sim.LeMansUltimate)));
    }

    [Fact]
    public void The_command_to_arrange_names_the_game_and_the_layout()
    {
        foreach (var game in Enum.GetValues<Sim>())
            foreach (var layout in (string[])["", "Night", "<3", "a > b"]) Assert.Equal((game, layout), AppCommand.PlacesIn(AppCommand.PlacesOf(game, layout)));
        Assert.Equal((Sim.None, ""), AppCommand.PlacesIn(""));
        Assert.Equal((Sim.None, "Night"), AppCommand.PlacesIn("Night"));
    }
}
