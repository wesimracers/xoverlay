using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// The setup that is on the player's car now. LMU keeps it in a small text file of its own and writes that anew when the car
/// leaves the garage; it is read on the background thread, some seconds after every change between garage and car. Until it
/// is written it can hold the setup of an earlier session: a bought one must not pass for the setup of a series.
/// </summary>
internal sealed class SetupOnCar(IWorker worker, Func<double> now)
{
    /// <summary>How long the game may take to write the file, and how far the time of a file may be off.</summary>
    private const double WriteSeconds = 3, ClockSeconds = 2;
    private static readonly string[] Kinds = ["Evo", "LMP2", "LMP3", "LMDh", "LMH"];
    private readonly SavedSetups _saved = new();
    private volatile SetupSheet? _read;
    private double _due = double.NegativeInfinity;
    private bool _driving;
    /// <summary>When this session with one setup for everybody began, by the clock of the PC. Null in any other session.</summary>
    private DateTime? _fixedSince;
    private int _changes;

    /// <summary>Null until it is known. <see cref="SetupSheet.UpdateCount"/> counts the setups seen on this car.</summary>
    public SetupSheet? Sheet { get; private set; }

    /// <summary>Another car: its setup is not known yet.</summary>
    public void Forget() => (_read, Sheet, _changes, _due) = (null, null, 0, now() + WriteSeconds);

    /// <summary>With every timing table. True when there is another setup on the car, or more is known about it.</summary>
    /// <param name="isFixed">The session has one setup for everybody.</param>
    /// <param name="userData">LMU's own folder, as the game names it.</param>
    public bool Look(bool driving, bool isFixed, ReadOnlySpan<byte> userData, string car)
    {
        if (driving != _driving) (_driving, _due) = (driving, now() + WriteSeconds);
        if (isFixed != _fixedSince.HasValue) _fixedSince = isFixed ? DateTime.UtcNow : null;
        if (now() > _due && car.Length > 0 && !userData.IsEmpty)
        {
            _due = double.NaN;
            ReadLater(Path.Combine(Raw.Decode(userData), "player", "TempModFile.svm"), car, _fixedSince);
        }
        if (_read is not { } read) return false;
        _read = null;
        // The driver can have taken another car while the file was read.
        if (read.CarPath != car) return false;
        var isKnown = Sheet is { } sheet && Same(sheet, read);
        if (isKnown && (read.Origin == SetupOrigin.Unknown || read.Origin == Sheet!.Origin)) return false;
        Sheet = read with { UpdateCount = isKnown ? _changes : ++_changes };
        return true;
    }

    /// <summary>A method of its own: a lambda in <see cref="Look"/> would cost memory on every call.</summary>
    private void ReadLater(string path, string car, DateTime? fixedSince) => worker.Run(() => Read(path, car, fixedSince));

    private void Read(string path, string car, DateTime? fixedSince)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || SavedSetups.SheetIn(file) is not { } sheet || !Fits(sheet.CarPath, car)) return;
            var origin = file.LastWriteTimeUtc.AddSeconds(ClockSeconds) >= fixedSince ? SetupOrigin.Series : SetupOrigin.Unknown;
            _read = sheet with { CarPath = car, Origin = origin, Name = _saved.NameOf(sheet, new DirectoryInfo(Path.Combine(file.DirectoryName!, "Settings"))) };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The game writes it just now. The next change between garage and car brings another chance.
            Log.Error("reading the setup on the car", error);
        }
    }

    /// <summary>
    /// The file names the car in its own way: "Corvette_Z06_LMGT3R" for "Chevrolet Corvette Z06 LMGT3.", which the game cuts.
    /// It is not left over from another car when more than half of its words are in the name of this one. Words that only
    /// say what kind of car it is do not count.
    /// </summary>
    internal static bool Fits(string inFile, string car)
    {
        var name = string.Concat(car.Where(char.IsAsciiLetterOrDigit));
        var (words, found) = (0, 0);
        foreach (var word in inFile.Split(['_', ' ', '-', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length == 1 || word.Contains("GT", StringComparison.OrdinalIgnoreCase) || Kinds.Contains(word, StringComparer.OrdinalIgnoreCase)) continue;
            words++;
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) found++;
        }
        return found * 2 > words;
    }

    /// <summary>Fuel and tyre compound do not make another setup.</summary>
    private static bool Same(SetupSheet one, SetupSheet two)
    {
        if (one.Name != two.Name || one.Values.Count != two.Values.Count) return false;
        foreach (var (key, value) in one.Values)
            if (!SvmFile.IsRaceChoice(key) && (!two.Values.TryGetValue(key, out var other) || other != value)) return false;
        return true;
    }
}
