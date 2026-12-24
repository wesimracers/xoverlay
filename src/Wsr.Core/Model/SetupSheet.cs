using System.Text.Json.Serialization;
using Wsr.Core.Setup;

namespace Wsr.Core.Model;

/// <summary>
/// A car setup as a flat list of "Section/Item" to text with units. Its name and values can be read inside Wsr.Core only: the
/// engineer lives in another project and gets setups through <see cref="ISetupShelf"/>, which knows what may leave this PC.
/// </summary>
public sealed record SetupSheet
{
    public SetupSheet(string carPath, string name, int updateCount, IReadOnlyDictionary<string, string> values) => (CarPath, Name, UpdateCount, Values) = (carPath, name, updateCount, values);

    public string CarPath { get; init; }
    [JsonInclude]
    internal string Name { get; init; }
    public int UpdateCount { get; init; }
    /// <summary>What the game itself says: the setup of a fixed session, or one delivered with the game that nobody has changed. Unknown when it says nothing; the driver's own word is on the shelf.</summary>
    public SetupOrigin Origin { get; init; }

    [JsonInclude]
    internal IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>
    /// The position of each setting where the game counts them (LMU), same keys. Compare these, not the texts: LMU writes
    /// the texts in the language of the game. One step in the garage is one position.
    /// </summary>
    [JsonInclude]
    internal IReadOnlyDictionary<string, SettingPosition> Positions { get; init; } = new Dictionary<string, SettingPosition>();
}

/// <param name="Lowest">Lowest and highest position the car allows, both -1 when unknown (setup files do not say it).</param>
/// <param name="Locked">A fixed-setup session does not let the driver change it.</param>
public readonly record struct SettingPosition(int Now, int Lowest = -1, int Highest = -1, bool Locked = false);
