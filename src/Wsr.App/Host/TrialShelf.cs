using Wsr.Core.Games.IRacing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>TRIAL ONLY, NEVER COMMITTED: until the real shelf is there.</summary>
internal sealed class TrialShelf(IWorker worker) : ITargetLaps
{
    private volatile IReadOnlyList<TargetChoice> _fitting = [];
    private volatile TargetLap? _best;
    private bool _drove;
    private string _car = "", _track = "";
    public IReadOnlyList<TargetChoice> Fitting => _fitting;
    public TargetChoice? Now => _fitting.Count > 0 ? _fitting[0] : null;
    public string Problem => "";

    public void Look()
    {
        var (car, track) = (_car, _track);
        if (car.Length > 0) worker.Run(() => Search(car, track));
    }

    public void Add(string file)
    {
    }

    public void Follow(RaceState race)
    {
        var drives = race.Frame.Player.Driving && race.Info.PlayerCar.Path.Length > 0;
        if (drives && !_drove)
        {
            (_car, _track) = (race.Info.PlayerCar.Path, race.Info.Track.Path);
            Look();
        }
        _drove = drives;
        race.Target.Choose(_best);
    }

    private void Search(string car, string track)
    {
        var found = new List<(TargetChoice Choice, TargetLap Lap)>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(IRacingFolder.Place, "setups", car), "*.blap", SearchOption.AllDirectories))
        {
            if (BlapFile.Read(File.ReadAllBytes(file)) is not { } read) continue;
            Log.Info($"trial shelf: {Path.GetFileName(Path.GetDirectoryName(file))}: {read.Head.Car} {read.Head.Track} {read.Head.Time}");
            if (read.Head.Track == track) found.Add((new TargetChoice(file, TargetSource.LapFile, read.Head.Driver, Path.GetFileName(file), read.Lap.Time, read.Head.Build, true), read.Lap));
        }
        found.Sort((a, b) => a.Choice.Time.CompareTo(b.Choice.Time));
        _fitting = [.. found.Select(one => one.Choice)];
        _best = found.Count > 0 ? found[0].Lap : null;
    }
}
