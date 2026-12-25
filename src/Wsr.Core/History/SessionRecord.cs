using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;

namespace Wsr.Core.History;

/// <summary>How a session ended for the driver's car.</summary>
public enum SessionEnd : byte { Left, Finished, Retired, Disqualified }

/// <summary>Somebody who drove in the session. Private: only stored on this PC.</summary>
/// <param name="Place">In class, 0 when unknown.</param>
/// <param name="NearAt">Laps on which this car was right beside or behind the driver when he got incident points. That says who was there, never whose fault it was.</param>
public sealed record Person(long DriverId, string Name, string Team, string Number, string Class, int Place, IReadOnlyList<int> NearAt);

/// <summary>A moment the driver marked with a button, to be asked about later.</summary>
/// <param name="Before">What happened to the driver in the half minute before, as <see cref="RaceEventKind"/> calls it.</param>
/// <param name="Clip">Name of the recording that holds these seconds.</param>
public sealed record MarkedMoment(double SessionTime, int Lap, Place Place, IReadOnlyList<string> Before, string Clip);

/// <summary>
/// What is worth keeping about one session. Small and readable, one file each. Unknown numbers are NaN (null in the file), places and counts 0 or -1.
/// "set" and not "init": the JSON reader fills init-only properties that an older file does not have with null and 0, never with their start value.
/// </summary>
public sealed record SessionRecord
{
    /// <summary>Start of the session, also the name of its file: "261224-203015".</summary>
    public string Id { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public float Minutes { get; set; }
    public Sim Sim { get; set; }
    /// <summary>The game's name of the event and the number of the session in it. The same again = the same session after a restart.</summary>
    public string EventKey { get; set; } = "";
    public int SessionIndex { get; set; }
    public SessionKind Kind { get; set; }
    public string Track { get; set; } = "";
    public string TrackKey { get; set; } = "";
    public string Car { get; set; } = "";
    public string CarPath { get; set; } = "";
    public string Class { get; set; } = "";

    public SessionEnd End { get; set; }
    public int ClassPlace { get; set; }
    public int Place { get; set; }
    public int StartedFrom { get; set; }
    public int CarsInClass { get; set; }
    public int Laps { get; set; }
    public float BestLap { get; set; } = float.NaN;
    /// <summary>-1 when the app came too late to see them all.</summary>
    public int Stops { get; set; } = -1;
    public int Incidents { get; set; } = -1;

    public float AirTemp { get; set; } = float.NaN;
    public float CoolestTrack { get; set; } = float.NaN;
    public float HottestTrack { get; set; } = float.NaN;
    /// <summary>Steps of <see cref="WeatherSample.Wetness"/>, 0 = unknown.</summary>
    public int Driest { get; set; }
    public int Wettest { get; set; }
    public bool Rain { get; set; }

    public IReadOnlyList<MarkedMoment> Marks { get; set; } = [];
    /// <summary>Names of the recordings: none, one, or more after a restart. The marked moments have their own.</summary>
    public IReadOnlyList<string> Recordings { get; set; } = [];
    /// <summary>Paths of the numbers for a summary inside the summaries folder: none, one, or more after a restart.</summary>
    public IReadOnlyList<string> Numbers { get; set; } = [];
    /// <summary>Best place first. Everybody who drove, also those who left.</summary>
    public IReadOnlyList<Person> People { get; set; } = [];

    /// <summary>Races only: where the time went, against the winner of the class first, or against the second when the driver has won.</summary>
    public IReadOnlyList<RaceBill> Bills { get; set; } = [];
    /// <summary>What the engineer said on his own, or kept to himself.</summary>
    public IReadOnlyList<CallNote> Calls { get; set; } = [];
    /// <summary>Null when nobody watched.</summary>
    public SmoothnessReport? Smoothness { get; set; }

    /// <summary>For a list of many sessions: without what is most of the file.</summary>
    public SessionRecord Short() => this with { People = [], Bills = [], Calls = [], Smoothness = null };

    /// <summary>The entry is about this session: noted by the same run of the app, or by an earlier one before a restart.</summary>
    public bool IsAbout(string id, string eventKey, int sessionIndex) => Id == id || (EventKey.Length > 0 && EventKey == eventKey && SessionIndex == sessionIndex);

    /// <summary>
    /// The same session went on after the app or the game was restarted: one entry instead of two. What the game counts is
    /// newer in the later part; what only we saw is put together.
    /// </summary>
    public SessionRecord After(SessionRecord earlier) => this with
    {
        Id = earlier.Id, At = earlier.At, Minutes = (float)(At.AddMinutes(Minutes) - earlier.At).TotalMinutes, StartedFrom = earlier.StartedFrom > 0 ? earlier.StartedFrom : StartedFrom, End = End == SessionEnd.Left ? earlier.End : End,
        CoolestTrack = float.MinNumber(CoolestTrack, earlier.CoolestTrack), HottestTrack = float.MaxNumber(HottestTrack, earlier.HottestTrack),
        Driest = Driest == 0 || earlier.Driest == 0 ? Math.Max(Driest, earlier.Driest) : Math.Min(Driest, earlier.Driest), Wettest = Math.Max(Wettest, earlier.Wettest),
        Rain = Rain || earlier.Rain, Recordings = [.. earlier.Recordings.Union(Recordings)], Numbers = [.. earlier.Numbers.Union(Numbers)],
        Marks = [.. earlier.Marks.Concat(Marks).DistinctBy(mark => mark.SessionTime)],
        Bills = Bills.Count > 0 ? Bills : earlier.Bills, Calls = [.. earlier.Calls, .. Calls], Smoothness = SmoothnessReport.Join(earlier.Smoothness, Smoothness),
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
