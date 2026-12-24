using Wsr.Core.Net;
using Wsr.Core.Race;

namespace Wsr.Core.Chat;

public sealed partial class ChatDesk
{
    private const double LongestRecording = 30, HeldAfter = 0.6, SilenceLasts = 600, OpeningTakes = 10, WritingTakes = 20, FreshFrame = 2, LongAway = 60, EngineerPause = 1.5, VoiceRests = 60;
    private const int ReadAtOnce = 3, MostTries = 12;

    private sealed record Dictation(double Since, TaskCompletionSource Done);

    /// <param name="asked">The driver pressed a button for it: it goes on in corners, and waits for the engineer.</param>
    private sealed class Reading(List<(string Text, ChatMessage? Message)> lines, bool asked, CancellationTokenSource stop)
    {
        public List<(string Text, ChatMessage? Message)> Lines => lines;
        public bool Asked => asked;
        public CancellationTokenSource Stop => stop;
        public int Tries { get; set; }
    }

    private Dictation? _recording;
    private Reading? _reading;
    private Task _voice = Task.CompletedTask;
    /// <summary>The last message the voice has at least begun to read.</summary>
    private ChatMessage? _heard;
    private double _heardAt, _pauseUntil;
    /// <summary>0 = not silent.</summary>
    private double _silentUntil;

    // Shared with the race thread, one number each: when the last frame came, when he last braked or turned, seconds he can listen, seconds the race still lasts.
    private double _frameAt = double.NegativeInfinity, _busyAt = double.NegativeInfinity, _timeToListen, _raceLeft = double.NaN;
    /// <summary>How many quiet seconds a waiting message needs, NaN when none waits.</summary>
    private double _wantsSeconds = double.NaN;
    private volatile bool _active, _readsByItself;

    /// <summary>After every frame, on the race thread. Allocates nothing on ordinary frames.</summary>
    public void Watch(RaceState race)
    {
        if (!_active) return;
        Notice(race.Now, ListeningTime.Of(race), race.Session.TimeLeft, race.Track.Busy);
        WatchForMarks(race);
    }

    /// <summary>What the desk has to know about the driver.</summary>
    /// <param name="time">Seconds he can listen from now on.</param>
    /// <param name="busy">He brakes or turns, and the panel keeps still.</param>
    internal void Notice(double now, double time, double raceLeft, bool busy)
    {
        if (now - _frameAt > LongAway) Post(() => (_links.GetValueOrDefault(ChatPlatform.YouTube)?.Source as YouTubeChat)?.LookNow());
        Volatile.Write(ref _timeToListen, time);
        Volatile.Write(ref _raceLeft, raceLeft);
        Volatile.Write(ref _frameAt, now);
        if (busy) Volatile.Write(ref _busyAt, now);
        if (time >= Volatile.Read(ref _wantsSeconds))
        {
            Volatile.Write(ref _wantsSeconds, double.NaN);
            Post(() => { });
        }
        else if (time <= 0 && _readsByItself)
        {
            _readsByItself = false;
            Post(() =>
            {
                if (_reading is { Asked: false }) StopReading();
            });
        }
    }

    private bool Driving(double now) => now - Volatile.Read(ref _frameAt) <= FreshFrame;

    /// <summary>Seconds the driver can listen now. Without fresh frames nobody drives.</summary>
    private double TimeToListen(double now) => Driving(now) ? Volatile.Read(ref _timeToListen) : double.PositiveInfinity;

    // ---- reading aloud ----

    /// <returns>When to look again.</returns>
    private double ReadByItself(double now)
    {
        Volatile.Write(ref _wantsSeconds, double.NaN);
        if (!_settings.Chat.ReadAloud || _world.Voice is null || _reading is not null || _recording is not null) return double.PositiveInfinity;
        if (now < _silentUntil || now < _pauseUntil) return Math.Max(_silentUntil, _pauseUntil);
        var choice = ReadAloud.Look(_feed.Messages, now, TimeToListen(now));
        if (choice.Next is { } next)
        {
            Read([(next.Spoken, next)], asked: false);
            return double.PositiveInfinity;
        }
        Volatile.Write(ref _wantsSeconds, choice.Needs);
        // The race thread calls when there is room. When the game closes it falls silent: then look by ourselves.
        return double.IsNaN(choice.Needs) ? choice.LookAgain : Math.Min(choice.LookAgain, now + FreshFrame);
    }

    /// <summary>The button: the newest three that were not read yet, or the last one again. Pressed while the voice reads, it stops it.</summary>
    private void ReadNow()
    {
        if (_world.Voice is null) Say("There is no Windows voice for reading aloud.");
        else if (_recording is not null) return;
        else if (_reading is not null) StopReading();
        else
        {
            var unread = _feed.Messages.Where(message => !message.Read && !message.Earlier && message.Spoken.Length > 0).TakeLast(ReadAtOnce).ToList();
            if (unread.Count == 0) unread = [.. _feed.Messages.Where(message => message.Spoken.Length > 0).TakeLast(1)];
            if (unread.Count == 0) Say("There is nothing to read aloud.");
            else Read([.. unread.Select(message => (message.Spoken, (ChatMessage?)message))], asked: true);
        }
    }

    /// <summary>Something of our own for the driver who cannot look: the text he is about to send, or that it was not sent.</summary>
    private void Speak(string text)
    {
        if (_world.Voice is null || Now < _silentUntil) return;
        StopReading();
        Read([(text, null)], asked: true);
    }

    private void Read(List<(string, ChatMessage?)> lines, bool asked)
    {
        _reading = new Reading(lines, asked, new CancellationTokenSource());
        _readsByItself = !asked;
        ReadOn(_reading);
    }

    private void ReadOn(Reading reading)
    {
        if (!ReferenceEquals(_reading, reading)) return;
        _hurry = true;
        // What was deleted while it waited is not spoken.
        while (reading.Lines is [{ Message: { } message }, ..] && !_feed.Has(message.Platform, message.Id)) reading.Lines.RemoveAt(0);
        if (reading.Lines.Count == 0 || reading.Stop.IsCancellationRequested)
        {
            (_reading, _readsByItself) = (null, false);
            return;
        }
        var line = reading.Lines[0];
        var before = _voice;
        _voice = Start(SayAsync);

        // One sentence at a time, also when the one before was just cut off.
        async Task SayAsync()
        {
            var (said, trouble) = (false, "");
            try
            {
                await before.ConfigureAwait(false);
                said = !reading.Stop.IsCancellationRequested && await _world.Voice!.SayAsync(line.Text, () => Post(Begins), reading.Stop.Token).ConfigureAwait(false);
                if (!said && reading.Asked) await Line.SleepAsync(EngineerPause, _world.Time, reading.Stop.Token).ConfigureAwait(false);
            }
            catch (ChatException error)
            {
                trouble = error.Message;
            }
            finally
            {
                Post(() => Said(reading, line.Message, said, trouble));
            }
        }

        void Begins()
        {
            if (line.Message is { } message) (_heard, _heardAt) = (message, Now);
        }
    }

    private void Said(Reading reading, ChatMessage? message, bool said, string trouble)
    {
        if (trouble.Length > 0)
        {
            _pauseUntil = Now + VoiceRests;
            StopReading(reading);
            // The note about a dictated answer matters more.
            if (message is not null) Say(trouble);
        }
        else if (said)
        {
            if (message is not null) _feed.MarkRead(message);
            reading.Lines.RemoveAt(0);
        }
        // The engineer talks. What the driver asked for waits for him; anything else can come later, if it is not too old by then.
        else if (!reading.Asked || ++reading.Tries > MostTries)
        {
            _pauseUntil = Now + EngineerPause;
            StopReading(reading);
        }
        ReadOn(reading);
    }

    private void StopReading(Reading? reading = null)
    {
        reading ??= _reading;
        if (reading is null) return;
        reading.Stop.Cancel();
        if (ReferenceEquals(_reading, reading)) (_reading, _readsByItself, _hurry) = (null, false, true);
    }

    /// <summary>Quiet at once and for ten minutes. Pressed again when it is quiet already, it ends the silence.</summary>
    private void Silence()
    {
        var isSilent = Now < _silentUntil;
        StopReading();
        _silentUntil = isSilent ? 0 : Now + SilenceLasts;
        Say(isSilent ? "The chat may be read aloud again." : "The chat is silent for ten minutes.", 6);
    }

    // ---- dictation ----

    /// <summary>Works as a push-to-talk button when it is held, and as a switch when it is only tapped.</summary>
    private void Record(bool released)
    {
        if (_recording is { } running)
        {
            if (!released || Now - running.Since > HeldAfter) running.Done.TrySetResult();
            return;
        }
        if (released) return;
        HoldTarget();
        if (_world.Ears is not { } ears) Say("Nobody can write down what you say yet. Choose who listens on the engineer page.");
        else if (_target is null) Say(WhyNobody());
        else
        {
            StopReading();
            var dictation = _recording = new Dictation(Now, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            Draft("", double.PositiveInfinity);
            Say("Speak now.", LongestRecording);
            Start(() => DictateAsync(ears, dictation));
        }
    }

    private async Task DictateAsync(IChatEars ears, Dictation dictation)
    {
        var (text, trouble) = ("", "Nothing was understood. Please try again.");
        try
        {
            await using var recording = await Line.WithinAsync(OpeningTakes, ears.ListenAsync, _world.Time, _over.Token).ConfigureAwait(false);
            await Task.WhenAny(dictation.Done.Task, Task.Delay(TimeSpan.FromSeconds(LongestRecording), _world.Time, _over.Token)).ConfigureAwait(false);
            Post(() => Say("Writing it down.", WritingTakes));
            text = await Line.WithinAsync(WritingTakes, recording.FinishAsync, _world.Time, _over.Token).ConfigureAwait(false);
        }
        catch (ChatException error)
        {
            trouble = error.Message;
        }
        catch (IOException)
        {
            trouble = "Nobody could write it down. Is there a connection to the internet?";
        }
        finally
        {
            Post(() => Dictated(text, trouble));
        }
    }

    private void Dictated(string text, string trouble)
    {
        _recording = null;
        text = ChatText.Outgoing(text, LongestDraft, out var cut);
        if (text.Length == 0)
        {
            Say(trouble);
            return;
        }
        Draft(text, Now + DraftLasts);
        Say(_target is null ? "Choose on the chat page who gets it." : cut ? "Only this much fits. Press send, or record again." : "Press send, or record again.", DraftLasts);
        Speak(_feed.Text.ForVoice(_target is { Author.Length: > 0 } person ? $"{person.Author}: {text}" : text));
    }
}
