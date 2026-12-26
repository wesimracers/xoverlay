using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>The real settings window with real text fields. Keys and clicks are sent to it as Windows sends them.</summary>
public sealed unsafe partial class EdgesWindowTests
{
    private const int Tab = 0x09, Enter = 0x0D, Escape = 0x1B;

    [Fact]
    public void What_was_typed_counts_when_the_box_is_left_and_the_field_goes_with_it() => OnWindowThread(page =>
    {
        page.Open("Name");
        page.Type("João 選手");
        Assert.Equal("", page.Name);
        page.Press(Tab);
        Assert.Equal("João 選手", page.Name);
        Assert.Equal("Key", page.Typing);
        page.Press(Escape);
        Assert.Equal(0, page.Field);
    });

    [Fact]
    public void Escape_brings_the_old_text_back() => OnWindowThread(page =>
    {
        page.Name = "Spa";
        page.Open("Name");
        page.Type("Monza");
        page.Press(Escape);
        Assert.Equal("Spa", page.Name);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closing_the_window_or_quitting_keeps_what_was_typed_last(bool closed) => OnWindowThread(page =>
    {
        page.Open("Key");
        page.Type("sk-1");
        if (closed) User32.SendMessage(page.Window, User32.WM_CLOSE, 0, 0);
        else MainWindow.Current!.Dispose();
        Assert.Equal("sk-1", page.Key);
        Assert.Null(MainWindow.Current);
    });

    [Fact]
    public void A_key_is_pasted_without_the_spaces_around_it_and_can_be_cleared_from_the_clipboard() => OnWindowThread(page =>
    {
        const string key = "sk-proj-0123456789abcdef";
        page.Open("Key");
        Assert.True(WindowsDesktop.WriteClipboard(page.Window, $"\r\n  {key} \r\n"));
        User32.SendMessage(page.Field, User32.WM_PASTE, 0, 0);
        page.Click("Clear it");
        Assert.Equal("", WindowsDesktop.ReadClipboard(page.Window));
        page.Press(Enter);
        Assert.Equal(key, page.Key);
    });

    [Fact]
    public void Something_like_a_key_in_the_wrong_box_is_noticed_but_nobody_claims_to_know() => OnWindowThread(page =>
    {
        page.Open("Name");
        WindowsDesktop.WriteClipboard(page.Window, "sk-abcdefgh123456789");
        User32.SendMessage(page.Field, User32.WM_PASTE, 0, 0);
        Assert.StartsWith("That looks like a key.", page.Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Whoever_pastes_a_key_and_presses_Enter_at_once_still_gets_the_offer_to_clear_the_clipboard() => OnWindowThread(page =>
    {
        page.Open("Key");
        WindowsDesktop.WriteClipboard(page.Window, "sk-proj-0123456789abcdef");
        User32.SendMessage(page.Field, User32.WM_PASTE, 0, 0);
        page.Press(Enter);
        Assert.StartsWith("Key saved. ", page.Message, StringComparison.Ordinal);
        page.Click("Clear it");
        Assert.Equal("", WindowsDesktop.ReadClipboard(page.Window));
    });

    [Fact]
    public void Something_copied_after_the_key_is_not_cleared_with_it() => OnWindowThread(page =>
    {
        page.Open("Key");
        WindowsDesktop.WriteClipboard(page.Window, "sk-proj-0123456789abcdef");
        User32.SendMessage(page.Field, User32.WM_PASTE, 0, 0);
        WindowsDesktop.WriteClipboard(page.Window, "my notes");
        page.Click("Clear it");
        Assert.Equal("my notes", WindowsDesktop.ReadClipboard(page.Window));
    });

    [Fact]
    public void Nobody_gets_a_key_out_of_its_box() => OnWindowThread(page =>
    {
        const int selectAll = 1;
        WindowsDesktop.WriteClipboard(page.Window, "before");
        page.Open("Key");
        page.Type("sk-secret");
        User32.SendMessage(page.Field, User32.WM_CHAR, selectAll, 0);
        User32.SendMessage(page.Field, User32.WM_COPY, 0, 0);
        User32.SendMessage(page.Field, User32.WM_CUT, 0, 0);
        Assert.Equal("before", WindowsDesktop.ReadClipboard(page.Window));
        page.Press(Enter);
        Assert.Equal("sk-secret", page.Key);
    });

    [Fact]
    public void More_than_fits_is_cut_off_and_said() => OnWindowThread(page =>
    {
        page.Open("Name");
        page.Type("abc");
        WindowsDesktop.WriteClipboard(page.Window, new string('x', 50));
        User32.SendMessage(page.Field, User32.WM_PASTE, 0, 0);
        Assert.Contains("takes 20 letters", page.Message, StringComparison.Ordinal);
        page.Press(Enter);
        Assert.Equal("abc" + new string('x', 17), page.Name);
    });

    /// <summary>The game came to the front while he was dragging, so the button went up over there.</summary>
    [Fact]
    public void A_slider_does_not_follow_a_mouse_whose_button_is_up() => OnWindowThread(page =>
    {
        const nuint leftButton = 1;
        var place = page.PlaceOf("Number");
        Mouse(User32.WM_LBUTTONDOWN, leftButton, place.Width / 4);
        Mouse(User32.WM_MOUSEMOVE, leftButton, place.Width / 2);
        var chosen = page.Number;
        Assert.InRange(chosen, 1, 99);
        Mouse(User32.WM_MOUSEMOVE, 0, place.Width / 8);
        Assert.Equal(chosen, page.Number);

        void Mouse(uint message, nuint buttons, int x) => User32.SendMessage(page.Window, message, buttons, ((place.Y + (place.Height / 2)) << 16) | (place.X + x));
    });

    /// <summary>A click chooses all of a number. A quick second one took that back, and what he typed stood behind the old digits: 512 became 51273, and that the largest number there is.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void After_one_click_or_two_what_he_types_takes_the_place_of_the_number(bool twice) => OnWindowThread(page =>
    {
        page.Number = 51;
        var place = page.PlaceOf("Number, exact");
        User32.SendMessage(page.Window, User32.WM_LBUTTONDOWN, 1, ((place.Y + (place.Height / 2)) << 16) | (place.X + 14));
        Assert.NotEqual(0, page.Field);
        if (twice) User32.SendMessage(page.Field, User32.WM_LBUTTONDOWN, 1, (8 << 16) | 4);
        page.Type("73");
        page.Press(Enter);
        Assert.Equal(73, page.Number);
    });

    [Fact]
    public void Shift_and_Tab_go_back_even_when_Shift_was_let_go_before_the_window_got_to_it() => OnWindowThread(page =>
    {
        const int shift = 0x10, down = 0x80;
        page.Open("Key");
        // What the messages say so far. The real key is up.
        var keys = stackalloc byte[256];
        keys[shift] = down;
        Assert.NotEqual(0, SetKeyboardState(keys));
        page.Press(Tab);
        Assert.Equal("Name", page.Typing);
    });

    [Fact]
    public void The_pointer_over_an_open_box_is_the_one_for_text() => OnWindowThread(page =>
    {
        const int inside = 1 | ((int)User32.WM_MOUSEMOVE << 16), textPointer = 32513;
        page.Open("Name");
        User32.SendMessage(page.Window, User32.WM_MOUSELEAVE, 0, 0);
        User32.SendMessage(page.Field, User32.WM_SETCURSOR, (nuint)page.Field, inside);
        Assert.Equal(User32.LoadCursor(0, textPointer), GetCursor());
    });

    [LibraryImport("user32")]
    private static partial int SetKeyboardState(byte* keys);

    [LibraryImport("user32")]
    private static partial nint GetCursor();

    [Fact]
    public void While_the_page_scrolls_the_field_never_draws_outside_of_it() => OnWindowThread(page =>
    {
        var view = new Box(0, 100, 600, 100);
        using var field = new TextEditor(page.Window, new EditBox(1, "Spa", "", default, default, Secret: false, 20), page.Font, _ => { }, (_, _) => { });
        for (var y = 50; y < 220; y++)
        {
            var place = new Box(20, y, 300, 32);
            field.Follow(new EditBox(1, "", "", place, view.Intersect(place), Secret: false, 20));
            var corner = default(Point32);
            User32.ClientToScreen(field.Handle, ref corner);
            User32.ScreenToClient(page.Window, ref corner);
            User32.GetClientRect(field.Handle, out var whole);
            Rect32 allowed;
            var dc = User32.GetDC(field.Handle);
            Assert.NotEqual(0, GetClipBox(dc, &allowed));
            _ = User32.ReleaseDC(field.Handle, dc);
            var expected = new Box(corner.X, corner.Y, whole.Width, whole.Height).Intersect(view);
            Assert.Equal(expected, expected.IsEmpty && allowed.Width == 0 ? default : new Box(corner.X + allowed.Left, corner.Y + allowed.Top, allowed.Width, allowed.Height));
        }
    });

    /// <summary>What Windows lets somebody draw on. 0 = it did not answer.</summary>
    [LibraryImport("gdi32")]
    private static partial int GetClipBox(nint dc, Rect32* allowed);

    private static void OnWindowThread(Action<TestPage> test) => OnThread(() =>
    {
        var page = new TestPage();
        MainWindow.Open(new Shell([page]), new Model(), 0);
        try
        {
            test(page);
        }
        finally
        {
            MainWindow.Current?.Dispose();
        }
    });

    private static void OnThread(Action action)
    {
        ExceptionDispatchInfo? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                fault = ExceptionDispatchInfo.Capture(error);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        fault?.Throw();
    }

    /// <summary>Two boxes, and what a user could do with them.</summary>
    private sealed class TestPage : Page
    {
        private Ui? _ui;

        public string Name = "", Key = "", Typing = "";
        public int Number;

        public override string Title => "Test";
        public override int Icon => Shapes.Check;
        public nint Window => MainWindow.Current!.Handle;
        public nint Field => User32.FindWindowEx(Window, 0, "EDIT", null);
        public string Message => _ui!.Message;
        public SizedFont Font => _ui!.Body;

        public override void Draw(Ui ui, IAppModel app)
        {
            _ui = ui;
            ui.Slider("Number", ref Number, 0, 100);
            Typing = "";
            ui.TextBox("Name", ref Name, most: 20);
            if (ui.Focused == ui.Id("Name")) Typing = "Name";
            if (ui.TextBox("Key", ref Key, secret: true)) ui.Toast("Key saved.");
            if (ui.Focused == ui.Id("Key")) Typing = "Key";
        }

        /// <summary>Goes to a box with the Tab key.</summary>
        public void Open(string box)
        {
            for (var i = 0; i < 10 && Typing != box; i++) Press(Tab);
            Assert.Equal(box, Typing);
        }

        public void Press(int key) => User32.SendMessage(Field != 0 ? Field : Window, User32.WM_KEYDOWN, (nuint)key, 0);

        public void Type(string text)
        {
            foreach (var letter in text) User32.SendMessage(Field, User32.WM_CHAR, letter, 0);
        }

        /// <summary>Presses something on the page by its name.</summary>
        public void Click(string name)
        {
            _ui!.Act(new UiAction(Find(name).Id, UiActionKind.Press));
            MainWindow.Current!.Refresh();
        }

        public Box PlaceOf(string name) => Find(name).Box;

        private UiNode Find(string name)
        {
            _ui!.Nodes = [];
            MainWindow.Current!.Refresh();
            return Assert.Single(_ui.Nodes, node => node.Name == name);
        }
    }

    private sealed class Model : IAppModel
    {
        public AppSettings Settings { get; } = new();
        public AppStatus Status => AppStatus.Empty;
        public IReadOnlyList<Overlay> Overlays => [];
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Do(AppCommand command) { }
        public T Service<T>() where T : class => throw new NotSupportedException();
    }
}
