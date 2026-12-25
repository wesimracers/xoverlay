using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>
/// The people the driver has marked, in drivers.json. The list is replaced as a whole and never changed, so every thread may
/// read it and see by its reference that there is a new one; the window thread changes it. Erasing races or learning leaves it alone.
/// </summary>
public sealed class DriverMarks
{
    private readonly string _path;
    private readonly IWorker _worker;
    private volatile DriverMark[] _all;
    private volatile string _problem = "";

    public DriverMarks(string folder, IWorker worker)
    {
        (_path, _worker) = (Path.Combine(folder, "drivers.json"), worker);
        var read = SafeFile.Read(_path, bytes => JsonSerializer.Deserialize(bytes, HistoryJson.Default.ListDriverMark));
        if (read is null && File.Exists(_path)) _problem = $"Your marked drivers could not be read.{KeepUnreadable()}";
        _all = read is null ? [] : [.. read.Where(mark => mark is not null && (mark.DriverId > 0 || mark.Name.Length > 0))];
    }

    private string KeepUnreadable()
    {
        try
        {
            var kept = _path + ".unreadable";
            File.Copy(_path, kept, overwrite: true);
            return $" The old file is kept as {Path.GetFileName(kept)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("keeping marked drivers", error);
            return "";
        }
    }

    /// <summary>Shown on the page of the marks. Empty = all is well.</summary>
    public string Problem => _problem;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<DriverMark> All => _all;

    /// <summary>Marks somebody, or changes the note of a mark where it stands.</summary>
    public void Set(DriverMark mark) => Store(_all.Any(known => IsSame(known, mark)) ? [.. _all.Select(known => IsSame(known, mark) ? mark : known)] : [mark, .. _all]);

    /// <summary>Several at once, for example from the old app. Who is marked already keeps his note.</summary>
    public void Add(IEnumerable<DriverMark> marks) => Store([.. _all, .. marks.Where(mark => !_all.Any(known => IsSame(known, mark))).DistinctBy(mark => $"{mark.Sim} {mark.DriverId} {(mark.DriverId > 0 ? "" : mark.Name)}")]);

    public void Remove(DriverMark mark) => Store([.. _all.Where(known => !IsSame(known, mark))]);

    public DriverMark? Of(Sim sim, long driverId, string name) => _all.FirstOrDefault(mark => mark.Sim == sim && mark.Fits(new DriverEntry { DriverId = driverId, Name = name }));

    /// <summary>Cars with a marked driver in them.</summary>
    public IReadOnlySet<int> CarsIn(RaceInfo info)
    {
        var all = _all;
        return info.Drivers.OfType<DriverEntry>().Where(driver => all.Any(mark => mark.Sim == info.Sim && mark.Fits(driver))).Select(driver => driver.CarIndex).ToHashSet();
    }

    private static bool IsSame(DriverMark one, DriverMark two) => one.Sim == two.Sim && one.DriverId == two.DriverId && (one.DriverId > 0 || one.Name == two.Name);

    private void Store(DriverMark[] all)
    {
        _all = all;
        _worker.Run(() =>
        {
            // Only the newest list matters, and somebody who was removed must not stay in an old version of the file.
            if (!ReferenceEquals(all, _all)) return;
            try
            {
                SafeFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes([.. all], HistoryJson.Default.ListDriverMark), keepOld: false);
                _problem = "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("saving marked drivers", error);
                _problem = "Your marked drivers could not be saved. Is the disk full?";
            }
        });
    }
}
