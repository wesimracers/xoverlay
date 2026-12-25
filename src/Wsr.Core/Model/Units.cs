namespace Wsr.Core.Model;

/// <summary>Units the driver reads and hears. The race state itself always stays metric.</summary>
public readonly record struct Units(bool Metric, bool Celsius)
{
    public string SpeedUnit => Metric ? "km/h" : "mph";
    public string VolumeUnit => Metric ? "L" : "gal";
    public string TemperatureUnit => Celsius ? "C" : "F";

    public float Speed(float metresPerSecond) => metresPerSecond * (Metric ? 3.6f : 2.2369363f);
    public float Volume(float litres) => Metric ? litres : litres * 0.26417205f;
    /// <summary>An amount to fill in, always rounded up: whole litres, or tenths of gallons. A whole gallon is a lap and a half, too coarse for that.</summary>
    public float Refill(float litres) => MathF.Ceiling((Volume(litres) * (Metric ? 1 : 10)) - 0.01f) / (Metric ? 1 : 10);
    public int RefillDecimals => Metric ? 0 : 1;
    public float Temperature(float celsius) => Celsius ? celsius : (celsius * 1.8f) + 32;
}
