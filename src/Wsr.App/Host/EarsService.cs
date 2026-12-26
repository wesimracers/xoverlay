using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Doctor;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;

namespace Wsr.App.Host;

/// <summary>What the free ears want to know from the rest of the app.</summary>
internal sealed record EarsSurroundings
{
    /// <summary>A game runs, if only in its menu: nothing is fetched beside it.</summary>
    public required Func<bool> GameRuns { get; init; }
    /// <summary>It has a session.</summary>
    public required Func<bool> HasSession { get; init; }
    /// <summary>The engineer may talk, and these are his ears. Any thread.</summary>
    public required Func<bool> InUse { get; init; }
    /// <summary>What the switch "Debug" keeps of them.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;
    /// <summary>Bytes that programs can still get, also where Windows may not put anything on the drive.</summary>
    public Func<ulong> FreeMemory { get; init; } = static () =>
    {
        var status = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        return Kernel32.GlobalMemoryStatusEx(ref status) ? Math.Min(status.Free, status.FreePages) : ulong.MaxValue;
    };
}

/// <summary>
/// The free ears as one part of the app: they come with a click, are awake while a game has a session and the engineer listens with them,
/// and fall asleep some minutes later. What the driver allows the app to use counts for them too.
/// </summary>
internal sealed class EarsService : IAppService, IEarsDesk
{
    /// <summary>After the session or the last question, and between two starts that nobody has asked for.</summary>
    private static readonly TimeSpan StaysAwake = TimeSpan.FromMinutes(5), StartsAgain = TimeSpan.FromMinutes(1);
    /// <summary>In the folder of the Windows user. In the second one lie the ears of whoever got them before there were better ones.</summary>
    public const string Folder = "better-ears", Former = "ears";
    /// <summary>
    /// Bytes that must be free before they wake up, because the game will want some more too, and so that they may stay awake. With less Windows
    /// takes their memory first, but every question would fetch it back from the drive, and the game would stand still for that.
    /// </summary>
    private const ulong Room = 1500UL << 20, LastRoom = 600UL << 20;
    private readonly EarsSurroundings _with;
    private readonly EarsStore _store;
    private readonly EarsStore? _former;
    private readonly TimeProvider _clock;
    private volatile AppSettings _settings = new();
    /// <summary>Timestamps, 0 = never.</summary>
    private long _neededAt, _startedAt;
    /// <summary>Starts in a row that nobody has asked for and that were in vain. Each one reads all the files, so the pauses get longer.</summary>
    private int _vain;
    private string _trouble = "";

    /// <param name="folder">Of this Windows user alone. Shared data is copied from one folder to the other, and nobody shall wait for these files at the start.</param>
    public EarsService(EarsSurroundings with, IWeb web, string folder)
        : this(with, new EarsStore(web, Path.Combine(folder, Folder), EarsParts.All, TimeProvider.System), static folder => new EarsProcess(folder), TimeProvider.System,
            new EarsStore(web, Path.Combine(folder, Former), EarsParts.Former, TimeProvider.System))
    {
    }

    /// <summary>For tests, with files, a helper and a clock of their own.</summary>
    internal EarsService(EarsSurroundings with, EarsStore store, Func<string, IEarsHelper> start, TimeProvider clock, EarsStore? former = null)
    {
        (_with, _store, _former, _clock) = (with, store, former, clock);
        Local = new LocalEars(store, start, Obstacle, clock) { Book = with.Book, Former = former };
        // The rest of a download that nobody goes on with. It may be hundreds of MB.
        if (!HasFormer) former?.Remove();
    }

    public LocalEars Local { get; }

    public string Name => "Free ears";
    public string Page => "Engineer";

    /// <summary>Only while there is something to tell: the engineer himself says who listens.</summary>
    public ServiceState State => _trouble.Length > 0 ? new(Health.Attention, _trouble) : _store.State switch
    {
        { Step: EarsStep.Fetching } state => new(Health.Good, $"{state.Share * 100:F0} % are here"),
        { Step: EarsStep.Waiting } state => new(Health.Waiting, state.Text),
        { Step: EarsStep.Stopped } state => new(Health.Attention, state.Text),
        _ => ServiceState.Off with { Text = "" },
    };

    public void Apply(AppSettings settings)
    {
        // Off is off: whoever does without the engineer gets the memory back at once, and when he comes back that start was not in vain.
        if (_settings.Engineer.On && !settings.Engineer.On)
        {
            Local.Sleep();
            _vain = 0;
        }
        _settings = settings;
    }

    public void Check()
    {
        _store.Look(_with.GameRuns);
        // Without a button to talk with nobody would ever ask them.
        var isNeeded = Local.IsThere && _with.HasSession() && _with.InUse() && _settings.Buttons.Has(CommandKind.Talk);
        if (isNeeded) _neededAt = _clock.GetTimestamp();
        var obstacle = isNeeded || Local.IsAwake ? Obstacle() : "";
        _trouble = !isNeeded ? "" : obstacle.Length > 0 ? obstacle : Local.Fault;
        if (Local.IsAwake)
        {
            if (Since(_startedAt) > StartsAgain) _vain = 0;
            if (obstacle.Length > 0 || Since(Math.Max(_neededAt, Local.Asked)) > StaysAwake) Local.Sleep();
        }
        else if (isNeeded && obstacle.Length == 0 && Since(_startedAt) > StartsAgain * (1 << Math.Min(_vain, 5)))
        {
            _vain++;
            _startedAt = _clock.GetTimestamp();
            Local.Wake();
        }

        TimeSpan Since(long at) => at == 0 ? TimeSpan.MaxValue : _clock.GetElapsedTime(at);
    }

    /// <summary>Why they may not wake up now, or not stay awake. Any thread.</summary>
    private string Obstacle()
    {
        if (_settings.Limits.MaxMemoryMb < IEarsDesk.NeedsMb) return $"With his free ears the app needs up to {IEarsDesk.NeedsMb} MB of memory, and your limit on the page General is {_settings.Limits.MaxMemoryMb} MB. So he does not hear you.";
        return _with.FreeMemory() < (Local.IsAwake ? LastRoom : Room) ? "Too little memory is free for his ears now, and the game comes first. So he does not hear you. Closing other programs helps." : "";
    }

    public bool Handle(AppCommand command) => false;

    public void Dispose()
    {
        _store.Dispose();
        _former?.Dispose();
        Local.Dispose();
    }

    // ---- the settings page, window thread ----

    EarsState IEarsDesk.State => _store.State;
    public long Lacks => _store.Lacks;
    public void Get() => _store.Get();

    public void Remove()
    {
        // As long as it runs, Windows does not let go of the files.
        Local.Sleep();
        _store.Remove();
    }

    public bool HasFormer => _former is { IsReady: true };

    public void RemoveFormer()
    {
        Local.Sleep();
        _former?.Remove();
    }
}
