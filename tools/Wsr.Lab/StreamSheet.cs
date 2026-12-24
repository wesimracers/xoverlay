using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>Draws the page "Stream and phone" at its full length, everything switched on.</summary>
internal static class StreamSheet
{
    /// <param name="click">Where to click first, for example "955,720" to open a row.</param>
    public static int Run(string output, float scale, string click)
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var app = new App();
        var stream = app.Settings.Stream;
        stream.GarageCover = stream.Page.On = stream.Phone.On = stream.Door = true;
        var ui = new Ui(fonts, new UiSheet.Host(), scale);
        var shell = new Shell([new HomePage(), new StreamPage()]);
        shell.Open("Stream and phone");
        int width = (int)(1180 * scale), height = (int)(2500 * scale);
        var list = new DisplayList();
        shell.Draw(ui, app, list, width, height, default);
        if (click.Split(',') is [var x, var y])
            foreach (var kind in (UiEventKind[])[UiEventKind.Down, UiEventKind.Up]) shell.Draw(ui, app, list, width, height, new UiEvent(kind, int.Parse(x), int.Parse(y)));
        for (var pass = 0; pass < 2; pass++) shell.Draw(ui, app, list, width, height, default);
        using var surface = new Surface(width, height);
        Painter.PaintAll(surface, list, fonts);
        Png.Save(output, surface);
        return 0;
    }

    private sealed class App : IAppModel, IStreamPages
    {
        public AppSettings Settings { get; } = new();
        public AppStatus Status { get; } = new() { Game = "iRacing", Connected = true };
        public IReadOnlyList<Overlay> Overlays { get; } = AllOverlays.Create();
        public string Problem => "";
        public bool? CoverNow => false;
        public string PhoneAddress => "http://192.168.178.20:8765/wall/k7qm2xh9pd";
        public string DoorAddress => "http://192.168.178.20:8765/door/w3rt9kcvhb";
        public string DoorSays => "RACING. Free at about 21:48. Short break in 9 min.";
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
