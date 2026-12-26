using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"The app should open again on the same screen position that I closed it."</summary>
public sealed class WindowPlacesTests : WithFolder
{
    private static readonly Screen Wide = Monitor("wide", 0, 0, 3440, 1440), Left = Monitor("left", -2560, 0, 2560, 1440), Right = Monitor("right", 3440, 200, 2560, 1440), Above = Monitor("above", 700, -1080, 1920, 1080),
        Fine = Monitor("fine", 3440, 0, 3840, 2160, scale: 1.5f);

    private static Screen Monitor(string id, int x, int y, int width, int height, float scale = 1, int above = 0, int below = 48) =>
        new(0, id, new Box(x, y, width, height), new Box(x, y + above, width, height - above - below), id == "wide", scale, float.NaN);

    /// <summary>Where it opens with these monitors. The file is read each time, as after a restart.</summary>
    private (Box Place, bool Maximised) Opens(params Screen[] screens) => WindowPlaces.Load(_folder).Find(screens, screens.FirstOrDefault(screen => screen.Primary) ?? screens[0]);

    /// <summary>He opens it, puts it there and closes it.</summary>
    private void Closes(Box place, Screen[] screens, Box? maximisedOn = null)
    {
        var window = Opened(screens);
        window.Follow(place, maximised: false);
        if (maximisedOn is { } covers) window.Follow(covers, maximised: true);
        window.Close(_folder, screens);
    }

    private WindowPlaces Opened(Screen[] screens)
    {
        var window = WindowPlaces.Load(_folder);
        window.Follow(window.Find(screens, screens.First(screen => screen.Primary)).Place, maximised: false);
        window.IsHis();
        return window;
    }

    private static void Whole(Box place, Screen on) => Assert.Equal(place, place.Intersect(on.Work));

    [Theory]
    [InlineData(420, 96, 1180, 820)]
    [InlineData(-2000, 300, 1180, 820)]        // left of the first monitor
    [InlineData(900, -1000, 1000, 700)]        // above it
    [InlineData(-600, 200, 1180, 820)]         // over the border of two
    [InlineData(-7, 0, 1734, 1399)]            // thrown to the left half: Windows' frame reaches a little over the edge, and nobody sees it
    [InlineData(4600, 1100, 1180, 820)]        // half outside, by his own hand
    [InlineData(3500, 260, 2300, 1300)]
    public void It_opens_exactly_where_it_was_closed(int x, int y, int width, int height)
    {
        Screen[] desk = [Wide, Left, Right, Above];
        Closes(new Box(x, y, width, height), desk);
        Assert.Equal((new Box(x, y, width, height), false), Opens(desk));
        // In whatever order Windows counts them.
        Assert.Equal((new Box(x, y, width, height), false), Opens(Above, Right, Left, Wide));
    }

    /// <summary>Of a window that he sees nothing about, the numbers are those of his desktop: nothing is lost on the way to a monitor with another scale or a task bar on top.</summary>
    [Fact]
    public void A_monitor_with_another_scale_and_a_task_bar_at_the_top_change_nothing()
    {
        Screen[] desk = [Monitor("wide", 0, 0, 3440, 1440, above: 48, below: 0), Fine];
        foreach (var place in (Box[])[new(3900, 300, 1770, 1230), new(300, 48, 1180, 820), new(3440 - 11, 0, 1931, 2123)])
        {
            Closes(place, desk);
            Assert.Equal((place, false), Opens(desk));
        }
    }

    [Fact]
    public void When_its_monitor_is_gone_it_opens_completely_visible_and_is_back_as_soon_as_the_monitor_is()
    {
        var place = new Box(3900, 500, 1300, 900);
        Closes(place, [Wide, Right]);
        var instead = Opens(Wide).Place;
        Whole(instead, Wide);
        Assert.Equal((1300, 900), (instead.Width, instead.Height));
        Assert.Equal(place, Opens(Wide, Right).Place);
        // Meanwhile he has moved it. There it opens as long as the other one is away, and no longer.
        Closes(new Box(100, 80, 1200, 850), [Wide]);
        Assert.Equal(new Box(100, 80, 1200, 850), Opens(Wide).Place);
        Assert.Equal(place, Opens(Right, Wide).Place);
        // Windows has put the monitor on the other side of the desk. It is still the same one.
        Assert.Equal(place.Offset(-6000, 0), Opens(Wide, Monitor("right", -2560, 200, 2560, 1440)).Place);
        // Now that both are there he takes it to the first one, and there it stays.
        Closes(new Box(700, 90, 1200, 850), [Wide, Right]);
        Assert.Equal(new Box(700, 90, 1200, 850), Opens(Wide, Right).Place);
        Assert.Equal(place, Opens(Right).Place);
    }

    /// <summary>
    /// Monitors that go to sleep are gone for Windows, and a game may want fewer pixels. Then Windows moves every window, and when the app ends meanwhile, that was the
    /// last place of ours. It is not the one that he has chosen.
    /// </summary>
    [Theory]
    [InlineData("a monitor sleeps")]
    [InlineData("fewer pixels")]
    [InlineData("another scale")]
    public void Where_Windows_has_put_it_because_the_monitors_are_others_is_not_his_choice(string change)
    {
        Screen[] before = [Wide, Right], after = change switch
        {
            "a monitor sleeps" => [Wide],
            "fewer pixels" => [Monitor("wide", 0, 0, 1920, 1080), Right with { Area = new Box(1920, 200, 2560, 1440), Work = new Box(1920, 200, 2560, 1392) }],
            _ => [Monitor("wide", 0, 0, 3440, 1440, scale: 1.5f), Right],
        };
        Box place = change == "a monitor sleeps" ? new(3900, 500, 1300, 900) : new(2200, 540, 1200, 840), pushed = new(131, 117, 1200, 840), his = new(90, 60, 1200, 840);
        var window = Opened(before);
        window.Follow(place, maximised: false);
        Pushed(window, before, pushed);
        window.Close(_folder, after);
        Whole(Opens(after).Place, after[0]);
        Assert.Equal(place, Opens(before).Place);
        // There and back while it is open.
        window = Opened(before);
        window.Follow(place.Offset(9, 9), maximised: false);
        Pushed(window, before, pushed);
        Pushed(window, after, place.Offset(9, 9));
        window.Close(_folder, before);
        Assert.Equal(place.Offset(9, 9), Opens(before).Place);
        // Older versions of Windows do not bring it back. Whoever closes it where it is then, with all monitors there, finds it there.
        window = Opened(before);
        Pushed(window, before, pushed);
        window.Close(_folder, after);
        window = Opened(before);
        Pushed(window, before, pushed);
        Pushed(window, after, pushed);
        window.Close(_folder, before);
        Assert.Equal(pushed, Opens(before).Place);
        Closes(place.Offset(9, 9), before);
        // What he does himself after that counts again, for the monitors that are there.
        window = Opened(before);
        Pushed(window, before, pushed);
        window.Follow(his, maximised: false);
        window.Close(_folder, after);
        Assert.Equal(his, Opens(after).Place);
        if (change == "a monitor sleeps") Assert.Equal(place.Offset(9, 9), Opens(before).Place);

        static void Pushed(WindowPlaces window, Screen[] from, Box to)
        {
            window.DeskChanges(from);
            window.Follow(to, maximised: false);
            window.IsHis();
        }
    }

    [Fact]
    public void Where_he_has_not_touched_it_nothing_is_written()
    {
        var window = Opened([Wide, Right]);
        window.DeskChanges([Wide, Right]);
        window.Follow(new Box(131, 117, 1180, 820), maximised: false);
        window.IsHis();
        window.Close(_folder, [Wide]);
        Assert.Empty(Directory.GetFiles(_folder));
        // No monitor at all, for example while somebody is on his way to this PC from another one.
        window.Follow(new Box(200, 117, 1180, 820), maximised: false);
        window.Close(_folder, []);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    public static TheoryData<string> Changes => ["fewer pixels", "another scale", "the task bar over its title", "the monitor beside it is gone", "a very small one"];

    [Theory]
    [MemberData(nameof(Changes))]
    public void What_would_not_be_seen_any_more_comes_into_the_picture_and_the_old_place_is_not_forgotten(string change)
    {
        var place = change == "the monitor beside it is gone" ? new Box(-500, 200, 1180, 820) : change == "the task bar over its title" ? new Box(900, 0, 1180, 820) : new Box(2100, 560, 1180, 820);
        Screen[] before = [Wide, Left];
        Closes(place, before);
        var now = change switch
        {
            "fewer pixels" => Monitor("wide", 0, 0, 1920, 1080),
            "another scale" => Monitor("wide", 0, 0, 3440, 1440, scale: 1.5f),
            "the task bar over its title" => Monitor("wide", 0, 0, 3440, 1440, above: 48, below: 0),
            "a very small one" => Monitor("wide", 0, 0, 800, 480),
            _ => Wide,
        };
        var opened = Opens(now).Place;
        Whole(opened, now);
        // It has only moved as far as it had to, and shows as much of a page as before.
        Assert.Equal((Math.Min((int)(1180 * now.Scale), now.Work.Width), Math.Min((int)(820 * now.Scale), now.Work.Height)), (opened.Width, opened.Height));
        if (change is "fewer pixels" or "another scale") Assert.Equal((now.Work.Right, now.Work.Bottom), (opened.Right, opened.Bottom));
        Assert.Equal(place, Opens(before).Place);
    }

    [Fact]
    public void A_maximised_window_opens_on_the_monitor_that_it_filled()
    {
        // He has sent it there with the keyboard: Windows still knows its small place on the first one.
        Closes(new Box(500, 120, 1180, 820), [Wide, Left], maximisedOn: Left.Work.Inset(-8));
        Assert.Equal((new Box(500 - 2560, 120, 1180, 820), true), Opens(Wide, Left));
        var (place, maximised) = Opens(Wide);
        Assert.True(maximised);
        Whole(place, Wide);
        // On one with finer pixels it has as much room for its pages.
        Closes(new Box(500, 120, 1180, 820), [Wide, Fine], maximisedOn: Fine.Work.Inset(-12));
        Assert.Equal((new Box(3440 + 500, 120, 1770, 1230), true), Opens(Wide, Fine));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    [InlineData("""{"places":null}""")]
    [InlineData("""{"places":[null]}""")]
    [InlineData("""{"places":[{"screen":null,"width":1180,"height":820}]}""")]
    [InlineData("""{"places":[{"screen":"wide","width":0,"height":-5}]}""")]
    [InlineData("""{"places":[{"screen":"wide","width":1180,"height":820,"scale":0}]}""")]
    public void A_broken_file_costs_nothing_but_the_place(string content)
    {
        var first = Opens(Wide, Left);
        File.WriteAllText(Path.Combine(_folder, "window.json"), content);
        Assert.Equal(first, Opens(Wide, Left));
        Closes(new Box(420, 96, 1180, 820), [Wide, Left]);
        Assert.Equal(new Box(420, 96, 1180, 820), Opens(Wide, Left).Place);
    }

    [Theory]
    [InlineData(int.MaxValue, int.MaxValue, 1180, 820)]
    [InlineData(int.MinValue, 40, int.MaxValue, int.MaxValue)]
    [InlineData(3439, 1430, 1180, 820)]
    public void Numbers_that_make_no_sense_never_hide_the_window(int x, int y, int width, int height)
    {
        File.WriteAllText(Path.Combine(_folder, "window.json"), $$"""{"places":[{"screen":"wide","x":{{x}},"y":{{y}},"width":{{width}},"height":{{height}},"seen":1}]}""");
        Whole(Opens(Wide, Left).Place, Wide);
    }

    /// <summary>A television that comes and goes, or the desktop of another PC, which has a new name each time.</summary>
    [Fact]
    public void Monitors_that_never_come_back_do_not_fill_the_file_and_the_last_place_still_counts()
    {
        for (var i = 0; i < 30; i++)
        {
            Screen[] now = [Monitor("wide", 0, 0, 3440, 1440) with { Id = $"desktop {i}" }];
            Closes(new Box(100 + i, 90, 1180, 820), now);
            Assert.Equal(new Box(100 + i, 90, 1180, 820), Opens(now).Place);
        }
        Assert.InRange(WindowPlaces.Load(_folder).Places.Count, 1, 8);
    }

    [Theory]
    [InlineData(1920, 1080, 298, 106, 1180, 820)]
    [InlineData(3440, 1440, 1130, 286, 1180, 820)]
    [InlineData(1024, 768, 0, 0, 1024, 720)]
    public void At_the_first_start_it_stands_in_the_middle_but_left_of_the_standings(int screenWidth, int screenHeight, int x, int y, int width, int height) =>
        Assert.Equal((new Box(x, y, width, height), false), Opens(Monitor("wide", 0, 0, screenWidth, screenHeight)));
}
