using System.Text;
using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class ButtonsImportTests
{
    private static ButtonImport Read(string json, ButtonSettings? current = null) => InputForgeImport.Read(Encoding.UTF8.GetBytes(json), current);

    private const string Typical = """
        {
          "Version": 1, "ActiveProfile": "racing", "ToggleHotkey": "Ctrl+Shift+F11", "StartMinimized": false, "JoystickPollMs": 4,
          "Profiles": [
            { "Name": "Desk", "Mappings": [ { "Input": "Mouse:X2", "Layer": 0, "Action": { "Type": "SendKeys", "Keys": "Win+D" }, "Block": true, "Enabled": false, "Note": "show the desktop" } ] },
            { "Name": "Racing", "Mappings": [
              { "Input": "Joy:My Wheel:Button 2", "Layer": 0, "Action": { "Type": "ShiftHold", "Layer": 1 }, "Block": true, "Enabled": true },
              { "Input": "Joy:My Wheel:Button 30", "Layer": 0, "Action": { "Type": "SendKeys", "Keys": "F17" }, "Block": true, "Enabled": true },
              { "Input": "Joy:my wheel:Button 30", "Layer": 1, "Action": { "Type": "Launch", "Path": "C:\\Tools\\player.exe", "Arguments": "next \"a b\"", "WorkingDirectory": "C:\\Tools" }, "Block": false, "Enabled": true },
              { "Input": "Joy:My Wheel #2:POV1 Up", "Layer": 0, "Action": { "Type": "SwitchProfile", "Profile": "desk" }, "Enabled": true },
              { "Input": "Joy:*:Button 1", "Layer": 0, "Action": { "Type": "MouseButton", "Button": "WheelUp" }, "Enabled": true },
              { "Input": "Key:Escape", "Layer": 0, "Action": { "Type": "TypeText", "Text": "gg" }, "Enabled": true }
            ] }
          ]
        }
        """;

    [Fact]
    public void Everything_of_a_usual_file_arrives()
    {
        var (settings, notes) = Read(Typical);
        Assert.Empty(notes);
        Assert.Equal(["Desk", "Racing"], settings!.Profiles.Select(profile => profile.Name));
        Assert.Equal("Racing", settings.ActiveProfile);
        Assert.Equal(["My Wheel", "My Wheel 2"], settings.Devices.Select(device => device.Name));
        Assert.All(settings.Devices, device => Assert.Equal("My Wheel", device.Model));
        var lines = settings.Profiles[1].Mappings;
        Assert.Equal(["Joy:my-wheel:Button 2", "Joy:my-wheel:Button 30", "Joy:my-wheel:Button 30", "Joy:my-wheel-2:POV1 Up", "Joy:*:Button 1", "Key:Esc"], lines.Select(line => line.Input));
        Assert.Equal((ActionKind.ShiftHold, 1), (lines[0].Action.Kind, lines[0].Action.Layer));
        Assert.Equal("F17", lines[1].Action.Keys);
        Assert.Equal(("C:\\Tools\\player.exe", "next \"a b\"", "C:\\Tools", 1, false), (lines[2].Action.Path, lines[2].Action.Arguments, lines[2].Action.Folder, lines[2].Layer, lines[2].Block));
        Assert.Equal("Desk", lines[3].Action.Profile);
        Assert.Equal(MouseButton.WheelUp, lines[4].Action.Button);
        Assert.True(lines[5].Block);
        Assert.Equal((false, "show the desktop"), (settings.Profiles[0].Mappings[0].On, settings.Profiles[0].Mappings[0].Note));
        Assert.Equal("Key:Ctrl+Shift+F11", settings.Always.Single(line => AppCommand.Parse(line.Action.Command).Kind == CommandKind.ToggleButtons).Input);
        Assert.Equal(4, settings.Always.Count);
    }

    [Fact]
    public void Bad_lines_are_named_and_do_not_cost_the_others()
    {
        var (settings, notes) = Read("""
            {
              // written by hand
              "Profiles": [ null, { "Name": " ", "Mappings": [
                { "Input": "Joy:Box:Button 5", "Action": { "Type": "Teleport" } },
                { "Input": "Pad:Box", "Action": { "Type": "SendKeys", "Keys": "A" } },
                { "Input": "Joy:Box:Button 6", "Layer": 99, "Action": { "Type": "SendKeys", "Keys": "Ctrl+Bogus" } },
                { "Input": "Joy:Box:Button 7", "Action": { "Type": "SendKeys", "Keys": "A" } },
                { "Input": "Joy:Box:Button 7", "Action": { "Type": "SendKeys", "Keys": "B" } },
                { "Input": "Joy:Box:Button 8", "Enabled": false, "Action": { "Type": "SendKeys" } }, null,
              ] }, { "Name": "Profile" }, ],
              "ToggleHotkey": "F12", "SomethingNew": 42,
            }
            """);
        Assert.Equal(["Profile", "Profile (2)"], settings!.Profiles.Select(profile => profile.Name));
        Assert.Equal("Profile", settings.ActiveProfile);
        Assert.Equal(4, settings.Profiles[0].Mappings.Count);
        Assert.Equal(3, settings.Profiles[0].Mappings[0].Layer);
        Assert.Equal(
        [
            "Button 5 (Box) was left out: its action \"Teleport\" is unknown.",
            "A line of the profile Profile was left out: its button \"Pad:Box\" cannot be read.",
            "Button 6 (Box, layer 3) does not work yet. This key is unknown. Record it again.",
            "Button 7 (Box) is there twice. Only the first line works.",
            "The on and off key \"F12\" cannot be used here. It is now Ctrl + Alt + F12.",
        ], notes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ this is not json")]
    [InlineData("{}")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "Profiles": [] }""")]
    [InlineData("""{ "Profiles": [ null ] }""")]
    public void Another_file_changes_nothing_and_says_so(string json)
    {
        var (settings, notes) = Read(json);
        Assert.Null(settings);
        Assert.Single(notes);
    }

    [Fact]
    public void The_driver_keeps_what_he_already_has()
    {
        var current = new ButtonSettings
        {
            Devices = [new InputDevice { Id = "my-wheel", Name = "Left hand", Model = "My Wheel", Vendor = 5 }],
            Profiles = [new ButtonProfile { Name = "Racing", When = new UseWhen { Game = Sim.IRacing }, Mappings = [ButtonsBench.Send("Key:F1", "F2")] }],
            Always = [ButtonsBench.Map("Joy:my-wheel:Button 9", ActionKind.App, "talk")],
        };
        var (settings, _) = Read(Typical, current);
        Assert.Equal(["Racing", "Desk", "Racing (2)"], settings!.Profiles.Select(profile => profile.Name));
        Assert.Equal("Racing (2)", settings.ActiveProfile);
        Assert.Equal(["Left hand", "My Wheel 2"], settings.Devices.Select(device => device.Name));
        Assert.Equal(["toggle-buttons", "talk"], settings.Always.Select(line => line.Action.Command));
        Assert.Single(current.Profiles);
    }

    [Fact]
    public void Buttons_for_the_old_overlay_program_show_and_hide_the_new_overlays()
    {
        var (settings, notes) = Read("""
            { "ToggleHotkey": "", "Profiles": [ { "Name": "P", "Mappings": [
              { "Input": "Joy:Box:Button 35", "Action": { "Type": "Launch", "Path": "C:\\old\\OverlayApp.exe" } },
              { "Input": "Joy:Box:Button 36", "Layer": 2, "Action": { "Type": "Launch", "Path": "taskkill.exe", "Arguments": "/F /IM OverlayApp.exe" } } ] } ] }
            """);
        Assert.All(settings!.Profiles[0].Mappings, line => Assert.Equal((ActionKind.App, "toggle-all-overlays"), (line.Action.Kind, line.Action.Command)));
        Assert.Equal(2, notes.Count);
        Assert.DoesNotContain(settings.Always, line => line.Action.Command == "toggle-buttons");
    }

    // ---- words ----

    /// <summary>He starts it with a button, and it does not run while he looks at this app for the first time.</summary>
    [Fact]
    public void The_button_that_starts_the_old_overlay_program_tells_where_its_settings_are()
    {
        const string file = """
            { "Profiles": [ null, { "Mappings": [
              { "Input": "Key:F5", "Action": { "Type": "Launch", "Path": " \"%UserProfile%\\Desktop\\Racing tools\\OverlayApp.exe\" " } },
              { "Input": "Key:F6", "Action": { "Type": "Launch", "Path": "C:\\Windows\\System32\\taskkill.exe", "Arguments": "/IM OverlayApp.exe" } },
              { "Input": "Key:F7", "Action": { "Type": "Launch", "Path": "OverlayApp.exe" } }, { "Input": "Key:F8" }, null,
              { "Input": "Key:F9", "Action": { "Type": "Launch", "Path": "\\\\server\\racing\\OverlayApp.exe" } },
              { "Input": "Key:F10", "Action": { "Type": "Launch", "Path": "//server/racing\\OverlayApp.exe" } }
            ] } ] }
            """;
        Assert.Equal([@"%UserProfile%\Desktop\Racing tools"], InputForgeImport.OverlayFolders(Encoding.UTF8.GetBytes(file)));
        Assert.Empty(InputForgeImport.OverlayFolders("not json"u8));
    }

    [Fact]
    public void Every_command_of_the_app_has_plain_words()
    {
        // var jobs = ButtonWords.Jobs([("relative", "Relative")], ["Night"]);  // 261226-110601 CLA
        var jobs = ButtonWords.Jobs([("relative", "Relative")], ["Night"], [("a1", "Clean up")]);  // 261226-110601 CLA
        Assert.Equal(Enum.GetValues<CommandKind>().Except([CommandKind.None]).Order(), jobs.Select(job => job.Command.Kind).Distinct().Order());
        Assert.Equal(jobs.Count, jobs.Select(job => job.Title).Distinct().Count());
        Assert.All(jobs, job => Assert.Equal(job.Command, AppCommand.Parse(job.Command.ToString())));
    }

    [Theory]
    [InlineData("Joy:box:Button 8", "Button 8", "Left box")]
    [InlineData("Joy:gone:POV2 Left", "Hat 2 left", "gone")]
    [InlineData("Joy:*:POV1 Up", "Hat up", "Any controller")]
    [InlineData("Key:Ctrl+PageUp", "Ctrl + Page up", "Keyboard")]
    [InlineData("Mouse:X1", "Side button back", "Mouse")]
    public void Buttons_have_names_a_driver_understands(string text, string name, string place)
    {
        Assert.Equal(name, ButtonWords.NameOf(ButtonsBench.Id(text)));
        Assert.Equal(place, ButtonWords.PlaceOf(ButtonsBench.Id(text), [new InputDevice { Id = "box", Name = "Left box" }]));
    }

    [Theory]
    [InlineData(ActionKind.SendKeys, "Ctrl+Alt+1", "Ctrl + Alt + 1")]
    [InlineData(ActionKind.Launch, @"C:\Program Files\Voice\voice_x64.exe", "Start voice_x64")]
    [InlineData(ActionKind.Launch, "https://www.example.com/page?x=1", "Open www.example.com")]
    [InlineData(ActionKind.Launch, @"D:\Races\", "Open Races")]
    [InlineData(ActionKind.Launch, @"D:\Races\plan.pdf", "Open plan.pdf")]
    [InlineData(ActionKind.App, "toggle-overlay:relative", "Show or hide Relative")]
    [InlineData(ActionKind.App, "toggle-overlay:removed", "toggle-overlay:removed")]
    [InlineData(ActionKind.SwitchProfile, "<next>", "Next profile")]
    [InlineData(ActionKind.ShiftHold, "1", "Second jobs while held")]
    [InlineData(ActionKind.ShiftToggle, "2", "Second jobs on or off (number 2)")]
    [InlineData(ActionKind.None, "", "Nothing")]
    public void Actions_are_described_in_a_few_words(ActionKind kind, string value, string words) =>
        Assert.Equal(words, ButtonWords.Does(ButtonsBench.Map("Key:F13", kind, value).Action, ButtonWords.Jobs([("relative", "Relative")], [])));
}
