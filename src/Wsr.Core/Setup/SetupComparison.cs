using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>Where a setup came from. Decides what may leave this PC.</summary>
public enum SetupOrigin : byte
{
    Unknown,
    /// <summary>The fixed setup of a series.</summary>
    Series,
    /// <summary>Delivered with the game: low, medium, high downforce, wet, endurance.</summary>
    Game,
    /// <summary>The driver's own, or made here step by step.</summary>
    Own,
    /// <summary>From a shop. Restricted unless the driver allowed it in the settings.</summary>
    Bought,
}

public interface ISetupShelf
{
    /// <summary>Where a setup came from. A changed copy keeps the origin it was made from. Unknown is treated like bought: nothing of it leaves this PC until the driver has said otherwise.</summary>
    SetupOrigin OriginOf(SetupSheet sheet);
}

/// <summary>A difference between two setups.</summary>
/// <param name="Path">Key in <see cref="SetupSheet.Values"/>.</param>
/// <param name="SettingId">Our own name from <see cref="SettingFacts.Id"/>, empty when unknown.</param>
/// <param name="Steps">Difference in steps of that setting, NaN when unknown.</param>
/// <param name="IsReading">The game calculates it (weights, heights at speed): it changes by itself and nobody can set it.</param>
public sealed record SettingChange(string Path, string Name, string SettingId, string From, string To, float Steps, bool IsReading);
