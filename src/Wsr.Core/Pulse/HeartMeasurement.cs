using System.Buffers.Binary;

namespace Wsr.Core.Pulse;

public enum SkinContact : byte { Unknown, None, Good }

/// <summary>
/// One message of a heart rate strap. Straps and watches of all makers send it in the same form: Bluetooth's Heart Rate
/// Measurement, characteristic 0x2A37 of the service 0x180D.
/// </summary>
/// <param name="Beats">Per minute as the strap says it, 0 = it finds no beat.</param>
/// <param name="Contact">Whether it feels skin. Many cannot tell.</param>
public readonly record struct HeartMeasurement(int Beats, SkinContact Contact)
{
    /// <summary>What a heart can do. A strap on a table sends anything.</summary>
    public bool IsPulse => Beats is >= 20 and <= 250;

    /// <summary>What may follow, energy and the time between beats, is not needed. Null when the message is too short to be one.</summary>
    public static HeartMeasurement? Read(ReadOnlySpan<byte> message)
    {
        const int wide = 1, felt = 2, canFeel = 4;
        if (message.Length < 2) return null;
        var flags = message[0];
        var contact = (flags & canFeel) == 0 ? SkinContact.Unknown : (flags & felt) != 0 ? SkinContact.Good : SkinContact.None;
        if ((flags & wide) == 0) return new HeartMeasurement(message[1], contact);
        return message.Length < 3 ? null : new HeartMeasurement(BinaryPrimitives.ReadUInt16LittleEndian(message[1..]), contact);
    }
}
