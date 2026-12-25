namespace Wsr.Core.Model;

/// <summary>Units the driver reads and hears. The race state itself always stays metric.</summary>
public readonly record struct Units(bool Metric, bool Celsius)
{
    public string SpeedUnit => Metric ? "km/h" : "mph";
    public string VolumeUnit => Metric ? "L" : "gal";
    public string TemperatureUnit => Celsius ? "C" : "F";

    public float Speed(float metresPerSecond) => metresPerSecond * (Metric ? 3.6f : 2.2369363f);
    public float Volume(float litres) => Metric ? litres : litres * 0.26417205f;
    public float Temperature(float celsius) => Celsius ? celsius : (celsius * 1.8f) + 32;
}
