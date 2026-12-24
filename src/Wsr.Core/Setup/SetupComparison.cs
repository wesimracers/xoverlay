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

/// <summary>A difference between two setups.</summary>
/// <param name="Path">Key in <see cref="SetupSheet.Values"/>, for a pair of wheels that of the left one.</param>
/// <param name="SettingId">Our own name from <see cref="SettingFacts.Id"/>, empty when unknown.</param>
/// <param name="Steps">Difference in steps of that setting, NaN when unknown.</param>
/// <param name="IsReading">The game calculates it (weights, heights at speed): it changes by itself and nobody can set it.</param>
public sealed record SettingChange(string Path, string Name, string SettingId, string From, string To, float Steps, bool IsReading)
{
    /// <summary>What it does, "2 steps stiffer". Empty when nobody knows which way the numbers run on this car.</summary>
    public string Words { get; init; } = "";
    /// <summary>Which part of the car it belongs to: says where on the lap it can be felt.</summary>
    public Area Area { get; init; } = Area.Other;
    /// <summary>For a screw that is turned until a ride height is reached: the setting id of that height, and its number. Empty for everything else.</summary>
    public (string Height, float Number) Until { get; init; } = ("", float.NaN);
}

/// <summary>
/// A setup as an AI may see it. Only the shelf can make one, and it puts nothing into it that may not leave this PC: a
/// restricted setup has a label that we invented, and no name and no settings.
/// </summary>
public sealed class SetupForAi
{
    /// <summary>One that nobody has said anything about.</summary>
    internal static readonly SetupForAi Unknown = new("a setup of unknown origin", SetupOrigin.Unknown, null);

    /// <param name="settings">Null = restricted.</param>
    internal SetupForAi(string label, SetupOrigin origin, IReadOnlyList<SettingForAi>? settings) => (Label, Origin, Settings, IsRestricted) = (label, origin, settings ?? [], settings is null);

    /// <summary>"race_v3", or "bought setup 1".</summary>
    public string Label { get; }
    public SetupOrigin Origin { get; }
    public bool IsRestricted { get; }
    /// <summary>Empty when restricted, and in games that do not show their setups.</summary>
    public IReadOnlyList<SettingForAi> Settings { get; }
}

/// <param name="Id">See <see cref="SettingFacts.Id"/>.</param>
/// <param name="IsReading">The game calculates it, nobody can set it.</param>
public sealed record SettingForAi(string Id, string Name, string Value, bool IsReading);

/// <summary>
/// The setups the driver has had on his cars. This is all that other projects can see of them; everything with values
/// is internal, so that code which asks for the AI has no way to a restricted setup, not even by mistake.
/// </summary>
public interface ISetupShelf
{
    /// <summary>Where a setup came from. A changed copy keeps the origin it was made from. Unknown is treated like bought: nothing of it leaves this PC until the driver has said otherwise.</summary>
    SetupOrigin OriginOf(SetupSheet sheet);

    /// <summary>What may be told about it. Nothing, unless the shelf knows better.</summary>
    SetupForAi ForAi(SetupSheet sheet) => SetupForAi.Unknown;

    /// <summary>What may be told about the way from one setup to another. Null when one of them is restricted: the difference to a known setup would give it away.</summary>
    IReadOnlyList<SettingChange>? ChangesForAi(SetupSheet from, SetupSheet to) => null;
}
