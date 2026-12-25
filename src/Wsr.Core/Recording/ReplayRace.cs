using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>
/// While the game shows a replay: a second race state, fed from our own recording of that session up to the moment in the
/// picture, so that the same overlays and the engineer can tell what was then. The state of the running session is not touched.
/// It only follows: nothing is ever sent to the game. Without a recording of that moment there is something to show only when the
/// game plays a replay from a file and hands out its cars: then a third race state takes them from there, and nobody knows what was
/// before he looked. Everything here belongs to the race thread; only files are looked for on the worker.
/// </summary>
/// <param name="known">What the app has learned about tracks and cars. A replay adds nothing to it.</param>
public sealed class ReplayRace(Recorder recorder, IWorker worker, TimeProvider? time = null, IKnowledge? known = null)
{
    /// <summary>Seconds of the session. So far back the picture may hop without a new start. The last stretch before it goes in frame by frame; for what was before, a few of them are enough.</summary>
    private const double Hop = 0.5, LastPart = 240;
    /// <summary>Seconds of the session. A picture so far from the next recorded frame shows a time nobody has seen.</summary>
    private const double Hole = 2;
    /// <summary>Seconds. A picture that is wound back is followed when it stands or runs again; so short nobody notices that the numbers are late; how often is looked for more, and for another file; when he will not come back to the replay.</summary>
    private const double Rest = 0.3, Blink = 0.1, LookEvery = 2, SearchEvery = 30, Forgotten = 120;
    /// <summary>Seconds after which a picture that has not changed is taken in once more.</summary>
    private const double StandsStill = 0.05;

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
    /// <summary>The race out of the pictures of the game: what it has taken in last, by which clock, and the newest picture it was shown.</summary>
    private RaceState? _pictured;
    private (int Session, double Time, double Clock, long At, long Tick) _taken;
    private double _newest;

    /// <summary>The race at the moment in the picture, or on its way there after a jump. Null while there is no replay or nobody knows anything about it.</summary>
    public RaceState? Race => !_wasThere ? null : IsPictured ? _pictured : _moment.EventKey.Length > 0 ? _then : null;

    /// <summary>What there is comes from the game itself, not from our own recording.</summary>
    public bool IsPictured { get; private set; }

    /// <summary>The driver's choices. A recording brings those of its evening along.</summary>
    public RaceSettings Settings { get; set; } = new();

    /// <summary>There is more to play right now: call <see cref="Follow"/> again at once.</summary>
    public bool HasWork { get; private set; }

    /// <summary>The picture has jumped, and <see cref="Race"/> is not there yet.</summary>
    public bool IsBehind => _behindSince != 0 && Since(_behindSince) > Blink;

    /// <summary>Goes a few milliseconds towards the moment in the picture. After every look at the game.</summary>
    /// <param name="picture">What the game itself hands out of that moment, see <see cref="IGameReader.Picture"/>.</param>
    public void Follow(ReplayMoment moment, ReplayPicture? picture = null)
    {
        HasWork = false;
        if (picture is null) LeavePictures();
        if (moment.EventKey.Length == 0)
        {
            _moment = moment;
            if (picture is not null) Take(picture.Frame, picture.Info);
            else _behindSince = 0;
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
        try
        {
            if (!_isUseless) Look();
            var isRecorded = _replay is not null && moment.Time >= _begins && moment.Time < _replay.EndSessionTime + Hole;
            if (picture is not null && !isRecorded)
            {
                // The first look for a recording takes a moment: whoever does not wait for it changes his mind right afterwards.
                if (_search is null || IsPictured) Take(picture.Frame, picture.Info);
                return;
            }
            LeavePictures();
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
        replay.Step = !(replay.NextSessionTime < fine) ? 0 : ReplayReader.StepThrough(replay.EndSessionTime - _begins);
        then.Hurries = replay.Step > 0;
        if (!replay.Feed(then, _frame, replay.Step > 0 ? fine : target, ReplayReader.Slice) || replay.Step > 0)
        {
            HasWork = true;
            FallBehind();
            return;
        }
        (_wasThere, _behindSince) = (true, 0);
        if (!(target - then.Frame.SessionTime < Hole)) then.GoSilent();
    }

    /// <summary>
    /// The race state goes on with this picture. Wound back it begins anew when the picture rests, and knows the pace of the cars already; what lies
    /// between two pictures that are far apart nobody has seen, as after a restart of the app.
    /// </summary>
    private void Take(Frame picture, RaceInfo info)
    {
        var now = _time.GetTimestamp();
        if (!IsPictured) (IsPictured, _wasThere, _newest, _taken) = (true, false, picture.SessionTime, (picture.SessionIndex, picture.SessionTime, 0, now, -1));
        var race = _pictured ??= new RaceState(new BorrowedKnowledge(known ?? NoKnowledge.Instance)) { IsPast = true, Settles = 0.5 };
        if (picture.SessionTime < _newest) _wentBack = now;
        _newest = picture.SessionTime;
        var (step, passed) = (picture.SessionTime - _taken.Time, Since(_taken.At));
        if (step < -Hop || picture.SessionIndex != _taken.Session)
        {
            FallBehind();
            if (Since(_wentBack) < Rest) return;
            race.Keep();
            race.Forget();
            step = 0;
        }
        // A picture that stands still brings no news, but whoever has just begun must get through his first seconds.
        else if (step < 0 || (picture.Tick == _taken.Tick && passed < StandsStill)) return;
        // The clock runs with the picture, and beside one that stands still like any other.
        _taken = (picture.SessionIndex, picture.SessionTime, _taken.Clock + Math.Max(step, Math.Min(passed, 1)), now, picture.Tick);
        (picture.Clock, race.Settings) = (_taken.Clock, Settings);
        race.Update(picture, info);
        if (race.Session.Settling) FallBehind();
        else (_wasThere, _behindSince) = (true, 0);
    }

    private void LeavePictures()
    {
        if (!IsPictured) return;
        (_pictured, IsPictured, _wasThere, _behindSince) = (null, false, false, 0);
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
        var isInHand = _replay is not null && _moment.Time >= _begins;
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
        LeavePictures();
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
        foreach (var file in RecordingFolder.Newest(recorder.Folder))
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
