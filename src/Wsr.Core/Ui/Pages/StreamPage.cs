using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Web;

namespace Wsr.Core.Ui.Pages;

/// <summary>What this page needs from the web pages of the app.</summary>
public interface IStreamPages
{
    /// <summary>What is wrong, in words for the user. Empty = all is well.</summary>
    string Problem { get; }

    /// <summary>What viewers see now: true = the cover, false = the game, null = OBS has not opened the cover page.</summary>
    bool? CoverNow { get; }

    /// <summary>The address for the phone with its secret code. Empty while the pit wall is off or cannot be reached.</summary>
    string PhoneAddress { get; }

    /// <summary>Phones with the old one are shown the door.</summary>
    void NewPhoneCode();

    /// <summary>Covers for ten seconds.</summary>
    void TestCover();

    /// <summary>Fills all pages with an invented race for ten minutes or until a game runs.</summary>
    void ShowExample();
}

/// <summary>Garage cover, overlays for viewers and the pit wall: what they show, and the addresses to use them.</summary>
public sealed class StreamPage : Page
{
    private static readonly string[] Colors = ["#0E1116", "#1D2A44", "#12382C", "#4A1424", "#3A414C", "#19E3C2", "#FFC53D", "#F2F4F7"];
    private string _opened = "";
    private (string Address, QrCode? Code) _qr = ("", null);

    public override string Title => "Stream and phone";
    public override int Icon => Shapes.Phone;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var stream = app.Settings.Stream;
        var pages = app.Service<IStreamPages>();
        ui.PageTitle("Stream and phone", "Pictures for your viewers in OBS, and a second screen for you. Everything comes from this PC, nothing goes to the internet.");
        if (pages.Problem.Length > 0) ui.Notice(pages.Problem, UiTheme.Warn, Shapes.Warning);
        using (ui.Card("Garage cover")) DrawCover(ui, app, stream, pages);
        using (ui.Card("Overlays for viewers")) DrawViewers(ui, app, stream, pages);
        using (ui.Card("Pit wall on a phone or tablet")) DrawPhone(ui, app, stream, pages);
        if (stream.GarageCover || stream.Page.On) DrawHelp(ui);
        if (stream.GarageCover || stream.Page.On || stream.Phone.On)
            using (ui.Card("Connection")) DrawPort(ui, app, stream);
    }

    private static void DrawHelp(Ui ui)
    {
        using var card = ui.Card("How to add an address in OBS");
        ui.Document("""
            - Under Sources press +, choose Browser and paste the address.
            - For the garage cover, set width and height to the size of your stream picture, for example 1920 and 1080, and put it above your game. Leave "Shutdown source when not visible" off.
            - For an overlay, leave width and height as they are and drag it to its place. The picture fills the width and stays sharp.
            - Set the custom frame rate to 30. That saves work for this PC.
            - The first time, start this app before OBS. After that the order does not matter.
            """);
    }

    private static void DrawPort(Ui ui, IAppModel app, StreamSettings stream)
    {
        var port = stream.Port.ToString();
        if (!ui.TextBox("Port", ref port, "8765", "Change it only when another program needs this one. All addresses on this page change with it.", most: 5)) return;
        if (!int.TryParse(port, out var number) || number is < 1024 or > 65535) return;
        stream.Port = number;
        app.Save();
    }

    private static void DrawCover(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Cover the garage", ref stream.GarageCover, "Hides the game from viewers while the garage or setup screen is open, and also whenever this app cannot tell what is on the screen.")) app.Save();
        if (!stream.GarageCover) return;
        Address(ui, "Address for OBS", Local(stream, "garage-cover"));
        var (words, color) = pages.CoverNow switch { null => ("OBS has not opened this page yet", UiTheme.Warn), true => ("Closed, viewers see the cover", UiTheme.Good), false => ("Open, viewers can see the game", UiTheme.Good) };
        ui.Value("Right now", words, color);
        if (ui.TextBox("Text", ref stream.GarageText, "No text", most: 80)) app.Save();
        if (Color(ui, "Background", ref stream.GarageColor)) app.Save();
        if (Color(ui, "Text colour", ref stream.GarageTextColor)) app.Save();
        Remark(ui, "While this app is closed the cover stays closed, so nothing can be seen by accident.");
        if (ui.Button("Show it for 10 seconds")) pages.TestCover();
    }

    private void DrawViewers(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Overlays in OBS", ref stream.Page.On, "Pictures of their own. What you change here does not change what you see while driving.")) app.Save();
        if (!stream.Page.On) return;
        if (ui.Toggle("Keep my strategy secret", ref stream.HideStrategy, "Rivals may be watching. Fuel, stops and plans stay out of every picture.")) app.Save();
        var metric = stream.Page.Look.MetricUnits;
        if (ui.Segments("Units for viewers", ref metric, [(true, "km/h, litres, °C"), (false, "mph, gallons, °F")]))
        {
            (stream.Page.Look.MetricUnits, stream.Page.Look.Celsius) = (metric, metric);
            app.Save();
        }
        foreach (var overlay in app.Overlays)
            if (overlay.Spec.Audience != Audience.DriverOnly) DrawOverlay(ui, app, stream.Page, overlay.Spec, Local(stream, $"overlay/{overlay.Spec.Id}"), overlay.Spec.Audience == Audience.NotRivals && stream.HideStrategy);
        Remark(ui, "Viewers never see your marks and notes about drivers, what the engineer says, or replies you are writing.");
        if (!ui.Button("Show an invented race for 10 minutes")) return;
        pages.ShowExample();
        ui.Toast("The pictures fill in a moment, a real race takes over at once");
    }

    private void DrawPhone(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Pit wall", ref stream.Phone.On, "Several overlays on one page for a second screen in your home network. It can only look, never change anything.")) app.Save();
        if (!stream.Phone.On) return;
        if (pages.PhoneAddress.Length > 0) DrawCode(ui, pages);
        foreach (var overlay in app.Overlays) DrawOverlay(ui, app, stream.Phone, overlay.Spec, "", hidden: false);
        Remark(ui, "Fewer overlays and fewer columns make the text larger.");
    }

    /// <summary>The QR code with the steps beside it.</summary>
    private void DrawCode(Ui ui, IStreamPages pages)
    {
        if (ui.Filter.Length > 0) return;
        if (_qr.Address != pages.PhoneAddress) _qr = (pages.PhoneAddress, new QrCode(pages.PhoneAddress));
        const int white = 4;
        var code = _qr.Code!;
        var dot = ui.Px(5);
        var area = ui.Take((code.Size + (2 * white)) * dot);
        var paper = new Box(area.X, area.Y, area.Height, area.Height);
        ui.List.Fill(paper, Rgba.White, ui.Px(6));
        for (var y = 0; y < code.Size; y++)
        {
            for (var x = 0; x < code.Size; x++)
            {
                var from = x;
                while (x < code.Size && code[x, y]) x++;
                if (x > from) ui.List.Fill(new Box(paper.X + ((white + from) * dot), paper.Y + ((white + y) * dot), (x - from) * dot, dot), Rgba.Black);
            }
        }
        using (ui.Column(new Box(paper.Right + ui.Px(20), area.Y, area.Right - paper.Right - ui.Px(20), area.Height)))
        {
            ui.Document("""
                - Connect the phone to the same network as this PC, not to a guest network.
                - Point its camera at the code and open the page. A tap shows it on the full screen.
                - Tell the phone to leave its screen on while you race.
                - If Windows asks whether this app may use your network, allow it. If the phone still finds no page, mark your network as private in the Windows settings.
                """);
            Remark(ui, _qr.Address);
            if (ui.Button("Make a new code"))
            {
                pages.NewPhoneCode();
                ui.Toast("The old code no longer works. Scan the new one");
            }
        }
        ui.Space(8);
    }

    /// <summary>One overlay: on or off, its address, and below it on demand what it shows.</summary>
    /// <param name="address">Empty on the pit wall, which has one address for all.</param>
    /// <param name="hidden">Viewers do not get it now, whatever the switch says.</param>
    private void DrawOverlay(Ui ui, IAppModel app, OutputSettings output, OverlaySpec spec, string address, bool hidden)
    {
        using var scope = ui.Scope(spec.Id);
        var viewers = address.Length > 0;
        var chosen = output.Overlays.GetValueOrDefault(spec.Id) ?? Start(spec, viewers);
        if (!ui.Row(spec.Title, hidden ? "Hidden while your strategy is a secret." : spec.Purpose, 300, out var place)) return;
        var (x, y, size) = (place.Right - ui.Px(42), place.Y + ((place.Height - ui.Px(34)) / 2), ui.Px(34));
        if (ui.ToggleAt(new Box(x, place.Y, ui.Px(42), place.Height), "on", ref chosen.On)) Keep(ui, app, output, spec, chosen);
        x -= ui.Px(12);
        if (viewers)
        {
            var width = ui.ButtonWidth("Copy address", -1);
            x -= width;
            if (ui.ButtonAt(new Box(x, y, width, size), "Copy address"))
            {
                chosen.On = true;
                Keep(ui, app, output, spec, chosen);
                Copy(ui, address);
            }
            x -= ui.Px(8);
        }
        if (ui.Filter.Length > 0 || (spec.Columns.Count == 0 && !viewers)) return;
        var key = $"{(viewers ? "obs" : "wall")} {spec.Id}";
        var open = _opened == key;
        if (ui.IconAt(new Box(x - size, y, size, size), "What it shows", open ? Shapes.ChevronDown : Shapes.ChevronRight))
        {
            _opened = open ? "" : key;
            ui.Changed();
        }
        if (!open) return;
        if (Columns(ui, spec, chosen, viewers ? app.Settings.Stream.HideStrategy : null)) Keep(ui, app, output, spec, chosen);
        if (viewers && !spec.WorksWithoutGame && ui.Toggle("Also when you are not driving", ref chosen.ShowInGarage, "In the garage, in a replay, or while a team mate drives.")) Keep(ui, app, output, spec, chosen);
        ui.Divider();
    }

    private static void Keep(Ui ui, IAppModel app, OutputSettings output, OverlaySpec spec, OverlaySettings chosen)
    {
        output.Overlays[spec.Id] = chosen;
        app.Save();
        ui.Changed();
    }

    /// <summary>The driver knows his rivals by number. Viewers want names.</summary>
    private static OverlaySettings Start(OverlaySpec spec, bool viewers) => new() { Columns = viewers && spec.Columns.Any(column => column.Id == "name") ? [new ColumnSettings { Id = "name" }] : [] };

    /// <summary>All columns as small switches side by side.</summary>
    /// <param name="hideStrategy">Null for the driver himself, who may see everything.</param>
    private static bool Columns(Ui ui, OverlaySpec spec, OverlaySettings chosen, bool? hideStrategy)
    {
        var clicked = "";
        var line = ui.Take(ui.Px(34));
        var x = line.X;
        foreach (var column in chosen.ColumnsInOrder(spec))
        {
            if (hideStrategy is { } secret && (column.Spec.Audience == Audience.DriverOnly || (column.Spec.Audience == Audience.NotRivals && secret))) continue;
            var width = (int)ui.Small.Measure(column.Spec.Title) + ui.Px(24);
            if (x > line.X && x + width > line.Right) (line, x) = (ui.Take(ui.Px(34)), line.X);
            var chip = new Box(x, line.Y + ui.Px(3), width, ui.Px(28));
            var touch = ui.Interact(ui.Id(column.Spec.Id), chip);
            ui.List.Fill(chip, column.On ? UiTheme.Selection : touch.Hover ? UiTheme.Hover : UiTheme.Input, ui.Px(14));
            ui.List.Stroke(chip, touch.Focused ? UiTheme.Strong : column.On ? UiTheme.Accent : UiTheme.InputBorder, Math.Max(1, ui.Px(1)), ui.Px(14));
            ui.List.Text(chip, column.Spec.Title, ui.Small, column.On ? UiTheme.Strong : UiTheme.Soft, TextAlign.Center);
            if (touch.Clicked) clicked = column.Spec.Id;
            x += width + ui.Px(6);
        }
        if (clicked.Length > 0) Switch(spec, chosen, clicked);
        return clicked.Length > 0;
    }

    /// <summary>Turns one column on or off. All of them are written down: with only a few in the list, the others would find their places around them and the order would change.</summary>
    internal static void Switch(OverlaySpec spec, OverlaySettings chosen, string id) => chosen.Columns =
    [
        .. chosen.ColumnsInOrder(spec).Select(column => new ColumnSettings
        {
            Id = column.Spec.Id, On = column.On != (column.Spec.Id == id), Header = column.Header == column.Spec.Header ? "" : column.Header, Digits = column.Digits == column.Spec.Digits ? 0 : column.Digits,
        }),
    ];

    private static void Remark(Ui ui, string text)
    {
        ui.Space(6);
        ui.Paragraph(text, UiTheme.Soft, ui.Small);
        ui.Space(6);
    }

    private static string Local(StreamSettings stream, string page) => $"http://127.0.0.1:{stream.Port}/{page}";

    private static void Address(Ui ui, string title, string address)
    {
        if (!ui.Row(title, address, 120, out var place)) return;
        var width = ui.ButtonWidth("Copy", -1);
        if (ui.ButtonAt(new Box(place.Right - width, place.Y + ((place.Height - ui.Px(34)) / 2), width, ui.Px(34)), "Copy")) Copy(ui, address);
    }

    private static void Copy(Ui ui, string address)
    {
        ui.Host.WriteClipboard(address);
        ui.Toast("Address copied. Paste it into a browser source in OBS");
    }

    /// <summary>A few colours to click, and any other one as "#RRGGBB".</summary>
    private static bool Color(Ui ui, string title, ref string value)
    {
        using var scope = ui.Scope(title);
        if (!ui.Row(title, "", 340, out var place)) return false;
        var size = ui.Px(26);
        var y = place.Y + ((place.Height - size) / 2);
        var before = value;
        for (var i = 0; i < Colors.Length; i++)
        {
            var patch = new Box(place.X + (i * (size + ui.Px(5))), y, size, size);
            var touch = ui.Interact(ui.Id(Colors[i]), patch);
            _ = Rgba.TryParse(Colors[i], out var color);
            ui.List.Fill(patch, color, ui.Px(4));
            ui.List.Stroke(patch, Colors[i] == value || touch.Focused || touch.Hover ? UiTheme.Strong : UiTheme.InputBorder, ui.Px(Colors[i] == value ? 2 : 1), ui.Px(4));
            if (touch.Clicked) value = Colors[i];
        }
        var text = value;
        if (ui.TextBoxAt(new Box(place.Right - ui.Px(86), place.Y + ((place.Height - ui.Px(32)) / 2), ui.Px(86), ui.Px(32)), "colour", ref text, "#RRGGBB", most: 7) && Rgba.TryParse(text, out _)) value = text.ToUpperInvariant();
        return value != before && ui.Changed();
    }
}
