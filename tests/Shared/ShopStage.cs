using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Tests;

/// <summary>
/// An invented Windows user with downloads, iRacing's and LMU's folders and a clock of his own. Everything lies in one folder
/// for tests: nobody's real documents and downloads are ever touched.
/// </summary>
internal sealed class ShopStage : TimeProvider, ISecretStore, IAddOnRunner, IDisposable
{
    public const string Vrs = "https://app.vrs.racing/", Go = "https://gosetups.gg/setups/iracing/", Unknown = "";

    /// <summary>Those that hold something come first in questions.</summary>
    private static readonly string[] Used = ["ferrari296gt3", "porsche992rgt3", "bmwm4gt3", "acuransxevo22gt3", "porsche9922cup", "lamborghinitemerariogt3"],
        Empty = ["porsche992cup", "bmwm4evogt4", "porsche911rgt3", "mercedesamgevogt3", "mercedesamggt3", "mclaren720sgt3", "stockcars toyotacamry2022", "lamborghinievogt3", "caterham caterham420r", "ferrari296challenge", "c8rvettegte", "fordmustanggt3", "dallarair18"];

    /// <param name="folder">An empty one, else one that goes away in the end.</param>
    public ShopStage(string? folder = null)
    {
        Root = folder ?? Directory.CreateTempSubdirectory("wsr-shops").FullName;
        foreach (var car in Used) Directory.CreateDirectory(Path.Combine(Setups, car, "MON"));
        foreach (var car in Empty) Directory.CreateDirectory(Path.Combine(Setups, car));
        foreach (var track in (string[])["Monza", "Lemans", "Circuit Of The Americas", "Silverstone", "Silverstone_International", "Silverstone_National", "Silverstonewec", "Daytonarc", "Showroom"]) Directory.CreateDirectory(Path.Combine(Lmu, track));
        Directory.CreateDirectory(Downloads);
        Settings = new ShopSettings { SortDownloads = true };
        Desk = Start();
        // What lay there before the app came is old.
        Pass(2);
    }

    public string Root { get; }
    public string Own => Path.Combine(Root, "own");
    public string Downloads => Path.Combine(Root, "Downloads");
    public string Setups => Path.Combine(Root, "Documents", "iRacing", "setups");
    public string Lmu => Path.Combine(Root, "UserData", "player", "Settings");
    public ShopSettings Settings { get; private set; }
    public ShopDesk Desk { get; private set; }
    public List<string> Told { get; } = [];
    public ShopView View => Desk.View;
    public bool Drives { get; set; }
    public bool GameRuns { get; set; }
    public IWorker Worker { get; init; } = RunAtOnce.Instance;

    /// <summary>The app is started once more: only what was written to the disk is known.</summary>
    public ShopDesk Start()
    {
        Directory.CreateDirectory(Own);
        var desk = new ShopDesk(Own, Setups, () => Lmu, Downloads, Worker, this, this, this) { Driven = () => ["Road America", "Autodromo Nazionale Monza"] };
        desk.Told += (title, text) => Told.Add($"{title}: {text}");
        desk.Apply(Settings);
        return Desk = desk;
    }

    /// <summary>The driver changes something on the page.</summary>
    public ShopStage Set(bool? sort = true, bool shortNames = false)
    {
        Desk.Apply(Settings = new ShopSettings { SortDownloads = sort, ShortNames = shortNames });
        return this;
    }

    // ---- time ----

    /// <summary>A Thursday.</summary>
    public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
    public override long GetTimestamp() => Now.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>So many seconds go by, and the app looks after everything once per second.</summary>
    public ShopStage Pass(double seconds = 8)
    {
        for (var i = 0; i < seconds; i++)
        {
            Now = Now.AddSeconds(1);
            Desk.Check(Drives, GameRuns);
        }
        return this;
    }

    // ---- files ----

    /// <summary>A setup of iRacing as far as anybody can read it: a head, values that say nothing, notes, and the mark of the shop behind it.</summary>
    /// <param name="seed">Another number is another setup.</param>
    /// <param name="mark">Another one with every download of the same setup.</param>
    public static byte[] Sto(int seed, int mark = 1, string notes = "")
    {
        const int values = 2240;
        var file = new byte[48 + values + (notes.Length * 2) + 2 + 80];
        new Random(seed).NextBytes(file.AsSpan(16, values + 32));
        new Random(mark).NextBytes(file.AsSpan(^80));
        BinaryPrimitives.WriteUInt32LittleEndian(file, 3);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 88));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), values);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), (uint)((notes.Length * 2) + 2));
        Encoding.Unicode.GetBytes(notes).CopyTo(file, 48 + values);
        return file;
    }

    public static byte[] Lap(string car, string track, bool isOptimal = false)
    {
        var file = BlapMaker.Write(BlapMaker.Lap(), car, track);
        if (isOptimal) "OLAP"u8.CopyTo(file);
        return file;
    }

    public static byte[] Svm(string car, int wing = 5) => Encoding.Latin1.GetBytes($"VehicleClassSetting=\"GT3 {car} WEC2025\"\r\nUpgradeSetting=(0,0,0,0)\r\n[GENERAL]\r\nNotes=\"\"\r\n[REARWING]\r\nRWSetting={wing}//P{wing}\r\n");

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        return bytes.ToArray();
    }

    /// <summary>The driver has clicked a download.</summary>
    /// <param name="page">The page he was on, as the browser notes it for Windows. Empty = none.</param>
    public ShopStage Download(string name, byte[] content, string page = Vrs)
    {
        var path = Path.Combine(Downloads, name);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, Now.UtcDateTime);
        if (page.Length > 0) File.WriteAllText($"{path}:Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl={page}\r\nHostUrl=https://files.example.com/x?token=secret\r\n");
        Desk.DownloadsChanged();
        return this;
    }

    /// <summary>What lies in the folders of the games now, "bmwm4gt3/MON/R1.sto", without empty folders.</summary>
    public IReadOnlyList<string> InPlace => [.. Files(Setups).Concat(Files(Lmu).Select(file => $"LMU/{file}")).Order(StringComparer.Ordinal)];

    private static IEnumerable<string> Files(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'));

    // ---- logins and add-ons ----

    public Dictionary<string, string> Secrets { get; } = [];
    public bool Has(string name) => Secrets.ContainsKey(name);
    public string? Read(string name) => Secrets.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        if (value is null) Secrets.Remove(name);
        else Secrets[name] = value;
    }

    /// <summary>What the invented add-on does: it gets its folder, its input and a way to write lines.</summary>
    public Func<string, string, Action<string>, CancellationToken, Task<AddOnEnd>> Program { get; set; } = (_, _, _, _) => Task.FromResult(new AddOnEnd(0));
    public int Starts { get; private set; }

    public Task<AddOnEnd> RunAsync(AddOn addOn, string work, byte[] input, Action<string> line, CancellationToken stop)
    {
        Starts++;
        return Program(work, Encoding.ASCII.GetString(input), line, stop);
    }

    /// <summary>Puts an add-on into its folder, as somebody does who got it from a friend.</summary>
    public ShopStage Install(string id, string json = """{ "interface": 1, "name": "Pit Lane Setups", "address": "https://example.com/setups", "start": "fetch.ps1", "login": true }""")
    {
        var folder = Directory.CreateDirectory(Path.Combine(Desk.AddOnFolder, id)).FullName;
        File.WriteAllText(Path.Combine(folder, "shop.json"), json);
        File.WriteAllText(Path.Combine(folder, "fetch.ps1"), "# invented");
        Desk.Look();
        return this;
    }

    public void Dispose()
    {
        Desk.Dispose();
        Directory.Delete(Root, recursive: true);
    }
}
