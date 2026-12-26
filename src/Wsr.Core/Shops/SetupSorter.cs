using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>What has become of files that came together.</summary>
/// <param name="Placed">In place now.</param>
/// <param name="AlreadyThere">The same setups lay there before.</param>
/// <param name="Asked">They wait: for the driver's answer, or for a folder that the game makes.</param>
/// <param name="Damaged">Files that are no setups, or that broke off.</param>
/// <param name="Failed">Windows did not allow something: worth another try later.</param>
internal sealed record SortResult(IReadOnlyList<PlacedBatch> Placed, int AlreadyThere, int Asked, int Damaged, bool Failed)
{
    public static readonly SortResult Nothing = new([], 0, 0, 0, false);
    /// <summary>Another setup of the same kind and week has its short name already. They stay in the downloads.</summary>
    public int Taken { get; init; }
}

/// <summary>
/// Puts setups and lap files into the folder of their car and track. Where a file belongs is read out of the file itself, the
/// folders around it, its name and what came with it. When that is not certain nobody guesses: it waits until the driver has
/// said it. Files are only ever added: none that is there is overwritten or deleted, and everything can be taken back. Belongs
/// to the worker.
/// </summary>
/// <param name="store">Our own folder for files that wait.</param>
internal sealed class SetupSorter(SorterBook book, SetupPlaces places, string store, TimeProvider time)
{
    /// <summary>Downloads that follow one another so quickly are one visit to a shop.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(60);
    /// <summary>In the list of what was put in place.</summary>
    private const int MostEntries = 200;

    /// <summary>Names in the driver's own short way instead of those of the shop.</summary>
    public bool ShortNames { get; set; }
    public bool WithoutNotes { get; set; }

    private DateTimeOffset Now => time.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    /// <summary>A file with everything that is known about it.</summary>
    private sealed record Item(Parcel Parcel, string Shop)
    {
        /// <summary>Folder in iRacing, in LMU what the file says. Empty = unknown.</summary>
        public string Car { get; init; } = "";
        public SetupTrack? Track { get; init; }
        /// <summary>What it can be, when the name leaves several open.</summary>
        public IReadOnlyList<string> Cars { get; init; } = [];
        public IReadOnlyList<SetupTrack> Tracks { get; init; } = [];
        /// <summary>Words that would name car and track, to be learned from the answer.</summary>
        public string CarWord { get; init; } = "";
        public string TrackWord { get; init; } = "";
        public SetupName Setup { get; init; } = new();
        /// <summary>Races and words nobody knows in its name.</summary>
        public IReadOnlyList<string> Beside { get; init; } = [];
        public bool IsClear => Track is not null && Car.Length > 0;

        /// <summary>What it says itself allows this car and this track.</summary>
        public bool Fits(string car, SetupTrack track) => (Car.Length == 0 ? Cars.Count == 0 || Cars.Contains(car) : Car == car) && (Track is null ? Tracks.Count == 0 || Tracks.Contains(track) : Track == track);
    }

    /// <param name="addOn">Who has brought them, empty = the driver's own downloads.</param>
    public SortResult Sort(IReadOnlyList<Parcel> parcels, string addOn = "")
    {
        var (damaged, items) = (0, new List<Item>());
        foreach (var parcel in parcels.Where(parcel => parcel.IsLmu ? places.HasLmu : places.HasIRacing))
        {
            if (parcel.Inside() is var (car, track)) items.Add(Understand(parcel, car, track));
            else damaged++;
        }
        items = [.. items.Select(item => item.IsClear ? item : FromNeighbours(item, items))];
        var (result, homeless) = PutAll(items.Where(item => item.IsClear), addOn);
        var (open, asked) = (items.Where(item => !item.IsClear).Concat(homeless).ToList(), 0);
        foreach (var item in open)
            if (Attempt(() => Ask(item, addOn))) asked++;
        // The lap file that tells car and track may be the last one he has clicked.
        if (result.Placed.Count > 0) result = result with { Placed = [.. result.Placed.Concat(LookAgain()).Distinct()] };
        return result with { Damaged = damaged, Asked = asked, Failed = result.Failed || asked < open.Count };
    }

    /// <summary>Where files would go, one line for each. Nothing is written and nothing is remembered.</summary>
    public IEnumerable<string> Preview(IReadOnlyList<Parcel> parcels)
    {
        var all = parcels.Select(parcel => (Parcel: parcel, Item: parcel.Inside() is var (car, track) ? Understand(parcel, car, track) : null)).ToList();
        var good = all.Select(one => one.Item).OfType<Item>().ToList();
        foreach (var (parcel, item) in all)
        {
            var known = item is null || item.IsClear ? item : FromNeighbours(item, good);
            var text = known is null ? "damaged, or no setup at all."
                : parcel.IsLmu && !places.HasLmu ? "Le Mans Ultimate was not found on this PC."
                : !parcel.IsLmu && !places.HasIRacing ? "iRacing's folder for setups was not found on this PC."
                : !known.IsClear ? $"the app would ask for the {(known.Car.Length > 0 ? "track" : known.Track is not null ? "car" : "car and the track")}."
                : FolderOf(known) is { } folder ? $"{(parcel.IsLmu ? "" : $"{known.Car}{Path.DirectorySeparatorChar}")}{Path.GetFileName(folder)}{Path.DirectorySeparatorChar}{ShortNameOf(known) ?? Path.GetFileNameWithoutExtension(parcel.Name)}{parcel.Ending}"
                : MissingOf(known);
            yield return $"{parcel.Name}: {text}";
        }
    }

    // ---- where does it belong ----

    private Item Understand(Parcel parcel, string carInside, string trackInside)
    {
        string[] texts = [SetupName.StemOf(parcel.Name), .. parcel.Around];
        var shop = parcel.Shop.Length > 0 ? parcel.Shop : texts.Select(text => NameFacts.Of(text).Shop).FirstOrDefault(found => found.Length > 0) ?? "";
        var facts = texts.Select(text => NameFacts.Of(text, shop, book.NewCars, places.IsUsed, Today)).ToList();
        var unknown = facts.SelectMany(one => one.Unknown).Distinct().ToList();
        var item = new Item(parcel, shop)
        {
            // Setup = parcel.Told ?? facts[0].Setup, Beside = facts[0].Beside, Car = parcel.IsLmu ? carInside : carInside.Length > 0 ? places.CarFolder(carInside)?.Name ?? carInside : "",  // 261226-174142 CLA
            Setup = WithWeather(parcel.Told ?? facts[0].Setup, parcel), Beside = facts[0].Beside, Car = parcel.IsLmu ? carInside : carInside.Length > 0 ? places.CarFolder(carInside)?.Name ?? carInside : "",  // 261226-174142 CLA
            // The name inside a lap file is the game's own, also when this version of the app does not know the track yet.
            Track = trackInside.Length > 0 ? SetupTracks.In(trackInside) ?? SetupTracks.New(trackInside) : null,
        };
        if (item.Car.Length == 0) item = FindCar(item, facts, unknown);
        if (item.Track is null) item = FindTrack(item, facts, unknown);
        return item.IsClear ? item : FromBefore(item);
    }

    private Item FindCar(Item item, List<NameFacts> facts, List<string> unknown)
    {
        // What an add-on says, or a zip that is built like iRacing's own folders.
        if (item.Parcel.Around.Prepend(item.Parcel.Car).Select(folder => places.CarFolder(folder)?.Name ?? SetupCars.ByFolder(folder, book.NewCars)).FirstOrDefault(folder => folder is not null) is { } exact) return item with { Car = exact };
        var said = facts.Append(NameFacts.Of(item.Parcel.Car, item.Shop, book.NewCars, places.IsUsed)).Where(one => one.Cars.Count > 0).ToList();
        if (said.Count == 0)
        {
            // "Late Model Stock": each word alone is an ordinary one, all together are a car.
            var together = string.Join(' ', unknown.Where(SetupCars.IsWord));
            if (Learned(book.CarWords, item.Shop, [.. unknown, together]) is { Length: > 0 } known) return item with { Car = known };
            var word = unknown.Count == 1 ? unknown[0] : together.Contains(' ') ? together : "";
            return item with { CarWord = facts.Exists(one => one.Tracks.Count > 0) && SetupCars.NamesOne(word, []) ? word : "" };
        }
        var (cars, words) = Open(said.Select(one => (one.Cars, one.CarWords)));
        if (cars.Count == 1) return item with { Car = cars[0] };
        if (!SetupCars.NamesOne(words, cars)) return item with { Cars = cars };
        return Learned(book.CarWords, item.Shop, [words]) is { Length: > 0 } learned && cars.Contains(learned) ? item with { Car = learned } : item with { Cars = cars, CarWord = words };
    }

    private Item FindTrack(Item item, List<NameFacts> facts, List<string> unknown)
    {
        if (SetupTracks.OfCode(item.Parcel.Track) is { } told) return item with { Track = told };
        var said = facts.Append(NameFacts.Of(item.Parcel.Track)).Where(one => one.Tracks.Count > 0).ToList();
        if (said.Count == 0)
        {
            if (Learned(book.TrackWords, item.Shop, unknown) is { Length: > 0 } known) return item with { Track = TrackOf(known) };
            // One word that nobody knows, and it cannot be the car: that is what he will tell us about.
            return item with { TrackWord = unknown.Count == 1 && (item.Parcel.IsLmu || facts.Exists(one => one.Cars.Count > 0)) ? unknown[0] : "" };
        }
        var (tracks, words) = Open(said.Select(one => (one.Tracks, one.TrackWords)));
        if (tracks.Count == 1) return item with { Track = tracks[0] };
        return Learned(book.TrackWords, item.Shop, [words]) is { Length: > 0 } learned && tracks.FirstOrDefault(track => track.Code == learned) is { } meant ? item with { Track = meant } : item with { Tracks = tracks, TrackWord = words };
    }

    /// <summary>What several texts leave open together, and the words of the one that says the most. When they contradict each other everything is possible, and no word can be learned.</summary>
    private static (IReadOnlyList<T> Possible, string Words) Open<T>(IEnumerable<(IReadOnlyList<T> Possible, string Words)> said)
    {
        var all = said.ToList();
        var possible = all[0].Possible.Where(one => all.TrueForAll(other => other.Possible.Contains(one))).ToList();
        return possible.Count > 0 ? (possible, all.MinBy(one => one.Possible.Count).Words) : ([.. all.SelectMany(one => one.Possible).Distinct()], "");
    }

    /// <summary>What the driver has said about these words. A word means something else in every shop, and two that mean different things say nothing.</summary>
    private static string Learned(Dictionary<string, string> known, string shop, IEnumerable<string> words) =>
        words.Select(word => known.GetValueOrDefault($"{shop}:{word}") ?? "").Where(meaning => meaning.Length > 0).Distinct().ToList() is [var only] ? only : "";

    private static SetupTrack TrackOf(string code) => SetupTracks.OfCode(code) ?? new SetupTrack(code, code);

    /// <summary>The very same setup has found its place before, perhaps because he has said it: nobody is asked twice.</summary>
    private Item FromBefore(Item item)
    {
        var print = item.Parcel.Print;
        var before = book.Placed.Where(batch => batch.Lmu == item.Parcel.IsLmu && batch.Files.Exists(file => file.Print == print)).Select(batch => (batch.Car, Track: SetupTracks.In(batch.Track))).Distinct().ToList();
        return before is [var (car, track)] && track is not null && item.Fits(car, track) ? item with { Car = car, Track = track } : item;
    }

    /// <summary>
    /// "Q.sto" says nothing, but it came out of the same zip as a lap file, or from the same shop in the same minute. That counts
    /// only when all who know something say the same, and when no other file has its name: that would be a second visit.
    /// </summary>
    private Item FromNeighbours(Item item, IReadOnlyList<Item> items)
    {
        var parcel = item.Parcel;
        if (parcel.Bundle.Length == 0) return item;
        var beside = items.Where(other => other != item && other.Parcel.Bundle == parcel.Bundle && other.Parcel.IsLmu == parcel.IsLmu).ToList();
        var before = book.Placed.Where(batch => batch.Shop == parcel.Bundle && batch.AddOn.Length == 0 && batch.Lmu == parcel.IsLmu && Now - batch.At < Together).ToList();
        if (beside.Exists(other => other.Parcel.Name == parcel.Name && other.Parcel.Print != parcel.Print) || before.Exists(batch => batch.Files.Exists(file => file.Name == parcel.Name && file.Print != parcel.Print))) return item;
        var cars = beside.Select(other => other.Car).Concat(before.Select(batch => batch.Car)).Where(car => car.Length > 0).Distinct().ToList();
        var tracks = beside.Select(other => other.Track).Concat(before.Select(batch => SetupTracks.In(batch.Track))).OfType<SetupTrack>().Distinct().ToList();
        if (cars.Count != 1 || tracks.Count != 1 || !item.Fits(cars[0], tracks[0])) return item;
        // Of the same shop, but the race of the DTM is on another track than that of the others. What lies in one zip belongs together.
        var known = beside.SelectMany(other => other.Beside).Concat(before.SelectMany(batch => batch.Files).SelectMany(file => NameFacts.Of(SetupName.StemOf(file.Name), parcel.Shop).Beside)).ToHashSet();
        if (parcel.Bundle == parcel.Shop && item.Beside.Any(word => !known.Contains(word) && !NameWords.CanStandFor(word, tracks[0].Name) && !NameWords.CanStandFor(word, NameOf(cars[0])))) return item;
        return item with { Car = cars[0], Track = tracks[0] };
    }

    // ---- putting it there ----

    /// <returns>What has become of them, and those for which the game has not made its folder yet.</returns>
    private (SortResult Result, List<Item> Homeless) PutAll(IEnumerable<Item> items, string addOn)
    {
        // var (placed, there, failed, homeless) = (new List<PlacedBatch>(), 0, false, new List<Item>());  // 261226-174142 CLA
        var (placed, there, taken, failed, homeless) = (new List<PlacedBatch>(), 0, 0, false, new List<Item>());  // 261226-174142 CLA
        // Of several of one kind only one gets the short name: rather the usual one than the safe one, and rather the newer one.
        // foreach (var item in items)  // 261226-174142 CLA
        foreach (var item in ShortNames ? items.OrderBy(static item => item.Setup.Safe).ThenByDescending(static item => item.Setup.Number) : items)  // 261226-174142 CLA
        {
            if (FolderOf(item) is not { } folder)
            {
                homeless.Add(item);
                continue;
            }
            var isNew = !Directory.Exists(folder);
            if (Attempt(() =>
            {
                var before = taken;
                // if (Put(item, folder) is { } file) Note(placed, item, folder, isNew, file, addOn);  // 261226-174142 CLA
                if (Put(item, folder, ref taken) is { } file) Note(placed, item, folder, isNew, file, addOn);  // 261226-174142 CLA
                // else there++;  // 261226-174142 CLA
                else if (taken == before) there++;  // 261226-174142 CLA
            })) continue;
            failed = true;
            if (isNew) Attempt(() => SetupPlaces.DeleteEmpty(folder));
        }
        // return (new SortResult(placed, there, 0, 0, failed), homeless);  // 261226-174142 CLA
        return (new SortResult(placed, there, 0, 0, failed) { Taken = taken }, homeless);  // 261226-174142 CLA
    }

    /// <returns>False when Windows has refused, on a full disk for example.</returns>
    private static bool Attempt(Action job)
    {
        try
        {
            job();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without the message: it names the file, and names of bought setups are written down nowhere.
            Log.Warn($"putting a setup in place failed: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>Null when the game has not made its folder yet, see <see cref="MissingOf"/>.</summary>
    private string? FolderOf(Item item) =>
        item.Parcel.IsLmu ? places.LmuFolder(item.Track!, [.. item.Parcel.Around.Prepend(item.Parcel.Name).SelectMany(NameWords.Of)]) : places.CarFolder(item.Car) is { } car ? SetupPlaces.TrackFolder(car, item.Track!) : null;

    private string MissingOf(Item item) => item.Parcel.IsLmu ? $"Le Mans Ultimate has no folder for {item.Track!.Name} yet. It makes one when you have been there."
        : places.IsElsewhere(item.Car) ? $"The folder of the {NameOf(item.Car)} is a link to another place, so nothing is put there."
        : places.CarFolder(item.Car) is null ? $"iRacing has no folder for the {NameOf(item.Car)} yet. It makes one when you start it." : $"The folder {item.Track!.Code} of the {NameOf(item.Car)} is a link to another place, so nothing is put there.";

    /// <summary>Its name does not say in which weather it was made, but its notes may.</summary>
    private static SetupName WithWeather(SetupName setup, Parcel parcel) => setup.Weather is null && SetupWeather.InNotes(parcel.Notes) is { } weather ? setup with { Weather = weather } : setup;

    /// <summary>The driver's own short name, null when he does not want it or when it is not known what the setup is for.</summary>
    private string? ShortNameOf(Item item) => ShortNames && item.Parcel.Ending == ".sto" ? item.Setup.Short(RaceWeek.ToPrepare(Now)) : null;

    /// <summary>Null when it lies there already, or when another one has its place.</summary>
    // private PlacedFile? Put(Item item, string folder)  // 261226-174142 CLA
    private PlacedFile? Put(Item item, string folder, ref int taken)  // 261226-174142 CLA
    {
        var parcel = item.Parcel;
        var print = parcel.Print;
        var own = ShortNameOf(item);
        var stem = own ?? Path.GetFileNameWithoutExtension(parcel.Name);
        // Our short name has the week in it, and a newer version a date behind its name: so the same setup may be there under another name.
        // if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, $"*{parcel.Ending}").Any(other => (own is not null || IsNamed(Path.GetFileNameWithoutExtension(other), stem)) && PrintAt(folder, other) == print)) return null;  // 261226-174142 CLA
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, $"*{parcel.Ending}").Any(other => (own is not null ? !SetupName.IsHisOwn(Path.GetFileNameWithoutExtension(other)) : IsNamed(Path.GetFileNameWithoutExtension(other), stem)) && PrintAt(folder, other) == print)) return null;  // 261226-174142 CLA
        var content = WithoutNotes && parcel.Ending == ".sto" ? Parcel.WithoutNotes(parcel.Content) : parcel.Content;
        // var file = new PlacedFile { Name = stem + parcel.Ending, Print = print, Whole = Parcel.WholeOf(parcel.Content) };  // 261226-153942 CLA
        var file = new PlacedFile { Name = stem + parcel.Ending, Print = print, Whole = Parcel.WholeOf(content) };  // 261226-153942 CLA
        if (own is not null && File.Exists(Path.Combine(folder, file.Name)))
        {
            taken++;
            return null;
        }
        for (var number = 1; File.Exists(Path.Combine(folder, file.Name)); number++)
            // file.Name = own is not null ? $"{stem}_{number + 1}{parcel.Ending}" : $"{stem}_{time.GetLocalNow():yyMMdd}{(number > 1 ? $"_{number}" : "")}{parcel.Ending}";  // 261226-174142 CLA
            file.Name = $"{stem}_{time.GetLocalNow():yyMMdd}{(number > 1 ? $"_{number}" : "")}{parcel.Ending}";  // 261226-174142 CLA
        Directory.CreateDirectory(folder);
        // SetupPlaces.Write(Path.Combine(folder, file.Name), parcel.Content, parcel.Written);  // 261226-153942 CLA
        SetupPlaces.Write(Path.Combine(folder, file.Name), content, parcel.Written);  // 261226-153942 CLA
        return file;
    }

    /// <summary>It has this name, or this name with a date or a number behind it.</summary>
    private static bool IsNamed(string name, string stem) =>
        name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && (name.Length == stem.Length || (name[stem.Length] == '_' && name[stem.Length..].All(letter => letter == '_' || char.IsAsciiDigit(letter))));

    /// <summary>One that lies only in the cloud is not opened: then our own list has to say what it is.</summary>
    private string? PrintAt(string folder, string path) => SetupPlaces.Read(path) is { } there ? Parcel.PrintOf(there)
        : book.Placed.Where(batch => batch.Folder == folder).SelectMany(batch => batch.Files).LastOrDefault(file => file.Name.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))?.Print;

    /// <summary>What came together and went to one place is one entry in the list, also when the driver has clicked the files one after another.</summary>
    private void Note(List<PlacedBatch> now, Item item, string folder, bool isNew, PlacedFile file, string addOn)
    {
        var batch = now.Find(Fits) ?? (book.Placed is [.., var last] && Fits(last) && Now - last.At < Together ? last : null);
        if (batch is null) book.Placed.Add(batch = new PlacedBatch { Id = ++book.LastId, Shop = item.Shop, AddOn = addOn, Lmu = item.Parcel.IsLmu, Car = item.Car, Track = item.Track!.Name, Folder = folder, MadeFolder = isNew });
        batch.At = Now;
        batch.Files.Add(file);
        if (!now.Contains(batch)) now.Add(batch);
        if (book.Placed.Count > MostEntries) book.Placed.RemoveAt(0);

        bool Fits(PlacedBatch other) => (other.Folder, other.Shop, other.AddOn, other.Car) == (folder, item.Shop, addOn, item.Car);
    }

    /// <summary>Takes back what an entry of the list has put in place. What the driver has changed since stays.</summary>
    /// <returns>How many files stayed.</returns>
    public int TakeBack(long id)
    {
        if (book.Placed.Find(batch => batch.Id == id) is not { } batch) return 0;
        var stayed = 0;
        foreach (var file in batch.Files)
        {
            var path = Path.Combine(batch.Folder, file.Name);
            if (!File.Exists(path)) continue;
            if (SetupPlaces.Read(path) is { } there && Parcel.WholeOf(there) == file.Whole) SafeFile.Patiently(() => File.Delete(path));
            else stayed++;
        }
        if (batch.MadeFolder) SetupPlaces.DeleteEmpty(batch.Folder);
        foreach (var word in batch.Learned) _ = book.CarWords.Remove(word) | book.TrackWords.Remove(word);
        book.Placed.Remove(batch);
        return stayed;
    }

    // ---- questions ----

    private void Ask(Item item, string addOn)
    {
        var (parcel, car, track) = (item.Parcel, item.Car, item.Track?.Code ?? "");
        // The same file, clicked once more: the question is there already.
        if (book.Waiting.Exists(other => other.Files.IndexOf(parcel.Name) is >= 0 and var at && SetupPlaces.Read(PathOf(other, at)) is { } known && Parcel.PrintOf(known) == parcel.Print)) return;
        var batch = book.Waiting.FindLast(other => Now - other.At < Together && !other.Files.Contains(parcel.Name) && (other.Bundle, other.Car, other.Track, other.CarWord, other.TrackWord, other.Lmu, other.AddOn) == (parcel.Bundle, car, track, item.CarWord, item.TrackWord, parcel.IsLmu, addOn))
            ?? new WaitingBatch
            {
                Id = ++book.LastId, Shop = item.Shop, AddOn = addOn, Bundle = parcel.Bundle, Lmu = parcel.IsLmu, Car = car, Track = track, Cars = [.. item.Cars], Tracks = [.. item.Tracks.Select(one => one.Code)],
                CarWord = item.CarWord, TrackWord = item.TrackWord, Missing = item.IsClear ? MissingOf(item) : "",
            };
        Directory.CreateDirectory(RoomOf(batch));
        SetupPlaces.Write(PathOf(batch, batch.Files.Count, parcel.Name), parcel.Content, parcel.Written, replace: true);
        // Only what lies there is a question.
        if (!book.Waiting.Contains(batch)) book.Waiting.Add(batch);
        batch.Files.Add(parcel.Name);
        batch.At = Now;
    }

    private string RoomOf(WaitingBatch batch) => Path.Combine(store, "waiting", batch.Id.ToString());

    private string PathOf(WaitingBatch batch, int file, string? name = null) => Path.Combine(RoomOf(batch), $"{file} {name ?? batch.Files[file]}");

    /// <summary>The files of a question with what is known about them.</summary>
    private List<Item> ItemsOf(WaitingBatch batch)
    {
        var items = new List<Item>();
        for (var i = 0; i < batch.Files.Count; i++)
        {
            if (SetupPlaces.Read(PathOf(batch, i)) is not { } content) continue;
            var parcel = new Parcel(batch.Files[i], content, [], batch.Shop, batch.Bundle, File.GetLastWriteTimeUtc(PathOf(batch, i)));
            var facts = NameFacts.Of(SetupName.StemOf(parcel.Name), batch.Shop, downloaded: Today);
            items.Add(new Item(parcel, batch.Shop)
            {
                Car = batch.Lmu ? parcel.Inside()?.Car ?? "" : batch.Car, Track = batch.Track.Length > 0 ? TrackOf(batch.Track) : null, Cars = batch.Cars, Tracks = [.. batch.Tracks.Select(TrackOf)],
                // Setup = facts.Setup, Beside = facts.Beside,  // 261226-174142 CLA
                Setup = WithWeather(facts.Setup, parcel), Beside = facts.Beside,  // 261226-174142 CLA
            });
        }
        return items;
    }

    /// <summary>The driver has said where the files of a question belong.</summary>
    /// <param name="car">Folder of the car. Not asked when it is known already.</param>
    /// <param name="track">Code of the track. Not asked when it is known already.</param>
    public SortResult Answer(long id, string car, string track)
    {
        if (book.Waiting.Find(batch => batch.Id == id) is not { } batch) return SortResult.Nothing;
        var result = PutWaiting(batch, ItemsOf(batch).Select(item => item with { Car = item.Car.Length > 0 ? item.Car : car, Track = item.Track ?? TrackOf(track) }));
        if (result.Failed || result.Asked > 0) return result;
        var learned = new List<string>();
        // "Thrustmaster" is a race that is on another track next week: a word that nobody knows is only learned when it can stand for the name.
        if (batch.Car.Length == 0 && (batch.Cars.Count > 0 || NameWords.CanStandFor(batch.CarWord, NameOf(car)))) Learn(book.CarWords, batch.Shop, batch.CarWord, car, learned);
        if (batch.Track.Length == 0 && (batch.Tracks.Count > 0 || NameWords.CanStandFor(batch.TrackWord, TrackOf(track).Name))) Learn(book.TrackWords, batch.Shop, batch.TrackWord, track, learned);
        foreach (var placed in result.Placed) placed.Learned.AddRange(learned);
        return result;
    }

    private SortResult PutWaiting(WaitingBatch batch, IEnumerable<Item> items)
    {
        var (result, homeless) = PutAll(items, batch.AddOn);
        if (!result.Failed && homeless.Count == 0) Leave(batch.Id);
        return result with { Asked = homeless.Count };
    }

    /// <summary>A word that has meant two things is asked about every time.</summary>
    private static void Learn(Dictionary<string, string> words, string shop, string word, string meaning, List<string> learned)
    {
        if (word.Length == 0 || meaning.Length == 0) return;
        var key = $"{shop}:{word}";
        words[key] = words.TryGetValue(key, out var before) && before != meaning ? "" : meaning;
        learned.Add(key);
    }

    /// <summary>These files stay where they are.</summary>
    public void Leave(long id)
    {
        if (book.Waiting.Find(batch => batch.Id == id) is not { } batch) return;
        book.Waiting.Remove(batch);
        if (Directory.Exists(RoomOf(batch))) Attempt(() => SafeFile.Patiently(() => Directory.Delete(RoomOf(batch), recursive: true)));
    }

    /// <summary>He does not want to answer any question. What only waits for a folder of the game goes on waiting.</summary>
    public void LeaveAll()
    {
        foreach (var batch in book.Waiting.Where(batch => batch.Missing.Length == 0).ToArray()) Leave(batch.Id);
    }

    /// <summary>
    /// What was missing may be there now: a folder that the game makes, or a neighbour that came a moment later. Questions that
    /// nobody wants to answer go away in the end.
    /// </summary>
    public IReadOnlyList<PlacedBatch> LookAgain()
    {
        var placed = new List<PlacedBatch>();
        foreach (var batch in book.Waiting.ToArray())
        {
            if (Now - batch.At > LongestWait) Leave(batch.Id);
            else if (batch.Missing.Length > 0) placed.AddRange(PutWaiting(batch, ItemsOf(batch)).Placed);
            else if (batch.Bundle.Length > 0 && batch.AddOn.Length == 0 && Now - batch.At < Together)
            {
                var known = ItemsOf(batch).Select(item => FromNeighbours(item, [])).ToList();
                if (known.Count > 0 && known.TrueForAll(item => item.IsClear)) placed.AddRange(PutWaiting(batch, known).Placed);
            }
        }
        return placed;
    }

    public string NameOf(string car) => book.NewCars.GetValueOrDefault(car) ?? SetupCars.NameOf(car);
}
