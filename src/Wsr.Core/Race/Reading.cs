namespace Wsr.Core.Race;

/// <summary>How far a number can be trusted. Overlays show it, the engineer says it. Missing data is never shown as 0.</summary>
public enum Trust : byte
{
    Unknown,
    /// <summary>Worked out or learned by us. Shown with "~".</summary>
    Estimated,
    /// <summary>Was measured, but some time ago. Shown greyed with its age.</summary>
    Old,
    Measured,
}

/// <summary>A number together with how far it can be trusted and how old it is.</summary>
public readonly record struct Reading(float Value, Trust Trust, float AgeSeconds = 0)
{
    public static readonly Reading Unknown = new(float.NaN, Trust.Unknown);

    public static Reading Measured(float value) => float.IsNaN(value) ? Unknown : new(value, Trust.Measured);

    public static Reading Estimated(float value) => float.IsNaN(value) ? Unknown : new(value, Trust.Estimated);

    public bool IsKnown => Trust != Trust.Unknown;
}
