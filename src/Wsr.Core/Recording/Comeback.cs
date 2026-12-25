using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>
/// After a restart of the app or the PC in the middle of a session: the race state gets back everything an earlier run of the
/// app has recorded of it, and goes on live from there. The frames of the recording go through the same race state in short
/// slices, so that windows and buttons stay alive; so long the race state is silent and the frames of the game are kept back.
/// What nobody saw stays a hole, and the race state marks it by itself.
/// A wrong race is far worse than an empty one: whatever is not certain, damaged or slow ends in a clean start and one line.
/// </summary>
public sealed class Comeback(Recorder recorder, IWorker worker, TimeProvider? time = null)
{
    /// <summary>The newest recordings, of which the first facts are read, and those among them that are looked at to their end because they may be the one.</summary>
    private const int MostFiles = 30, MostLooks = 5, MostTries = 2;
    /// <summary>Seconds. Older recordings are not looked at, and one that was tried before must have grown by so much since. Who begins empty so early has lost nothing.</summary>
    private const double Oldest = 6 * 3600, LeastGrowth = 60, Early = 60;
    /// <summary>Seconds to find the recording, to wait for what is worked out in the background, and to take all of it in.</summary>
    private const double PatienceToFind = 8, PatienceToThink = 8, PatienceToFeed = 20;
    /// <summary>Seconds. The last part goes in frame by frame. What was before does not need so many: LMU itself measures its cars five times a second.</summary>
    private const double LastPart = 600, Coarse = 0.1, Coarser = 0.2, ManyHours = 3 * 3600;
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(5);

    private enum Stage : byte { Decided, Looking, Feeding }

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Frame _past = new();
    private readonly List<GameReport> _reports = [];
    private Stage _stage;
    private long _session, _since, _ticks;
    /// <summary>Frames of this session have got through before its first part was looked for. / The note about the last try is still there.</summary>
    private bool _hasPassed, _isTried;
    private Task<Find>? _search;
    private Find _found = Find.Nothing;
    /// <summary>From this session time on every frame is taken.</summary>
    private double _fineFrom;
    /// <summary>The newest frame that was kept back.</summary>
    private (double SessionTime, double Clock, long Tick) _kept;
    private volatile string _note = "";

    /// <param name="Reason">Why nothing is taken up although there is something, for the driver. Empty when there is nothing.</param>
    private sealed record Find(ReplayReader? Replay, string File, RaceInfo Facts, string Reason)
    {
        public static readonly Find Nothing = new(null, "", RaceInfo.Empty, "");

        /// <summary>It is so long that only its end is taken.</summary>
        public bool IsCut { get; init; }

        public static Find Not(string reason) => Nothing with { Reason = reason };
    }

    /// <summary>One line for the start page about the running session, empty when there is nothing to say. Any thread.</summary>
    public string Note => _note;

    /// <summary>The past is being played: call <see cref="Go"/> again at once.</summary>
    public bool IsFeeding => _stage == Stage.Feeding;

    /// <summary>It is looking for the first part of the session, or playing it: until then nobody sees anything of the race.</summary>
    public bool IsBusy => _stage != Stage.Decided;

    /// <summary>It stands still for a moment, until something is worked out in the background.</summary>
    public bool IsWaiting { get; private set; }

    /// <summary>Seconds that our clock is ahead of the PC's: it goes on where the recording ended, also when the PC was off meanwhile.</summary>
    public double Ahead { get; private set; }

    /// <summary>Runs with every frame of the past, on the race thread.</summary>
    public Action<RaceState>? Each { get; set; }

    /// <summary>The race state is where it was. The recording says when the session was first seen.</summary>
    public Action<RaceState, RecordingAbout>? Done { get; set; }

    /// <summary>Seconds. Of a session that is longer only so much of its end is taken up. Shorter in a test.</summary>
    internal double Longest { get; set; } = 6 * 3600;

    private string Tried => Path.Combine(recorder.Folder, "taken-up.txt");
    private string LeftOver => Path.Combine(recorder.Folder, "left-over.txt");

    // ---- race thread ----

    /// <summary>The app ends, perhaps in the middle of it. A race state that has only half of the past must not teach anybody anything.</summary>
    public void End(RaceState race)
    {
        if (_stage == Stage.Feeding) Stop(race, "");
        AllIsWell();
    }

    /// <summary>This run of the app has survived the recording it has taken up: that one may be tried again.</summary>
    private void AllIsWell()
    {
        if (!_isTried) return;
        _isTried = false;
        worker.Run(() => RecordingFolder.TryDelete(Tried));
    }

    /// <summary>
    /// A session has ended that is worth no entry: he has hardly driven, or his teammate still sits in the car. Its recording
    /// stays as long as he may come back to it.
    /// </summary>
    public void Leave(long session)
    {
        if (_session == 0)
        {
            // An invented race: nobody ever looks for its first part.
            recorder.Drop(session);
            return;
        }
        // It goes on in this one just now.
        var inUse = _found.File;
        worker.Run(() =>
        {
            if (recorder.FilesOf(session).Where(file => file != inUse).Select(file => (recorder.Now, file)).ToList() is { Count: > 0 } more) WriteLeftOvers([.. LeftOvers(), .. more]);
        });
    }

    /// <summary>Every frame of the game goes through here first. True = it is kept back, and nobody else may see it.</summary>
    public bool Holds(RaceState race, IGameReader reader, Frame live)
    {
        if (live.SessionId != _session) Begin(race, live.SessionId);
        if (_stage == Stage.Decided)
        {
            live.Tick += _ticks;
            foreach (var report in _reports) live.Report(report);
            _reports.Clear();
            return false;
        }
        // A replay in place of the session shows nobody: which one it is must wait until the game is back in it.
        if (_stage == Stage.Looking && live is { CarCount: 0, Player.InReplay: true })
        {
            (_hasPassed, _since) = (true, _time.GetTimestamp());
            return false;
        }
        _kept = (live.SessionTime, live.Clock, live.Tick);
        if (_stage == Stage.Looking) Look(race, reader, live);
        if (_stage == Stage.Decided) return false;
        _reports.AddRange(live.Reports.AsSpan(0, live.ReportCount));
        race.GoSilent();
        return true;
    }

    private void Begin(RaceState race, long session)
    {
        if (_stage == Stage.Feeding) Stop(race, "");
        LetGo();
        AllIsWell();
        _reports.Clear();
        (_stage, _session, _since, _ticks, _hasPassed, _note) = (Stage.Looking, session, _time.GetTimestamp(), 0, false, "");
        // The file of the session before is complete then, should it be this one after all.
        recorder.End();
    }

    private void Look(RaceState race, IGameReader reader, Frame live)
    {
        // The facts can come a little later than the numbers.
        if (_search is null && reader.Info.SessionId == live.SessionId)
        {
            var now = SessionMoment.Of(live, reader.Info, recorder.Now);
            _search = worker.RunAsync(() => FindPart(now), CancellationToken.None);
        }
        if (_search is not { IsCompleted: true } search)
        {
            if (_time.GetElapsedTime(_since).TotalSeconds < PatienceToFind) return;
            LetGo();
            (_stage, _note) = (Stage.Decided, NoteOn(live.SessionTime > Early ? "looking for its first part took too long" : ""));
            return;
        }
        _search = null;
        _found = search.IsCompletedSuccessfully ? search.Result : Find.Not("the recording of its first part could not be read");
        if (search.Exception is { } error) Log.Error("looking for the first part of this session", error);
        var inUse = _found.File;
        worker.Run(() => TidyUp(inUse));
        if (_found.Replay is not { } replay)
        {
            (_stage, _note) = (Stage.Decided, NoteOn(_found.Reason));
            return;
        }
        // The race state must begin with the first frame of the past.
        if (_hasPassed) race.Forget();
        (replay.SessionId, replay.WithSettings) = (_session, false);
        recorder.KnownThen = replay.Knowledge;
        // Somebody may have come or gone since the search began.
        reader.GoOnFrom(_found.Facts, SessionMoment.Places(reader.Info, _found.Facts));
        _fineFrom = replay.Step > 0 ? replay.EndSessionTime - LastPart : double.PositiveInfinity;
        (_stage, _since, _isTried, _note) = (Stage.Feeding, _time.GetTimestamp(), true, "Catching up with the session so far.");
        Log.Info("an earlier part of this session is taken up");
    }

    /// <summary>Plays the next few milliseconds of the past.</summary>
    public void Go(RaceState race)
    {
        if (_stage != Stage.Feeding) return;
        var (replay, spent) = (_found.Replay!, _time.GetElapsedTime(_since).TotalSeconds);
        replay.WaitsForAnswers = spent < PatienceToThink;
        if (IsWaiting = replay.WaitsForAnswers && race.IsThinking) return;
        try
        {
            if (!replay.Feed(race, _past, _fineFrom, Slice, Each))
            {
                if (spent > PatienceToFeed) Stop(race, "reading its first part took too long");
            }
            else if (replay.Step > 0) (replay.Step, _fineFrom) = (0, double.PositiveInfinity);
            else if (replay.Damaged > 0) Stop(race, "the recording of its first part is damaged");
            else GoOn(race, replay);
        }
        catch (Exception error)
        {
            Log.Error("taking up a session", error);
            Stop(race, "the recording of its first part could not be read");
        }
        race.GoSilent();
    }

    /// <summary>All of it is in. The next frame of the game is the first one after the hole.</summary>
    private void GoOn(RaceState race, ReplayReader replay)
    {
        var hole = double.IsNaN(_kept.SessionTime) ? 0 : Math.Max(0, _kept.SessionTime - replay.EndSessionTime);
        Ahead += Math.Max(0, replay.EndClock + hole - _kept.Clock);
        _ticks = Math.Max(0, _past.Tick + (long)(hole * 60) + 1 - _kept.Tick);
        recorder.KnownThen = null;
        recorder.GoOn(race, _session, _found.File, replay.GoodBytes, replay.NextNumber);
        Done?.Invoke(race, replay.About);
        var laps = race.Me >= 0 ? race.Laps[race.Me].All.Length : 0;
        var known = _found.IsCut ? $"the last {Longest / 3600:F0} hours are" : laps == 0 ? "its beginning is" : laps == 1 ? "1 lap is" : $"{laps} laps are";
        _note = $"This session goes on: {known} known again{(hole < 2 ? "" : hole < 90 ? $", {hole:F0} seconds are missing" : $", {hole / 60:F0} minutes are missing")}.";
        LetGo();
        _stage = Stage.Decided;
    }

    /// <summary>Back to an empty race state.</summary>
    private void Stop(RaceState race, string reason)
    {
        race.Forget();
        recorder.KnownThen = null;
        LetGo();
        (_stage, _note) = (Stage.Decided, NoteOn(reason));
    }

    private static string NoteOn(string reason) => reason.Length == 0 ? "" : $"This session starts empty: {reason}.";

    private void LetGo()
    {
        _found.Replay?.Dispose();
        _found = Find.Nothing;
        // Nobody waits for it any more.
        _search?.ContinueWith(static late => late.Result.Replay?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        _search = null;
    }

    // ---- worker ----

    private Find FindPart(SessionMoment now)
    {
        var (frame, looks) = (new Frame(), 0);
        foreach (var file in RecordingFolder.Newest(recorder.Folder).Take(MostFiles))
        {
            if (looks == MostLooks) break;
            var replay = Open(file.FullName, now.Info);
            try
            {
                if (replay is null) continue;
                looks++;
                if (replay.ReadEnd(frame) is not { } facts || (now.At - replay.EndedAt).TotalSeconds > Oldest) continue;
                switch (now.With(SessionMoment.Of(frame, facts, replay.EndedAt)))
                {
                    case Kinship.Unsure: return Find.Not("an earlier recording looks like it, but that is not certain");
                    case Kinship.Same:
                        if (WhyNot(replay, file.Name) is { Length: > 0 } reason) return Find.Not(reason);
                        var found = new Find(replay, file.Name, facts, "") { IsCut = Prepare(replay, file) };
                        replay = null;
                        return found;
                }
            }
            finally
            {
                replay?.Dispose();
            }
        }
        return Find.Nothing;
    }

    private List<(DateTimeOffset Left, string File)> LeftOvers()
    {
        var left = new List<(DateTimeOffset, string)>();
        foreach (var line in SafeFile.Read(LeftOver, bytes => Encoding.UTF8.GetString(bytes).Split('\n')) ?? [])
            if (line.Split('\t') is [var at, var file] && DateTimeOffset.TryParse(at, out var when) && Path.GetFileName(file) == file) left.Add((when, file));
        return left;
    }

    private void WriteLeftOvers(List<(DateTimeOffset Left, string File)> left)
    {
        if (left.Count > 0) SafeFile.Write(LeftOver, Encoding.UTF8.GetBytes(string.Join('\n', left.Select(one => $"{one.Left:O}\t{one.File}"))), keepOld: false);
        else RecordingFolder.TryDelete(LeftOver);
    }

    /// <summary>What was left over goes when nobody can come back to it any more.</summary>
    /// <param name="inUse">He has come back to this one.</param>
    private void TidyUp(string inUse)
    {
        if (LeftOvers() is not { Count: > 0 } left) return;
        var stays = left.FindAll(one => one.File != inUse && (recorder.Now - one.Left).TotalSeconds < Oldest);
        foreach (var (_, file) in left.Except(stays).Where(one => one.File != inUse)) RecordingFolder.TryDelete(Path.Combine(recorder.Folder, file));
        if (stays.Count < left.Count) WriteLeftOvers(stays);
    }

    /// <summary>Null when it is no recording, about something else, or closed to us.</summary>
    private static ReplayReader? Open(string path, RaceInfo now)
    {
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                if (RecordingFile.FirstFacts(file) is not { } first || !SessionMoment.CanBe(first, now)) return null;
            return new ReplayReader(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException || RecordingFile.IsDamage(error))
        {
            Log.Error("looking at a recording", error);
            return null;
        }
    }

    /// <summary>
    /// A recording is tried twice: if this app falls over it, he must not be left without the app. Once is no proof, he may have
    /// started it again only because he was impatient. When the app has ended as it should or the recording has gone on since,
    /// all was well. What cannot be noted is not tried.
    /// </summary>
    private string WhyNot(ReplayReader replay, string file)
    {
        if (replay.About.App != RecordingAbout.ThisApp) return "its first part was recorded by another version of this app";
        var (name, end) = (RecordingFolder.WithoutMark(file), replay.EndSessionTime);
        var tries = File.Exists(Tried) && File.ReadAllText(Tried).Split('\n') is [var before, var until, var count, ..] && before == name && double.TryParse(until, out var tried) && end < tried + LeastGrowth
            && int.TryParse(count, out var known) ? known : 0;
        if (tries >= MostTries) return "reading its first part failed twice";
        SafeFile.Write(Tried, Encoding.UTF8.GetBytes($"{name}\n{end:R}\n{tries + 1}\n"), keepOld: false);
        return "";
    }

    /// <summary>Chooses how much of a long recording is taken. True = only its end.</summary>
    private bool Prepare(ReplayReader replay, FileInfo file)
    {
        var isCut = replay.EndSessionTime - replay.NextSessionTime > Longest;
        if (isCut) replay.JumpTo(replay.EndSessionTime - Longest);
        var seconds = replay.EndSessionTime - replay.NextSessionTime;
        replay.Step = seconds > ManyHours ? Coarser : seconds > 3 * LastPart ? Coarse : 0;
        RecordingFile.Warm(file.FullName);
        return isCut;
    }
}
