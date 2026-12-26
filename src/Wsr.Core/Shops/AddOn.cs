using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>
/// A program that somebody else has written and that fetches setups: a folder with "shop.json" and its files. See
/// docs/SHOPS.md. It is not part of the app and can do everything the driver can do on this PC.
/// </summary>
public sealed record AddOn
{
    /// <summary>Version of what an add-on and the app say to each other.</summary>
    public const int Interface = 1;
    public const string FileName = "shop.json", NotesName = "files.json";
    /// <summary>The folder with all of them, in the one of this Windows user.</summary>
    public const string Home = "shops";
    private const int MostFiles = 20_000, MostMinutes = 60, LongestText = 120;
    private const long MostBytes = 1L << 30;

    /// <summary>The name of its folder.</summary>
    public string Id { get; init; } = "";
    public string Folder { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Web page of the shop.</summary>
    public string Address { get; init; } = "";
    /// <summary>The file that is started, a path inside the folder.</summary>
    public string Start { get; init; } = "";
    public bool NeedsLogin { get; init; }
    public DayOfWeek Day { get; init; } = DayOfWeek.Tuesday;
    public int Hour { get; init; } = 9;
    /// <summary>It is stopped after this time.</summary>
    public int Minutes { get; init; } = 10;
    public int Files { get; init; }
    /// <summary>One number for all its files: with one changed byte it is another one.</summary>
    public string Print { get; init; } = "";
    /// <summary>Why it cannot be used, for the driver or for whoever writes it. Empty = it can.</summary>
    public string Problem { get; init; } = "";

    /// <summary>What the login at this shop is called among his secrets.</summary>
    public static (string Name, string Password) SecretsOf(string id) => ($"{Secret}{id}:name", $"{Secret}{id}:password");

    /// <summary>With this the names of all such secrets begin.</summary>
    public const string Secret = "shop:";

    /// <summary>"fetch.ps1 with PowerShell".</summary>
    public string How => Runs == "Windows" ? Start : $"{Start} with {Runs}";

    /// <summary>What it is started with, by the ending of the file.</summary>
    public string Runs => Path.GetExtension(Start).ToLowerInvariant() switch { ".ps1" => "PowerShell", ".py" => "Python", ".js" or ".mjs" or ".cjs" => "Node", ".exe" => "Windows", _ => "" };

    /// <summary>Never throws: what is wrong stands in <see cref="Problem"/>. Reads every file of the folder.</summary>
    public static AddOn Read(string folder)
    {
        var addOn = new AddOn { Id = Path.GetFileName(folder), Folder = folder, Name = Path.GetFileName(folder) };
        try
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return addOn with { Problem = $"There is no {FileName} in this folder." };
            using var json = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            addOn = addOn.With(json.RootElement);
            return addOn.Problem.Length > 0 ? addOn : addOn.WithPrint();
        }
        catch (JsonException error)
        {
            return addOn with { Problem = $"{FileName} has a mistake near line {error.LineNumber + 1}." };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return addOn with { Problem = "Its files cannot be read." };
        }
    }

    private AddOn With(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) return this with { Problem = $"{FileName} must begin with {{ and end with }}." };
        if (Number("interface") is not Interface) return this with { Problem = $"{FileName} needs \"interface\": {Interface}. Another number is for another version of wesimracers." };
        var addOn = this with { Name = Clean(Text("name")) is { Length: > 0 } name ? name : Id, Address = Clean(Text("address"), LongestText), Start = Clean(Text("start"), LongestText), NeedsLogin = json.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.True };
        // "https://vrs.racing@example.com" is not the page of VRS.
        if (!Uri.TryCreate(addOn.Address, UriKind.Absolute, out var address) || address.Scheme is not "https" || address.UserInfo.Length > 0) return addOn with { Problem = "\"address\" must be the web page of the shop, beginning with https://." };
        // The driver reads this name before he allows it. And what stands behind a colon is hidden in another file, where no check would find it.
        if (addOn.Start != Text("start") || !addOn.Start.All(letter => char.IsLetterOrDigit(letter) || " -_.()/\\".Contains(letter))) return addOn with { Problem = "\"start\" must be a plain file name: letters, digits, spaces and - _ . ( )." };
        if (addOn.Runs.Length == 0) return addOn with { Problem = "\"start\" must name a file that ends with .ps1, .py, .js, .mjs or .exe." };
        var start = Path.GetFullPath(Path.Combine(Folder, addOn.Start));
        if (Path.IsPathRooted(addOn.Start) || !start.StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(start)) return addOn with { Problem = "The file named in \"start\" is not in this folder." };
        if (json.TryGetProperty("day", out _))
        {
            if (!Enum.TryParse<DayOfWeek>(Text("day"), ignoreCase: true, out var day) || Text("day").Any(char.IsAsciiDigit)) return addOn with { Problem = "\"day\" must be a day of the week in English, \"Tuesday\"." };
            addOn = addOn with { Day = day };
        }
        return addOn with { Hour = Math.Clamp(Number("hour") ?? addOn.Hour, 0, 23), Minutes = Math.Clamp(Number("minutes") ?? addOn.Minutes, 1, MostMinutes) };

        string Text(string name) => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";

        int? Number(string name) => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var whole) ? whole : null;
    }

    /// <summary>What somebody else has written, for one line of ours.</summary>
    internal static string Clean(string text, int longest = 40) => (Parcel.Visible(text) is var line && line.Length > longest ? line[..longest] : line).Trim();

    private AddOn WithPrint()
    {
        var files = new DirectoryInfo(Folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }).Take(MostFiles + 1).ToList();
        // Something behind a link could change without the folder changing.
        if (files.Exists(file => file.LinkTarget is not null) || new DirectoryInfo(Folder).EnumerateDirectories("*", SearchOption.AllDirectories).Any(inner => inner.LinkTarget is not null)) return this with { Problem = "There is a link to another place in its folder. Put the files themselves there." };
        if (files.Count > MostFiles || files.Sum(file => file.Length) > MostBytes) return this with { Problem = "Its folder is too large to be checked before every start." };
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> one = stackalloc byte[SHA256.HashSizeInBytes];
        foreach (var file in files.OrderBy(file => file.FullName, StringComparer.Ordinal))
        {
            using var content = file.OpenRead();
            SHA256.HashData(content, one);
            // The length of the name keeps two files apart from one with a longer name.
            var name = Encoding.UTF8.GetBytes(Path.GetRelativePath(Folder, file.FullName).Replace('\\', '/'));
            all.AppendData(BitConverter.GetBytes(name.Length));
            all.AppendData(name);
            all.AppendData(one);
        }
        return this with { Files = files.Count, Print = Convert.ToHexStringLower(all.GetHashAndReset()) };
    }

    /// <summary>The last moment at which it should have been started, by the clock of this PC.</summary>
    public static DateTimeOffset LastDue(DayOfWeek day, int hour, DateTimeOffset now)
    {
        var due = new DateTimeOffset(now.Date.AddDays(-(((int)now.DayOfWeek - (int)day + 7) % 7)).AddHours(hour), now.Offset);
        return due > now ? due.AddDays(-7) : due;
    }

    // ---- what is said to it and what it answers ----

    /// <summary>
    /// The one text that it gets, through its standard input and nowhere else: other programs can read command lines, files and
    /// the environment. Letters beyond ASCII are written as numbers, because Windows PowerShell reads everything else wrongly.
    /// </summary>
    /// <param name="work">An empty folder for its files.</param>
    /// <param name="cars">Folder and name of the cars he has setups of.</param>
    public static byte[] Input(DateOnly week, string work, IEnumerable<(string Folder, string Name)> cars, IEnumerable<SetupTrack> tracks, (string Name, string Password)? login)
    {
        var text = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(text);
        json.WriteStartObject();
        json.WriteNumber("interface", Interface);
        json.WriteStartObject("week");
        json.WriteString("from", week.ToString("yyyy-MM-dd"));
        json.WriteString("until", week.AddDays(6).ToString("yyyy-MM-dd"));
        json.WriteEndObject();
        json.WriteString("folder", work);
        json.WriteStartArray("cars");
        foreach (var (folder, name) in cars) Pair("folder", folder, name);
        json.WriteEndArray();
        json.WriteStartArray("tracks");
        foreach (var track in tracks) Pair("code", track.Code, track.Name);
        json.WriteEndArray();
        if (login is var (user, password))
        {
            json.WriteStartObject("login");
            json.WriteString("name", user);
            json.WriteString("password", password);
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.Flush();
        return text.WrittenSpan.ToArray();

        void Pair(string key, string value, string name)
        {
            json.WriteStartObject();
            json.WriteString(key, value);
            json.WriteString("name", name);
            json.WriteEndObject();
        }
    }

    /// <summary>What it has left in its folder. Its files go the same way as downloads and are trusted as little.</summary>
    /// <param name="isCut">It has brought more than could be read.</param>
    internal static List<Parcel> Results(string work, string id, string address, out bool isCut)
    {
        const int deepest = 4;
        var shop = SetupShops.OfAddress(address);
        var told = ReadNotes(Path.Combine(work, NotesName));
        var parcels = new List<Parcel>();
        isCut = false;
        if (!Directory.Exists(work)) return parcels;
        foreach (var file in new DirectoryInfo(work).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = deepest, AttributesToSkip = FileAttributes.ReparsePoint }).Where(file => Parcel.IsWanted(file.Name) || Parcel.IsZip(file.Name)))
        {
            if (parcels.Count >= Parcel.MostFiles || parcels.Sum(parcel => (long)parcel.Content.Length) > Parcel.LargestSum)
            {
                isCut = true;
                break;
            }
            var way = Path.GetRelativePath(work, file.FullName).Split('/', '\\');
            var note = told.GetValueOrDefault(string.Join('/', way).ToLowerInvariant());
            if (Parcel.IsZip(file.Name))
            {
                using var zip = file.OpenRead();
                parcels.AddRange(DownloadBox.Unpack(zip, Path.GetFileNameWithoutExtension(note?.Name is { Length: > 0 } called ? called : file.Name), shop, out var isPart).Select(parcel => parcel with { Car = note?.Car ?? "", Track = note?.Track ?? "" }));
                isCut |= isPart;
                continue;
            }
            if (SetupPlaces.Read(file.FullName) is not { } content) continue;
            var name = Parcel.CleanName(note?.Name is { Length: > 0 } better && Parcel.IsWanted(better) ? better : file.Name, fromBrowser: false);
            if (name.Length == 0 || !name.EndsWith(file.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            // What lies in one of its folders belongs together.
            parcels.Add(new Parcel(name, content, [.. way[..^1].Reverse()], shop, way.Length > 1 ? $"{id} {string.Join('/', way[..^1])}" : "", file.LastWriteTimeUtc) { Car = note?.Car ?? "", Track = note?.Track ?? "", Told = note?.Setup });
        }
        return parcels;
    }

    private sealed record Note(string Car, string Track, string Name, SetupName? Setup);

    /// <summary>What it knows about its files, by their names. Nonsense in it is left out.</summary>
    private static Dictionary<string, Note> ReadNotes(string path)
    {
        var notes = new Dictionary<string, Note>();
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > Parcel.LargestFile) return notes;
            // As text, because PowerShell writes it in several ways.
            using var json = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            // And a list with one entry it writes without the brackets.
            foreach (var entry in json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray() : (IEnumerable<JsonElement>)[json.RootElement])
                if (entry.ValueKind == JsonValueKind.Object && Text(entry, "file") is { Length: > 0 } file) notes[file.Replace('\\', '/').ToLowerInvariant()] = new Note(Text(entry, "car"), Text(entry, "track"), Text(entry, "name"), SetupIn(entry));
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{NotesName} of an add-on cannot be read: {(error is JsonException { LineNumber: { } line } ? $"mistake near line {line + 1}" : error.GetType().Name)}");
        }
        return notes;

        static string Text(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? Clean(value.GetString()!, LongestText) : "";

        static bool Yes(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

        static float Number(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number) ? number : float.NaN;

        static SetupName? SetupIn(JsonElement entry)
        {
            var weather = entry.TryGetProperty("weather", out var w) && w.ValueKind == JsonValueKind.Object ? SetupWeather.Of(Number(w, "airF"), Text(w, "sky"), Number(w, "humidity"), Text(w, "wind"), Number(w, "windMph")) : null;
            var kind = Text(entry, "kind").ToLowerInvariant() switch { "qualifying" => SetupKind.Qualifying, "race" => SetupKind.Race, "endurance" => SetupKind.Endurance, _ => SetupKind.Unknown };
            return kind == SetupKind.Unknown ? null : new SetupName { Kind = kind, Wet = Yes(entry, "wet"), Safe = Yes(entry, "safe"), Fixed = Yes(entry, "fixed"), Weather = weather };
        }
    }
}
