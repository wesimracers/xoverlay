using System.Globalization;

namespace Wsr.Core.Buttons;

/// <summary>A controller that is plugged in now.</summary>
/// <param name="Path">Windows' address of it. Contains the USB port and stays the same after a restart.</param>
public sealed record FoundDevice(string Path, ushort Vendor, ushort Product, string Serial, string Model)
{
    /// <summary>Which part of a device with several parts: number of the USB interface times 16 plus number of the collection.</summary>
    public byte Collection { get; } = (byte)((Number(Path, "&mi_") * 16) + Number(Path, "&col"));

    private static int Number(string path, string mark)
    {
        var at = path.IndexOf(mark, StringComparison.OrdinalIgnoreCase) + mark.Length;
        return at >= mark.Length && at + 2 <= path.Length && int.TryParse(path.AsSpan(at, 2), NumberStyles.HexNumber, null, out var number) ? number & 15 : 0;
    }
}

/// <summary>Finds out which entry of the settings each controller is. A name is not enough: two equal boxes have the same one.</summary>
public static class DeviceMatcher
{
    /// <summary>
    /// The entry for each controller. Tried in this order: serial number, same USB port, the only one of its kind. Equal
    /// controllers that cannot be told apart stay out of the result: the driver has to say which one is which.
    /// </summary>
    public static Dictionary<FoundDevice, InputDevice> Match(IReadOnlyList<InputDevice> known, IReadOnlyList<FoundDevice> present)
    {
        var result = new Dictionary<FoundDevice, InputDevice>();
        // Many cheap boxes all carry the same serial number: worth nothing.
        bool HasSerial(FoundDevice device) => device.Serial.Length > 0 && present.Count(other => SameKind(other, device) && other.Serial == device.Serial) == 1;

        Pair((entry, device) => HasSerial(device) && entry.Serial == device.Serial && SameKind(entry, device));
        Pair((entry, device) => entry.Path.Equals(device.Path, StringComparison.OrdinalIgnoreCase) && SameKind(entry, device));
        Pair((entry, device) => SameKind(entry, device) && (entry.Serial.Length == 0 || !HasSerial(device) || entry.Serial == device.Serial));
        Pair((entry, device) => entry.Vendor == 0 && entry.Model.Equals(device.Model, StringComparison.OrdinalIgnoreCase));
        return result;

        void Pair(Func<InputDevice, FoundDevice, bool> fits)
        {
            var devices = present.Where(device => !result.ContainsKey(device)).ToArray();
            var entries = known.Where(entry => !result.ContainsValue(entry)).ToArray();
            foreach (var device in devices)
                if (entries.Where(entry => fits(entry, device)).ToArray() is [var only] && devices.Count(other => fits(only, other)) == 1) result[device] = only;
        }
    }

    /// <summary>The entry already says how to find this controller again.</summary>
    public static bool Knows(InputDevice entry, FoundDevice device) =>
        (entry.Vendor, entry.Product, entry.Collection, entry.Serial, entry.Path, entry.Model) == (device.Vendor, device.Product, device.Collection, device.Serial, device.Path, device.Model);

    /// <summary>Writes down how to find this controller again.</summary>
    public static void Learn(InputDevice entry, FoundDevice device) =>
        (entry.Vendor, entry.Product, entry.Collection, entry.Serial, entry.Path, entry.Model) = (device.Vendor, device.Product, device.Collection, device.Serial, device.Path, device.Model);

    /// <summary>
    /// The driver has shown which controller this entry is. When another entry had it until now, the two change places: that
    /// is what happens when two equal boxes were mixed up.
    /// </summary>
    public static void Assign(IReadOnlyList<InputDevice> known, InputDevice entry, FoundDevice device)
    {
        if (known.FirstOrDefault(other => other != entry && Knows(other, device)) is { } other)
            (other.Vendor, other.Product, other.Collection, other.Serial, other.Path, other.Model) = (entry.Vendor, entry.Product, entry.Collection, entry.Serial, entry.Path, entry.Model);
        Learn(entry, device);
    }

    /// <summary>A new entry with a short id that nobody else has: "wheel-hub", "wheel-hub-2".</summary>
    public static InputDevice NewEntry(IReadOnlyList<InputDevice> known, FoundDevice device)
    {
        var entry = NewEntry(known, device.Model);
        Learn(entry, device);
        return entry;
    }

    public static InputDevice NewEntry(IReadOnlyList<InputDevice> known, string model)
    {
        var name = model.Trim().Length > 0 ? model.Trim() : "Controller";
        var id = string.Join('-', string.Concat(name.Select(letter => char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (id.Length == 0) id = "controller";
        var number = 1;
        while (known.Any(other => other.Id == Numbered(id, "-", number) || other.Name == Numbered(name, " ", number))) number++;
        return new InputDevice { Id = Numbered(id, "-", number), Name = Numbered(name, " ", number), Model = model };
    }

    private static string Numbered(string text, string between, int number) => number == 1 ? text : $"{text}{between}{number}";

    private static bool SameKind(InputDevice entry, FoundDevice device) => entry.Vendor != 0 && (entry.Vendor, entry.Product, entry.Collection) == (device.Vendor, device.Product, device.Collection);

    private static bool SameKind(FoundDevice a, FoundDevice b) => (a.Vendor, a.Product, a.Collection) == (b.Vendor, b.Product, b.Collection);
}
