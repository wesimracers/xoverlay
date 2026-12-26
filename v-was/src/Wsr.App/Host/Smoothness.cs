using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.History;
using Wsr.Core.Race;
using Wsr.Core.Review;

namespace Wsr.App.Host;

/// <summary>
/// Watches how smoothly the game runs, and what this app did at the same time. That costs two comparisons per frame and five
/// numbers per second; what the rest of the PC was doing, Windows is asked only in the moment of a hitch. When no races are
/// kept, nothing is watched. All on the race thread, the questions to Windows on the background thread.
/// </summary>
internal sealed class Smoothness
{
    private readonly RaceMemory _memory;
    private readonly RaceLoop _loop;
    private readonly OverlayHost _overlays;
    private readonly Worker _worker;
    private readonly Func<TimeSpan> _helper;
    /// <summary>The games, and our helper, which has the same name as we.</summary>
    private readonly string[] _notForeign;
    private HitchWatch? _watch;
    private LoopStatus? _status;
    private string _track = "";
    private int _epoch = -1;
    private double _before, _second, _askAgain = double.PositiveInfinity;
    private TimeSpan _background, _cleanUp, _processor;
    /// <summary>The first look at the other programs, only for the background thread.</summary>
    private (Dictionary<string, TimeSpan> Programs, long At, int Memory) _first = ([], 0, 0);

    /// <param name="helper">Processor time of a helper program of ours. What it does counts as done by us.</param>
    /// <param name="games">Their programs, without ".exe".</param>
    public Smoothness(RaceMemory memory, RaceLoop loop, OverlayHost overlays, Worker worker, Func<TimeSpan> helper, IEnumerable<string> games)
    {
        (_memory, _loop, _overlays, _worker, _helper, _notForeign) = (memory, loop, overlays, worker, helper, [.. games, Path.GetFileNameWithoutExtension(Environment.ProcessPath!)]);
        memory.Smoothness = () => _watch?.Report;
        loop.Watch(Follow);
    }

    private void Follow(RaceState race)
    {
        if (!_memory.Keeps)
        {
            _watch = null;
            return;
        }
        if (race.Info.SessionId != race.Frame.SessionId) return;
        if (_watch is null || race.Epoch != _epoch)
        {
            _watch ??= new HitchWatch();
            _watch.Begin(sameTrack: race.Info.Track.Key == _track);
            (_epoch, _track) = (race.Epoch, race.Info.Track.Key);
        }
        // The loop has a new status once per second.
        if (!ReferenceEquals(_loop.Status, _status))
        {
            _status = _loop.Status;
            TakeSecond(race.Now);
        }
        if (_watch.Look(race.Frame)) Ask(race.Now);
        if (race.Now >= _askAgain) AskAgain();
        _before = race.Now;
    }

    private void TakeSecond(double now)
    {
        var (background, cleanUp, processor) = (_worker.Busy, GC.GetTotalPauseDuration(), Usage.Worked + _helper());
        // After a break without a game the difference would be more than a second's work.
        if (now - _second < 2) _watch!.Note(new OwnSecond(_before, (float)_status!.WorstStepMs, (float)(_overlays.Costs.Sum(cost => cost.Microseconds) / 1000), Since(background, _background), Since(cleanUp, _cleanUp), Since(processor, _processor)));
        (_background, _cleanUp, _processor, _second) = (background, cleanUp, processor, now);

        // A helper that has ended takes its time with it.
        static float Since(TimeSpan now, TimeSpan before) => (float)Math.Max(0, (now - before).TotalMilliseconds);
    }

    /// <summary>How full the memory is now, and the first of two looks at what the other programs use.</summary>
    private void Ask(double now)
    {
        if (!double.IsPositiveInfinity(_askAgain)) return;
        _askAgain = now + 1;
        _worker.Run(() => _first = (Programs.Times(), Stopwatch.GetTimestamp(), MemoryLoad()));
    }

    private void AskAgain()
    {
        _askAgain = double.PositiveInfinity;
        _worker.Run(() =>
        {
            var program = BusyProgram.Between(_first.Programs, Programs.Times(), Stopwatch.GetElapsedTime(_first.At), _notForeign);
            var memory = _first.Memory;
            _loop.Post(() => _watch?.Note(memory, program));
        });
    }

    /// <summary>Percent, 0 when Windows does not say it.</summary>
    internal static int MemoryLoad()
    {
        var status = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        return Kernel32.GlobalMemoryStatusEx(ref status) ? (int)status.Load : 0;
    }
}
