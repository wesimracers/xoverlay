using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Windows;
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
    /// <summary>On the thread of the window.</summary>
    public required Action<Action> Post { get; init; }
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
    /// <summary>In the folder of the Windows user.</summary>
    public const string Folder = "ears";
    /// <summary>
    /// Bytes that must be free before they wake up, because the game will want some more too, and so that they may stay awake. With less Windows
    /// takes their memory first, but every question would fetch it back from the drive, and the game would stand still for that.
    /// </summary>
    private const ulong Room = 1500UL << 20, LastRoom = 600UL << 20;
    /// <summary>Milliseconds of a try: the longest one, what is still recorded after the button is up, and until an answer comes.</summary>
    private const int LongestTry = 20_000, Tail = 250, LongestWait = 60_000;
    private readonly EarsSurroundings _with;
    private readonly EarsStore _store;
    private readonly Microphone _microphone;
    private readonly TimeProvider _clock;
    private volatile AppSettings _settings = new();
    private TaskCompletionSource? _letGo;
    /// <summary>Timestamps, 0 = never.</summary>
    private long _neededAt, _startedAt;
    /// <summary>Starts in a row that nobody has asked for and that were in vain. Each one reads all the files, so the pauses get longer.</summary>
    private int _vain;
    private string _trouble = "";

    /// <param name="folder">Of this Windows user alone. Shared data is copied from one folder to the other, and nobody shall wait for these files at the start.</param>
    public EarsService(EarsSurroundings with, IWeb web, ISoundSystem sound, string folder)
        : this(with, sound, new EarsStore(web, Path.Combine(folder, Folder), EarsParts.All, TimeProvider.System), static folder => new EarsProcess(folder), TimeProvider.System)
    {
    }

    /// <summary>For tests, with files, a helper and a clock of their own.</summary>
    internal EarsService(EarsSurroundings with, ISoundSystem sound, EarsStore store, Func<string, IEarsHelper> start, TimeProvider clock)
    {
        (_with, _microphone, _store, _clock) = (with, new Microphone(sound), store, clock);
        Local = new LocalEars(store, start, Obstacle, clock);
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
        var isNeeded = _store.IsReady && _with.HasSession() && _with.InUse() && _settings.Buttons.Has(CommandKind.Talk);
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

    public bool IsListening => _letGo is { Task.IsCompleted: false };
    public string Heard { get; private set; } = "";

    public void Listen(bool on)
    {
        if (on == IsListening) return;
        if (on) _ = TryAsync(_letGo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        else _letGo!.TrySetResult();
        Heard = on ? "" : "One moment.";
    }

    /// <summary>The same way as over the radio: the same microphone, the same ears.</summary>
    /// <param name="letGo">Completes when the button is up. The newest try is the one that counts.</param>
    private async Task TryAsync(TaskCompletionSource letGo)
    {
        string heard;
        try
        {
            var engineer = _settings.Engineer;
            var session = await Local.OpenAsync("", engineer.Language, [], CancellationToken.None).ConfigureAwait(false);
            using (_microphone.Record(engineer.Microphone, Local.SampleRate, session.Send))
            {
                await Task.WhenAny(letGo.Task, Task.Delay(LongestTry)).ConfigureAwait(false);
                await Task.Delay(Tail).ConfigureAwait(false);
            }
            using var patience = new CancellationTokenSource(LongestWait);
            var text = await session.FinishAsync(patience.Token).ConfigureAwait(false);
            heard = text.Length > 0 ? $"He has heard: \"{text}\"" : _microphone.Problem is { Length: > 0 } problem ? problem : "He has heard nothing that he could understand. Hold the button while you speak, and try again.";
        }
        catch (AiException error)
        {
            heard = error.Error.Message;
        }
        catch (Exception error)
        {
            if (error is not OperationCanceledException) Log.Error("trying the free ears", error);
            heard = "That took too long. Please try again.";
        }
        letGo.TrySetResult();
        _with.Post(() =>
        {
            if (_letGo == letGo) Heard = heard;
            MainWindow.Current?.Refresh();
        });
    }
}
