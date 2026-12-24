namespace Wsr.Core.Race;

/// <summary>A lap the driver could drive against.</summary>
/// <param name="Id">What stands in <see cref="Settings.TargetSettings.Lap"/> when he chooses it.</param>
/// <param name="Driver">See <see cref="TargetLap.Driver"/>: for the page only.</param>
/// <param name="Name">Of the file, without its folder. Empty for his own best lap.</param>
/// <param name="Bought">It may not be his to pass on: nothing of it goes to an AI unless he has allowed it.</param>
public sealed record TargetChoice(string Id, TargetSource Source, string Driver, string Name, float Time, DateOnly? Build, bool Bought);

/// <summary>Finds the laps that fit the car and track the driver sits in. For the page; any thread.</summary>
public interface ITargetLaps
{
    /// <summary>The fastest first. Empty before he sat in a car.</summary>
    IReadOnlyList<TargetChoice> Fitting { get; }
    /// <summary>Which of them is driven against, null = none.</summary>
    TargetChoice? Now { get; }
    /// <summary>A sentence for the page when a file could not be read, otherwise empty.</summary>
    string Problem { get; }
    /// <summary>Somebody looks at the page: the folders are searched again.</summary>
    void Look();
    /// <summary>A lap file or telemetry file from anywhere on this PC.</summary>
    void Add(string file);
}
