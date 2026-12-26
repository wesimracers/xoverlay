using System.Globalization;

namespace Wsr.Core.Pulse;

/// <summary>
/// A heart rate strap, or a watch that can do the same. Its address is private: whoever knows it recognises the driver by it.
/// So it lies in the secret store and never becomes text by itself.
/// </summary>
/// <param name="Address">48 bits.</param>
/// <param name="IsRandom">Made up by the strap and not given to it by its maker. Windows has to know that when it connects.</param>
/// <param name="Name">What it calls itself, empty when it does not say.</param>
public sealed record Strap(ulong Address, bool IsRandom, string Name)
{
    public const string Secret = "pulse-strap", Nameless = "A strap without a name";

    /// <summary>Of the addresses that are made up some last, and the others are made anew every few minutes. Then only the name tells which one it is.</summary>
    internal bool Changes => IsRandom && Address >> 46 != 3;

    public bool IsTheSameAs(Strap other) => Address == other.Address || (Changes && Name.Length > 0 && Name == other.Name);

    /// <summary>For the secret store, see <see cref="Parse"/>.</summary>
    public string Stored => $"{Address:X12} {(IsRandom ? "random" : "public")} {Name}";

    public static Strap? Parse(string stored) =>
        stored.Split(' ', 3) is [var address, var kind and ("random" or "public"), var name] && ulong.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var known) ? new Strap(known, kind == "random", name) : null;

    public override string ToString() => "a strap";
}

public enum BluetoothState : byte { On, Off, Missing }

/// <summary>Bluetooth has failed. For the diary: the step and the number that Windows gives, never a name or an address.</summary>
public sealed class StrapException(string step, int code) : Exception($"{step} ended with 0x{code:X8}")
{
    public int Code { get; } = code;
}

/// <summary>
/// The Bluetooth of this PC, as far as a strap needs it. Calls take seconds and end at their stop. What they report comes from
/// any thread. Failures throw <see cref="StrapException"/>.
/// </summary>
public interface IStrapRadio
{
    Task<BluetoothState> StateAsync(CancellationToken stop);

    /// <summary>Until stop: every strap in reach, each of them again and again with its present signal.</summary>
    /// <param name="thorough">Asks the devices around for their names too. For a search that somebody watches: it takes air time from headsets.</param>
    /// <param name="seen">The strap, and its signal in dBm: -40 is beside the antenna, -90 at the end of its reach.</param>
    Task SearchAsync(bool thorough, Action<Strap, int> seen, CancellationToken stop);

    /// <summary>Connects and hands over every message of the strap until the line is lost, then it returns.</summary>
    Task ListenAsync(Strap strap, Action connected, Action<byte[]> heard, CancellationToken stop);
}
