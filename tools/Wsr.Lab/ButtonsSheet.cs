using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests.Shared;

namespace Wsr.Lab;

/// <summary>An invented wheel with its buttons, for pictures of the buttons page.</summary>
internal static class ButtonsSheet
{
    internal sealed class Desk : IButtonDesk
    {
        public ButtonsNow Now { get; set; } = ButtonsNow.Empty;
        public Action<string>? Heard { get; private set; }

        public void Watch() { }
        public void StopListening() => Now = Now with { Listening = ListenFor.Nothing };
        public void Assign(InputDevice entry) => Now = Now with { Listening = ListenFor.Controller };
        public void UseProfile(string name) => Now = Now with { Profile = name };

        public void Listen(ListenFor what, Action<string> heard) => (Now, Heard) = (Now with { Listening = what }, heard);

        public void Answer(string text)
        {
            StopListening();
            Heard?.Invoke(text);
        }
    }

    /// <summary>What would become of a config.json of InputForge.</summary>
    public static int Run(string import, string output)
    {
        var (settings, notes) = InputForgeImport.Read(File.ReadAllBytes(import));
        foreach (var note in notes) Console.WriteLine(note);
        if (settings is null) return 1;
        var stage = new PageStage([new ButtonsPage()], new AppSettings { Buttons = settings }, height: 2400);
        stage.Offer<IButtonDesk>(new Desk { Now = Plugged(settings) });
        stage.Draw();
        stage.SavePicture(output);
        return 0;
    }

    internal static InputId Id(string text) => InputId.TryParse(text, out var input) ? input : default;

    internal static ButtonsNow Plugged(ButtonSettings settings) => new()
    {
        Profile = settings.ActiveProfile,
        Controllers = [.. settings.Devices.Take(1).Select(device => new ControllerNow(device, new FoundDevice("a", 1, 1, "", device.Model), true)), new ControllerNow(new InputDevice { Id = "gamepad", Name = "Gamepad" }, new FoundDevice("b", 1, 2, "", "Gamepad"), false)],
    };

    internal static ButtonSettings Invented()
    {
        Mapping Line(string input, ActionKind kind, string value, int layer = 0, Trigger when = Trigger.Press, string note = "", bool on = true) => new()
        {
            Input = input.StartsWith('B') ? $"Joy:wheel-hub:{input}" : input, Layer = layer, When = when, Note = note, On = on,
            Action = new ButtonAction { Kind = kind, Keys = value, Text = value, Path = value, Command = value, Profile = value, Layer = kind == ActionKind.ShiftHold ? int.Parse(value) : 1 },
        };
        var settings = new ButtonSettings
        {
            Devices = [new InputDevice { Id = "wheel-hub", Name = "Wheel hub", Model = "Wheel hub", Vendor = 1, Product = 1 }, new InputDevice { Id = "left-box", Name = "Left box", Model = "Arduino Leonardo", Vendor = 2, Product = 2 }],
            Profiles =
            [
                new ButtonProfile
                {
                    Mappings =
                    [
                        Line("Button 14", ActionKind.ShiftHold, "1"),
                        Line("Button 2", ActionKind.SendKeys, "F15", note: "save the replay"),
                        Line("Button 5", ActionKind.SendKeys, "Space"),
                        Line("Button 5", ActionKind.SendKeys, "F8", when: Trigger.DoublePress),
                        Line("Button 18", ActionKind.SendKeys, "Ctrl+Shift+F2", note: "black box left"),
                        Line("Button 19", ActionKind.SendKeys, "Ctrl+Shift+F3", note: "black box right"),
                        Line("Button 27", ActionKind.SendKeys, "NumAdd"),
                        Line("Button 28", ActionKind.SendKeys, "Alt+Home"),
                        Line("Button 18", ActionKind.TypeText, "Leaving the pits", 1),
                        Line("Button 27", ActionKind.SendKeys, "VolumeUp", 1),
                        Line("Button 28", ActionKind.SendKeys, "VolumeDown", 1),
                        Line("Button 2", ActionKind.Launch, @"C:\Racing\Track map\map.exe", 1),
                        Line("Joy:left-box:Button 1", ActionKind.SendKeys, "L", note: "lights on"),
                        Line("Joy:left-box:Button 1", ActionKind.SendKeys, "K", when: Trigger.Release, note: "lights off"),
                        Line("Joy:left-box:Button 2", ActionKind.SendKeys, ""),
                        Line("Mouse:X2", ActionKind.Launch, @"C:\Windows\System32\calc.exe", on: false),
                        Line("Mouse:Middle", ActionKind.SendKeys, "Win+D", note: "show the desktop"),
                    ],
                },
            ],
        };
        settings.Always.InsertRange(0, [Line("Button 7", ActionKind.App, "talk"), Line("Button 21", ActionKind.App, "toggle-all-overlays"), Line("Button 21", ActionKind.App, "quick-ask:fuel", when: Trigger.LongPress)]);
        return settings;
    }

    internal static ButtonSettings WithProfiles()
    {
        var settings = Invented();
        settings.Profiles.Add(new ButtonProfile { Name = "Endurance", When = new UseWhen { Game = Sim.LeMansUltimate, Sessions = [SessionKind.Race], Cars = ["HYPERCAR"] }, Mappings = settings.Profiles[0].Mappings[1..4] });
        settings.Profiles.Add(new ButtonProfile { Name = "iRacing", When = new UseWhen { Game = Sim.IRacing } });
        return settings;
    }
}
