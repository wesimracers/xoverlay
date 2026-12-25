using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.Lab;

/// <summary>Draws a sample page with every control, to judge the look of the settings screens.</summary>
internal static class UiSheet
{
    public static int Run(string output, float scale)
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var ui = new Ui(fonts, new Host(), scale);
        var list = new DisplayList();
        int width = (int)(1180 * scale), height = (int)(860 * scale);
        var move = new UiEvent(UiEventKind.Move, (int)(600 * scale), (int)(262 * scale));
        for (var pass = 0; pass < 3; pass++) Page(ui, list, width, height, move);
        using var surface = new Surface(width, height);
        Painter.PaintAll(surface, list, fonts);
        Png.Save(output, surface);
        return 0;
    }

    private static void Page(Ui ui, DisplayList list, int width, int height, UiEvent happened)
    {
        bool on = true, off = false;
        float size = 15, delay = 1.5f;
        var talk = 1;
        var voice = "gpt";
        var name = "Watkins Glen";
        ui.Begin(list, width, height, happened);
        var side = ui.Px(210);
        list.Fill(new Box(0, 0, side, height), UiTheme.Side);
        using (ui.Column(new Box(0, 0, side, height)))
        {
            var brand = ui.Take(ui.Px(72));
            list.Shape(new Box(brand.X + ui.Px(18), brand.Y + ui.Px(22), ui.Px(28), ui.Px(28)), Shapes.Bolt, UiTheme.Accent);
            list.Text(new Box(brand.X + ui.Px(54), brand.Y, ui.Px(150), brand.Height), "wesimracers", ui.Heading, UiTheme.Strong);
            ui.SideMenu([("Home", Shapes.Gauge), ("Overlays", Shapes.Eye), ("Engineer", Shapes.Microphone), ("Setup lab", Shapes.Wrench), ("Buttons", Shapes.Keys), ("Races", Shapes.Trophy), ("Drivers", Shapes.Car), ("Chat & stream", Shapes.Chat), ("Protection", Shapes.Shield), ("Settings", Shapes.Gear)], 2);
        }
        using (ui.Scroll("page", new Box(side + ui.Px(24), ui.Px(12), width - side - ui.Px(28), height - ui.Px(12))))
        {
            ui.PageTitle("Engineer", "Talks with you about the race: fuel, rivals, tyres, weather and setup. Hold a button and ask, or let the engineer speak first.");
            ui.Notice("No AI key yet. The engineer already reads out facts with a Windows voice, free and without internet.", UiTheme.Warn, Shapes.Info);
            using (ui.Card("Voice"))
            {
                ui.Toggle("Engineer", ref on, "Off means no microphone, no connection, no cost.");
                ui.Choice("Voice service", ref voice, [("gpt", "ChatGPT live voice"), ("grok", "Grok voice")], "Who talks and listens. Needs its own key.");
                ui.Segments("How much to talk", ref talk, [(0, "Quiet"), (1, "Normal"), (2, "Talkative")]);
                ui.Slider("Speak after a corner", ref delay, 0, 4, 0.1f, "s", "Waits this long after the corner before a sentence starts.");
                ui.TextBox("Name of this track", ref name);
                ui.Toggle("Radio sound", ref off);
            }
            var split = ui.Split(1, 1);
            using (split.Next())
            using (ui.Card("Cost"))
            {
                ui.Value("Today", "$0.31");
                ui.Value("This month", "$4.12", UiTheme.Text);
                ui.Meter("Limit", 0.41f, "$4 of $10", UiTheme.Accent);
            }
            using (split.Next())
            using (ui.Card("Look"))
            {
                ui.Slider("Text size", ref size, 9, 40, 1, "px");
                ui.Divider();
                ui.Buttons(("Test voice", ButtonLook.Primary), ("Edit on screen", ButtonLook.Normal), ("Reset", ButtonLook.Danger));
            }
            split.Done();
            using (ui.Card("Last answers"))
                ui.Table("answers", [new("Lap", 1, TextAlign.Right), new("You", 5), new("Engineer", 8)], 3, 1, (row, column) => column switch
                {
                    0 => ((12 + row).ToString(), UiTheme.Soft),
                    1 => ("How is my fuel?", UiTheme.Text),
                    _ => ("Fuel is fine to lap 31, then 24 litres.", UiTheme.Strong),
                });
        }
        ui.End();
    }

    internal sealed class Host : IUiHost
    {
        public double Clock => 0;
        public string ReadClipboard() => "";
        public void WriteClipboard(string text) { }
        public void OpenLink(string address) { }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
    }
}
