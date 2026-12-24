using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>A file that we have put into a setup folder.</summary>
public sealed class PlacedFile
{
    public string Name = "";
    /// <summary>See <see cref="Parcel.Print"/>. While the file still has it, it is ours and may be replaced or taken back.</summary>
    public string Print = "";
    /// <summary>The file it has taken the place of, kept in our own folder. Empty when there was none.</summary>
    public string Before = "";
}

/// <summary>Files that came together and went to the same place.</summary>
public sealed class PlacedBatch
{
    public long Id;
    public DateTimeOffset At;
    /// <summary>Id of the shop, empty when unknown.</summary>
    public string Shop = "";
    /// <summary>Name of the add-on that brought them, empty = the driver's own download.</summary>
    public string AddOn = "";
    public bool Lmu;
    /// <summary>The folder of the car in iRacing, in LMU the car as the file names it.</summary>
    public string Car = "";
    public string Track = "";
    /// <summary>Whole path of the folder. Never shown and never logged.</summary>
    public string Folder = "";
    public bool MadeFolder;
    public List<PlacedFile> Files = [];
    /// <summary>What was learned from the answer that brought them here, to be forgotten with them.</summary>
    public List<string> Learned = [];
}

/// <summary>Files that nobody could sort: they lie in our own folder until the driver has answered.</summary>
public sealed class WaitingBatch
{
    public long Id;
    public DateTimeOffset At;
    public string Shop = "";
    public string AddOn = "";
    /// <summary>What came together: the zip, or the shop.</summary>
    public string Bundle = "";
    public bool Lmu;
    /// <summary>Known already, else empty.</summary>
    public string Car = "";
    /// <summary>Code of the track when it is known already, else empty.</summary>
    public string Track = "";
    /// <summary>The cars and the tracks it can be, by folder and code. All when empty.</summary>
    public List<string> Cars = [], Tracks = [];
    /// <summary>The words that would name the car and the track, to be learned from the answer. Empty when it is not certain which they are.</summary>
    public string CarWord = "", TrackWord = "";
    /// <summary>Why an answer alone does not help, for the driver. Empty = it does.</summary>
    public string Missing = "";
    public List<string> Files = [];
}

/// <summary>What the driver has said about an add-on, and how it went.</summary>
public sealed class AddOnNote
{
    /// <summary>The print of all its files when he allowed it. One changed byte, and he is asked again.</summary>
    public string Allowed = "";
    /// <summary>When it was started the last time.</summary>
    public DateTimeOffset Started;
    /// <summary>It has ended well, or he has stopped it himself: nothing more to do in this week.</summary>
    public bool IsDone;
    /// <summary>What came out of it, one sentence for the driver.</summary>
    public string Result = "";
}

/// <summary>Does he want his downloads sorted?</summary>
public enum SortWish : byte { NotAsked, Yes, No }

/// <summary>Everything the app remembers about downloaded setups. It belongs to one Windows user: his downloads, his documents.</summary>
public sealed class SorterBook
{
    /// <summary>His own word, not one of the settings: those can be shared with other Windows users of this PC.</summary>
    public SortWish Wish;
    public List<PlacedBatch> Placed = [];
    public List<WaitingBatch> Waiting = [];
    /// <summary>Files in the downloads that have been dealt with, by name, with size and time. Null = never looked, then everything that is there now is old.</summary>
    public Dictionary<string, string>? Seen;
    /// <summary>The folder in which they were seen: another one is looked at for the first time.</summary>
    public string SeenIn = "";
    /// <summary>So many new setups he was told about while he has not decided yet.</summary>
    public int Offered;
    /// <summary>What a word means in the files of a shop: "gng:pcup" is a folder of a car, or the code of a track.</summary>
    public Dictionary<string, string> CarWords = [], TrackWords = [];
    /// <summary>Cars that iRacing has brought after this version of the app, folder and name.</summary>
    public Dictionary<string, string> NewCars = [];
    /// <summary>The race week about which he has been reminded.</summary>
    public DateOnly Reminded;
    /// <summary>By the name of its folder.</summary>
    public Dictionary<string, AddOnNote> AddOns = [];
    public long LastId;

    public static string PathIn(string folder) => Path.Combine(folder, "shops.json");

    public static SorterBook Load(string folder) => SafeFile.Read(PathIn(folder), bytes => JsonSerializer.Deserialize(bytes, SorterJson.Default.SorterBook)) ?? new SorterBook();

    public void Save(string folder) => SafeFile.Write(PathIn(folder), JsonSerializer.SerializeToUtf8Bytes(this, SorterJson.Default.SorterBook));
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(SorterBook))]
public sealed partial class SorterJson : JsonSerializerContext;
