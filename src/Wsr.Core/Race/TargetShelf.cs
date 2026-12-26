using System.Text.Json.Serialization;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Race;

/// <summary>What the driver has added by hand: lap files wherever they lie, and the best lap out of a telemetry file for one car on one track.</summary>
/// <param name="Files">Only where they are. A lap that was bought is not copied.</param>
internal sealed record AddedFilesDocument(string[] Files) : KnowledgeDocument;

/// <param name="Name">Of the file it came from.</param>
/// <param name="IsOwn">He has driven it himself.</param>
internal sealed record AddedLapDocument(string Name, bool IsOwn, OwnLapDocument Lap) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(AddedFilesDocument))]
[JsonSerializable(typeof(AddedLapDocument))]
internal sealed partial class ShelfJson : JsonSerializerContext;

/// <summary>
/// Finds the laps to drive against, without being asked. As soon as the driver sits in a car on a track, and again every time he
/// gets into it, all lap files in iRacing's folders are looked at: those beside the setups of the car, those the game itself has
/// written, and what he has added by hand. Only the car and the track INSIDE a file count, never the name of a file or a folder:
/// these are given by services and by hand, and they are often wrong. In every game his own best lap is there too. The fastest one
/// counts, unless he has chosen another.
/// Files are only read, on the worker, and only here.
/// </summary>
public sealed class TargetShelf : ITargetLaps
{
    private const int MostFiles = 1000, InOneGo = 20, Deepest = 8, LargestFile = 4 << 20;
    /// <summary>Laps out of files that stay in memory: that of the driver, that of the coach, and those of the car before.</summary>
    private const int MostLoaded = 4;
    /// <summary>Seconds: a file that is just being written is looked at again after some of them, until nobody has written on for so long.</summary>
    private const double Again = 5, Writing = 120;
    private static readonly KnowledgeKey FilesKey = new("added-laps", Sim.IRacing);
    private readonly IKnowledge _knowledge;
    private readonly ICarLibrary _cars;
    private readonly IWorker _worker;
    private readonly string _folder;

    /// <param name="folder">See <see cref="IRacingFolder.Place"/>.</param>
    public TargetShelf(IKnowledge knowledge, ICarLibrary cars, IWorker worker, string folder) => (_knowledge, _cars, _worker, _folder) = (knowledge, cars, worker, folder);

    /// <summary>One car on one track, and who drives it.</summary>
    /// <param name="Path">The game's own name of the track, see <see cref="TrackInfo.Path"/>.</param>
    /// <param name="DriverId">Only compared, never kept.</param>
    private sealed record Seat(Sim Sim, string Car, string Track, string Path, string TrackName, long DriverId);

    /// <summary>A lap that fits.</summary>
    /// <param name="File">Null when the lap is here already.</param>
    private sealed record Fit(TargetChoice Choice, string? File, DateTime Written, TargetLap? Lap);

    /// <summary>What a search has found.</summary>
    /// <param name="Hint">Why nothing fits although there are files, or what else is wrong. Empty = nothing to say.</param>
    /// <param name="IsUnfinished">Somebody is just writing a file.</param>
    private sealed record Found(Seat Seat, IReadOnlyList<Fit> Laps, string Hint, bool IsUnfinished);

    /// <summary>A file that was opened, and what came out of it.</summary>
    private sealed record Loaded(string File, DateTime Written, TargetLap? Lap);

    private sealed record Shown(IReadOnlyList<TargetChoice> Fitting, TargetChoice? Now);

    // ---- race thread ----
    private RaceInfo? _info;
    private int _epoch = -1;
    private bool _sat;
    private double _lookAt = double.PositiveInfinity;
    /// <summary>Files that look like laps and hold none.</summary>
    // private readonly HashSet<(string File, DateTime Written)> _broken = [];  // 261226-134130 CLA
    private readonly HashSet<(string File, DateTime Written)> _broken = [], _reading = [];  // 261226-134130 CLA
    // private (Found? Found, Loaded? Loaded, string Setting, TargetLap? Own, int Epoch) _decided;  // 261226-134130 CLA
    private (Found? Found, Loaded[] Loaded, string Setting, TargetLap? Own, bool IsAsked, int Epoch) _decided;  // 261226-134130 CLA

    // ---- worker ----
    private readonly Dictionary<string, (long Length, DateTime Written, BlapFile.Head? Head)> _heads = [];

    // ---- everybody ----
    private volatile Seat? _seat;
    private volatile Found? _found;
    private readonly Lock _gate = new();
    // private volatile Loaded? _loaded;  // 261226-134130 CLA
    private volatile Loaded[] _loaded = [];  // 261226-134130 CLA
    private volatile Shown _shown = new([], null);
    private volatile string _added = "";

    /// <summary>The driver has added a file and it fits: whoever keeps the settings writes this id into <see cref="TargetSettings.Lap"/>. On the worker.</summary>
    public Action<string>? Choose { get; set; }

    public IReadOnlyList<TargetChoice> Fitting => _shown.Fitting;
    public TargetChoice? Now => _shown.Now;
    public string Problem => _added.Length > 0 ? _added : _found is { } found && found.Seat == _seat ? found.Hint : "";

    public void Look()
    {
        _added = "";
        if (_seat is { } seat) Search(seat);
    }

    // ---- race thread ----

    /// <summary>After every frame. An ordinary one costs a few comparisons.</summary>
    public void Follow(RaceState race)
    {
        if (!ReferenceEquals(race.Info, _info) || race.Epoch != _epoch) SitDown(race);
        if (_seat is not { } seat) return;
        var sits = race.Frame.Player.Driving;
        if (sits && !_sat) _lookAt = race.Now;
        _sat = sits;
        // Whoever drives without a target is left in peace until he wants one, looks at the page, or has an overlay that shows a lap by its name.
        // if (race.Now >= _lookAt && race.Settings.Target.Lap != TargetSettings.None)  // 261226-134130 CLA
        if (race.Now >= _lookAt && (race.Settings.Target.Lap != TargetSettings.None || race.Target.IsAsked))  // 261226-134130 CLA
        {
            _lookAt = double.PositiveInfinity;
            Search(seat);
        }
        // var now = (_found, _loaded, race.Settings.Target.Lap, race.Target.Own, race.Epoch);  // 261226-134130 CLA
        var now = (_found, _loaded, race.Settings.Target.Lap, race.Target.Own, race.Target.IsAsked, race.Epoch);  // 261226-134130 CLA
        if (now == _decided) return;
        if (!ReferenceEquals(now._found, _decided.Found))
        {
            // What could not be read the last time gets another chance.
            if (now._found is { IsUnfinished: true }) _lookAt = race.Now + Again;
            _broken.Clear();
            // if (now._loaded is { Lap: null }) now._loaded = _loaded = null;  // 261226-134130 CLA
            // removed  261226-134130 CLA
            _reading.Clear();
            now._loaded = Keep(null);
        }
        _decided = now;
        Decide(race, seat);
    }

    private void SitDown(RaceState race)
    {
        var info = race.Info;
        if (race.Me < 0 || info.Track.Key.Length == 0 || info.PlayerCar.Path.Length == 0) return;
        var seat = new Seat(info.Sim, Plain(info.PlayerCar.Path), info.Track.Key, Plain(info.Track.Path), info.Track.Name, info.Driver(race.Me)?.DriverId ?? 0);
        var isNew = seat != _seat || race.Epoch != _epoch;
        (_info, _epoch) = (info, race.Epoch);
        if (!isNew) return;
        if (seat != _seat) (_seat, _added) = (seat, "");
        _lookAt = race.Now;
    }

    /// <summary>Takes the lap that he has chosen, or the fastest one.</summary>
    private void Decide(RaceState race, Seat seat)
    {
        var fits = _found is { } found && found.Seat == seat ? found.Laps.ToList() : [];
        foreach (var loaded in _loaded)
        {
            _reading.Remove((loaded.File, loaded.Written));
        // if (_loaded is { Lap: null } broken) _broken.Add((broken.File, broken.Written));  // 261226-134130 CLA
            if (loaded.Lap is null) _broken.Add((loaded.File, loaded.Written));  // 261226-134130 CLA
        }
        fits.RemoveAll(fit => fit.File is { } file && _broken.Contains((file, fit.Written)));
        // Of his own best laps there is only one: that of the game, or that of today, which the game writes down much later.
        if (race.Target.Own is { } own) fits.Add(new Fit(new TargetChoice("", TargetSource.OwnBest, "", "", own.Time, own.Build, Bought: false), null, default, own));
        var best = fits.Where(fit => fit.Choice.Source == TargetSource.OwnBest).OrderBy(IsOld).ThenBy(fit => fit.Choice.Time).FirstOrDefault();
        fits.RemoveAll(fit => fit.Choice.Source == TargetSource.OwnBest && fit != best);
        for (var i = 0; i < fits.Count; i++)
            if (fits[i] == best) fits[i] = best = best with { Choice = best.Choice with { Id = $"own {seat.Track} {seat.Car}" } };
        fits.Sort((one, other) => (IsOld(one), one.Choice.Time).CompareTo((IsOld(other), other.Choice.Time)));
        var setting = race.Settings.Target.Lap;
        var now = setting == TargetSettings.None ? null : fits.Find(fit => fit.Choice.Id == setting) ?? fits.FirstOrDefault();
        _shown = new Shown([.. fits.Select(fit => fit.Choice)], now?.Choice);
        var target = LapOf(now, seat);
        // While a file is being read he goes on against the lap of before.
        // if (now is null || now.Lap is not null) race.Target.Choose(now?.Lap);  // 261226-134130 CLA
        if (now is null || target is not null) race.Target.Choose(target);  // 261226-134130 CLA
        // else if (_loaded is { } loaded && loaded.File == now.File && loaded.Written == now.Written) race.Target.Choose(loaded.Lap);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // else _worker.Run(() => _loaded = new Loaded(now.File!, now.Written, Load(now.File!, seat)));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        if (race.Target.IsAsked) race.Target.Name(LapOf(best, seat), LapOf(now is { Choice.Source: not TargetSource.OwnBest } ? now : fits.Find(fit => fit.Choice.Source != TargetSource.OwnBest), seat));

        // In another season the car is another one. An old lap of his own may be out of reach today: it counts when there is nothing else.
        bool IsOld(Fit fit) => fit.Choice is { Source: TargetSource.OwnBest, Build: { } day } && GameUpdate.IsLater(seat.Sim, race.Info.GameBuild, $"{day:yyyy.MM.dd}");
    }

    /// <summary>The lap itself. Null while its file is still being read; when that is done everything is decided anew.</summary>
    private TargetLap? LapOf(Fit? fit, Seat seat)
    {
        if (fit is not { Lap: null, File: { } file }) return fit?.Lap;
        if (Array.Find(_loaded, one => one.File == file && one.Written == fit.Written) is { } ready) return ready.Lap;
        if (_reading.Add((file, fit.Written))) _worker.Run(() => Keep(new Loaded(file, fit.Written, Load(file, seat))));
        return null;
    }

    /// <summary>What was read, on the worker. Null = files that hold no lap are forgotten, so that they get another chance.</summary>
    private Loaded[] Keep(Loaded? fresh)
    {
        lock (_gate) return _loaded = fresh is null ? [.. _loaded.Where(static one => one.Lap is not null)] : [.. _loaded.Where(one => one.File != fresh.File).TakeLast(MostLoaded - 1), fresh];
    }

    // ---- worker ----

    private static TargetLap? Load(string file, Seat seat)
    {
        try
        {
            return new FileInfo(file).Length <= LargestFile && BlapFile.Read(File.ReadAllBytes(file), seat.DriverId) is var (_, lap) ? lap : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Note(error);
            return null;
        }
    }

    /// <summary>Services put the number of a person into the name of a lap file, and what Windows says about a file holds its name: only the kind of the error goes into the log.</summary>
    private static void Note(Exception error) => Log.Error("lap file", new IOException(error.GetType().Name));

    /// <summary>One look through the folders. Some files at a time, so that other work gets in between.</summary>
    private sealed class Round(Seat seat, List<FileInfo> files)
    {
        public Seat Seat => seat;
        public List<FileInfo> Files => files;
        public int Next;
        public readonly List<Fit> Fits = [];
        /// <summary>Laps in the folder of the car that do not fit, and the first folder on the way to them: from somewhere else, or with another car.</summary>
        public readonly List<(string Folder, string Track)> Others = [];
        public readonly List<(string Folder, string Car)> Strangers = [];
        public int InCloud, Broken;
        public bool IsUnfinished;
    }

    private void Search(Seat seat) => _worker.Run(() => GoOn(new Round(seat, seat.Sim == Sim.IRacing ? FilesFor(seat) : [])));

    private void GoOn(Round round)
    {
        for (var i = 0; i < InOneGo && round.Next < round.Files.Count; i++) Look(round, round.Files[round.Next++]);
        if (round.Next < round.Files.Count) _worker.Run(() => GoOn(round));
        else _found = new Found(round.Seat, [.. round.Fits, .. AddedTo(round.Seat)], HintOf(round), round.IsUnfinished);
    }

    private List<FileInfo> FilesFor(Seat seat)
    {
        var files = new List<FileInfo>();
        foreach (var place in (ReadOnlySpan<string>)[Path.Combine(_folder, "setups", seat.Car), Path.Combine(_folder, "lapfiles", seat.Path)])
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = Deepest, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 };
                if (Directory.Exists(place)) files.AddRange(new DirectoryInfo(place).EnumerateFiles("*.blap", options).Take(MostFiles));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Note(error);
            }
        }
        foreach (var added in _knowledge.Load(FilesKey, ShelfJson.Default.AddedFilesDocument)?.Files ?? [])
            if (File.Exists(added) && files.TrueForAll(file => !IsSame(file.FullName, added))) files.Add(new FileInfo(added));
        return files;
    }

    private void Look(Round round, FileInfo file)
    {
        if (!CloudFile.IsHere(file))
        {
            round.InCloud++;
            return;
        }
        if (HeadOf(file) is not { } head)
        {
            round.IsUnfinished |= (DateTime.UtcNow - file.LastWriteTimeUtc).Duration() < TimeSpan.FromSeconds(Writing);
            round.Broken++;
            return;
        }
        var (isOwn, isCar) = (head.DriverId == round.Seat.DriverId, IsSame(head.Car, round.Seat.Car));
        if (isCar && IsSame(head.Track, round.Seat.Path))
        {
            // Whoever has copied a file into the right folder has two of it, and it is still one lap.
            var fit = new TargetChoice(IdOf(head), isOwn ? TargetSource.OwnBest : TargetSource.LapFile, head.Driver, file.Name, head.Time, head.Build, !isOwn);
            if (!round.Fits.Exists(other => other.Choice.Id == fit.Id)) round.Fits.Add(new Fit(fit, file.FullName, file.LastWriteTimeUtc, null));
        }
        else if (Path.GetRelativePath(Path.Combine(_folder, "setups", round.Seat.Car), file.FullName) is var way && !way.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(way))
        {
            var folder = Path.GetDirectoryName(way) is { Length: > 0 } folders ? folders.Split('/', '\\')[0] : "";
            if (isCar) round.Others.Add((folder, head.Track));
            else round.Strangers.Add((folder, head.Car));
        }
    }

    private static bool IsSame(string name, string other) => name.Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Some names are two folders in one another; most texts of the game have a space there.</summary>
    private static string Plain(string path) => path.Replace('\\', ' ');

    /// <summary>It goes into the settings: no name of a person or a folder is in it. The lap keeps it when the file moves.</summary>
    private static string IdOf(BlapFile.Head head) => $"file {StableHash.Of(0, $"{head.Car}|{head.Track}|{head.Build:yyyyMMdd}|{head.Time:F3}".ToLowerInvariant()):x}";

    /// <summary>What stands at the top of the file, remembered until the file changes. Null when it is not whole, or when somebody else holds it at this moment.</summary>
    private BlapFile.Head? HeadOf(FileInfo file)
    {
        try
        {
            if (_heads.TryGetValue(file.FullName, out var known) && known.Length == file.Length && known.Written == file.LastWriteTimeUtc) return known.Head;
            var start = new byte[BlapFile.SureBytes];
            // Whoever writes it may go on.
            using var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var read = RandomAccess.Read(handle, start, 0);
            var head = BlapFile.LengthOf(start.AsSpan(0, read)) == RandomAccess.GetLength(handle) ? BlapFile.ReadHead(start.AsSpan(0, read)) : null;
            _heads[file.FullName] = (file.Length, file.LastWriteTimeUtc, head);
            return head;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Note(error);
            return null;
        }
    }

    /// <summary>One sentence about what lies there and does not help, the most useful one.</summary>
    private static string HintOf(Round round)
    {
        if (round.Fits.Exists(fit => fit.Choice.Bought)) return "";
        var here = SetupTracks.In(round.Seat.Path) ?? SetupTracks.In(round.Seat.TrackName);
        foreach (var (folder, track) in round.Others)
        {
            // He has put it into the folder of this track, but it is from another one.
            if (here is null || SetupTracks.OfFolder(folder) != here || SetupTracks.In(track) == here) continue;
            return $"Your folder {folder} ({here.Name}) holds a lap file, but it is from {NameOf(track)}.{(SetupTracks.In(track) is { } right ? $" It belongs in {right.Code}." : "")}";
        }
        foreach (var (_, track) in round.Others)
            if (here is not null && SetupTracks.In(track) == here) return $"There is a lap file for {here.Name}, but for another layout ({track[(track.IndexOf(' ') + 1)..]}).";
        if (round.Others is [var (only, from)]) return $"1 lap file for this car, but it is from {NameOf(from)}{(only.Length > 0 ? $" (folder {only})" : "")}.";
        if (round.Others.Count > 1) return $"{round.Others.Count} lap files for this car, but none from {here?.Name ?? round.Seat.TrackName}.";
        if (round.Strangers is [var (place, car)]) return $"1 lap file in {(place.Length > 0 ? $"the folder {place}" : "the folder of this car")} was driven with another car, the {SetupCars.NameOf(car)}.";
        if (round.Strangers.Count > 1) return $"{round.Strangers.Count} lap files in the folder of this car were driven with other cars.";
        if (round.InCloud > 0) return $"{Format.Count(round.InCloud, "lap file")} {(round.InCloud == 1 ? "lies" : "lie")} only in the cloud. Click on the file in Windows and choose \"Always keep on this device\".";
        return round.Broken == 0 ? "" : round.IsUnfinished ? "A lap file is just being written." : $"{Format.Count(round.Broken, "lap file")} for this car cannot be read. Perhaps the download broke off.";

        static string NameOf(string track) => SetupTracks.In(track)?.Name ?? track;
    }

    // ---- added by hand ----

    private static KnowledgeKey LapKey(Sim sim, string track, string car) => new("added-lap", sim, track, car);

    private static string TelemetryId(Seat seat) => $"telemetry {seat.Track} {seat.Car}";

    private IEnumerable<Fit> AddedTo(Seat seat)
    {
        if (_knowledge.Load(LapKey(seat.Sim, seat.Track, seat.Car), ShelfJson.Default.AddedLapDocument) is not { Lap: { } packed } added || packed.Unpack(TargetSource.Telemetry, !added.IsOwn) is not { } lap) return [];
        return [new Fit(new TargetChoice(TelemetryId(seat), lap.Source, "", added.Name, lap.Time, lap.Build, lap.Bought), null, default, lap)];
    }

    public void Add(string file) => _worker.Run(() =>
    {
        var seat = _seat;
        var (id, words) = Path.GetExtension(file).ToLowerInvariant() switch { ".blap" => AddFile(file, seat), ".ibt" => AddTelemetry(file, seat), _ => ("", "Only lap files (.blap) and telemetry files of iRacing (.ibt) can be read.") };
        _added = words;
        if (seat is null || id.Length == 0) return;
        Search(seat);
        Choose?.Invoke(id);
    });

    /// <returns>The id when it fits, and a sentence when there is something to say.</returns>
    private (string Id, string Words) AddFile(string file, Seat? seat)
    {
        var info = new FileInfo(file);
        if (!info.Exists || HeadOf(info) is not { } head) return ("", "This lap file cannot be read. Perhaps the download broke off.");
        var known = _knowledge.Load(FilesKey, ShelfJson.Default.AddedFilesDocument)?.Files ?? [];
        if (!known.Contains(file)) _knowledge.Save(FilesKey, new AddedFilesDocument([.. known.TakeLast(MostFiles / 10), file]), ShelfJson.Default.AddedFilesDocument);
        return seat is not null && IsSame(head.Car, seat.Car) && IsSame(head.Track, seat.Path) ? (IdOf(head), "") : ("", Later(head.Car, SetupTracks.In(head.Track)?.Name ?? head.Track));
    }

    private (string Id, string Words) AddTelemetry(string file, Seat? seat)
    {
        if (IbtFiles.BestLapOf(file, _cars) is not var (info, driver, lap)) return ("", "There is no clean lap in this file.");
        var seen = new Seat(info.Sim, Plain(info.PlayerCar.Path), info.Track.Key, "", info.Track.Name, driver);
        var added = new AddedLapDocument(Path.GetFileName(file), seat is not null && driver == seat.DriverId, OwnLapDocument.Pack(lap) with { GameBuild = info.GameBuild }) { GameBuild = info.GameBuild };
        _knowledge.Save(LapKey(seen.Sim, seen.Track, seen.Car), added, ShelfJson.Default.AddedLapDocument);
        return seat is not null && (seen.Car, seen.Track) == (seat.Car, seat.Track) ? (TelemetryId(seat), "") : ("", Later(seen.Car, seen.TrackName));
    }

    private static string Later(string car, string track) => $"This lap is from {track} with the {SetupCars.NameOf(car)}. It is there when you drive that car on that track.";
}
