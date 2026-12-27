using InputForge.Core;

namespace InputForge.Tests;

public class EngineTests
{
    private const int VK_ENTER = 0x0D, VK_ESC = 0x1B, VK_CTRL = 0x11, VK_SHIFT = 0x10, VK_LCTRL = 0xA2, VK_LALT = 0xA4,
        VK_F12 = 0x7B, VK_F13 = 0x7C, VK_TAB = 0x09, VK_WIN = 0x5B, VK_C = 0x43, VK_V = 0x56, VK_MEDIANEXT = 0xB0, VK_A = 0x41;

    private static readonly InputId Wheel1 = InputId.JoyButton("Simucube 2 Sport", 1);
    private static readonly InputId Wheel2 = InputId.JoyButton("Simucube 2 Sport", 2);
    private static readonly InputId Wheel3 = InputId.JoyButton("Simucube 2 Sport", 3);
    private static readonly InputId F13 = InputId.Key(VK_F13);
    private static readonly InputId X1 = InputId.Mouse(MouseButton.X1);

    private static Mapping Map(string input, ActionSpec action, int layer = 0, bool block = true) =>
        new() { Input = input, Action = action, Layer = layer, Block = block };

    private static ActionSpec Keys(string k) => new() { Type = ActionType.SendKeys, Keys = k };

    private static MappingEngine Engine(params Mapping[] mappings) =>
        new(new AppConfig { Profiles = { new Profile { Name = "P", Mappings = mappings.ToList() } }, ActiveProfile = "P" });

    private static EngineResult Down(MappingEngine e, InputId i) => e.Process(new InputEvent(i, InputPhase.Down));
    private static EngineResult Up(MappingEngine e, InputId i) => e.Process(new InputEvent(i, InputPhase.Up));
    private static EngineResult Tap(MappingEngine e, InputId i) => e.Process(new InputEvent(i, InputPhase.Tap));

    [Fact]
    public void KeyComboMirrorsPressAndRelease()
    {
        var e = Engine(Map("Mouse:X1", Keys("Ctrl+Shift+Esc")));
        var d = Down(e, X1);
        Assert.True(d.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_CTRL, true), new KeyOutput(VK_SHIFT, true), new KeyOutput(VK_ESC, true) }, d.Commands);
        var u = Up(e, X1);
        Assert.True(u.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, false), new KeyOutput(VK_SHIFT, false), new KeyOutput(VK_CTRL, false) }, u.Commands);
    }

    [Fact]
    public void UnmappedInputPassesThrough()
    {
        var e = Engine(Map("Mouse:X1", Keys("Enter")));
        var d = Down(e, InputId.Mouse(MouseButton.X2));
        Assert.False(d.Suppress);
        Assert.Empty(d.Commands);
        Assert.False(Up(e, InputId.Mouse(MouseButton.X2)).Suppress);
    }

    [Fact]
    public void BlockFalseLetsOriginalThrough()
    {
        var e = Engine(Map("Key:F13", Keys("Enter"), block: false));
        var d = Down(e, F13);
        Assert.False(d.Suppress);
        Assert.Single(d.Commands);
    }

    [Fact]
    public void JoystickIsNeverSuppressed()
    {
        var e = Engine(Map("Joy:Simucube 2 Sport:Button 1", Keys("Esc")));
        var d = Down(e, Wheel1);
        Assert.False(d.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, d.Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, false) }, Up(e, Wheel1).Commands);
    }

    [Fact]
    public void WildcardDeviceMatchesAnyController_ExactWins()
    {
        var e = Engine(Map("Joy:*:Button 1", Keys("Esc")), Map("Joy:Simucube 2 Sport:Button 1", Keys("Enter")));
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ENTER, true) }, Down(e, Wheel1).Commands);
        var other = InputId.JoyButton("Some Gamepad", 1);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, other).Commands);
    }

    [Fact]
    public void DeviceNameMatchIsCaseInsensitive()
    {
        var e = Engine(Map("Joy:simucube 2 sport:button 1", Keys("Esc")));
        Assert.Single(Down(e, Wheel1).Commands);
    }

    [Fact]
    public void LaunchAndTypeFireOnPressOnly()
    {
        var e = Engine(
            Map("Key:F13", new ActionSpec { Type = ActionType.Launch, Path = " notepad.exe ", Arguments = "x.txt" }),
            Map("Mouse:X1", new ActionSpec { Type = ActionType.TypeText, Text = "gg" }));
        Assert.Equal(new OutputCommand[] { new LaunchOutput("notepad.exe", "x.txt", null) }, Down(e, F13).Commands);
        Assert.Empty(Up(e, F13).Commands);
        Assert.Equal(new OutputCommand[] { new TypeTextOutput("gg") }, Down(e, X1).Commands);
        Assert.Empty(Up(e, X1).Commands);
    }

    [Fact]
    public void KeyboardAutoRepeatRepeatsOnlyNonModifiers_AndStaysSuppressed()
    {
        var e = Engine(Map("Key:F13", Keys("Ctrl+C")));
        Down(e, F13);
        var r = Down(e, F13); // OS auto-repeat
        Assert.True(r.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_C, true) }, r.Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_C, false), new KeyOutput(VK_CTRL, false) }, Up(e, F13).Commands);
    }

    [Fact]
    public void WheelTapPressesAndReleasesImmediately()
    {
        var e = Engine(Map("Mouse:WheelUp", Keys("VolumeUp")));
        var t = Tap(e, InputId.Mouse(MouseButton.WheelUp));
        Assert.True(t.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(0xAF, true), new KeyOutput(0xAF, false) }, t.Commands);
        Assert.Equal(0, e.HeldCount);
    }

    [Fact]
    public void MouseOutputHoldsAndWheelOutputIsOneNotch()
    {
        var e = Engine(
            Map("Key:F13", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.Left }),
            Map("Key:A", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.WheelDown }));
        Assert.Equal(new OutputCommand[] { new MouseOutput(MouseButton.Left, true) }, Down(e, F13).Commands);
        Assert.Equal(new OutputCommand[] { new MouseOutput(MouseButton.Left, false) }, Up(e, F13).Commands);
        Assert.Equal(new OutputCommand[] { new MouseOutput(MouseButton.WheelDown, true) }, Down(e, InputId.Key(VK_A)).Commands);
        Assert.Empty(Up(e, InputId.Key(VK_A)).Commands);
    }

    [Fact]
    public void SharedOutputKeysAreReferenceCounted()
    {
        var e = Engine(Map("Joy:Simucube 2 Sport:Button 1", Keys("Ctrl+C")), Map("Joy:Simucube 2 Sport:Button 2", Keys("Ctrl+V")));
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_CTRL, true), new KeyOutput(VK_C, true) }, Down(e, Wheel1).Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_V, true) }, Down(e, Wheel2).Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_C, false) }, Up(e, Wheel1).Commands); // Ctrl still held by button 2
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_V, false), new KeyOutput(VK_CTRL, false) }, Up(e, Wheel2).Commands);
    }

    [Fact]
    public void ShiftHoldSelectsLayer_FallsBackToBase_AndRestores()
    {
        var e = Engine(
            Map("Joy:Simucube 2 Sport:Button 1", new ActionSpec { Type = ActionType.ShiftHold, Layer = 1 }),
            Map("Joy:Simucube 2 Sport:Button 2", Keys("Esc")),
            Map("Joy:Simucube 2 Sport:Button 2", Keys("MediaNext"), layer: 1),
            Map("Joy:Simucube 2 Sport:Button 3", Keys("Enter")));

        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, Wheel2).Commands);
        Up(e, Wheel2);

        Assert.Equal(new OutputCommand[] { new LayerChangedOutput(1) }, Down(e, Wheel1).Commands);
        Assert.Equal(1, e.CurrentLayer);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_MEDIANEXT, true) }, Down(e, Wheel2).Commands);
        Up(e, Wheel2);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ENTER, true) }, Down(e, Wheel3).Commands); // fallback to base
        Up(e, Wheel3);
        Assert.Equal(new OutputCommand[] { new LayerChangedOutput(0) }, Up(e, Wheel1).Commands);
        Assert.Equal(0, e.CurrentLayer);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, Wheel2).Commands);
    }

    [Fact]
    public void ReleaseUndoesWhatPressDid_EvenIfLayerChangedMeanwhile()
    {
        var e = Engine(
            Map("Joy:Simucube 2 Sport:Button 1", new ActionSpec { Type = ActionType.ShiftHold, Layer = 1 }),
            Map("Joy:Simucube 2 Sport:Button 2", Keys("Esc")),
            Map("Joy:Simucube 2 Sport:Button 2", Keys("MediaNext"), layer: 1));
        Down(e, Wheel2);   // Esc down (base layer)
        Down(e, Wheel1);   // shift on
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, false) }, Up(e, Wheel2).Commands); // not MediaNext
    }

    [Fact]
    public void ShiftToggleFlipsLayer()
    {
        var e = Engine(
            Map("Key:F13", new ActionSpec { Type = ActionType.ShiftToggle, Layer = 2 }),
            Map("Mouse:X1", Keys("Enter")),
            Map("Mouse:X1", Keys("Tab"), layer: 2));
        Down(e, F13); Up(e, F13);
        Assert.Equal(2, e.CurrentLayer);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_TAB, true) }, Down(e, X1).Commands);
        Up(e, X1);
        Down(e, F13); Up(e, F13);
        Assert.Equal(0, e.CurrentLayer);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ENTER, true) }, Down(e, X1).Commands);
    }

    [Fact]
    public void MostRecentHeldShiftWins()
    {
        var e = Engine(
            Map("Joy:Simucube 2 Sport:Button 1", new ActionSpec { Type = ActionType.ShiftHold, Layer = 1 }),
            Map("Joy:Simucube 2 Sport:Button 2", new ActionSpec { Type = ActionType.ShiftHold, Layer = 2 }));
        Down(e, Wheel1);
        Down(e, Wheel2);
        Assert.Equal(2, e.CurrentLayer);
        Up(e, Wheel2);
        Assert.Equal(1, e.CurrentLayer);
        Up(e, Wheel1);
        Assert.Equal(0, e.CurrentLayer);
    }

    [Fact]
    public void SwitchProfileAction()
    {
        var cfg = new AppConfig
        {
            ActiveProfile = "A",
            Profiles =
            {
                new Profile { Name = "A", Mappings = { Map("Key:F13", new ActionSpec { Type = ActionType.SwitchProfile, Profile = ActionSpec.NextProfile }), Map("Mouse:X1", Keys("Enter")) } },
                new Profile { Name = "B", Mappings = { Map("Key:F13", new ActionSpec { Type = ActionType.SwitchProfile, Profile = "A" }), Map("Mouse:X1", Keys("Esc")) } },
            },
        };
        var e = new MappingEngine(cfg);
        Assert.Equal(new OutputCommand[] { new ProfileChangedOutput("B") }, Down(e, F13).Commands);
        Up(e, F13);
        Assert.Equal("B", e.ActiveProfile);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, X1).Commands);
        Up(e, X1);
        Down(e, F13); Up(e, F13);
        Assert.Equal("A", e.ActiveProfile);
        Assert.Equal("A", cfg.ActiveProfile); // engine works on its own copy; caller's config untouched
    }

    [Fact]
    public void DisabledMappingsAndInvalidMappingsAreIgnoredWithWarnings()
    {
        var e = Engine(
            new Mapping { Input = "Key:F13", Action = Keys("Enter"), Enabled = false },
            new Mapping { Input = "Mouse:X1", Action = Keys("Ctrl+Bogus") },
            Map("Mouse:X2", Keys("Esc")),
            Map("Mouse:X2", Keys("Tab")));
        Assert.Empty(Down(e, F13).Commands);
        Assert.Empty(Down(e, X1).Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, InputId.Mouse(MouseButton.X2)).Commands);
        Assert.Equal(2, e.Warnings.Count);
    }

    [Fact]
    public void ToggleHotkeyDisablesAndReleasesHeldOutputs()
    {
        var cfg = new AppConfig { ToggleHotkey = "Ctrl+Alt+F12", Profiles = { new Profile { Name = "P", Mappings = { Map("Joy:Simucube 2 Sport:Button 1", Keys("Win+Tab")) } } } };
        var e = new MappingEngine(cfg);
        Down(e, Wheel1); // Win+Tab held

        Down(e, InputId.Key(VK_LCTRL));
        Down(e, InputId.Key(VK_LALT));
        var hk = Down(e, InputId.Key(VK_F12));
        Assert.True(hk.Suppress);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_TAB, false), new KeyOutput(VK_WIN, false), new EnabledChangedOutput(false) }, hk.Commands);
        Assert.False(e.Enabled);
        Assert.True(Up(e, InputId.Key(VK_F12)).Suppress);

        Assert.Empty(Up(e, Wheel1).Commands); // already released, no stray key-up
        Assert.Empty(Down(e, Wheel1).Commands); // disabled
        Up(e, Wheel1);

        var hk2 = Down(e, InputId.Key(VK_F12));
        Assert.Equal(new OutputCommand[] { new EnabledChangedOutput(true) }, hk2.Commands);
        Up(e, InputId.Key(VK_F12));
        Assert.Equal(2, Down(e, Wheel1).Commands.Count);
    }

    [Fact]
    public void HotkeyNeedsModifiers()
    {
        var e = new MappingEngine(new AppConfig { ToggleHotkey = "Ctrl+Alt+F12", Profiles = { new Profile() } });
        var r = Down(e, InputId.Key(VK_F12));
        Assert.False(r.Suppress);
        Assert.True(e.Enabled);
    }

    [Fact]
    public void BlockedKeyStaysBlockedOnReleaseAfterDisable()
    {
        var e = Engine(Map("Key:F13", Keys("Enter")));
        Assert.True(Down(e, F13).Suppress);
        e.SetEnabled(false);
        Assert.True(Up(e, F13).Suppress); // app never saw F13 down, so it must not see F13 up
    }

    [Fact]
    public void ConfigReloadKeepsHeldActionConsistent()
    {
        var cfg = new AppConfig { Profiles = { new Profile { Name = "P", Mappings = { Map("Mouse:X1", Keys("Enter")) } } } };
        var e = new MappingEngine(cfg);
        Down(e, X1);
        cfg.Profiles[0].Mappings[0].Action.Keys = "Esc";
        e.LoadConfig(cfg);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ENTER, false) }, Up(e, X1).Commands);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, true) }, Down(e, X1).Commands);
    }

    [Fact]
    public void ReleaseWhereReleasesDisconnectedDevice()
    {
        var e = Engine(Map("Joy:Simucube 2 Sport:Button 1", Keys("Esc")), Map("Key:F13", Keys("Enter")));
        Down(e, Wheel1);
        Down(e, F13);
        var cmds = e.ReleaseWhere(i => i.Kind == InputKind.Joystick && i.Device == "Simucube 2 Sport");
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ESC, false) }, cmds);
        Assert.Equal(1, e.HeldCount);
        Assert.Equal(new OutputCommand[] { new KeyOutput(VK_ENTER, false) }, e.ReleaseAll());
        Assert.Equal(0, e.HeldCount);
    }

    [Fact]
    public void UpWithoutDownPassesThrough()
    {
        var e = Engine(Map("Key:F13", Keys("Enter")));
        var r = Up(e, F13);
        Assert.False(r.Suppress);
        Assert.Empty(r.Commands);
    }

    [Fact]
    public void NoneActionBlocksKey()
    {
        var e = Engine(Map("Key:CapsLock", new ActionSpec { Type = ActionType.None }));
        var r = Down(e, InputId.Key(0x14));
        Assert.True(r.Suppress);
        Assert.Empty(r.Commands);
    }

    [Fact]
    public async Task ConcurrentUseDoesNotCorruptState()
    {
        var e = Engine(Map("Joy:Simucube 2 Sport:Button 1", Keys("Ctrl+C")), Map("Key:F13", Keys("Ctrl+V")));
        int ctrlDowns = 0, ctrlUps = 0;
        void Count(EngineResult r)
        {
            foreach (var c in r.Commands)
                if (c is KeyOutput { Vk: VK_CTRL } k)
                {
                    if (k.Down) Interlocked.Increment(ref ctrlDowns); else Interlocked.Increment(ref ctrlUps);
                }
        }
        var t1 = Task.Run(() => { for (int i = 0; i < 20000; i++) { Count(Down(e, Wheel1)); Count(Up(e, Wheel1)); } });
        var t2 = Task.Run(() => { for (int i = 0; i < 20000; i++) { Count(Down(e, F13)); Count(Up(e, F13)); } });
        await Task.WhenAll(t1, t2);
        Assert.Equal(ctrlDowns, ctrlUps);
        Assert.Equal(0, e.HeldCount);
    }
}
