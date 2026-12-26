using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Ui;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His pulse straight from the strap, over the Bluetooth of the PC.</summary>
public sealed class PulseTests : IDisposable
{
    private static readonly Strap Mine = new(0xC1_02_03_04_05_06, IsRandom: true, "Helio Strap"), Other = new(0xA0_02_03_04_05_07, IsRandom: false, "Watch");
    private readonly FakeStrapRadio _radio = new();
    private readonly FakeTime _time = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<HeartRate> _shown = [];
    private readonly List<string> _told = [];
    private readonly List<Strap> _moved = [];

    public void Dispose() => _stop.Dispose();

    private string State => _told.LastOrDefault() ?? "";

    private Task Hold(Strap? strap = null) => StrapLine.HoldAsync(_radio, strap ?? Mine, _shown.Add, (health, text) => _told.Add($"{health}: {text}"), _moved.Add, _time, _stop.Token);

    private async Task End(Task run)
    {
        await _stop.CancelAsync();
        await run;
        Assert.Equal(HeartRate.None, _shown[^1]);
        Assert.False(_radio.IsConnected);
    }

    // ---- what a strap sends ----

    /// <summary>As Bluetooth lays it down: flags, then one or two bytes with the pulse, then what else the maker likes to send.</summary>
    [Theory]
    [InlineData("00 4D", 77, SkinContact.Unknown)]
    [InlineData("02 4D", 77, SkinContact.Unknown)]            // feels skin, but does not claim that it can
    [InlineData("04 4D", 77, SkinContact.None)]
    [InlineData("06 4D", 77, SkinContact.Good)]
    [InlineData("01 4D 00", 77, SkinContact.Unknown)]         // two bytes for the pulse
    [InlineData("07 2C 01", 300, SkinContact.Good)]
    [InlineData("10 8E 1B 02 F0 01", 142, SkinContact.Unknown)] // with the times between the last beats
    [InlineData("1E 8E 10 27 1B 02", 142, SkinContact.Good)]  // and with the energy used
    [InlineData("E0 4D", 77, SkinContact.Unknown)]            // flags that nobody has defined yet
    [InlineData("04 00", 0, SkinContact.None)]
    public void The_pulse_and_the_skin_are_read_and_the_rest_is_left_alone(string message, int beats, SkinContact contact) =>
        Assert.Equal(new HeartMeasurement(beats, contact), HeartMeasurement.Read(Convert.FromHexString(message.Replace(" ", ""))));

    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("01 4D")]
    public void Half_a_message_is_none(string message) => Assert.Null(HeartMeasurement.Read(Convert.FromHexString(message.Replace(" ", ""))));

    [Theory]
    [InlineData(0, false)]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(250, true)]
    [InlineData(251, false)]
    public void What_no_heart_can_do_is_no_pulse(int beats, bool isPulse) => Assert.Equal(isPulse, new HeartMeasurement(beats, SkinContact.Unknown).IsPulse);

    // ---- the line ----

    private const string NotThere = "Waiting: Your strap is not in reach. Wear it. A strap talks to one device at a time: close Pulsoid, or what else holds it on your phone. It is looked for by itself.",
        Lost = "Waiting: The strap is out of reach. It is looked for by itself.";

    [Fact]
    public async Task The_strap_he_has_chosen_is_found_and_its_pulse_is_there()
    {
        _radio.Shows(Other, -40);
        _radio.Shows(Mine);
        var run = Hold();
        await _time.Until(() => State == "Waiting: Connected. Waiting for the first beat.", step: 0);
        Assert.Equal(["Waiting: Looking for your strap.", State], _told);
        _radio.Says(0x06, 77);
        await _time.Until(() => State == "Good: Connected to your strap.", step: 0);
        Assert.Equal(new HeartRate(77, _time.Seconds), Assert.Single(_shown));
        Assert.Equal(["state", "search", "listen"], _radio.Asked);
        Assert.Equal([Mine.Address], _radio.Tried);
        await End(run);
    }

    /// <summary>Pulsoid on his phone still holds it. He must read that, and the PC must not search the whole evening.</summary>
    [Fact]
    public async Task While_it_is_missing_it_is_looked_for_less_and_less_often()
    {
        var run = Hold();
        await _time.Until(() => State == NotThere, step: 1);
        var began = _time.Seconds;
        var looks = new List<double>();
        for (var searches = _radio.Searches; _time.Seconds - began < 3600;)
        {
            _time.Advance(1);
            await Task.Yield();
            if (_radio.Searches == searches) continue;
            searches = _radio.Searches;
            looks.Add(_time.Seconds - began);
        }
        Assert.InRange(looks.Count, 10, 22);
        Assert.InRange(looks[^1] - looks[^2], 300, 360);
        Assert.Equal(NotThere, State);
        // Then the phone lets it go.
        _radio.Shows(Mine);
        await _time.Until(() => _radio.IsConnected, step: 1);
        await End(run);
    }

    [Fact]
    public async Task Out_of_reach_and_back_needs_nobody()
    {
        _radio.Shows(Mine);
        var run = Hold();
        await _time.Until(() => _radio.IsConnected, step: 0);
        _radio.Says(0x00, 140);
        await _time.Until(() => _shown.Count == 1, step: 0);
        _radio.GoesAway(Mine);
        await _time.Until(() => State == Lost, step: 0);
        // For a moment the last number may stay: the overlay takes it away when it is old.
        Assert.Single(_shown);
        _radio.Shows(Mine);
        await _time.Until(() => _radio.IsConnected, step: 0.5);
        _radio.Says(0x00, 141);
        await _time.Until(() => _shown.Count == 2, step: 0);
        Assert.Equal([140, 141], _shown.Select(rate => rate.Beats));
        await End(run);
    }

    [Theory]
    [InlineData(BluetoothState.Off, "Attention: Bluetooth is switched off. Switch it on in the settings of Windows.")]
    [InlineData(BluetoothState.Missing, "Attention: This PC has no Bluetooth. A small USB adapter is enough.")]
    public async Task Without_Bluetooth_he_reads_what_is_missing_and_it_goes_on_as_soon_as_it_is_there(BluetoothState state, string said)
    {
        _radio.State = state;
        _radio.Shows(Mine);
        var run = Hold();
        await _time.Until(() => State == said, step: 0);
        _time.Advance(60);
        Assert.Equal(0, _radio.Searches);
        _radio.State = BluetoothState.On;
        await _time.Until(() => _radio.IsConnected, step: 1);
        await End(run);
    }

    [Fact]
    public async Task A_strap_without_skin_and_a_silent_one_are_told_in_plain_words()
    {
        _radio.Shows(Mine);
        var run = Hold();
        await _time.Until(() => _radio.IsConnected, step: 0);
        foreach (var (flags, beats, shown, said) in ((byte, byte, int, string)[])
            [
                (0x04, 77, 77, "Waiting: The strap feels no skin, so the number may be wrong. Wear it a little tighter."), (0x04, 0, 0, "Waiting: Connected, but the strap feels no skin. Wear it a little tighter."),
                (0x00, 0, 0, "Waiting: Connected, but the strap finds no pulse. Wear it a little tighter."), (0x06, 78, 78, "Good: Connected to your strap."),
            ])
        {
            var before = _shown.Count;
            _radio.Says(flags, beats);
            await _time.Until(() => _shown.Count == before + 1 && State == said, step: 0);
            Assert.Equal(shown, _shown[^1].Beats);
        }
        _time.Advance(29);
        Assert.Equal(78, _shown[^1].Beats);
        _time.Advance(2);
        Assert.Equal((HeartRate.None, "Waiting: Connected, but the strap sends nothing. Is it on your arm?"), (_shown[^1], State));
        // The line is still there: with the next beat all is well.
        _time.Advance(1000);
        Assert.True(_radio.IsConnected);
        _radio.Says(0x06, 79);
        await _time.Until(() => State == "Good: Connected to your strap.", step: 0);
        await End(run);
    }

    /// <summary>Straps that hide themselves make up a new address every few minutes. Another strap of the same make beside him has the same name, but an address that lasts.</summary>
    [Fact]
    public async Task A_strap_with_a_new_address_is_known_by_its_name_and_only_then()
    {
        var hidden = new Strap(0x41_02_03_04_05_06, IsRandom: true, "Helio Strap");
        var later = hidden with { Address = 0x52_02_03_04_05_06 };
        _radio.Shows(later);
        var run = Hold(hidden);
        await _time.Until(() => _radio.IsConnected, step: 0);
        Assert.Equal((later, later.Address), (Assert.Single(_moved), Assert.Single(_radio.Tried)));
        // Many tell their name only when somebody asks.
        Assert.Equal(["state", "thorough search", "listen"], _radio.Asked);
        await End(run);
        Assert.False(Mine.IsTheSameAs(later) || Mine.IsTheSameAs(Mine with { Address = Mine.Address + 1 }) || Other.IsTheSameAs(Other with { Address = 1 }));
        Assert.False(hidden.IsTheSameAs(later with { Name = "" }) || (hidden with { Name = "" }).IsTheSameAs(later with { Name = "" }));
    }

    /// <summary>Windows says no, or nothing at all. Both end like a strap that is not there, and the next look comes by itself.</summary>
    [Theory]
    [InlineData(unchecked((int)0x8007048F), false)]
    [InlineData(0, true)]
    public async Task A_fault_of_Windows_only_costs_a_moment(int fault, bool hangs)
    {
        (_radio.Fault, _radio.Hangs) = (fault, hangs);
        _radio.Shows(Mine);
        var run = Hold();
        await _time.Until(() => State == NotThere, step: 1);
        (_radio.Fault, _radio.Hangs) = (0, false);
        await _time.Until(() => _radio.IsConnected, step: 1);
        await End(run);
    }

    [Fact]
    public void The_address_is_kept_and_never_becomes_text_by_itself()
    {
        foreach (var strap in (Strap[])[Mine, Other, Mine with { Name = "" }, Other with { Name = "Pulse of J\u00F6 2" }]) Assert.Equal(strap, Strap.Parse(strap.Stored));
        Assert.Equal("a strap", $"{Mine}");
        foreach (var broken in (string[])["", "x", "C10203040506", "C10203040506 other Name", "zz random Name"]) Assert.Null(Strap.Parse(broken));
    }
}
