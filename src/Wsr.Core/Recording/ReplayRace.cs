using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>
/// While the game shows a replay: a second race state, fed from our own recording of that session up to the moment in the
/// picture, so that the same overlays and the engineer can tell what was then. The state of the running session is not touched.
/// It only follows: nothing is ever sent to the game. Without a recording of that moment there is nothing to show.
/// Everything here belongs to the race thread; only files are looked for on the worker.
/// </summary>
public sealed class ReplayRace(Recorder recorder, IWorker worker, TimeProvider? time = null)
{
    /// <summary>Seconds of the session. So far back the picture may hop without a new start. The last stretch before it goes in frame by frame; for what was before, a few of them are enough.</summary>
    private const double Hop = 0.5, LastPart = 240, Coarse = 0.1, Coarser = 0.2, ManyHours = 3 * 3600;
    /// <summary>Seconds of the session. A picture so far from the next recorded frame shows a time nobody has seen.</summary>
    private const double Hole = 2;
    /// <summary>Seconds. A picture that is wound back is followed when it stands or runs again; so short nobody notices that the numbers are late; how often is looked for more, and for another file; when he will not come back to the replay.</summary>
    private const double Rest = 0.3, Blink = 0.1, LookEvery = 2, SearchEvery = 30, Forgotten = 120;
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Frame _frame = new();
    private ReplayMoment _moment = ReplayMoment.None;
    /// <summary>What the recording in hand is about, or the one that is looked for.</summary>
    private string _event = "";
    private Task<ReplayReader?>? _search;
    private ReplayReader? _replay;
    private RaceState? _then;
    private double _begins;
    private long _seen, _wentBack, _behindSince, _looked, _searched;
    private bool _wasThere, _isUseless;

    /// <summary>The race at the moment in the picture, or on its way there after a jump. Null while there is no replay or no recording of it.</summary>
    public RaceState? Race => _moment.EventKey.Length > 0 && _wasThere ? _then : null;

    /// <summary>There is more to play right now: call <see cref="Follow"/> again at once.</summary>
    public bool HasWork { get; private set; }

    /// <summary>The picture has jumped, and <see cref="Race"/> is not there yet.</summary>
    public bool IsBehind => _behindSince != 0 && Since(_behindSince) > Blink;

    /// <summary>Goes a few milliseconds towards the moment in the picture. After every look at the game.</summary>
    public void Follow(ReplayMoment moment)
    {
        HasWork = false;
        if (moment.EventKey.Length == 0)
        {
            (_moment, _behindSince) = (moment, 0);
            // He may want to see it once more.
            if (_event.Length > 0 && Since(_seen) > Forgotten) LetGo();
            return;
        }
        var now = _time.GetTimestamp();
        if (moment.EventKey != _event)
        {
            LetGo();
            _event = moment.EventKey;
        }
        if (moment.Time < _moment.Time) _wentBack = now;
        if (Math.Abs(moment.Time - _moment.Time) > LookEvery) (_looked, _searched) = (0, 0);
        (_moment, _seen) = (moment, now);
        if (_isUseless) return;
        try
        {
            Look();
            if (_replay is { } replay && _then is { } then) Go(replay, then);
        }
        catch (Exception error)
        {
            // Whatever is wrong with the recording stays wrong.
            Log.Error("following a replay", error);
            LetGo();
            (_event, _isUseless) = (moment.EventKey, true);
        }
    }

    private void Go(ReplayReader replay, RaceState then)
    {
        var target = _moment.Time;
        if (target < then.Frame.SessionTime - Hop)
        {
            FallBehind();
            if (Since(_wentBack) < Rest) return;
            then.Forget();
            _frame.Clear();
            replay.Rewind();
        }
        var fine = target - LastPart;
        replay.Step = !(replay.NextSessionTime < fine) ? 0 : replay.EndSessionTime - _begins > ManyHours ? Coarser : Coarse;
        then.Hurries = replay.Step > 0;
        if (!replay.Feed(then, _frame, replay.Step > 0 ? fine : target, Slice) || replay.Step > 0)
        {
            HasWork = true;
            FallBehind();
            return;
        }
        (_wasThere, _behindSince) = (true, 0);
        if (!(target - then.Frame.SessionTime < Hole)) then.GoSilent();
    }

    private void FallBehind() => _behindSince = _behindSince == 0 ? _time.GetTimestamp() : _behindSince;

    /// <summary>Finds the recording of this moment. There can be several of one session, and the one that is being written grows.</summary>
    private void Look()
    {
        if (_search is { IsCompleted: true } search)
        {
            _search = null;
            if (search.GetAwaiter().GetResult() is { } found) Take(found);
        }
        var isInHand = _replay is { } replay && _moment.Time >= _begins;
        if (_search is not null || (isInHand && _moment.Time < _replay!.EndSessionTime + Hole) || !IsTime(ref _looked, LookEvery) || (isInHand && _replay!.LookForMore())) return;
        // What the recorder still holds may be about this moment. It is in the file at the next look.
        recorder.HandOver();
        if (!IsTime(ref _searched, SearchEvery)) return;
        var (moment, begins) = (_moment, _replay is null ? double.NaN : _begins);
        _search = worker.RunAsync(() => Find(moment, begins), CancellationToken.None);
    }

    private bool IsTime(ref long last, double every)
    {
        if (last != 0 && Since(last) < every) return false;
        last = _time.GetTimestamp();
        return true;
    }

    private void Take(ReplayReader found)
    {
        _replay?.Dispose();
        (_replay, _begins, _wasThere) = (found, found.NextSessionTime, false);
        // Everything is worked out at once: when the picture stands still, nobody would come to take in a late result.
        _then = new RaceState(found.Knowledge) { IsPast = true };
    }

    private void LetGo()
    {
        _replay?.Dispose();
        // Nobody waits for it any more.
        _search?.ContinueWith(static late => late.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        (_replay, _then, _search, _event, _wasThere, _isUseless, _behindSince, _looked, _searched) = (null, null, null, "", false, false, 0, 0, 0);
    }

    private double Since(long then) => _time.GetElapsedTime(then).TotalSeconds;

    // ---- worker ----

    /// <summary>The newest recording of this session that begins before this moment. Null when there is none, or when it is the one in hand.</summary>
    /// <param name="inHand">Session time at which that one begins.</param>
    private ReplayReader? Find(ReplayMoment moment, double inHand)
    {
        foreach (var file in RecordingFolder.All(recorder.Folder).Where(file => !RecordingFolder.IsClip(file.Name)).OrderByDescending(file => file.Name, StringComparer.Ordinal))
        {
            ReplayReader? replay = null;
            try
            {
                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    if (RecordingFile.FirstFacts(stream) is not { } facts || facts.EventKey != moment.EventKey) continue;
                replay = new ReplayReader(file.FullName);
                if (!(replay.NextSessionTime <= moment.Time)) continue;
                if (replay.NextSessionTime == inHand) return null;
                RecordingFile.Warm(file.FullName);
                var found = replay;
                replay = null;
                return found;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException || RecordingFile.IsDamage(error))
            {
                Log.Error("looking at a recording", error);
            }
            finally
            {
                replay?.Dispose();
            }
        }
        return null;
    }
}
