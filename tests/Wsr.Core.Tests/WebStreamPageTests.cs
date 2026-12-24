using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The page "Stream and phone", used with the mouse.</summary>
public sealed class WebStreamPageTests
{
    [Fact]
    public void One_click_adds_an_overlay_and_the_next_one_copies_its_address()
    {
        var stage = new Stage(1180, new() { Page = { On = true }, Port = 9000 });
        stage.Click("+ RPM");
        Assert.True(stage.Settings.Stream.Page.Overlays["rpm"].On);
        Assert.DoesNotContain("+ RPM", stage.Texts);
        // The last one in the list, below Relative and Standings that are on from the start.
        stage.Click("Copy address", 2);
        Assert.Equal("http://127.0.0.1:9000/overlay/rpm", stage.Clipboard);
    }

    [Fact]
    public void What_viewers_must_not_see_is_not_even_offered()
    {
        var stage = new Stage(1180, new() { Page = { On = true } }, new Named("Weather", Audience.Everybody), new Named("Fuel", Audience.NotRivals), new Named("Engineer", Audience.DriverOnly));
        Assert.Equal(["+ Weather"], stage.Offered);
        stage.Settings.Stream.HideStrategy = false;
        Assert.Equal(["+ Weather", "+ Fuel"], stage.Offered);
        (stage.Settings.Stream.Page.On, stage.Settings.Stream.Phone) = (false, new() { On = true });
        Assert.Equal(["+ Weather", "+ Fuel", "+ Engineer"], stage.Offered);
    }

    [Fact]
    public void Choosing_columns_for_viewers_keeps_the_order_of_the_table()
    {
        var spec = new RelativeOverlay().Spec;
        var chosen = new StreamSettings().Page.Overlays["relative"];
        var before = chosen.ColumnsInOrder(spec);
        Assert.True(before.Single(column => column.Spec.Id == "name").On);
        foreach (var id in (string[])["gap", "flag", "pos", "flag"]) StreamPage.Switch(spec, chosen, id);
        var after = chosen.ColumnsInOrder(spec);
        Assert.Equal(spec.Columns.Select(column => column.Id), after.Select(column => column.Spec.Id));
        Assert.Equal(["pos", "gap"], after.Where((column, i) => column.On != before[i].On).Select(column => column.Spec.Id));
    }

    [Theory]
    [InlineData(560)]
    [InlineData(620)]
    [InlineData(930)]
    public void Nothing_lies_on_top_of_something_else(int width)
    {
        var stage = new Stage(width, new() { GarageCover = true, Page = { On = true }, Phone = { On = true }, Door = true });
        var boxes = stage.Boxes;
        for (var i = 0; i < boxes.Count; i++)
            foreach (var other in boxes.Skip(i + 1))
                Assert.True(boxes[i].Intersect(other) is var shared && (shared.IsEmpty || shared == boxes[i] || shared == other), $"{boxes[i]} and {other}");
    }

    private sealed class Named(string title, Audience audience) : Overlay
    {
        public override OverlaySpec Spec { get; } = new() { Id = title, Title = title, Purpose = "", Rate = 1, Audience = audience };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (100, 100);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) { }
    }

    /// <summary>The page without a window, with an app that has all it asks for.</summary>
    private sealed class Stage : IAppModel, IStreamPages, IUiHost
    {
        private readonly StreamPage _page = new();
        private readonly DisplayList _list = new();
        private readonly Ui.Ui _ui;
        private readonly int _width;

        public Stage(int width, StreamSettings stream, params Overlay[] overlays)
        {
            (_width, Settings, Overlays) = (width, new() { Stream = stream }, overlays.Length > 0 ? overlays : AllOverlays.Create());
            _ui = new(new FontSet([new BuiltInFonts()], BuiltInFonts.Family), this, 1);
        }

        public AppSettings Settings { get; }
        public IReadOnlyList<Overlay> Overlays { get; }
        public AppStatus Status => AppStatus.Empty;
        public string Clipboard { get; private set; } = "";
        public string Problem => "";
        public bool? CoverNow => null;
        public string PhoneAddress => "http://192.168.178.120:9000/wall/k7qm2xh9pd";
        public string DoorAddress => "http://192.168.178.120:9000/door/w3rt9kcvhb";
        public IReadOnlyList<string> DoorSays => ["RACING", "Free at about 21:48", "Short break in 9 min"];
        public double Clock => 0;

        public IEnumerable<string> Offered => Texts.Where(text => text.StartsWith('+'));

        public IReadOnlyList<string> Texts
        {
            get
            {
                Draw();
                var texts = new List<string>();
                foreach (ref readonly var command in _list.Commands)
                    if (command.Kind == DrawKind.Text) texts.Add(_list.TextOf(command).ToString());
                return texts;
            }
        }

        /// <summary>Where texts and the frames of buttons, boxes and switches are.</summary>
        public IReadOnlyList<Box> Boxes
        {
            get
            {
                Draw();
                var boxes = new List<Box>();
                foreach (ref readonly var command in _list.Commands)
                    if (command.Kind is DrawKind.Text or DrawKind.Stroke) boxes.Add(command.Box);
                return boxes;
            }
        }

        /// <param name="which">Among equal ones, from the top.</param>
        public void Click(string text, int which = 0)
        {
            Draw();
            foreach (ref readonly var command in _list.Commands)
            {
                if (command.Kind != DrawKind.Text || !_list.TextOf(command).SequenceEqual(text) || which-- > 0) continue;
                var (x, y) = (command.Box.X + (command.Box.Width / 2), command.Box.Y + (command.Box.Height / 2));
                Draw(new UiEvent(UiEventKind.Down, x, y));
                Draw(new UiEvent(UiEventKind.Up, x, y));
                return;
            }
            Assert.Fail($"\"{text}\" is not on the page.");
        }

        private void Draw(UiEvent happened = default)
        {
            _ui.Begin(_list, _width, 4000, happened);
            using (_ui.Column(new Box(0, 0, _width, 4000))) _page.Draw(_ui, this);
            _ui.End();
        }

        public void WriteClipboard(string text) => Clipboard = text;
        public string ReadClipboard() => "";
        public void OpenLink(string address) { }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Do(AppCommand command) { }
        public T Service<T>() where T : class => (T)(object)this;
        public void NewPhoneCode() { }
        public void NewDoorCode() { }
        public void TestCover() { }
        public void ShowExample() { }
    }
}
