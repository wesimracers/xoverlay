using Wsr.Core.Drawing;
using Wsr.Core.Ui;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The arrow beside the name of the app: to the page he came from, as in a browser.</summary>
public sealed class WayBackTests
{
    private readonly Sheet _look = new("Look");
    private readonly Stage _stage;

    public WayBackTests() => _stage = new Stage(new StandInApp(), [new Sheet("Home"), _look, new Sheet("Race")]);

    [Fact]
    public void The_arrow_beside_the_name_goes_to_the_page_he_came_from()
    {
        // At the start there is nothing to go back to.
        Assert.False(ArrowIsLit());
        Press();
        Assert.True(_stage.Shows("This is Home"));
        _stage.Click("Look").Click("Race").Click("Race");
        Assert.True(ArrowIsLit());
        Press();
        Assert.True(_stage.Shows("This is Look"));
        // A page that was opened by a button of another one counts too.
        _stage.Click("Go to Race");
        Assert.True(_stage.Shows("This is Race"));
        Press();
        Press();
        Assert.True(_stage.Shows("This is Home"));
        Assert.False(ArrowIsLit());
    }

    [Fact]
    public void It_leads_out_of_the_search_first()
    {
        _stage.Click("Look").Click("Find a setting").Type("race").Key(UiKey.Enter);
        Assert.True(_stage.Shows("Results"));
        Press();
        Assert.True(_stage.Shows("This is Look") && _stage.Shows("Find a setting") && !_stage.Shows("Results"));
        Press();
        Assert.True(_stage.Shows("This is Home"));
    }

    [Fact]
    public void Alt_and_the_arrow_key_and_the_button_of_the_mouse_do_the_same()
    {
        _stage.Click("Look").Click("Race").Key(UiKey.Left, alt: true);
        Assert.True(_stage.Shows("This is Look"));
        _stage.Key(UiKey.Back);
        Assert.True(_stage.Shows("This is Home"));
        _stage.Key(UiKey.Back).Key(UiKey.Left, alt: true);
        Assert.True(_stage.Shows("This is Home"));
        // On a slider the arrow key alone still moves it, and with Alt it does not.
        _look.TakesKeyboard = true;
        _stage.Click("Look").Key(UiKey.Left);
        Assert.True(_stage.Shows("This is Look") && _stage.Shows("Speed 4"));
        _stage.Key(UiKey.Left, alt: true);
        Assert.True(_stage.Shows("This is Home"));
        Assert.True(_stage.Click("Look").Shows("Speed 4"));
    }

    private void Press()
    {
        var name = _stage.Send(default).Find("wesimracers")!.Value;
        _stage.Click(180, name.Y + (name.Height / 2));
    }

    private bool ArrowIsLit()
    {
        _stage.Send(default);
        foreach (ref readonly var command in _stage.List.Commands)
            if (command.Kind == DrawKind.Shape && command.Box.Contains(180, 35)) return command.Color != UiTheme.Off;
        throw new InvalidOperationException("There is no arrow beside the name.");
    }

    private sealed class Sheet(string title) : Page
    {
        private float _speed = 5;

        /// <summary>The slider has the keyboard.</summary>
        public bool TakesKeyboard { get; set; }

        public override string Title => title;
        public override int Icon => Shapes.Dot;

        public override void Draw(Ui.Ui ui, IAppModel app)
        {
            ui.PageTitle($"This is {title}");
            if (ui.Button("Go to Race")) ui.GoTo = "Race";
            if (TakesKeyboard) ui.Focus(ui.Id("Pace"));
            ui.Slider("Pace", ref _speed, 0, 10, 1, "");
            ui.Paragraph($"Speed {_speed:F0}");
        }
    }
}
