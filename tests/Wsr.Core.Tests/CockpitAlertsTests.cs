using System.Globalization;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>One warning at a time. A race of 13 cars, the player is car 7 and has driven for some time.</summary>
public sealed class CockpitAlertsTests
{
    private readonly CockpitStage _stage = new(seconds: 130);
    private readonly AlertsOverlay _alerts = new();
    private readonly OverlaySettings _settings = new();
    private readonly LookSettings _look = new();
    private TrackFlags _flags;
    private CarFlags _mine;
    private TrafficItem[]? _hazards;

    public CockpitAlertsTests() => _stage.Game = Flags;

    private void Flags(Frame frame)
    {
        frame.Flags = _flags;
        frame.Cars[7].Flags = _mine;
    }

    private readonly record struct Shown(double At, string Text, string Picture);

    /// <summary>Ten pictures a second, as on the screen.</summary>
    private List<Shown> Watch(double seconds)
    {
        var (style, seen) = (CockpitStage.Dress(_alerts, _stage.Info, 15, _settings, _look), new List<Shown>());
        for (var i = 0; i < Math.Round(seconds * 10); i++)
        {
            _stage.Run(0.1);
            if (_hazards is not null) _stage.Hazards(_hazards);
            var list = _stage.Draw(_alerts, style, new DisplayList());
            seen.Add(new(_stage.Race.Now, CockpitStage.TextsOf(list), string.Join(" ", list.Commands.ToArray().Select(command => command.Hash))));
        }
        return seen;
    }

    private string After(double seconds) => Watch(seconds)[^1].Text;

    private static double SecondsOf(List<Shown> seen, string text) => seen.Count(picture => picture.Text == text) / 10.0;

    [Fact]
    public void Only_the_most_important_one_is_there_and_the_driver_says_which_one_that_is()
    {
        (_flags, _mine) = (TrackFlags.Yellow | TrackFlags.Debris | TrackFlags.Blue, CarFlags.Black);
        Assert.Equal("PENALTY", After(2.5));
        _mine = CarFlags.None;
        Assert.Equal("YELLOW", After(2.5));
        _settings.Options["order"] = "blue,-yellow";
        Assert.StartsWith("BLUE FLAG", After(2.5));
        _flags &= ~TrackFlags.Blue;
        Assert.Equal("DEBRIS", After(2.5));
        _flags = TrackFlags.Yellow;
        Assert.Equal("", After(2.5));
    }

    [Fact]
    public void What_lasts_makes_room_after_eight_seconds()
    {
        _flags = TrackFlags.Caution;
        Assert.InRange(SecondsOf(Watch(30), "CAUTION"), 7.9, 8.1);
        // It must not hide what happens meanwhile, and its end is news again.
        _flags |= TrackFlags.Debris;
        Assert.Equal("DEBRIS", After(1));
        _flags = TrackFlags.Caution | TrackFlags.OneToGreen;
        Assert.InRange(SecondsOf(Watch(30), "GREEN NEXT LAP"), 7.9, 8.1);
    }

    [Fact]
    public void Another_penalty_is_news_again()
    {
        _mine = CarFlags.Warning;
        Assert.InRange(SecondsOf(Watch(12), "SLOW DOWN"), 7.9, 8.1);
        _mine = CarFlags.Black;
        Assert.InRange(SecondsOf(Watch(14), "PENALTY"), 7.9, 8.1);
        // From one card to the next there is no empty place.
        _mine = CarFlags.None;
        Watch(5);
        _mine = CarFlags.Warning;
        var seen = Watch(4);
        _mine = CarFlags.Repair;
        seen.AddRange(Watch(4));
        Assert.Equal(["", "SLOW DOWN", "REPAIR"], Texts(seen));
    }

    [Fact]
    public void What_is_over_keeps_its_words_until_the_card_goes()
    {
        _mine = CarFlags.Warning;
        var seen = Watch(0.5);
        _mine = CarFlags.None;
        seen.AddRange(Watch(3));
        Assert.Equal(["", "SLOW DOWN", ""], Texts(seen));
        _flags = TrackFlags.Caution | TrackFlags.OneToGreen;
        seen = Watch(0.5);
        _flags = TrackFlags.None;
        seen.AddRange(Watch(3));
        Assert.Equal(["", "GREEN NEXT LAP", ""], Texts(seen));
    }

    private static List<string> Texts(List<Shown> seen)
    {
        var texts = new List<string>();
        foreach (var picture in seen)
            if (texts.Count == 0 || texts[^1] != picture.Text) texts.Add(picture.Text);
        return texts;
    }

    /// <summary>Six seconds away nobody can say who leaves the lane first, and a car right in front he sees himself.</summary>
    [Fact]
    public void Dangers_are_told_when_they_are_sure_and_not_yet_in_sight()
    {
        _hazards = [new TrafficItem { Car = 3, Seconds = 6, Hazard = HazardKind.PitExit }];
        Assert.Equal("", After(2));
        // It does not hide what is behind it.
        _hazards = [.. _hazards, new TrafficItem { Car = 4, Seconds = 7, Hazard = HazardKind.StoppedCar }];
        Assert.Equal("STOPPED CAR | 7 s", After(1));
        _hazards = [new TrafficItem { Car = 3, Seconds = 3.8f, Hazard = HazardKind.PitExit }];
        Assert.Equal("PIT EXIT | 4 s", After(3));
        _hazards = [new TrafficItem { Car = 3, Seconds = 0.6f, Hazard = HazardKind.PitExit }];
        Assert.Equal("PIT EXIT | 1 s", After(1));
        _hazards = [];
        Assert.Equal("", After(0.1));
        _hazards = [new TrafficItem { Car = 5, Seconds = 1.2f, Hazard = HazardKind.OffTrackCar }];
        Assert.Equal("", After(2));
        // Gone before anybody could read it: the card stays for two seconds.
        _hazards = [new TrafficItem { Car = 6, Seconds = 5, Hazard = HazardKind.SlowCar }];
        var seen = Watch(0.5);
        _hazards = [];
        seen.AddRange(Watch(4));
        Assert.InRange(SecondsOf(seen, "SLOW CAR | 5 s"), 1.9, 2.1);
    }

    [Fact]
    public void A_warning_that_was_hidden_by_another_one_still_gets_its_time()
    {
        _flags = TrackFlags.Red | TrackFlags.Caution;
        Assert.Equal(0, SecondsOf(Watch(12), "CAUTION"));
        _flags = TrackFlags.Caution;
        Assert.InRange(SecondsOf(Watch(20), "CAUTION"), 7.9, 8.1);
    }

    [Fact]
    public void Only_the_blocks_flash_and_only_twice_in_the_first_second()
    {
        _flags = TrackFlags.Yellow;
        var seen = Watch(4).SkipWhile(picture => picture.Text.Length == 0).ToList();
        Assert.All(seen, picture => Assert.Equal("YELLOW", picture.Text));
        var changes = Enumerable.Range(1, seen.Count - 1).Where(i => seen[i].Picture != seen[i - 1].Picture).ToList();
        // Off and on again, twice.
        Assert.Equal(4, changes.Count);
        Assert.True(seen[changes[^1]].At - seen[0].At <= 1.05);
        // Who has switched blinking off sees no change at all.
        _flags = TrackFlags.None;
        Assert.Equal("", After(3));
        (_flags, _look.Blinking) = (TrackFlags.Yellow, false);
        Assert.Single(Watch(4).Where(picture => picture.Text.Length > 0).Select(picture => picture.Picture).Distinct());
    }

    [Fact]
    public void A_flicker_of_the_game_is_not_shown_and_what_is_shown_can_be_read()
    {
        _flags = TrackFlags.Yellow;
        var seen = Watch(0.2);
        _flags = TrackFlags.None;
        seen.AddRange(Watch(3));
        Assert.All(seen, picture => Assert.Equal("", picture.Text));
        _flags = TrackFlags.Yellow;
        seen = Watch(0.6);
        _flags = TrackFlags.None;
        seen.AddRange(Watch(4));
        Assert.InRange(SecondsOf(seen, "YELLOW"), 1.9, 2.1);
    }

    [Fact]
    public void The_blue_flag_stands_at_the_lower_edge_and_everything_else_above_it()
    {
        var top = Edges(TrackFlags.Yellow);
        var bottom = Edges(TrackFlags.Blue);
        Assert.True(top.Bottom <= bottom.Y);
        Assert.True(bottom.Height < top.Height);

        Box Edges(TrackFlags flags)
        {
            _flags = flags;
            Watch(3);
            var list = _stage.Draw(_alerts, 15, _settings, _look);
            return list.Commands.ToArray().Select(command => command.Box).Aggregate((one, other) => one.Union(other));
        }
    }

    /// <summary>At the start iRacing takes a car that is not over the line yet for a lapping one.</summary>
    [Fact]
    public void The_blue_flag_of_the_start_is_not_shown()
    {
        var stage = new CockpitStage(seconds: 0.1);
        var (alerts, blue) = (new AlertsOverlay(), new List<double>());
        stage.Game = frame => frame.Flags = TrackFlags.Blue;
        for (var i = 0; i < 1200; i++)
            if (CockpitStage.TextsOf(stage.Run(0.1).Draw(alerts)).Contains("BLUE", StringComparison.Ordinal) && stage.Race.Session.Racing) blue.Add(stage.Race.Session.TimeGone);
        Assert.InRange(blue.Min(), 30, 31);
    }

    [Fact]
    public void A_stopped_car_is_told_in_seconds_and_goes_with_it()
    {
        // 600 metres away, at more than 40 metres a second.
        _stage.Game = _stage.Stopped(600);
        var seen = Watch(25);
        var told = seen.Where(picture => picture.Text.StartsWith("STOPPED CAR", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(told);
        var seconds = told.Select(picture => int.Parse(picture.Text.Split(' ')[^2])).ToList();
        Assert.True(seconds[0] >= 4);
        Assert.Equal(seconds.OrderDescending(), seconds);
        Assert.Equal(1, seconds[^1]);
        // He is past it.
        Assert.Equal("", seen[^1].Text);
    }

    [Fact]
    public void A_car_that_comes_back_quickly_is_told_until_he_is_with_it()
    {
        // The driver wants to hear of it earlier than usual.
        _stage.Race.Settings.ClosingRate = 0.3f;
        _stage.Game = _stage.ComesBack(200, 28);
        var seen = Watch(8);
        var told = seen.Where(picture => picture.Text.Length > 0).ToList();
        Assert.NotEmpty(told);
        Assert.All(told, picture => Assert.StartsWith("CLOSING FAST", picture.Text));
        // In half seconds, and never "0.0 s".
        Assert.All(told, picture => Assert.True(float.Parse(picture.Text.Split(' ')[^2], CultureInfo.InvariantCulture) >= 0.5f, picture.Text));
        Assert.Equal("", After(2));
    }

    [Fact]
    public void Nothing_is_drawn_without_a_warning_and_an_example_when_he_arranges_his_screen()
    {
        Assert.Equal(0, _stage.Draw(_alerts).Count);
        _stage.Context.Example = true;
        Assert.Equal("CLOSING FAST | 0.9 s | BLUE FLAG", CockpitStage.TextsOf(_stage.Draw(_alerts)));
        _flags = TrackFlags.Red;
        Assert.Equal("RED FLAG", After(1));
    }
}
