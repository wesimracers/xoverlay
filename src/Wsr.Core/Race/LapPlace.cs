namespace Wsr.Core.Race;

/// <summary>Places on the lap are shares of it: 0 at the line, nearly 1 just before it, and then 0 again.</summary>
public static class LapPlace
{
    /// <summary>The same place between 0 and 1, for a number that has run over the line.</summary>
    public static float Within(float place) => place - MathF.Floor(place);

    /// <summary>The way from one place forwards to another, 0 to just under 1.</summary>
    public static float Ahead(float from, float to) => Within(to - from);

    /// <summary>The short way from one place to another, below 0 = backwards.</summary>
    public static float Way(float from, float to) => to - from - MathF.Round(to - from);

    /// <summary>How far two places are from each other, the short way.</summary>
    public static float Apart(float one, float other) => MathF.Abs(Way(one, other));
}
