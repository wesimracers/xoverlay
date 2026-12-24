using System.Diagnostics;
using Wsr.App.Windows;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The setup lab and the setups from shops as a part of the app. Neither has a thread of its own: the race thread hands over
/// what happens, the worker thinks. Only whether something arrives in the downloads is watched here, by Windows itself, and
/// not at all when that is switched off.
/// </summary>
/// <param name="gameRuns">Also a game that is only in its menu. Asked only when an add-on could start.</param>
internal sealed class SetupService(SetupLab lab, ShopDesk shops, string downloads, Func<LoopStatus> race, Func<bool> gameRuns) : IAppService
{
    /// <summary>Seconds until another try when the folder is not there: a drive that is not connected.</summary>
    private const double TryAgain = 60;
    private FileSystemWatcher? _watcher;
    private double _triedAt = double.NegativeInfinity;
    private volatile bool _isBroken;

    /// <summary>The desk for setups from shops, with the folders of this Windows user.</summary>
    /// <param name="own">The folder of this Windows user.</param>
    /// <param name="lmu">LMU's folder "UserData", empty when the game is not on this PC.</param>
    public static ShopDesk Shops(UserFolders places, string own, Func<string> lmu, IWorker worker, ISecretStore secrets, Func<IEnumerable<string>> driven) =>
        new(own, Path.Combine(places.Documents, "iRacing", "setups"), () => places.Lmu(lmu()) is { Length: > 0 } userData ? Path.Combine(userData, "player", "Settings") : "", places.Downloads, worker, secrets, new AddOnProgram()) { Driven = driven };

    public string Name => "Setup";

    public ServiceState State
    {
        get
        {
            var (health, text) = lab.State;
            // What the lab needs to know comes first.
            if (health != Health.Attention && shops.State is { } shop) (health, text) = shop;
            return new ServiceState((ServiceHealth)health, text);
        }
    }

    public void Apply(AppSettings settings)
    {
        lab.Apply(settings.SetupLab);
        shops.Apply(settings.Shops);
        Watch();
    }

    public void Check()
    {
        Watch();
        shops.Check(race().Driving, gameRuns);
    }

    private void Watch()
    {
        if (_isBroken || (_watcher is not null && !shops.Watches))
        {
            _watcher?.Dispose();
            (_watcher, _isBroken) = (null, false);
        }
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (_watcher is not null || !shops.Watches || now - _triedAt < TryAgain) return;
        _triedAt = now;
        try
        {
            if (!Directory.Exists(downloads)) return;
            // Only our kinds of files, so that a large download of something else does not wake anybody.
            var watcher = new FileSystemWatcher(downloads) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, Filters = { "*.sto", "*.blap", "*.olap", "*.svm", "*.zip" } };
            watcher.Created += (_, _) => shops.DownloadsChanged();
            watcher.Changed += (_, _) => shops.DownloadsChanged();
            watcher.Renamed += (_, _) => shops.DownloadsChanged();
            watcher.Error += (_, _) => _isBroken = true;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            // What has come while nobody watched.
            shops.DownloadsChanged();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Error("watching the downloads", error);
        }
    }

    public bool Handle(AppCommand command) => lab.Handle(command);

    public void Dispose()
    {
        _watcher?.Dispose();
        shops.Dispose();
    }
}
