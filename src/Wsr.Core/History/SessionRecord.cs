using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.History;

/// <summary>How a session ended for the driver's car.</summary>
public enum SessionEnd : byte { Left, Finished, Retired, Disqualified }

/// <summary>Somebody who drove in the session. Private: only stored on this PC.</summary>
/// <param name="Place">In class, 0 when unknown.</param>
/// <param name="NearAt">Laps on which this car was right beside or behind the driver when he got incident points. That says who was there, never whose fault it was.</param>
public sealed record Person(long DriverId, string Name, string Team, string Number, string Class, int Place, IReadOnlyList<int> NearAt);

/// <summary>A moment the driver marked with a button, to be asked about later.</summary>
/// <param name="Corner">0 = on a straight or unknown.</param>
/// <param name="Before">What happened to the driver in the half minute before, as <see cref="RaceEventKind"/> calls it.</param>
/// <param name="Clip">Name of the recording that holds these seconds.</param>
public sealed record MarkedMoment(double SessionTime, int Lap, float Fraction, int Corner, IReadOnlyList<string> Before, string Clip);

/// <summary>What is worth keeping about one session. Small and readable, one file each. Unknown numbers are NaN (null in the file), places and counts 0 or -1.</summary>
public sealed record SessionRecord
{
    /// <summary>Start of the session, also the name of its file: "261224-203015".</summary>
    public string Id { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public float Minutes { get; init; }
    public Sim Sim { get; init; }
    /// <summary>The game's name of the event and the number of the session in it. The same again = the same session after a restart.</summary>
    public string EventKey { get; init; } = "";
    public int SessionIndex { get; init; }
    public SessionKind Kind { get; init; }
    public string Track { get; init; } = "";
    public string TrackKey { get; init; } = "";
    public string Car { get; init; } = "";
    public string CarPath { get; init; } = "";
    public string Class { get; init; } = "";

    public SessionEnd End { get; init; }
    public int ClassPlace { get; init; }
    public int Place { get; init; }
    public int StartedFrom { get; init; }
    public int CarsInClass { get; init; }
    public int Laps { get; init; }
    public float BestLap { get; init; } = float.NaN;
    /// <summary>-1 when the app came too late to see them all.</summary>
    public int Stops { get; init; } = -1;
    public int Incidents { get; init; } = -1;

    public float AirTemp { get; init; } = float.NaN;
    public float CoolestTrack { get; init; } = float.NaN;
    public float HottestTrack { get; init; } = float.NaN;
    /// <summary>Steps of <see cref="WeatherSample.Wetness"/>, 0 = unknown.</summary>
    public int Driest { get; init; }
    public int Wettest { get; init; }
    public bool Rain { get; init; }

    public IReadOnlyList<MarkedMoment> Marks { get; init; } = [];
    /// <summary>Names of the recordings: none, one, or more after a restart. The marked moments have their own.</summary>
    public IReadOnlyList<string> Recordings { get; init; } = [];
    /// <summary>Paths of the numbers for a summary inside the summaries folder: none, one, or more after a restart.</summary>
    public IReadOnlyList<string> Numbers { get; init; } = [];
    /// <summary>Best place first. Everybody who drove, also those who left.</summary>
    public IReadOnlyList<Person> People { get; init; } = [];

    /// <summary>The entry is about this session: noted by the same run of the app, or by an earlier one before a restart.</summary>
    public bool IsAbout(string id, string eventKey, int sessionIndex) => Id == id || (EventKey.Length > 0 && EventKey == eventKey && SessionIndex == sessionIndex);

    /// <summary>
    /// The same session went on after the app or the game was restarted: one entry instead of two. What the game counts is
    /// newer in the later part; what only we saw is put together.
    /// </summary>
    public SessionRecord After(SessionRecord earlier) => this with
    {
        Id = earlier.Id, At = earlier.At, Minutes = (float)(At.AddMinutes(Minutes) - earlier.At).TotalMinutes, StartedFrom = earlier.StartedFrom > 0 ? earlier.StartedFrom : StartedFrom,
        Rain = Rain || earlier.Rain, Recordings = [.. earlier.Recordings.Union(Recordings)], Numbers = [.. earlier.Numbers.Union(Numbers)],
        Marks = [.. earlier.Marks.Concat(Marks).DistinctBy(mark => mark.SessionTime)],
        People = [.. People.Select(person => earlier.People.FirstOrDefault(known => known.DriverId == person.DriverId && known.Name == person.Name) is { } known ? person with { NearAt = [.. known.NearAt.Union(person.NearAt)] } : person),
            .. earlier.People.Where(known => !People.Any(person => person.DriverId == known.DriverId && person.Name == known.Name))],
    };
}

/// <summary>Numbers in files for people and for the AI: rounded to what can be measured, and null instead of "NaN".</summary>
internal sealed class ShortNumber : JsonConverter<float>
{
    public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType == JsonTokenType.Null ? float.NaN : reader.GetSingle();

    public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
    {
        if (float.IsFinite(value)) writer.WriteNumberValue(Math.Round((double)value, 3));
        else writer.WriteNullValue();
    }

    public override bool HandleNull => true;
}

/// <summary>The same for times of the session clock.</summary>
internal sealed class ShortTime : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType == JsonTokenType.Null ? double.NaN : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        if (double.IsFinite(value)) writer.WriteNumberValue(Math.Round(value, 3));
        else writer.WriteNullValue();
    }

    public override bool HandleNull => true;
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, IgnoreReadOnlyProperties = true, Converters = [typeof(ShortNumber), typeof(ShortTime)])]
[JsonSerializable(typeof(SessionRecord))]
[JsonSerializable(typeof(List<DriverMark>))]
internal sealed partial class HistoryJson : JsonSerializerContext;
