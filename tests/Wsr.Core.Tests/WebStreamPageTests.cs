using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page "Stream and phone", used with the mouse.</summary>
public sealed class WebStreamPageTests
{
    private static Stage Open(StreamSettings stream, int width = 1180, params Overlay[] overlays)
    {
        var app = new StandInApp { Extras = { new StandInPhones() } };
        if (overlays.Length > 0) app.Overlays = overlays;
        app.Settings.Stream = stream;
        return new Stage(app, [new StreamPage()], width, 4000);
    }

    [Fact]
    public void One_click_adds_an_overlay_and_the_next_one_copies_its_address()
    {
        var stage = Open(new() { Page = { On = true }, Port = 9000 });
        stage.Click("+ RPM");
        Assert.True(stage.App.Settings.Stream.Page.Overlays["rpm"].On);
        Assert.DoesNotContain("+ RPM", stage.Texts);
        // The last one in the list, below Relative and Standings that are on from the start.
        stage.Click("Copy address", 2);
        Assert.Equal("http://127.0.0.1:9000/overlay/rpm", stage.Clipboard);
    }

    [Fact]
    public void What_viewers_must_not_see_is_not_even_offered()
    {
        var stage = Open(new() { Page = { On = true } }, 1180, new Named("Weather", Audience.Everybody), new Named("Fuel", Audience.NotRivals), new Named("Engineer", Audience.DriverOnly));
        Assert.Equal(["+ Weather"], Offered());
        stage.App.Settings.Stream.HideStrategy = false;
        Assert.Equal(["+ Weather", "+ Fuel"], Offered());
        (stage.App.Settings.Stream.Page.On, stage.App.Settings.Stream.Phone) = (false, new() { On = true });
        Assert.Equal(["+ Weather", "+ Fuel", "+ Engineer"], Offered());

        IEnumerable<string> Offered() => stage.Send(default).Texts.Where(text => text.StartsWith('+'));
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
    [InlineData(860)]
    [InlineData(920)]
    [InlineData(1230)]
    public void Nothing_lies_on_top_of_something_else(int width)
    {
        var stage = Open(new() { GarageCover = true, Page = { On = true }, Phone = { On = true }, Door = true }, width);
        // Texts and the frames of buttons, boxes and switches, without those of the menu.
        var boxes = stage.List.Commands.ToArray().Where(command => command.Kind is DrawKind.Text or DrawKind.Stroke && command.Clip.X > 0).Select(command => command.Box).ToList();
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
}
