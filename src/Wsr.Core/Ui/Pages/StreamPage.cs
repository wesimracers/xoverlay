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

    /// <summary>The address for the phone on the door, with a code of its own. Empty while the sign is off or cannot be reached.</summary>
    string DoorAddress { get; }

    /// <summary>What it says there: "RACING. Free at about 21:48. Short break in 9 min." Empty = no phone shows it.</summary>
    string DoorSays { get; }

    /// <summary>Phones with the old one see nothing any more.</summary>
    void NewPhoneCode();

    void NewDoorCode();

    /// <summary>Covers for ten seconds.</summary>
    void TestCover();

    /// <summary>Fills all pages with an invented race for ten minutes or until a game runs.</summary>
    void ShowExample();
}

/// <summary>Garage cover, overlays for viewers, the pit wall and the sign on the door: what they show, and the addresses to use them.</summary>
public sealed class StreamPage : Page
{
    private static readonly string[] Colors = ["#0E1116", "#1D2A44", "#12382C", "#4A1424", "#3A414C", "#19E3C2", "#FFC53D", "#F2F4F7"];
    private readonly Dictionary<string, QrCode> _codes = [];
    private string _opened = "";

    public override string Title => "Stream and phone";
    public override int Icon => Shapes.Phone;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var stream = app.Settings.Stream;
        var pages = app.Service<IStreamPages>();
        ui.PageTitle("Stream and phone", "Pictures for your viewers in OBS, a second screen for you and a sign for your door. Everything comes from this PC, nothing goes to the internet.");
        if (pages.Problem.Length > 0) ui.Notice(pages.Problem, UiTheme.Warn, Shapes.Warning);
        using (ui.Card("Garage cover")) DrawCover(ui, app, stream, pages);
        using (ui.Card("Overlays for viewers")) DrawViewers(ui, app, stream, pages);
        if (stream.GarageCover || stream.Page.On) DrawHelp(ui);
        using (ui.Card("Pit wall on a phone or tablet")) DrawPhone(ui, app, stream, pages);
        using (ui.Card("Sign on your door")) DrawDoor(ui, app, stream, pages);
        if (stream.GarageCover || stream.Page.On || stream.Phone.On || stream.Door)
            using (ui.Card("Connection")) DrawPort(ui, app, stream);
    }

    private static void DrawHelp(Ui ui)
    {
        using var card = ui.Card("How to add an address in OBS");
        ui.Document("""
            - Under Sources press +, choose Browser and paste the address.
            - Garage cover: set width and height to the size of your stream picture, for example 1920 and 1080, and put it above your game. Leave "Shutdown source when not visible" off.
            - The cover needs a blink of an eye to close. To hide even that, give your game source the filter "Render Delay" with 150 ms.
            - Overlay: it fills its source. Choose the size with width and height there, not by pulling the corners, and the text stays sharp. Tick "Use custom frame rate" and set it to 30, that saves work for this PC.
            - Start this app before OBS the first time. If a picture stays away, press "Refresh cache of current page" in the properties of its source.
            """);
    }

    private static void DrawPort(Ui ui, IAppModel app, StreamSettings stream)
    {
        var port = stream.Port.ToString();
        if (!ui.TextBox("Port", ref port, "8765", "Change it only when another program needs this one. All addresses on this page change with it.", most: 5)) return;
        if (int.TryParse(port, out var number) && number is >= 1024 and <= 65535)
        {
            stream.Port = number;
            app.Save();
        }
        else ui.Toast("A port is a number from 1024 to 65535");
    }

    private static void DrawCover(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Cover the garage", ref stream.GarageCover, "Hides the game from viewers while the garage or setup screen is open, and also whenever this app cannot tell what is on the screen."))
        {
            app.Save();
            if (!stream.GarageCover) ui.Toast("If OBS shows the cover again one day, remove its source there");
        }
        if (!stream.GarageCover) return;
        Address(ui, "Address for OBS", Local(stream, "garage-cover"));
        var (words, color) = pages.CoverNow switch { null => ("OBS has not opened this page yet", UiTheme.Warn), true => ("Closed, viewers see the cover", UiTheme.Good), false => ("Open, viewers can see the game", UiTheme.Good) };
        ui.Value("Right now", words, color);
        if (ui.TextBox("Text", ref stream.GarageText, "No text", most: 80)) app.Save();
        if (Color(ui, "Background", ref stream.GarageColor)) app.Save();
        if (Color(ui, "Text colour", ref stream.GarageTextColor)) app.Save();
        Remark(ui, "While this app is closed the cover stays closed, so nothing can be seen by accident. Le Mans Ultimate and rFactor 2 do not tell which of their pages is open, so there it is closed whenever you are not in the car.");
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
        DrawOverlays(ui, app, stream.Page, stream.MayBeSeen, id => Local(stream, $"overlay/{id}"));
        Remark(ui, "Viewers never see your chat, your marks and notes about drivers, or what the engineer says.");
        if (!ui.Button("Show an invented race for 10 minutes")) return;
        pages.ShowExample();
        ui.Toast("The pictures fill in a moment, a real race takes over at once");
    }

    private void DrawPhone(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Pit wall", ref stream.Phone.On, "Several overlays on one page for a second screen in your home network. It can only look, never change anything.")) app.Save();
        if (!stream.Phone.On) return;
        DrawCode(ui, pages.PhoneAddress, pages.NewPhoneCode);
        DrawOverlays(ui, app, stream.Phone, _ => true, null);
        Remark(ui, "Fewer overlays and fewer columns make the text larger.");
    }

    private void DrawDoor(Ui ui, IAppModel app, StreamSettings stream, IStreamPages pages)
    {
        if (ui.Toggle("Door sign", ref stream.Door, "An old phone on your door tells everybody at home whether you are racing, and when you are free. No names, no race data.")) app.Save();
        if (!stream.Door) return;
        DrawCode(ui, pages.DoorAddress, pages.NewDoorCode);
        ui.Value("Right now", "", help: pages.DoorSays.Length > 0 ? pages.DoorSays : "No phone shows it yet.");
    }

    /// <summary>The QR code with the steps beside it. Nothing while there is no address.</summary>
    private void DrawCode(Ui ui, string address, Action makeNew)
    {
        if (ui.Filter.Length > 0 || address.Length == 0) return;
        if (!_codes.TryGetValue(address, out var code)) _codes[address] = code = new QrCode(address);
        const int white = 4;
        var dot = ui.Px(5);
        var side = (code.Size + (2 * white)) * dot;
        var columns = ui.Split(side, ui.Width - ui.Px(16) - side);
        using (columns.Next())
        {
            var paper = ui.Take(side);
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
        }
        using (columns.Next())
        {
            ui.Document("""
                - Connect the phone to the same network as this PC, not to a guest network.
                - Point its camera at the code and open the page. A tap fills the screen; on an iPhone choose Share, then Add to Home Screen.
                - Set the phone to leave its screen on as long as it can, and plug it in. After sleep the page goes on by itself.
                - If Windows asks whether this app may use your network, allow it. If the phone still finds no page, mark your network as private in the Windows settings.
                """);
            Remark(ui, address);
            if (ui.Button("Make a new code"))
            {
                makeNew();
                ui.Toast("The old code no longer works. Scan the new one");
            }
        }
        columns.Done();
        ui.Space(8);
    }

    /// <summary>What is switched on as rows, everything else as small buttons below them.</summary>
    /// <param name="maySee">What those who look at it may see.</param>
    /// <param name="address">The address of an overlay. Null on the pit wall, which has one for all.</param>
    private void DrawOverlays(Ui ui, IAppModel app, OutputSettings output, Func<Audience, bool> maySee, Func<string, string>? address)
    {
        var others = new List<OverlaySpec>();
        foreach (var overlay in app.Overlays)
        {
            var spec = overlay.Spec;
            if (output.Overlays.GetValueOrDefault(spec.Id) is { On: true } chosen) DrawOverlay(ui, app, spec, chosen, maySee, address);
            else if (maySee(spec.Audience)) others.Add(spec);
        }
        if (others.Count == 0 || ui.Filter.Length > 0) return;
        var picked = Chips(ui, [.. others.Select(spec => ($"+ {spec.Title}", false))]);
        if (picked < 0) return;
        var added = others[picked];
        // The driver knows his rivals by number, viewers want names.
        List<ColumnSettings> names = address is not null && added.Columns.Any(column => column.Id == "name") ? [new() { Id = "name" }] : [];
        var known = output.Overlays[added.Id] = output.Overlays.GetValueOrDefault(added.Id) ?? new OverlaySettings { Columns = names };
        known.On = true;
        app.Save();
    }

    /// <summary>One overlay: switch, address, and below it on demand what it shows.</summary>
    private void DrawOverlay(Ui ui, IAppModel app, OverlaySpec spec, OverlaySettings chosen, Func<Audience, bool> maySee, Func<string, string>? address)
    {
        using var scope = ui.Scope(spec.Id);
        if (!ui.Row(spec.Title, maySee(spec.Audience) ? spec.Purpose : "Hidden while your strategy is a secret.", address is null ? 90 : 220, out var place)) return;
        var (x, y, size) = (place.Right - ui.Px(42), place.Y + ((place.Height - ui.Px(34)) / 2), ui.Px(34));
        if (ui.ToggleAt(new Box(x, place.Y, ui.Px(42), place.Height), "on", ref chosen.On)) app.Save();
        if (address is not null)
        {
            var width = ui.ButtonWidth("Copy address", -1);
            x -= width + ui.Px(12);
            if (ui.ButtonAt(new Box(x, y, width, size), "Copy address")) Copy(ui, address(spec.Id));
        }
        if (ui.Filter.Length > 0 || (spec.Columns.Count == 0 && address is null)) return;
        var key = $"{(address is null ? "wall" : "obs")} {spec.Id}";
        var open = _opened == key;
        if (ui.IconAt(new Box(x - size - ui.Px(8), y, size, size), "What it shows", open ? Shapes.ChevronDown : Shapes.ChevronRight))
        {
            _opened = open ? "" : key;
            ui.Changed();
        }
        if (!open) return;
        var columns = chosen.ColumnsInOrder(spec).Where(column => maySee(column.Spec.Audience)).ToList();
        if (columns.Count > 0 && Chips(ui, [.. columns.Select(column => (column.Spec.Title, column.On))]) is >= 0 and var clicked)
        {
            Switch(spec, chosen, columns[clicked].Spec.Id);
            app.Save();
        }
        if (address is not null && !spec.WorksWithoutGame && ui.Toggle("Also when you are not driving", ref chosen.ShowInGarage, "In the garage, in a replay, or while a team mate drives.")) app.Save();
        ui.Divider();
    }

    /// <summary>Small buttons side by side, in as many lines as they need. Returns the one that was clicked, or -1.</summary>
    private static int Chips(Ui ui, ReadOnlySpan<(string Text, bool On)> chips)
    {
        var clicked = -1;
        var line = ui.Take(ui.Px(34));
        var x = line.X;
        for (var i = 0; i < chips.Length; i++)
        {
            var (text, on) = chips[i];
            var width = (int)ui.Small.Measure(text) + ui.Px(24);
            if (x > line.X && x + width > line.Right) (line, x) = (ui.Take(ui.Px(34)), line.X);
            var chip = new Box(x, line.Y + ui.Px(3), width, ui.Px(28));
            var touch = ui.Interact(ui.Id(text), chip);
            ui.Describe(ui.Id(text), UiRole.Switch, text, chip, on: on);
            ui.List.Fill(chip, on ? UiTheme.Selection : touch.Hover ? UiTheme.Hover : UiTheme.Input, ui.Px(14));
            ui.List.Stroke(chip, touch.Focused ? UiTheme.Strong : on ? UiTheme.Accent : UiTheme.InputBorder, Math.Max(1, ui.Px(1)), ui.Px(14));
            ui.List.Text(chip, text, ui.Small, on ? UiTheme.Strong : UiTheme.Soft, TextAlign.Center);
            if (touch.Clicked) clicked = i;
            x += width + ui.Px(6);
        }
        if (clicked >= 0) ui.Changed();
        return clicked;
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
        var (size, y, before) = (ui.Px(26), place.Y + ((place.Height - ui.Px(26)) / 2), value);
        var box = new Box(place.Right - ui.Px(86), place.Y + ((place.Height - ui.Px(32)) / 2), ui.Px(86), ui.Px(32));
        for (var i = 0; i < Colors.Length; i++)
        {
            var patch = new Box(place.X + (i * (size + ui.Px(5))), y, size, size);
            if (patch.Right > box.X) break;
            var touch = ui.Interact(ui.Id(Colors[i]), patch);
            ui.Describe(ui.Id(Colors[i]), UiRole.Radio, Colors[i], patch, on: Colors[i] == value);
            _ = Rgba.TryParse(Colors[i], out var color);
            ui.List.Fill(patch, color, ui.Px(4));
            ui.List.Stroke(patch, Colors[i] == value || touch.Focused || touch.Hover ? UiTheme.Strong : UiTheme.InputBorder, ui.Px(Colors[i] == value ? 2 : 1), ui.Px(4));
            if (touch.Clicked) value = Colors[i];
        }
        var text = value;
        if (ui.TextBoxAt(box, "colour", ref text, "#RRGGBB", most: 7) && Rgba.TryParse(text, out _)) value = text.ToUpperInvariant();
        return value != before && ui.Changed();
    }
}
