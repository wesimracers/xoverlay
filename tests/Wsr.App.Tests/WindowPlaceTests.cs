using System.Runtime.CompilerServices;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>"The app should open again on the same screen position that I closed it": the real window. What happens with several monitors is in the tests of the core.</summary>
[Collection(Alone.Name)]
public sealed class WindowPlaceTests : WithFolder
{
    private const int Minimise = 6;

    private string File => Path.Combine(_folder, "window.json");

    private static nint Window => MainWindow.Current!.Handle;

    private static Box Place
    {
        get
        {
            Assert.NotEqual(0, User32.GetWindowRect(Window, out var place));
            return Box.FromEdges(place.Left, place.Top, place.Right, place.Bottom);
        }
    }

    private void Open() => MainWindow.Open(new Shell([new GeneralPage()]), new StandInApp(), 0, _folder);

    private static void Move(Box place) => Assert.True(User32.SetWindowPos(Window, 0, place.X, place.Y, place.Width, place.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE));

    private static void Close() => User32.SendMessage(Window, User32.WM_CLOSE, 0, 0);

    /// <summary>A place on this monitor that is not the one of the first start.</summary>
    private static Box Chosen(int step = 0)
    {
        var work = Screens.Primary(Screens.All()).Work;
        return new Box(work.X + 13 + step, work.Y + 17 + step, 880, 600);
    }

    [Fact]
    public void The_window_opens_where_it_was_closed_and_nothing_is_written_while_he_moves_it() => OnWindowThread(() =>
    {
        Open();
        var first = Place;
        Assert.NotEqual(Chosen(), first);
        for (var step = 40; step >= 0; step--) Move(Chosen(step));
        Assert.False(System.IO.File.Exists(File));
        Close();
        Assert.Null(MainWindow.Current);
        Open();
        Assert.Equal(Chosen(), Place);
        // He only looks at it. There is nothing new to write.
        var written = System.IO.File.GetLastWriteTimeUtc(File);
        Close();
        Assert.Equal(written, System.IO.File.GetLastWriteTimeUtc(File));
        // The program ends with the window open: for an update, a new program of the workshop, or because Windows shuts down.
        Open();
        Move(Chosen(9));
        MainWindow.Current!.Dispose();
        Open();
        Assert.Equal(Chosen(9), Place);
        // Half outside by his own hand.
        var outside = Chosen() with { X = -300 };
        Move(outside);
        Close();
        Open();
        Assert.Equal(outside, Place);
    });

    /// <summary>A pixel each time would be a hand's breadth after some weeks.</summary>
    [Theory]
    [InlineData(User32.SW_RESTORE)]
    [InlineData(User32.SW_SHOWMAXIMIZED)]
    [InlineData(Minimise)]
    public void However_often_it_is_closed_and_opened_it_does_not_wander(int closedAs) => OnWindowThread(() =>
    {
        for (var i = 0; i < 10; i++)
        {
            Open();
            Move(Chosen(3));
            Move(Chosen());
            User32.ShowWindow(Window, closedAs);
            Close();
            Open();
            Assert.Equal((closedAs == User32.SW_SHOWMAXIMIZED, false), (User32.IsZoomed(Window), User32.IsIconic(Window)));
            User32.ShowWindow(Window, User32.SW_RESTORE);
            Assert.Equal(Chosen(), Place);
            Close();
        }
    });

    /// <summary>A game switches the colours or the rate of the monitor. It is still the same one, so what he has chosen counts.</summary>
    [Fact]
    public void News_about_the_same_monitor_takes_nothing_away() => OnWindowThread(() =>
    {
        Open();
        Move(Chosen());
        User32.SendMessage(Window, User32.WM_DISPLAYCHANGE, 32, 0);
        Close();
        Open();
        Assert.Equal(Chosen(), Place);
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_screens")]
    private static extern ref List<Screen> ScreensOf(MainWindow window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_desk")]
    private static extern ref (Box, int, int, int) DeskOf(MainWindow window);

    /// <summary>A game wants fewer pixels. Windows moves the window out of the way first, and only then says that the monitor is another one.</summary>
    [Fact]
    public void Where_Windows_pushes_it_is_not_kept_as_his_place() => OnWindowThread(() =>
    {
        Open();
        var (work, his) = (Screens.Primary(Screens.All()).Work, Chosen() with { X = Screens.Primary(Screens.All()).Area.Right - 100 });
        Move(his);
        // Until now the monitor was twice as wide, and all of the window was there.
        ScreensOf(MainWindow.Current!) = [.. Screens.All().Select(screen => screen with { Area = screen.Area with { Width = screen.Area.Width * 2 }, Work = screen.Work with { Width = screen.Work.Width * 2 } })];
        DeskOf(MainWindow.Current!) = default;
        Move(Chosen());
        User32.SendMessage(Window, User32.WM_DISPLAYCHANGE, 32, 0);
        Close();
        Assert.Equal((his.X, his.Y), (WindowPlaces.Load(_folder).Places[0].X, WindowPlaces.Load(_folder).Places[0].Y));
        // As long as it does not fit there, all of it is in the picture.
        Open();
        Assert.Equal(Place, Place.Intersect(work));
    });

    [Fact]
    public void Maximised_it_opens_maximised_and_goes_back_to_its_old_place() => OnWindowThread(() =>
    {
        Open();
        Move(Chosen());
        User32.ShowWindow(Window, User32.SW_SHOWMAXIMIZED);
        var filled = Place;
        Close();
        Open();
        Assert.True(User32.IsZoomed(Window));
        Assert.Equal(filled, Place);
        // The sign beside the clock brings it to the front, as it is.
        Open();
        Assert.True(User32.IsZoomed(Window));
        User32.ShowWindow(Window, User32.SW_RESTORE);
        Assert.Equal(Chosen(), Place);
        Close();
        Open();
        Assert.Equal((false, Chosen()), (User32.IsZoomed(Window), Place));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Minimised_when_it_was_closed_it_opens_as_it_was_before(bool maximised) => OnWindowThread(() =>
    {
        Open();
        Move(Chosen());
        if (maximised) User32.ShowWindow(Window, User32.SW_SHOWMAXIMIZED);
        var before = Place;
        User32.ShowWindow(Window, Minimise);
        Assert.True(User32.IsIconic(Window));
        // The sign beside the clock brings it back, and he does the same once more.
        Open();
        Assert.Equal((false, maximised, before), (User32.IsIconic(Window), User32.IsZoomed(Window), Place));
        User32.ShowWindow(Window, Minimise);
        Close();
        Open();
        Assert.Equal((false, maximised, before), (User32.IsIconic(Window), User32.IsZoomed(Window), Place));
    });

    [Theory]
    [InlineData("""{"places":[{"screen":""")]
    [InlineData("""{"places":[{"screen":"a monitor that is not here","x":5000,"y":-3000,"width":900,"height":610,"scale":1,"seen":549000}]}""")]
    public void With_a_broken_file_or_without_its_monitor_all_of_it_is_there(string content) => OnWindowThread(() =>
    {
        System.IO.File.WriteAllText(File, content);
        Open();
        Assert.Equal(Place, Place.Intersect(Screens.Primary(Screens.All()).Work));
        Move(Chosen());
        Close();
        Open();
        Assert.Equal(Chosen(), Place);
    });

    /// <summary>A full disk, or a folder that nobody may write into: the window closes all the same.</summary>
    [Fact]
    public void Where_nothing_can_be_written_the_window_closes_like_any_other() => OnWindowThread(() =>
    {
        MainWindow.Open(new Shell([new GeneralPage()]), new StandInApp(), 0, RefusingDisk());
        Move(Chosen());
        Close();
        Assert.Null(MainWindow.Current);
    });

    private static void OnWindowThread(Action test)
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception error)
            {
                fault = error;
            }
            finally
            {
                MainWindow.Current?.Dispose();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(fault);
    }
}
