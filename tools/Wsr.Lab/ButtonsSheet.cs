using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests.Shared;

namespace Wsr.Lab;

/// <summary>Draws the buttons page in the moments that matter, with an invented wheel, to judge how it looks.</summary>
internal static class ButtonsSheet
{
    private sealed class Desk : IButtonDesk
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

    private sealed class Stub(string title, int icon) : Page
    {
        public override string Title => title;
        public override int Icon => icon;
        public override void Draw(Ui ui, IAppModel app) { }
    }

    /// <param name="import">A config.json of InputForge to look at instead of the invented wheel.</param>
    public static int Run(string folder, float scale, string import, int width)
    {
        Directory.CreateDirectory(folder);
        void Scene(string name, ButtonSettings buttons, Action<PageStage, Desk> act, int height = 860)
        {
            var desk = new Desk { Now = Plugged(buttons) };
            var stage = new PageStage([new ButtonsPage(), new Stub("Home", Shapes.Gauge), new Stub("Overlays", Shapes.Eye), new Stub("Engineer", Shapes.Microphone), new Stub("Settings", Shapes.Gear)], new AppSettings { Buttons = buttons }, scale, width, height);
            stage.Offer<IButtonDesk>(desk);
            stage.Draw();
            act(stage, desk);
            stage.Draw();
            stage.SavePicture(Path.Combine(folder, $"{name}.png"));
        }
        if (import.Length > 0)
        {
            var (settings, notes) = InputForgeImport.Read(File.ReadAllBytes(import));
            foreach (var note in notes) Console.WriteLine(note);
            if (settings is null) return 1;
            Scene("imported", settings, (_, _) => { }, height: 2400);
            return 0;
        }
        var wheel = "Joy:wheel-hub:Button ";
        Scene("first", new ButtonSettings(), (_, _) => { });
        Scene("list", Invented(), (_, desk) => desk.Now = desk.Now with { Last = Id(wheel + 2), Lit = new HashSet<InputId> { Id(wheel + 2) } }, height: 1500);
        Scene("free", Invented(), (_, desk) => desk.Now = desk.Now with { Last = Id(wheel + 33), Lit = new HashSet<InputId> { Id(wheel + 33) } });
        Scene("ask", new ButtonSettings(), (stage, _) => stage.Click("Press a key in the game"));
        Scene("keys", new ButtonSettings { Devices = Invented().Devices }, (stage, desk) =>
        {
            stage.Click("Press a key in the game");
            desk.Answer(wheel + 2);
            stage.Click("Take a free one");
            stage.Click("Ctrl");
        }, height: 1000);
        Scene("jobs", new ButtonSettings { Devices = Invented().Devices }, (stage, desk) =>
        {
            stage.Click("Talk to the engineer");
            desk.Answer(wheel + 7);
        }, height: 1250);
        Scene("layer", Invented(), (stage, _) => stage.Click("Button 14"));
        Scene("moments", Invented(), (stage, _) => stage.Click("Button 5"), height: 1000);
        Scene("search", Invented(), (stage, _) =>
        {
            stage.Click("Find a setting");
            stage.Type("volume");
        });
        Scene("trouble", Invented(), (_, desk) => desk.Now = desk.Now with
        {
            Controllers = [], Missing = ["wheel-hub"], Problems = [ButtonWords.KeysDoNotArrive("Le Mans Ultimate", protectedByWindows: false)],
        }, height: 1600);
        Scene("profiles", WithProfiles(), (stage, desk) =>
        {
            desk.Now = desk.Now with { Profile = "Endurance", Situation = new Situation(Sim.LeMansUltimate, SessionKind.Race, "ferrari-499p", "HYPERCAR", "Ferrari 499P") };
            stage.Click("Settings of this profile");
        }, height: 1100);
        return 0;
    }

    private static InputId Id(string text) => InputId.TryParse(text, out var input) ? input : default;

    private static ButtonsNow Plugged(ButtonSettings settings) => new()
    {
        Profile = settings.ActiveProfile,
        Controllers = [.. settings.Devices.Take(1).Select(device => new ControllerNow(device, new FoundDevice("a", 1, 1, "", device.Model), true)), new ControllerNow(new InputDevice { Id = "gamepad", Name = "Gamepad" }, new FoundDevice("b", 1, 2, "", "Gamepad"), false)],
    };

    private static ButtonSettings Invented()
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

    private static ButtonSettings WithProfiles()
    {
        var settings = Invented();
        settings.Profiles.Add(new ButtonProfile { Name = "Endurance", When = new UseWhen { Game = Sim.LeMansUltimate, Sessions = [SessionKind.Race], Cars = ["HYPERCAR"] }, Mappings = settings.Profiles[0].Mappings[1..4] });
        settings.Profiles.Add(new ButtonProfile { Name = "iRacing", When = new UseWhen { Game = Sim.IRacing } });
        return settings;
    }
}
