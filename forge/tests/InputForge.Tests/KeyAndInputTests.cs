using InputForge.Core;

namespace InputForge.Tests;

public class KeyAndInputTests
{
    [Theory]
    [InlineData("Enter", 0x0D)]
    [InlineData("return", 0x0D)]
    [InlineData("Esc", 0x1B)]
    [InlineData("Media Next", 0xB0)]
    [InlineData("media-play-pause", 0xB3)]
    [InlineData("VolumeUp", 0xAF)]
    [InlineData("a", 0x41)]
    [InlineData("7", 0x37)]
    [InlineData("F24", 0x87)]
    [InlineData(";", 0xBA)]
    [InlineData("VK0x7C", 0x7C)]
    [InlineData("VK124", 124)]
    [InlineData("Win", 0x5B)]
    public void ParsesKeyNames(string name, int vk)
    {
        Assert.True(KeyNames.TryParseKey(name, out int got));
        Assert.Equal(vk, got);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bogus")]
    [InlineData("VK0x1FF")]
    [InlineData("F25")]
    public void RejectsUnknownKeys(string name) => Assert.False(KeyNames.TryParseKey(name, out _));

    [Fact]
    public void ParsesCombosInOrder()
    {
        Assert.True(KeyNames.TryParseCombo("Ctrl+Shift+Esc", out var keys, out var err));
        Assert.Null(err);
        Assert.Equal(new[] { 0x11, 0x10, 0x1B }, keys);
    }

    [Theory]
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+Nope")]
    [InlineData("  ")]
    [InlineData(null)]
    public void RejectsBadCombos(string? combo)
    {
        Assert.False(KeyNames.TryParseCombo(combo, out _, out var err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    [Fact]
    public void FormatsCombosModifiersFirst() =>
        Assert.Equal("Ctrl+Shift+Esc", KeyNames.FormatCombo(new[] { 0x1B, 0x10, 0x11 }));

    [Fact]
    public void EveryPickerNameParses()
    {
        foreach (var n in KeyNames.PickerNames)
            Assert.True(KeyNames.TryParseKey(n, out _), n);
        foreach (var (_, keys) in KeyNames.PickerGroups)
            foreach (var n in keys)
                Assert.True(KeyNames.TryParseKey(n, out _), n);
    }

    [Theory]
    [InlineData("Key:Enter")]
    [InlineData("Key:F13")]
    [InlineData("Mouse:X1")]
    [InlineData("Mouse:WheelDown")]
    [InlineData("Joy:Simucube 2 Sport:Button 5")]
    [InlineData("Joy:Simucube Link Hub:Button 128")]
    [InlineData("Joy:*:POV1 Up")]
    [InlineData("Joy:Weird:Name:With:Colons:POV4 Left")]
    public void InputIdRoundTrips(string text)
    {
        Assert.True(InputId.TryParse(text, out var id), text);
        Assert.Equal(text, id.ToString());
        Assert.True(InputId.TryParse(id.ToString(), out var again));
        Assert.Equal(id, again);
    }

    [Theory]
    [InlineData("key:enter", "Key:Enter")]
    [InlineData("mouse:x2", "Mouse:X2")]
    [InlineData("joy:Dev:button 3", "Joy:Dev:Button 3")]
    [InlineData("Joy:Dev:pov2 down", "Joy:Dev:POV2 Down")]
    public void InputIdParsingIsCaseInsensitive(string text, string canonical)
    {
        Assert.True(InputId.TryParse(text, out var id));
        Assert.Equal(canonical, id.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Key:")]
    [InlineData("Key:Nope")]
    [InlineData("Mouse:Button9")]
    [InlineData("Mouse:3")]
    [InlineData("Joy:Dev:Button 0")]
    [InlineData("Joy:Dev:Button 129")]
    [InlineData("Joy::Button 1")]
    [InlineData("Joy:Dev:POV5 Up")]
    [InlineData("Joy:Dev:POV1 Sideways")]
    [InlineData("Pad:Dev:Button 1")]
    public void InputIdRejectsGarbage(string text) => Assert.False(InputId.TryParse(text, out _));

    [Fact]
    public void LookupKeyIsCaseInsensitive()
    {
        InputId.TryParse("Joy:SIMUCUBE:Button 1", out var a);
        InputId.TryParse("joy:simucube:button 1", out var b);
        Assert.Equal(a.LookupKey(), b.LookupKey());
    }

    [Theory]
    [InlineData(-1, new PovDirection[0])]
    [InlineData(65535, new PovDirection[0])]
    [InlineData(0, new[] { PovDirection.Up })]
    [InlineData(4500, new[] { PovDirection.Up, PovDirection.Right })]
    [InlineData(9000, new[] { PovDirection.Right })]
    [InlineData(13500, new[] { PovDirection.Right, PovDirection.Down })]
    [InlineData(18000, new[] { PovDirection.Down })]
    [InlineData(22500, new[] { PovDirection.Down, PovDirection.Left })]
    [InlineData(27000, new[] { PovDirection.Left })]
    [InlineData(31500, new[] { PovDirection.Left, PovDirection.Up })]
    [InlineData(35999, new[] { PovDirection.Up })]
    public void PovValuesMapToDirections(int value, PovDirection[] expected) =>
        Assert.Equal(expected, InputId.PovToDirections(value).ToArray());

    [Fact]
    public void OnlyWheelIsTapAndJoystickCannotBeSuppressed()
    {
        Assert.True(InputId.Mouse(MouseButton.WheelUp).IsTap);
        Assert.False(InputId.Mouse(MouseButton.X1).IsTap);
        Assert.False(InputId.JoyButton("d", 1).CanSuppress);
        Assert.True(InputId.Key(0x0D).CanSuppress);
    }
}
