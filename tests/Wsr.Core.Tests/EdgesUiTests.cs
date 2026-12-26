using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.Core.Tests;

/// <summary>Text boxes and screen readers, as far as they can be tried without Windows.</summary>
public sealed class EdgesUiTests : IUiHost
{
    private readonly Ui.Ui _ui;
    private readonly DisplayList _list = new();
    private bool _on, _small = true;
    private float _delay = 1;
    private string _voice = "gpt", _name = "Spa", _key = "", _pressed = "";
    private int _talk, _row = -1, _page;
    private double _clock;
    private bool _lends;
    private string? _typed;
    private EditBox? _asked;

    public EdgesUiTests() => _ui = new Ui.Ui(new FontSet([new BuiltInFonts()], BuiltInFonts.Family), this, 1);

    [Fact]
    public void Everything_the_keyboard_can_reach_has_a_name_for_the_screen_reader()
    {
        _ui.Nodes = [];
        Draw();
        var reached = new HashSet<int>();
        for (Press(UiKey.Tab); reached.Add(_ui.Focused); Press(UiKey.Tab))
        {
            if (Listen().Role is UiRole.TextBox or UiRole.Slider or UiRole.Choice) continue;
            // Things of one kind are one stop, and the arrow keys go on inside.
            for (var last = 0; last != _ui.Focused; Press(UiKey.Right))
            {
                (last, _) = (_ui.Focused, reached.Add(_ui.Focused));
                Listen();
            }
        }
        Assert.Equal(_ui.Nodes.Count(node => node.Focusable), reached.Count);
        Assert.Equal(["Engineer", "Small", "Speak after", "Speak after, exact", "Voice", "Quiet", "Normal", "Track", "API key", "Save", "Erase", "Lap 1, Time 1:40", "Lap 2, Time 1:41"],
            _ui.Nodes.Where(node => node.Focusable && _ui.Nodes.Find(parent => parent.Id == node.Parent)?.Role != UiRole.Menu).Select(node => node.Name));

        void Press(UiKey key) => Draw(new UiEvent(UiEventKind.Key, Key: key));

        UiNode Listen()
        {
            var node = Assert.Single(_ui.Nodes, node => node.Id == _ui.Focused);
            Assert.True(node.Focusable && node.Name.Length > 0, $"{node.Role} '{node.Name}'");
            return node;
        }
    }

    [Fact]
    public void A_screen_reader_hears_the_state_and_the_help_of_a_control_once()
    {
        _ui.Nodes = [];
        Draw();
        Assert.Equal((UiRole.Switch, false, "Off means no connection."), (Node("Engineer").Role, Node("Engineer").On, Node("Engineer").Help));
        Assert.Equal((UiRole.Slider, "1.0 s", (1f, 0f, 4f, 0.1f)), (Node("Speak after").Role, Node("Speak after").Value, Node("Speak after").Number));
        Assert.Equal((UiRole.Choice, "ChatGPT"), (Node("Voice").Role, Node("Voice").Value));
        Assert.Equal((UiRole.TextBox, "Spa"), (Node("Track").Role, Node("Track").Value));
        Assert.Equal((UiRole.Text, "12 litres"), (Node("Fuel").Role, Node("Fuel").Value));
        Assert.Equal((UiRole.Entry, true), (Node("Home").Role, Node("Home").On));
        Assert.Equal(Node("Talking").Id, Node("Engineer").Parent);
        Assert.Equal((false, false), (Node("Not now").Enabled, Node("Not now").Focusable));
        Assert.Equal(_ui.Nodes.Count, _ui.Nodes.Select(node => node.Id).Distinct().Count());
    }

    [Fact]
    public void A_screen_reader_can_press_set_and_choose_without_a_mouse()
    {
        _ui.Nodes = [];
        Draw();
        Do("Engineer", UiActionKind.Press);
        Do("Speak after", UiActionKind.Set, number: 99);
        Do("Normal", UiActionKind.Press);
        Do("Track", UiActionKind.Set, text: "Monza");
        Do("Save", UiActionKind.Press);
        Do("Lap 2, Time 1:41", UiActionKind.Press);
        Do("Races", UiActionKind.Press);
        Assert.Equal((true, 4f, 1, "Monza", "Save", 1, 1), (_on, _delay, _talk, _name, _pressed, _row, _page));
        Do("Voice", UiActionKind.Press);
        Assert.True(Node("Voice").On);
        Assert.Equal(Node("Voice").Id, Node("Grok").Parent);
        Do("Grok", UiActionKind.Press);
        Assert.Equal(("grok", "Grok", false), (_voice, Node("Voice").Value, Node("Voice").On));
        Do("Small", UiActionKind.Focus);
        Assert.Equal((Node("Small").Id, true), (_ui.Focused, _small));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_a_screen_reader_puts_into_a_box_wins_over_what_was_being_typed(bool lends)
    {
        (_ui.Nodes, _lends, _name) = ([], lends, "Nordschleife");
        Draw();
        Do("Track", UiActionKind.Focus);
        _typed = "Nordschleife 24h";
        Draw();
        Do("Track", UiActionKind.Set, text: "Spa");
        Draw();
        Assert.Equal(("Spa", false), (_name, _ui.Typing));
    }

    [Fact]
    public void A_key_is_never_read_aloud_and_marks_the_window_as_secret()
    {
        _ui.Nodes = [];
        _key = "sk-very-secret";
        _lends = true;
        Draw();
        Assert.True(_ui.ShowsSecret);
        Do("API key", UiActionKind.Focus);
        _typed = "sk-even-more-secret";
        Draw();
        Assert.True(Node("API key").Secret);
        Assert.DoesNotContain(_ui.Nodes, node => $"{node.Name} {node.Value} {node.Help}".Contains("sk-", StringComparison.Ordinal));
        _ui.Begin(_list, 100, 100, default);
        _ui.End();
        Assert.False(_ui.ShowsSecret);
    }

    [Fact]
    public void Nothing_is_written_down_while_no_screen_reader_listens()
    {
        Draw();
        Assert.Null(_ui.Nodes);
    }

    [Theory]
    [InlineData(UiKey.Enter, "Le Mans")]
    [InlineData(UiKey.Tab, "Le Mans")]
    [InlineData(UiKey.Escape, "Spa")]
    public void Text_from_the_borrowed_field_counts_when_the_user_is_done(UiKey end, string expected)
    {
        _lends = true;
        Draw();
        Draw(new UiEvent(UiEventKind.Down, 780, Row("Track")));
        Assert.Equal(("Spa", false, 256), (_asked!.Value.Text, _asked.Value.Secret, _asked.Value.Most));
        Assert.True(_ui.Typing);
        _typed = "Le Mans";
        Draw();
        Assert.Equal("Spa", _name);
        Draw(new UiEvent(UiEventKind.Key, Key: end));
        Assert.Equal(expected, _name);
        _asked = null;
        Draw();
        Assert.Equal(end == UiKey.Tab, _asked is { Secret: true });
        Assert.Equal(end == UiKey.Tab, _ui.Typing);
    }

    [Fact]
    public void After_Enter_the_Tab_key_goes_on_from_the_box_and_not_from_the_top()
    {
        _lends = true;
        Draw();
        Draw(new UiEvent(UiEventKind.Down, 780, Row("Track")));
        Draw(new UiEvent(UiEventKind.Key, Key: UiKey.Enter));
        Assert.False(_ui.Typing);
        Draw(new UiEvent(UiEventKind.Key, Key: UiKey.Tab));
        Assert.True(_asked!.Value.Secret);
    }

    [Fact]
    public void A_message_never_covers_the_box_somebody_types_in()
    {
        _lends = true;
        _ui.Nodes = [];
        Draw(height: 400);
        Do("Track", UiActionKind.Focus, height: 400);
        for (var i = 0; i < 8; i++)
        {
            _ui.Toast("Your key is still in the clipboard, where every program can read it.", "Clear it");
            Draw(new UiEvent(UiEventKind.Wheel, 500, 150, Wheel: 20), 400);
            Assert.False(Node(_ui.Message).Box.Overlaps(_asked!.Value.Place));
        }
    }

    [Fact]
    public void A_borrowed_field_knows_when_it_is_scrolled_away_and_typing_brings_it_back()
    {
        _lends = true;
        Draw(height: 300);
        _ui.Nodes = [];
        Draw(height: 300);
        Do("Track", UiActionKind.Focus, height: 300);
        Assert.Equal(_asked!.Value.Place, _asked.Value.InSight);
        for (var i = 0; i < 20; i++) Draw(new UiEvent(UiEventKind.Wheel, 500, 150, Wheel: 120), 300);
        Assert.True(_asked.Value.InSight.IsEmpty);
        _typed = "Spa 24";
        Draw(height: 300);
        Assert.Equal(_asked.Value.Place, _asked.Value.InSight);
    }

    [Theory]
    [InlineData("sk-proj-Ab12Cd34Ef56Gh78Ij90", true)]
    [InlineData("AIzaSyA1234567890abcdefghijklmnopqrstu", true)]
    [InlineData("https://dashboard.example.com/keys/12345", false)]
    [InlineData("Autodromo Nazionale Monza 2026 Endurance", false)]
    [InlineData("P1-gap-2.3", false)]
    public void Something_shaped_like_a_key_is_recognised(string text, bool key) => Assert.Equal(key, Ui.Ui.LooksLikeKey(text));

    [Fact]
    public void Only_one_line_is_taken_from_the_clipboard_and_a_key_loses_the_space_around_it()
    {
        Assert.Equal("sk-1 2", Ui.Ui.Pasted("\r\n  sk-1 2 \n", secret: true));
        Assert.Equal(" Spa24h", Ui.Ui.Pasted(" Spa\r\n24h", secret: false));
    }

    // ---- a page with every control ----

    private void Page(UiEvent happened, int height)
    {
        _ui.Begin(_list, 1000, height, happened);
        using (_ui.Column(new Box(0, 0, 200, height)))
            if (_ui.SideMenu([("Home", 0, false), ("Races", 1, true)], _page) is >= 0 and var chosen) _page = chosen;
        using (_ui.Scroll("page", new Box(200, 0, 800, height)))
        {
            _ui.PageTitle("Settings", "Everything in one place.");
            using (_ui.Card("Talking"))
            {
                _ui.Toggle("Engineer", ref _on, "Off means no connection.");
                _ui.ToggleAt(_ui.Take(30), "Small", ref _small);
                _ui.Slider("Speak after", ref _delay, 0, 4, 0.1f, "s");
                _ui.Choice("Voice", ref _voice, [("gpt", "ChatGPT"), ("grok", "Grok")]);
                _ui.Segments("Talk", ref _talk, [(0, "Quiet"), (1, "Normal")]);
                _ui.TextBox("Track", ref _name);
                _ui.TextBox("API key", ref _key, secret: true);
                _ui.Value("Fuel", "12 litres");
                _ui.Meter("Limit", 0.4f, "$4 of $10", UiTheme.Accent);
            }
            if (_ui.Button("Save")) _pressed = "Save";
            _ui.IconAt(_ui.Take(30), "Erase", Shapes.Trash);
            _ui.Button("Not now", enabled: false);
            if (_ui.Table("Laps", [new("Lap", 1), new("Time", 1)], 2, _row, (row, column) => (column == 0 ? $"{row + 1}" : $"1:4{row}", UiTheme.Text)) is >= 0 and var row) _row = row;
        }
        _ui.End();
    }

    private void Draw(UiEvent happened = default, int height = 900)
    {
        _clock += 0.1;
        for (var pass = 0; pass < 5; pass++)
        {
            Page(happened, height);
            happened = default;
            if (!_ui.Again) return;
        }
    }

    private UiNode Node(string name) => Assert.Single(_ui.Nodes!, node => node.Name == name);

    private void Do(string name, UiActionKind kind, float number = 0, string text = "", int height = 900)
    {
        _ui.Act(new UiAction(Node(name).Id, kind, number, text));
        Draw(height: height);
    }

    /// <summary>The middle of a row on the screen.</summary>
    private int Row(string title)
    {
        _ui.Nodes = [];
        Draw();
        var box = Node(title).Box;
        _ui.Nodes = null;
        return box.Y + (box.Height / 2);
    }

    double IUiHost.Clock => _clock;
    string IUiHost.ReadClipboard() => "";
    void IUiHost.WriteClipboard(string text) { }
    void IUiHost.OpenLink(string address) { }
    string? IUiHost.PickFile(string title, string filter) => null;
    string? IUiHost.PickFolder(string title) => null;

    string? IUiHost.Edit(in EditBox box)
    {
        if (!_lends) return null;
        _asked = box;
        return _typed ?? box.Text;
    }
}
