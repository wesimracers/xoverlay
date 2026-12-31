using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>
/// Everything about setups from shops: sorts what the driver downloads, reminds him of a new race week and lets add-ons fetch.
/// All work is done on the worker, and only while nobody drives. Pages read a picture that is replaced as a whole.
/// </summary>
public sealed partial class ShopDesk : IDisposable
{
    /// <summary>Seconds. A browser needs a moment to finish a file, and people click several: they are told once, when nothing more has come for a while.</summary>
    private const double Settled = 3, Calm = 15;
    /// <summary>Bytes of setups that are sorted in one go, when something has piled up over the years.</summary>
    private const int MostAtOnce = 60 << 20;
    private readonly string _own;
    private readonly IWorker _worker;
    private readonly ISecretStore _secrets;
    private readonly IAddOnRunner _runner;
    private readonly TimeProvider _time;
    private readonly SorterBook _book;
    private readonly SetupPlaces _places;
    private readonly SetupSorter _sorter;
    private readonly DownloadBox _downloads;
    private volatile ShopView _view = ShopView.Empty;
    private volatile ShopSettings _settings = new();
    private volatile SortWish _wish;
    private volatile string _problem = "";
    private volatile int _offered;
    /// <summary>Steady seconds at which to look into the downloads, and at which to tell what came of it. Infinite = nothing has happened.</summary>
    private double _lookAt = double.PositiveInfinity, _tellAt = double.PositiveInfinity;
    private volatile bool _isLooking;
    /// <summary>What he has not been told yet: what was put in place, how much lay there before, and from which question on. On the worker.</summary>
    private readonly List<PlacedBatch> _news = [];
    // private int _thereBefore;  // 261226-174142 CLA
    private int _thereBefore, _taken;  // 261226-174142 CLA
    private long _toldUntil;
    private RaceInfo? _seen;

    /// <param name="own">The folder of this Windows user: what is remembered here is about his downloads.</param>
    /// <param name="iRacing">"Documents\iRacing\setups".</param>
    /// <param name="lmu">LMU's folder "UserData\player\Settings", empty when there is no LMU.</param>
    public ShopDesk(string own, string iRacing, Func<string> lmu, string downloads, IWorker worker, ISecretStore secrets, IAddOnRunner runner, TimeProvider? time = null)
    {
        (_own, _worker, _secrets, _runner, _time) = (own, worker, secrets, runner, time ?? TimeProvider.System);
        _book = SorterBook.Load(own);
        (_wish, _toldUntil) = (_book.Wish, _book.LastId);
        _places = new SetupPlaces(iRacing, lmu);
        _sorter = new SetupSorter(_book, _places, Path.Combine(own, "shops-files"), _time);
        _downloads = new DownloadBox(downloads, _book, _time);
    }

    /// <summary>Tracks the driver has been to, for the questions. The newest first.</summary>
    public Func<IEnumerable<string>> Driven { get; init; } = () => [];

    /// <summary>For the driver who does not look at this window: a title and a sentence. On the worker.</summary>
    public event Action<string, string>? Told;

    internal ShopView View => _view;

    /// <summary>Somebody has to look whether files arrive in the downloads.</summary>
    public bool Watches => _wish != SortWish.No;

    /// <summary>One sentence for the start page when there is something to say, else null. It names no setups and no cars: it also stands in problem reports.</summary>
    public (Health Health, string Text)? State => _view switch
    {
        { Problem.Length: > 0 } view => (Health.Waiting, view.Problem),
        { Offered: > 0 } => (Health.Waiting, "New setups in your downloads. Shall they be put in place?"),
        { Waiting.Count: > 0 } view when view.Waiting.Any(waiting => waiting.Missing.Length == 0) => (Health.Waiting, "Say where your new setups belong."),
        { AddOns: var addOns } when addOns.Any(addOn => addOn.IsRunning) => (Health.Good, "Fetching setups."),
        _ => null,
    };

    private double Clock => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    // ---- window thread ----

    public void Apply(ShopSettings settings)
    {
        var isStart = _view == ShopView.Empty;
        _settings = settings;
        // _sorter.ShortNames = settings.ShortNames;  // 261226-153942 CLA
        (_sorter.ShortNames, _sorter.WithoutNotes) = (settings.ShortNames, settings.WithoutNotes);  // 261226-153942 CLA
        // What has arrived while the app was closed.
        if (isStart) _lookAt = Clock;
        Do(isStart ? ReadAddOns : () => { });
    }

    /// <summary>The driver says whether he wants his downloads sorted.</summary>
    internal void Sort(SortWish wish)
    {
        var wasOff = _wish == SortWish.No;
        _wish = wish;
        _lookAt = Clock;
        Do(() =>
        {
            (_book.Wish, _book.Offered, _offered) = (wish, 0, 0);
            // What has come while it was not wanted is old, like everything on the first day.
            if (wasOff) _book.Seen = null;
            Save();
        });
    }

    /// <summary>Something has changed in the downloads. Any thread.</summary>
    public void DownloadsChanged() => Volatile.Write(ref _lookAt, Clock + Settled);

    /// <summary>Once per second.</summary>
    /// <param name="drives">He sits in the car: nothing at all happens then.</param>
    /// <param name="gameRuns">Also when it only shows its menu: add-ons wait until it is closed. Asked only when there are any.</param>
    public void Check(bool drives, Func<bool> gameRuns)
    {
        CheckAddOns(gameRuns);
        if (drives) return;
        if (Clock >= Volatile.Read(ref _tellAt))
        {
            _tellAt = double.PositiveInfinity;
            _worker.Run(TellNews);
        }
        if (!Watches || _isLooking || Clock < Volatile.Read(ref _lookAt)) return;
        (_isLooking, _lookAt) = (true, double.PositiveInfinity);
        Do(LookIntoDownloads);
    }

    // ---- race thread ----

    /// <summary>After every frame. A car that is newer than this version of the app gets the name that the game gives it. Nobody needs it while everything here is off.</summary>
    public void Follow(RaceState race)
    {
        if (ReferenceEquals(race.Info, _seen) || (!Watches && _addOns.Count == 0)) return;
        _seen = race.Info;
        if (_seen.Sim != Sim.IRacing) return;
        foreach (var driver in _seen.Drivers)
            if (driver is { IsPaceCar: false, CarPath.Length: > 0, CarName.Length: > 0 } && SetupCars.NameOf(driver.CarPath) == driver.CarPath && driver.CarName != driver.CarPath) Learn(driver.CarPath, driver.CarName);
    }

    private void Learn(string folder, string name) => _worker.Run(() =>
    {
        if (_book.NewCars.TryGetValue(folder, out var known) && known == name) return;
        _book.NewCars[folder] = name;
        Save();
    });

    // ---- worker ----

    /// <summary>One job, and then a new picture.</summary>
    private void Do(Action job) => _worker.Run(() =>
    {
        try
        {
            job();
        }
        finally
        {
            Publish();
        }
    });

    private void Save()
    {
        try
        {
            _book.Save(_own);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("keeping the list of setups", error);
            _problem = "The list of your setups could not be saved. Is the disk full?";
        }
    }

    private void LookIntoDownloads()
    {
        try
        {
            if (_wish == SortWish.Yes) SortNew();
            else CountNew();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without the message: it can hold the name of a setup.
            Log.Warn($"looking into the downloads failed: {error.GetType().Name}");
        }
        finally
        {
            _isLooking = false;
        }
    }

    /// <summary>He has not decided yet: he is told how many there are, and nothing is touched.</summary>
    private void CountNew()
    {
        var offered = 0;
        foreach (var download in _downloads.Look())
            if (download.Parcels.Count == 0) _downloads.Done(download);
            else offered += download.Parcels.Count;
        _offered = offered;
        if (_downloads.HasMore) DownloadsChanged();
        else _book.Offered = Math.Min(_book.Offered, offered);
        if (offered > _book.Offered) TellSoon();
        Save();
    }

    private void SortNew()
    {
        var (found, bytes) = (new List<Download>(), 0L);
        foreach (var download in _downloads.Look())
        {
            found.Add(download);
            bytes += download.Parcels.Sum(parcel => (long)parcel.Content.Length);
            if (bytes > MostAtOnce) break;
        }
        if (_downloads.HasMore || bytes > MostAtOnce) DownloadsChanged();
        // Before the first start of a game there is no place for them, and they stay new until then.
        if (_places.HasIRacing || _places.HasLmu)
        {
            var again = _sorter.LookAgain();
            var result = _sorter.Sort([.. found.SelectMany(download => download.Parcels)]);
            Take(result with { Placed = [.. again.Concat(result.Placed).Distinct()] }, isCut: found.Exists(download => download.IsCut));
            if (!result.Failed)
                foreach (var download in found) _downloads.Done(download);
        }
        Save();
    }

    /// <summary>Notes what the page and the driver have to hear about it.</summary>
    /// <param name="isCut">A zip held more than could be read.</param>
    private void Take(SortResult result, bool isCut = false)
    {
        _problem = result.Failed ? "Windows did not allow a setup to be put in place. It is tried again with the next download." : string.Join(' ', new[]
        {
            result.Damaged > 0 ? $"{Format.Count(result.Damaged, "download")} {(result.Damaged == 1 ? "is" : "are")} damaged or no setup at all. Download {(result.Damaged == 1 ? "it" : "them")} again." : "",
            isCut ? "A zip is damaged, locked with a password or too large, so not all of its setups are in place." : "",
        }.Where(sentence => sentence.Length > 0));
        _news.AddRange(result.Placed.Except(_news));
        // When something has failed everything comes once more, and what lies there now is no news.
        // if (!result.Failed) _thereBefore += result.AlreadyThere;  // 261226-174142 CLA
        if (!result.Failed) (_thereBefore, _taken) = (_thereBefore + result.AlreadyThere, _taken + result.Taken);  // 261226-174142 CLA
        // if (result.Placed.Count + _thereBefore + result.Asked > 0) TellSoon();  // 261226-174142 CLA
        if (result.Placed.Count + _thereBefore + _taken + result.Asked > 0) TellSoon();  // 261226-174142 CLA
    }

    private void TellSoon() => Volatile.Write(ref _tellAt, Clock + Calm);

    /// <summary>The folders of cars in which something lies. Any thread, reads the disk.</summary>
    public IReadOnlyList<string> CarsWithSetups => [.. _places.Cars().Where(static car => car.IsUsed).Select(static car => car.Folder)];

    /// <summary>One message for everything that has come in one visit to a shop.</summary>
    private void TellNews()
    {
        // What he has undone meanwhile is none.
        var placed = _news.Where(_book.Placed.Contains).Select(batch => ViewOf(batch).Sentence).ToList();
        var questions = _book.Waiting.Where(batch => batch.Id > _toldUntil).ToList();
        var asked = questions.Where(question => question.Missing.Length == 0).Sum(question => question.Files.Count);
        var missing = questions.Find(question => question.Missing.Length > 0)?.Missing ?? "";
        if (_offered > _book.Offered) Told?.Invoke("New setups", $"{Format.Count(_offered, "setup")} in your downloads. Click here if wesimracers shall put {(_offered == 1 ? "it" : "them")} in place.");
        else if (asked > 0) Told?.Invoke("Which car and track?", $"{Format.Count(asked, "new file")} {(asked == 1 ? "does" : "do")} not say where {(asked == 1 ? "it belongs" : "they belong")}. Click here to answer.{(placed.Count > 0 ? $" {placed[0]}" : "")}");
        // else if (placed.Count > 0) Told?.Invoke(placed.Count == 1 ? "In place" : $"In place for {placed.Count} cars and tracks", string.Join(' ', placed.Take(2)));  // 261226-174142 CLA
        else if (placed.Count > 0) Told?.Invoke(placed.Count == 1 ? "In place" : $"In place for {placed.Count} cars and tracks", $"{string.Join(' ', placed.Take(2))}{(_taken > 0 ? $" {More()}" : "")}");  // 261226-174142 CLA
        else if (missing.Length > 0) Told?.Invoke("Waiting for the game", missing);
        else if (_thereBefore > 0) Told?.Invoke("There already", $"{Format.Count(_thereBefore, "file")} {(_thereBefore == 1 ? "lies in its folder" : "lie in their folders")} already.");
        else if (_taken > 0) Told?.Invoke("One of each kind", More());
        // (_thereBefore, _toldUntil) = (0, _book.LastId);  // 261226-174142 CLA
        (_thereBefore, _taken, _toldUntil) = (0, 0, _book.LastId);  // 261226-174142 CLA
        _news.Clear();
        if (_book.Offered == _offered) return;
        _book.Offered = _offered;
        Save();

        string More() => $"{Format.Count(_taken, "setup")} of a kind that this week has already {(_taken == 1 ? "stays" : "stay")} in your downloads.";
    }

    // ---- what the pages ask for, on the window thread ----

    /// <summary>He wants to see the part for shops when the page Setup is drawn the next time.</summary>
    public bool OpensPage { get; set; }

    /// <summary>Whether he wants his downloads sorted.</summary>
    internal SortWish Wish => _wish;

    /// <summary>The page was opened: what lies in the folders may have changed.</summary>
    internal void Look()
    {
        _lookAt = Math.Min(_lookAt, Clock);
        Do(ReadAddOns);
    }

    /// <summary>He wants everything sorted that has piled up in the downloads.</summary>
    internal void SortOldOnes()
    {
        _lookAt = Clock;
        Do(_downloads.Forget);
    }

    /// <summary>He sees on the page where they go, so nobody has to tell him.</summary>
    internal void Answer(long id, string car, string track) => Do(() =>
    {
        var result = _sorter.Answer(id, car, track);
        _problem = result.Failed ? "Windows did not allow that. Is the disk full?" : result.Asked > 0 ? "That folder is a link to another place, so nothing is put there." : "";
        Save();
    });

    internal void Leave(long id) => Do(() =>
    {
        _sorter.Leave(id);
        Save();
    });

    internal void LeaveAll() => Do(() =>
    {
        _sorter.LeaveAll();
        Save();
    });

    internal void TakeBack(long id) => Do(() =>
    {
        try
        {
            var stayed = _sorter.TakeBack(id);
            _problem = stayed > 0 ? $"{Format.Count(stayed, "file")} stayed: you have changed {(stayed == 1 ? "it" : "them")} since, or Windows cannot open {(stayed == 1 ? "it" : "them")}." : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _problem = "Windows did not allow that. Is the file open in another program?";
        }
        Save();
    });

    /// <summary>He has seen the reminder of this race week.</summary>
    internal void WeekIsDone() => Do(() =>
    {
        _book.Reminded = ThisWeek;
        Save();
    });

    /// <summary>There is a race week about which Home has not reminded him yet.</summary>
    internal bool IsNewWeek => _view != ShopView.Empty && _view.Reminded < ThisWeek;

    internal DateOnly ThisWeek => RaceWeek.Of(_time.GetUtcNow());

    /// <summary>It was put in place since yesterday at this time: worth a line on Home.</summary>
    internal bool IsFresh(PlacedView placed) => _time.GetUtcNow() - placed.At < TimeSpan.FromDays(1);

    // ---- for the setup lab ----

    /// <summary>Where a setup on the car is from, when it lies there because of us or when its name says it: the name of the shop. Empty = nobody knows. On the worker.</summary>
    /// <param name="car">The game's name of the car.</param>
    /// <param name="setup">The name of its file, in LMU without an ending.</param>
    public string ShopOf(Sim sim, string car, string setup)
    {
        if (setup.Length == 0) return "";
        // The newest first: "Q1" can come from a shop today and has come from another one last year.
        foreach (var batch in _book.Placed.AsEnumerable().Reverse())
            if (batch.Lmu == (sim == Sim.LeMansUltimate) && (batch.Lmu || batch.Car.Equals(car, StringComparison.OrdinalIgnoreCase)) && batch.Files.Exists(file => (batch.Lmu ? Path.GetFileNameWithoutExtension(file.Name) : file.Name).Equals(setup, StringComparison.OrdinalIgnoreCase)))
                return FromOf(batch) is { Length: > 0 } from ? from : "a download";
        var facts = NameFacts.Of(SetupName.StemOf(setup));
        // Only a service that knows the weather of its laps writes it into a name.
        return facts.Shop.Length > 0 ? SetupShops.NameOf(facts.Shop) : facts.Setup.Weather is not null ? "a shop" : "";
    }

    // ---- the picture ----

    private void Publish()
    {
        const int mostShown = 30;
        _view = new ShopView
        {
            HasGame = _places.HasIRacing || _places.HasLmu, Offered = _offered, Problem = _problem, Reminded = _book.Reminded, AddOns = ViewOfAddOns(),
            Placed = [.. _book.Placed.AsEnumerable().Reverse().Take(mostShown).Select(ViewOf)], Waiting = _book.Waiting.Count == 0 ? [] : ViewOfQuestions(),
        };
    }

    private PlacedView ViewOf(PlacedBatch batch)
    {
        var laps = batch.Files.Count(file => Path.GetExtension(file.Name) is ".blap" or ".olap");
        var setups = batch.Files.Count - laps;
        var what = string.Join(" and ", new[] { Some(setups, "setup"), Some(laps, "lap file") }.Where(part => part.Length > 0));
        return new PlacedView(batch.Id, batch.At, $"{Format.Capital(what)} for the {NameOf(batch.Lmu, batch.Car)} at {batch.Track}", Path.GetFileName(batch.Folder), FromOf(batch), NeedsGarage: !batch.Lmu && setups > 0);

        static string Some(int number, string thing) => number switch { 0 => "", 1 => $"a {thing}", _ => $"{number} {thing}s" };
    }

    private static string FromOf(PlacedBatch batch) => batch.AddOn.Length > 0 ? batch.AddOn : SetupShops.NameOf(batch.Shop);

    private string NameOf(bool isLmu, string car) => isLmu ? car.Replace('_', ' ') : _sorter.NameOf(car);

    private List<WaitingView> ViewOfQuestions()
    {
        var used = _places.Cars();
        var driven = Driven().Select(SetupTracks.In).OfType<SetupTrack>().Distinct().ToList();
        IReadOnlyList<Candidate> tracks = [.. driven.Select(track => new Candidate(track.Code, track.Name, true)), .. SetupTracks.All.Except(driven).OrderBy(track => track.Name, StringComparer.Ordinal).Select(track => new Candidate(track.Code, track.Name, false))];
        // Only the game makes the folders of LMU, so there is nothing to choose beyond them.
        var inLmu = _places.LmuTracks();
        return [.. _book.Waiting.AsEnumerable().Reverse().Select(batch =>
        {
            IReadOnlyList<Candidate> cars = batch.Lmu || batch.Car.Length > 0 ? [] : [.. used.Select(car => new Candidate(car.Folder, _sorter.NameOf(car.Folder), batch.Cars.Count > 0 ? batch.Cars.Contains(car.Folder) : car.IsUsed)).OrderBy(car => !car.IsLikely).ThenBy(car => car.Name, StringComparer.OrdinalIgnoreCase)];
            IReadOnlyList<Candidate> places = batch.Track.Length > 0 ? [] : [.. tracks.Where(track => !batch.Lmu || inLmu.Any(known => known.Code == track.Id)).Select(track => track with { IsLikely = batch.Tracks.Count > 0 ? batch.Tracks.Contains(track.Id) : batch.Lmu || track.IsLikely }).OrderBy(track => !track.IsLikely)];
            return new WaitingView(batch.Id, batch.Files, batch.AddOn.Length > 0 ? batch.AddOn : SetupShops.NameOf(batch.Shop), batch.Lmu ? NameOf(true, batch.Car) : batch.Car.Length > 0 ? NameOf(false, batch.Car) : "", cars, SetupTracks.OfCode(batch.Track)?.Name ?? batch.Track, places, batch.Missing);
        })];
    }
}
