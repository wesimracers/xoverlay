using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>What the loop is doing, for the settings screen.</summary>
/// <param name="Sim">The game that runs, also while it gives no data because the driver is in its menu.</param>
/// <param name="Connected">It gives data.</param>
/// <param name="Note">Something worth knowing about the running session, no problem. Usually empty.</param>
internal sealed record LoopStatus(Sim Sim, bool Connected, string Problem, string Track, string Session, string Car, bool Driving, double FramesPerSecond, double WorstStepMs, string CarPath = "", float ShiftRpm = float.NaN, bool Moving = false, bool Racing = false, string GameBuild = "", string Note = "")
{
    public static readonly LoopStatus Idle = new(Sim.None, false, "", "", "", "", false, 0, 0);
}

/// <summary>
/// The race thread. It sleeps until the game has news, a window needs attention or somebody asks something. Then it reads
/// the game, updates the race state and lets the overlays paint. Without a game it looks for one every two seconds.
/// </summary>
internal sealed unsafe class RaceLoop : IRaceAccess, IDisposable
{
    /// <summary>
    /// Milliseconds. A game that says when it has news does it every 17: a little more is enough for the rare signal that gets lost, and
    /// a little less would wake this thread for nothing before every second one.
    /// </summary>
    private const uint WaitForNews = 20, WaitWithGame = 16, WaitInMenu = 100, WaitWhenUnwatched = 200, WaitForAnswer = 20;
    private const double SearchEvery = 2;
    /// <summary>Seconds in which a game that stands still has only taken a break.</summary>
    private const double OnlyAPause = 5;
    private const int NotThere = -1;
    private readonly Thread _thread;
    /// <summary>Never closed: a check or the background thread may still have something to say while the app ends.</summary>
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly IReadOnlyList<IGameReader> _readers;
    private readonly string[] _programs;
    private readonly Frame _frame = new(), _otherFrame = new();
    private readonly RaceState _race;
    private readonly OverlayHost _overlays;
    private readonly Comeback? _comeback;
    private readonly ReplayRace? _replay;
    private readonly IWorker _worker;
    private readonly List<Action<RaceState>> _watchers = [];
    private readonly List<Action> _artists = [];
    private Action<RaceState, Frame, RaceInfo>? _first;
    private Action<IGameReader?, bool>? _looks;
    /// <summary>The game we follow. / One that runs but gives nothing.</summary>
    private IGameReader? _reader, _silent;
    /// <summary>How often each game had news since ours stands still.</summary>
    private readonly int[] _news;
    private bool _looksAround;
    private volatile bool _stop, _isWatched = true;
    private bool _hurries, _isPunctual;
    private volatile Action<RaceState>? _follower;
    private volatile LoopStatus _status = LoopStatus.Idle;
    private readonly Action _pumpStep, _searchStep, _frameStep, _pastStep, _replayStep, _overlayStep;
    private double _nextSearch, _nextStatus;
    /// <summary>When a step with the game has last come to its end, by the clock of the PC: ours can jump ahead.</summary>
    private long _workedAt;
    /// <summary>When a step has last brought a new picture of the race.</summary>
    private double _givenAt;
    private long _framesSeen;
    /// <summary>Milliseconds.</summary>
    private double _worstStep;
    /// <summary>How often .NET had cleaned up, and how many bytes had been used, when that was last different.</summary>
    private (int CleanUps, long Used) _before;

    /// <param name="comeback">Brings a session back after a restart, null = every start is an empty one.</param>
    /// <param name="replay">Knows what was at the moment that a replay of the game shows, null = replays show nothing.</param>
    public RaceLoop(IReadOnlyList<IGameReader> readers, IKnowledge knowledge, IWorker worker, OverlayHost overlays, Comeback? comeback = null, ReplayRace? replay = null)
    {
        (_readers, _overlays, _comeback, _replay, _worker, _programs) = (readers, overlays, comeback, replay, worker, [.. readers.SelectMany(reader => reader.ProcessNames)]);
        _news = [.. readers.Select(_ => NotThere)];
        _race = new RaceState(knowledge, new Waking(worker, _wake));
        _overlays.Attach(_race);
        (_pumpStep, _searchStep, _frameStep, _pastStep, _replayStep, _overlayStep) = (PumpMessages, FindGame, () =>
        {
            Step();
            _workedAt = Stopwatch.GetTimestamp();
        }, () => _comeback!.Go(_race), FollowReplay, () => _overlays.Step(Clock));
        _thread = new Thread(Run) { Name = "race", IsBackground = true };
    }

    public LoopStatus Status => _status;

    /// <summary>A game runs, whether it gives data or not. Ask on the race thread.</summary>
    public bool GameRuns => _reader is not null || _silent?.Problem is not null;

    public void Start() => _thread.Start();

    /// <summary>Follows every frame on the race thread, for example the recorder. Must be quick. Only before <see cref="Start"/>.</summary>
    public void Watch(Action<RaceState> watcher) => _watchers.Add(watcher);

    /// <summary>
    /// Has his turn after the overlays in every pass of the race thread, also between two readings of the game: for whoever draws what glides. Must be quick. Only before <see cref="Start"/>.
    /// </summary>
    public void DrawAlong(Action artist) => _artists.Add(artist);

    /// <summary>
    /// Gets every frame just before the race state does: the recorder, which rounds the numbers so that a replay works with
    /// the same ones. It must be quick and must not throw. Only before <see cref="Start"/>.
    /// </summary>
    public void WatchFirst(Action<RaceState, Frame, RaceInfo> watcher) => _first = watcher;

    /// <summary>
    /// Sees the game itself after every reading, whether that has brought news or not, and null when it has gone: for whoever writes down what the game hands out.
    /// It must be quick. Only before <see cref="Start"/>.
    /// </summary>
    public void WatchGame(Action<IGameReader?, bool> looks) => _looks = looks;

    /// <summary>Runs something on the race thread soon.</summary>
    public void Post(Action action)
    {
        _posts.Enqueue(action);
        _wake.Set();
    }

    public void Follow(Action<RaceState>? everyFrame) => _follower = everyFrame;

    /// <summary>
    /// Somebody besides overlays and engineer needs every picture of the game: the recorder, a page, the window. When nobody at all
    /// does, five looks per second are enough to know what is driven where. Any thread.
    /// </summary>
    public bool IsWatched { get => _isWatched; set => _isWatched = value; }

    double IRaceAccess.Clock => Clock;

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            if (stop.IsCancellationRequested) return;
            try
            {
                answer.SetResult(question(_race));
            }
            catch (Exception error)
            {
                answer.SetException(error);
            }
        });
        return answer.Task.WaitAsync(stop);
    }

    /// <summary>Steady, and it goes on where an earlier part of the session ended, also when the PC was off meanwhile: then it jumps ahead once.</summary>
    private double Clock => (Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) + (_comeback?.Ahead ?? 0);

    /// <summary>The steps with the game end in an error again and again: its last numbers must not stay on the screen as if they were new.</summary>
    private bool FallsOver => _reader is not null && Stopwatch.GetElapsedTime(_workedAt).TotalSeconds > 2;

    /// <summary>
    /// The driver waits for what the background thread finds: the first part of the session, or the texts of the game, without which
    /// iRacing's numbers say nothing. While a game stands still this is true too, and then there is nothing to do.
    /// </summary>
    private bool Waits => _comeback is { IsBusy: true } || (_reader is not null && Clock - _givenAt > 0.25);

    /// <summary>What was recorded before a restart is being played into the race state, as fast as it goes. Any thread.</summary>
    public bool CatchesUp => _comeback is { IsFeeding: true };

    /// <summary>
    /// Whoever has slept for a game without a signal gets his turn last: beside one that takes every core up to sixty milliseconds late, and the rev
    /// lights with him. So the short steps go first. What takes seconds, like catching up, has no hurry beside a game.
    /// </summary>
    private void TakeTurn()
    {
        var isPunctual = !CatchesUp && _replay is not { HasWork: true };
        if (isPunctual != _isPunctual) Thread.CurrentThread.Priority = (_isPunctual = isPunctual) ? ThreadPriority.AboveNormal : ThreadPriority.Normal;
    }

    private void Run()
    {
        // A signal of the game would lift it still higher than the clock does.
        Kernel32.SetThreadPriorityBoost(Kernel32.GetCurrentThread(), never: 1);
        while (!_stop)
        {
            TakeTurn();
            Wait();
            var (began, started) = (Stopwatch.GetTimestamp(), Clock);
            Try("messages", _pumpStep);
            while (_posts.TryDequeue(out var action)) Try("post", action);
            if (_reader is null && started >= _nextSearch) Try("search", _searchStep);
            if (_reader is not null) Try("frame", _frameStep);
            if (FallsOver) _race.GoSilent();
            if (_hurries != Waits) _worker.Hurry(_hurries = !_hurries);
            if (CatchesUp) Try("the past", _pastStep);
            else if (_replay is not null) Try("replay", _replayStep);
            Try("overlays", _overlayStep);
            if (!CatchesUp && Clock - _givenAt < OverlayContext.LongestWait)
                foreach (var artist in _artists) Try("pages", artist);
            _worstStep = Math.Max(_worstStep, Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            if (started < _nextStatus) continue;
            Publish(started);
            CleanUpInTime();
        }
        Try("keeping what was learned", () =>
        {
            _comeback?.End(_race);
            _race.End();
        });
        Try("closing overlays", _overlays.Dispose);
    }

    private void Wait()
    {
        var handles = stackalloc nint[2];
        handles[0] = _wake.SafeWaitHandle.DangerousGetHandle();
        var isNeeded = _isWatched || _follower is not null || _overlays.AnyOn;
        var news = isNeeded ? _reader?.NewsEvent ?? 0 : 0;
        handles[1] = news;
        var time = CatchesUp ? _comeback!.IsWaiting ? WaitForAnswer : 0 : _replay is { HasWork: true } ? 0 : _reader is null ? (uint)(Math.Clamp(_nextSearch - Clock, 0, SearchEvery) * 1000) + 1
            : !isNeeded ? WaitWhenUnwatched : news != 0 ? WaitForNews : _race.Frame.Player.Driving ? WaitWithGame : WaitInMenu;
        User32.MsgWaitForMultipleObjectsEx(news == 0 ? 1u : 2u, handles, Math.Min(time, _overlays.WaitAtMost), User32.QS_ALLINPUT, User32.MWMO_INPUTAVAILABLE);
    }

    private static void PumpMessages()
    {
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE))
        {
            User32.TranslateMessage(message);
            User32.DispatchMessage(message);
        }
    }

    private void FindGame()
    {
        _nextSearch = Clock + SearchEvery;
        _silent = null;
        // One look for all games: Windows needs a millisecond or two for it, and most of the day nobody plays.
        var running = Programs.Running(_programs);
        foreach (var reader in _readers)
        {
            if (!Runs(reader, running)) continue;
            if (reader.Read(_frame) == ReadResult.NoGame)
            {
                _silent = reader;       // it runs but gives nothing: it may know why
                continue;
            }
            _reader = reader;
            Log.Info($"connected to {reader.Sim}");
            return;
        }
        if (_silent is not null) ShowGame(_silent, hasNews: false);
    }

    private static bool Runs(IGameReader reader, IReadOnlyCollection<string> running) => reader.ProcessNames.Count == 0 || reader.ProcessNames.Any(running.Contains);

    /// <summary>
    /// Ours stands still: is there life in another one? A game that did not end well can stay in the background for hours, with its last numbers in the memory.
    /// So what lies there at the first look says nothing, only what is new at the next one. iRacing shows itself only to somebody who looks all the time.
    /// </summary>
    private IGameReader? Other()
    {
        for (var i = 0; i < _news.Length; i++)
            if (_news[i] >= 0 && _readers[i].Read(_otherFrame) == ReadResult.Fresh && ++_news[i] > 1) return _readers[i];
        return null;
    }

    private void FindOthers(IReadOnlyCollection<string> running)
    {
        for (var i = 0; i < _news.Length; i++) _news[i] = _readers[i] != _reader && Runs(_readers[i], running) ? Math.Max(0, _news[i]) : NotThere;
        _looksAround = true;
    }

    /// <summary>Ours goes on, or we have gone over to another one.</summary>
    private void ForgetOthers()
    {
        _looksAround = false;
        for (var i = 0; i < _news.Length; i++)
        {
            if (_news[i] >= 0 && _readers[i] != _reader) _readers[i].Close();
            _news[i] = NotThere;
        }
    }

    private void Step()
    {
        var frame = _frame;
        var result = _reader!.Read(frame);
        ShowGame(_reader, result == ReadResult.Fresh);
        switch (result)
        {
            case ReadResult.Nothing:
                if (Clock - _race.Frame.Clock < 2) return;
                // Paused, frozen or closed. The memory cannot tell: Windows keeps it as long as we hold it open.
                _race.GoSilent();
                if (Clock - _givenAt > OnlyAPause && Other() is { } other)
                {
                    Leave($"stands still, and {other.Sim} runs", other);
                    return;
                }
                if (Clock < _nextSearch) return;
                _nextSearch = Clock + 1;
                var running = Programs.Running(_programs);
                if (Runs(_reader, running)) FindOthers(running);
                else Leave("has closed");
                return;
            case ReadResult.NoGame:
                Leave(Runs(_reader, Programs.Running(_programs)) ? "has no session now" : "has closed");
                return;
        }
        if (_looksAround) ForgetOthers();
        _framesSeen++;
        frame.Clock = _givenAt = Clock;
        if (_comeback?.Holds(_race, _reader, frame) == true) return;
        frame.Clock = Clock;
        var info = _reader.Info;
        _first?.Invoke(_race, frame, info);
        _race.Update(frame, info);
        foreach (var watcher in _watchers) Show(watcher);
        if (_follower is { } follower) Show(follower);
    }

    private void Leave(string why, IGameReader? next = null)
    {
        Log.Info($"{_reader!.Sim} {why}");
        _reader.Close();
        _reader = next;
        ShowGame(null, hasNews: false);
        ForgetOthers();
        _race.GoSilent();
        if (!CatchesUp) _race.Keep();
    }

    /// <summary>
    /// The engineer goes with the picture, also when it shows a replay. The overlays do so only with a replay from a file: in a running session a replay is like the garage, so there is what the driver wants there, and it shows the race that
    /// goes on.
    /// </summary>
    private void FollowReplay()
    {
        var moment = _reader?.Replay ?? ReplayMoment.None;
        _replay!.Settings = _race.Settings;
        _replay.Follow(moment, _reader?.Picture);
        _race.OnScreen = _replay.Race ?? _race;
        var playsFile = _race.Frame.PlaysFile;
        // _overlays.Follow(_race.OnScreen, _replay.IsBehind, moment.Car);  // 261226-112429 CLA
        _overlays.Follow(playsFile ? _race.OnScreen : _race, playsFile && _replay.IsBehind, moment.Car);  // 261226-112429 CLA
    }

    private void Show(Action<RaceState> watcher)
    {
        try
        {
            watcher(_race);
        }
        catch (Exception error)
        {
            Log.Error("watcher", error);
        }
    }

    private void ShowGame(IGameReader? game, bool hasNews)
    {
        try
        {
            _looks?.Invoke(game, hasNews);
        }
        catch (Exception error)
        {
            Log.Error("watching the game", error);
        }
    }

    private void Publish(double now)
    {
        _nextStatus = now + 1;
        var (info, seen, inReplay) = (_race.Info, _race.OnScreen, _race.OnScreen.IsPast);
        // A replay from a file has no session beside it: then this one is what he is looking at.
        var isAlone = inReplay && _replay is { IsPictured: true };
        // A game that was closed, has crashed or hangs with him in the car leaves its last moment behind: nobody drives any more.
        var drives = _reader is not null && _race.Frame.Player.Driving && now - _givenAt < 60;
        var problem = inReplay ? "" : FallsOver ? "The game cannot be read at the moment. The log says why." : (_reader ?? _silent)?.Problem ?? "";
        _status = new LoopStatus((_reader ?? _silent)?.Sim ?? Sim.None, _reader is not null && (_framesSeen > 0 || isAlone), problem, isAlone ? seen.Info.Track.Name : info.Track.Name,
            isAlone ? "Replay" : _race.Session.Name, isAlone ? seen.Info.PlayerCar.Name : info.PlayerCar.Name, drives, _framesSeen, _worstStep, info.PlayerCar.Path, info.PlayerCar.ShiftRpm > 0 ? info.PlayerCar.ShiftRpm : info.PlayerCar.RedlineRpm,
            drives && _race.Frame.Player.Speed > 5, _race.Session is { IsRace: true, Racing: true }, info.GameBuild,
            // isAlone ? "The overlays follow the replay. It holds all cars and the pedals of whoever saved it, but no fuel and no tyres." : inReplay ? "The overlays show the moment in the replay, from your own recording." : _comeback?.Note ?? "");  // 261226-112429 CLA
            isAlone ? "The overlays with \"Show in the garage\" follow the replay. It holds all cars and the pedals of whoever saved it, but no fuel and no tyres." : inReplay && _race.Frame.PlaysFile ? "The overlays with \"Show in the garage\" show the moment in the replay, from your own recording." : inReplay ? "You look at a replay, so the overlays are as in the garage. Your engineer knows the moment in it: ask him." : _comeback?.Note ?? "");  // 261226-153942 CLA
        _framesSeen = 0;
        _worstStep = 0;
    }

    /// <summary>
    /// While .NET cleans up, everything of ours stands still. By itself it does that in the middle of any work, and after four megabytes it takes up to five
    /// milliseconds. Here, after a step and four times as often, it takes half a millisecond, and nobody waits.
    /// </summary>
    private void CleanUpInTime()
    {
        const long enough = 1 << 20;
        var (cleanUps, used) = (GC.CollectionCount(0), GC.GetTotalAllocatedBytes());
        if (cleanUps != _before.CleanUps) _before = (cleanUps, used);
        else if (used - _before.Used > enough) GC.Collect(0, GCCollectionMode.Forced, blocking: true);
    }

    /// <summary>One broken part must never take the others down.</summary>
    private static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            Log.Error(what, error);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        foreach (var reader in _readers) reader.Dispose();
    }

    /// <summary>The background thread, which says when it is done: whoever waits for an answer need not ask all the time.</summary>
    private sealed class Waking(IWorker worker, AutoResetEvent wake) : IWorker
    {
        public void Run(Action job) => worker.Run(() =>
        {
            job();
            wake.Set();
        });
    }
}
