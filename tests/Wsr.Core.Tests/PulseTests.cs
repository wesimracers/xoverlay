using Wsr.Core.Pulse;

namespace Wsr.Core.Tests;

/// <summary>His pulse straight from the strap, over the Bluetooth of the PC.</summary>
public sealed class PulseTests
{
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
}
