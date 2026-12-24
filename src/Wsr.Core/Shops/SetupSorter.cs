using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>What has become of files that came together.</summary>
/// <param name="Placed">In place now.</param>
/// <param name="AlreadyThere">The same setups lay there before.</param>
/// <param name="Asked">They wait for the driver's answer.</param>
/// <param name="Damaged">Names of files that are none, or that broke off.</param>
/// <param name="Failed">Windows did not allow something: worth another try later.</param>
internal sealed record SortResult(IReadOnlyList<PlacedBatch> Placed, int AlreadyThere, int Asked, IReadOnlyList<string> Damaged, bool Failed)
{
    public static readonly SortResult Nothing = new([], 0, 0, [], false);
}

/// <summary>
/// Puts setups and lap files into the folder of their car and track. Where a file belongs is read out of the file itself, the
/// folders around it, its name and what came with it. When that is not certain nobody guesses: it waits until the driver has
/// said it. Nothing of his is ever overwritten or deleted, and everything can be taken back. Belongs to the worker.
/// </summary>
/// <param name="store">Our own folder for files that wait, and for those whose place was taken.</param>
internal sealed class SetupSorter(SorterBook book, SetupPlaces places, string store, TimeProvider time)
{
    /// <summary>Downloads that follow one another so quickly are one visit to a shop.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromMinutes(2);
    /// <summary>The same name with another content is a newer version, but not on the same evening: then it is for another series.</summary>
    private static readonly TimeSpan NewVersion = TimeSpan.FromHours(12);
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(60);
    /// <summary>In the list of what was put in place.</summary>
    private const int MostEntries = 200;

    /// <summary>Names in the driver's own short way instead of those of the shop.</summary>
    public bool ShortNames { get; set; }

    private DateTimeOffset Now => time.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    /// <summary>A file with everything that is known about it.</summary>
    private sealed record Item(Parcel Parcel, string Shop)
    {
        /// <summary>Folder in iRacing, in LMU what the file says. Empty = unknown.</summary>
        public string Car { get; init; } = "";
        public SetupTrack? Track { get; init; }
        /// <summary>The cars it can be, when there are several.</summary>
        public IReadOnlyList<string> Cars { get; init; } = [];
        /// <summary>Words that would name car and track, to be learned from the answer.</summary>
        public string CarWord { get; init; } = "";
        public string TrackWord { get; init; } = "";
        public SetupName Setup { get; init; } = new();
        public bool IsClear => Track is not null && Car.Length > 0;
    }

    /// <param name="addOn">Who has brought them, empty = the driver's own downloads.</param>
    public SortResult Sort(IReadOnlyList<Parcel> parcels, string addOn = "")
    {
        var (damaged, items) = (new List<string>(), new List<Item>());
        foreach (var parcel in parcels)
        {
            if (parcel.IsLmu ? !places.HasLmu : !places.HasIRacing) continue;
            if (parcel.Inside() is var (car, track)) items.Add(Understand(parcel, car, track));
            else damaged.Add(parcel.Name);
        }
        items = [.. items.Select(item => item.IsClear ? item : FromNeighbours(item, items))];
        var (result, homeless) = PutAll(items.Where(item => item.IsClear), addOn);
        foreach (var item in items.Where(item => !item.IsClear).Concat(homeless)) Ask(item, addOn);
        // The lap file that tells car and track may be the last one he has clicked.
        if (result.Placed.Count > 0) result = result with { Placed = [.. result.Placed.Concat(LookAgain()).Distinct()] };
        return result with { Damaged = damaged, Asked = items.Count(item => !item.IsClear) + homeless.Count };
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
        var item = new Item(parcel, shop) { Setup = parcel.Told ?? facts[0].Setup, Car = parcel.IsLmu ? carInside : carInside.Length > 0 ? places.CarFolder(carInside)?.Name ?? carInside : "" };
        if (item.Car.Length == 0) item = FindCar(item, facts, unknown);
        // The name inside a lap file is the game's own, also when this version of the app does not know the track yet.
        if (trackInside.Length > 0) return item with { Track = SetupTracks.In(trackInside) ?? SetupTracks.New(trackInside) };
        return FindTrack(item, facts, unknown);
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
            return item with { CarWord = !facts.Exists(one => one.Track is not null) ? "" : unknown.Count == 1 ? unknown[0] : together.Contains(' ') ? together : "" };
        }
        IEnumerable<string> possible = said[0].Cars;
        foreach (var one in said) possible = possible.Intersect(one.Cars);
        var cars = possible.ToList();
        // The name of the file and that of its folder contradict each other.
        if (cars.Count == 0) return item with { Cars = [.. said.SelectMany(one => one.Cars).Distinct()] };
        if (cars.Count == 1) return item with { Car = cars[0] };
        var words = said.MinBy(one => one.Cars.Count)!.CarWords;
        return Learned(book.CarWords, item.Shop, [words]) is { Length: > 0 } learned && cars.Contains(learned) ? item with { Car = learned } : item with { Cars = cars, CarWord = words };
    }

    private Item FindTrack(Item item, List<NameFacts> facts, List<string> unknown)
    {
        if (item.Parcel.Track.Length > 0 && (SetupTracks.OfFolder(item.Parcel.Track) ?? SetupTracks.In(item.Parcel.Track)) is { } told) return item with { Track = told };
        var said = facts.Select(one => one.Track).OfType<SetupTrack>().Distinct().ToList();
        if (said.Count == 1 && !facts.Exists(one => one.NamesSeveralTracks)) return item with { Track = said[0] };
        if (said.Count > 0 || facts.Exists(one => one.NamesSeveralTracks)) return item;
        if (Learned(book.TrackWords, item.Shop, unknown) is { Length: > 0 } known) return item with { Track = TrackOf(known) };
        // One word that nobody knows, and it cannot be the car: that is what he will tell us about.
        return item with { TrackWord = unknown.Count == 1 && (item.Parcel.IsLmu || facts.Exists(one => one.Cars.Count > 0)) ? unknown[0] : "" };
    }

    /// <summary>What the driver has said about these words. A word means something else in every shop, and two that mean different things say nothing.</summary>
    private static string Learned(Dictionary<string, string> known, string shop, IEnumerable<string> words) =>
        words.Select(word => known.GetValueOrDefault($"{shop}:{word}") ?? "").Where(meaning => meaning.Length > 0).Distinct().ToList() is [var only] ? only : "";

    private static SetupTrack TrackOf(string code) => SetupTracks.ByCode(code) ?? new SetupTrack(code, code);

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
        if (cars.Count != 1 || tracks.Count != 1) return item;
        // What it says itself must fit to them.
        if ((item.Car.Length > 0 && item.Car != cars[0]) || (item.Track is not null && item.Track != tracks[0]) || (item.Cars.Count > 0 && !item.Cars.Contains(cars[0]))) return item;
        return item with { Car = cars[0], Track = tracks[0] };
    }

    // ---- putting it there ----

    /// <returns>What has become of them, and those for which the game has not made its folder yet.</returns>
    private (SortResult Result, List<Item> Homeless) PutAll(IEnumerable<Item> items, string addOn)
    {
        var (placed, there, failed, homeless) = (new List<PlacedBatch>(), 0, false, new List<Item>());
        foreach (var item in items)
        {
            if (FolderOf(item) is not { } folder)
            {
                homeless.Add(item);
                continue;
            }
            try
            {
                var isNew = !Directory.Exists(folder);
                if (Put(item, folder) is { } file) Note(placed, item, folder, isNew, file, addOn);
                else there++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Without the message: it names the file, and names of bought setups are written down nowhere.
                Log.Warn($"putting a setup in place failed: {error.GetType().Name}");
                failed = true;
            }
        }
        return (new SortResult(placed, there, 0, [], failed), homeless);
    }

    /// <summary>Null when the game has not made its folder yet, see <see cref="MissingOf"/>.</summary>
    private string? FolderOf(Item item) =>
        item.Parcel.IsLmu ? places.LmuFolder(item.Track!, NameWords.Of(string.Join(' ', item.Parcel.Around.Prepend(item.Parcel.Name)))) : places.CarFolder(item.Car) is { } car ? SetupPlaces.TrackFolder(car, item.Track!) : null;

    private string MissingOf(Item item) => item.Parcel.IsLmu ? $"Le Mans Ultimate has no folder for {item.Track!.Name} yet. It makes one when you have been there."
        : places.CarFolder(item.Car) is null ? $"iRacing has no folder for the {NameOf(item.Car)} yet. It makes one when you start it." : $"The folder {item.Track!.Code} of the {NameOf(item.Car)} is a link to another place, so nothing is put there.";

    /// <summary>The driver's own short name, null when he does not want it or when it is not known what the setup is for.</summary>
    private string? ShortNameOf(Item item) => ShortNames && item.Parcel.Ending == ".sto" ? item.Setup.Short(RaceWeek.ToPrepare(Now)) : null;

    /// <summary>Null when it lies there already.</summary>
    private PlacedFile? Put(Item item, string folder)
    {
        var parcel = item.Parcel;
        var print = parcel.Print;
        var own = ShortNameOf(item);
        var stem = own ?? Path.GetFileNameWithoutExtension(parcel.Name);
        var file = new PlacedFile { Name = stem + parcel.Ending, Print = print, Was = own is null ? "" : parcel.Name };
        for (var number = 1; File.Exists(Path.Combine(folder, file.Name)); number++)
        {
            var path = Path.Combine(folder, file.Name);
            var there = SetupPlaces.Read(path);
            if (there is not null && Parcel.PrintOf(there) == print) return null;
            // Ours, and nobody has touched it since: the newer version takes its place, and the old one is kept.
            if (there is not null && LastAt(folder, file.Name) is var (batch, ours) && ours.Print == Parcel.PrintOf(there) && Now - batch.At > NewVersion)
            {
                file.Before = ours.Print + parcel.Ending;
                Directory.CreateDirectory(Path.Combine(store, "replaced"));
                SetupPlaces.Write(PathOf(file), there, File.GetLastWriteTimeUtc(path));
                break;
            }
            // A short name has a date already.
            file.Name = own is not null ? $"{stem}_{number + 1}{parcel.Ending}" : $"{stem}_{time.GetLocalNow():yyMMdd}{(number > 1 ? $"_{number}" : "")}{parcel.Ending}";
        }
        Directory.CreateDirectory(folder);
        SetupPlaces.Write(Path.Combine(folder, file.Name), parcel.Content, parcel.Written);
        return file;
    }

    /// <summary>Where the file is kept whose place it has taken.</summary>
    private string PathOf(PlacedFile file) => Path.Combine(store, "replaced", file.Before);

    private (PlacedBatch Batch, PlacedFile File)? LastAt(string folder, string name)
    {
        for (var i = book.Placed.Count - 1; i >= 0; i--)
            if (book.Placed[i].Folder == folder && book.Placed[i].Files.Find(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } found) return (book.Placed[i], found);
        return null;
    }

    /// <summary>What came together and went to one place is one entry in the list, also when the driver has clicked the files one after another.</summary>
    private void Note(List<PlacedBatch> now, Item item, string folder, bool isNew, PlacedFile file, string addOn)
    {
        var batch = now.Find(Fits) ?? (book.Placed is [.., var last] && Fits(last) && Now - last.At < Together ? last : null);
        if (batch is null) book.Placed.Add(batch = new PlacedBatch { Id = ++book.LastId, Shop = item.Shop, AddOn = addOn, Lmu = item.Parcel.IsLmu, Car = item.Car, Track = item.Track!.Name, Folder = folder, MadeFolder = isNew });
        batch.At = Now;
        batch.Files.Add(file);
        if (!now.Contains(batch)) now.Add(batch);
        // What was kept for undo goes with its entry.
        for (; book.Placed.Count > MostEntries; book.Placed.RemoveAt(0))
            foreach (var old in book.Placed[0].Files.Where(old => old.Before.Length > 0)) SafeFile.Patiently(() => File.Delete(PathOf(old)));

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
            if (SetupPlaces.Read(path) is not { } there) continue;
            if (Parcel.PrintOf(there) != file.Print) stayed++;
            else if (file.Before.Length > 0 && SetupPlaces.Read(PathOf(file)) is { } old) SetupPlaces.Write(path, old, File.GetLastWriteTimeUtc(PathOf(file)));
            else SafeFile.Patiently(() => File.Delete(path));
        }
        if (batch.MadeFolder && Directory.Exists(batch.Folder) && !Directory.EnumerateFileSystemEntries(batch.Folder).Any()) Directory.Delete(batch.Folder);
        foreach (var word in batch.Learned) _ = book.CarWords.Remove(word) | book.TrackWords.Remove(word);
        book.Placed.Remove(batch);
        return stayed;
    }

    // ---- questions ----

    private void Ask(Item item, string addOn)
    {
        var (parcel, car, track) = (item.Parcel, item.Car, item.Track?.Code ?? "");
        var batch = book.Waiting.FindLast(other => Now - other.At < Together && (other.Bundle, other.Car, other.Track, other.CarWord, other.TrackWord, other.Lmu, other.AddOn) == (parcel.Bundle, car, track, item.CarWord, item.TrackWord, parcel.IsLmu, addOn));
        var isTwice = false;
        for (var i = 0; i < batch?.Files.Count; i++)
        {
            if (batch.Files[i] != parcel.Name || SetupPlaces.Read(PathOf(batch, i)) is not { } known) continue;
            // The same file, clicked once more.
            if (Parcel.PrintOf(known) == parcel.Print) return;
            isTwice = true;
        }
        if (batch is null || isTwice)
        {
            batch = new WaitingBatch { Id = ++book.LastId, Shop = item.Shop, AddOn = addOn, Bundle = parcel.Bundle, Lmu = parcel.IsLmu, Car = car, Track = track, Cars = [.. item.Cars], CarWord = item.CarWord, TrackWord = item.TrackWord };
            if (item.IsClear) batch.Missing = MissingOf(item);
            book.Waiting.Add(batch);
        }
        batch.At = Now;
        batch.Files.Add(parcel.Name);
        var path = PathOf(batch, batch.Files.Count - 1);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SetupPlaces.Write(path, parcel.Content, parcel.Written);
    }

    private string RoomOf(WaitingBatch batch) => Path.Combine(store, "waiting", batch.Id.ToString());

    private string PathOf(WaitingBatch batch, int file) => Path.Combine(RoomOf(batch), $"{file} {batch.Files[file]}");

    /// <summary>The driver has said where the files of a question belong.</summary>
    /// <param name="car">Folder of the car. Not asked when it is known already.</param>
    /// <param name="track">Code of the track. Not asked when it is known already.</param>
    public SortResult Answer(long id, string car, string track)
    {
        if (book.Waiting.Find(batch => batch.Id == id) is not { } batch) return SortResult.Nothing;
        var result = PutWaiting(batch, batch.Car.Length > 0 ? batch.Car : car, TrackOf(batch.Track.Length > 0 ? batch.Track : track));
        if (result.Failed || result.Asked > 0) return result;
        var learned = new List<string>();
        if (batch.Car.Length == 0) Learn(book.CarWords, batch.Shop, batch.CarWord, car, learned);
        if (batch.Track.Length == 0) Learn(book.TrackWords, batch.Shop, batch.TrackWord, track, learned);
        foreach (var placed in result.Placed) placed.Learned.AddRange(learned);
        return result;
    }

    private SortResult PutWaiting(WaitingBatch batch, string car, SetupTrack track)
    {
        var items = new List<Item>();
        for (var i = 0; i < batch.Files.Count; i++)
        {
            if (SetupPlaces.Read(PathOf(batch, i)) is not { } content) continue;
            var parcel = new Parcel(batch.Files[i], content, [], batch.Shop, "", File.GetLastWriteTimeUtc(PathOf(batch, i)));
            items.Add(new Item(parcel, batch.Shop) { Car = batch.Lmu ? parcel.Inside()?.Car ?? "" : car, Track = track, Setup = NameFacts.Of(SetupName.StemOf(parcel.Name), batch.Shop, downloaded: Today).Setup });
        }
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
        if (Directory.Exists(RoomOf(batch))) SafeFile.Patiently(() => Directory.Delete(RoomOf(batch), recursive: true));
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
            else if (batch.Missing.Length > 0) placed.AddRange(PutWaiting(batch, batch.Car, TrackOf(batch.Track)).Placed);
            else if (batch.Bundle.Length > 0 && batch.AddOn.Length == 0 && Now - batch.At < Together)
            {
                // All files of one question know the same, so the first one speaks for them.
                var items = batch.Files.Select((name, i) => SetupPlaces.Read(PathOf(batch, i)) is { } content ? new Item(new Parcel(name, content, [], batch.Shop, batch.Bundle, default), batch.Shop) { Car = batch.Car, Track = batch.Track.Length > 0 ? TrackOf(batch.Track) : null, Cars = batch.Cars } : null).OfType<Item>().ToList();
                var known = items.Select(item => FromNeighbours(item, [])).ToList();
                if (known.Count > 0 && known.TrueForAll(item => item.IsClear)) placed.AddRange(PutWaiting(batch, known[0].Car, known[0].Track!).Placed);
            }
        }
        return placed;
    }

    public string NameOf(string car) => book.NewCars.GetValueOrDefault(car) ?? SetupCars.NameOf(car);
}
