using System.Threading.Channels;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// The race chat: collects the messages of all services, knows who gets the next answer, sends it only after the driver's
/// button, reads aloud and takes dictation. Everything it owns is changed by one worker that takes the orders of buttons,
/// pages and services one after the other; pages and overlays get finished pictures. Without work it uses nothing.
/// Chat text stays in here: it is stored nowhere and never reaches an AI.
/// </summary>
public sealed partial class ChatDesk : IChatDesk, IAsyncDisposable
{
    private const int PanelLines = 12;
    private const double PictureEvery = 0.5, SeenAfter = 1.5, Reaction = 0.8, AnswerEvery = 2, DraftLasts = 120;
    private readonly ChatSurroundings _world;
    private readonly Channel<Action> _work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _over = new();
    private readonly HashSet<Task> _tasks = [];
    private readonly ITimer _alarm;
    private readonly Task _worker;
    private readonly ChatFeed _feed = new(new ChatText([], "en"));
    private AppSettings _settings = new();
    /// <summary>What the cleaning was last set up with.</summary>
    private string _rules = "";
    private volatile ChatView _view = ChatView.Empty;

    private ChatTarget? _target, _targetBefore;
    private double _targetSince = double.NegativeInfinity;
    /// <summary>The driver has picked the target himself.</summary>
    private bool _picked;
    private string _draft = "", _note = "";
    /// <summary>Goes up with every draft that the chat page has not typed itself.</summary>
    private int _draftNumber;
    /// <summary>Infinity for a draft that was typed.</summary>
    private double _draftUntil = double.PositiveInfinity;
    private Answer? _answer;
    private double _noteUntil, _sentAt = double.NegativeInfinity, _shownAt = double.NegativeInfinity;
    private bool _changed, _hurry;

    /// <summary>What the driver sent last, until it is certain what became of it.</summary>
    private sealed class Answer(ChatTarget target, string text)
    {
        public ChatTarget Target => target;
        public string Text => text;
        /// <summary>False when the line broke, so that nobody knows whether it arrived.</summary>
        public bool OnItsWay { get; set; } = true;
    }

    public ChatDesk(ChatSurroundings world)
    {
        _world = world;
        _alarm = world.Time.CreateTimer(_ => Post(() => { }), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        foreach (var secret in Secrets) Load(secret);
        _worker = WorkAsync();
    }

    public ChatView View => _view;

    private double Now => _world.Time.GetTimestamp() / (double)_world.Time.TimestampFrequency;

    // ---- orders, from any thread ----

    public void Apply(AppSettings settings) => Post(() =>
    {
        _settings = settings;
        var rules = $"{settings.Engineer.Language} {string.Join(' ', settings.Chat.HiddenWords)}";
        if (rules != _rules) (_rules, _feed.Text) = (rules, new ChatText(settings.Chat.HiddenWords, settings.Engineer.Language));
        FollowSettings();
        if (!settings.Chat.Replies) DropDraft();
        _changed = true;
    });

    /// <returns>True when nobody else needs to see the command.</returns>
    public bool Do(AppCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.RecordReply: Post(() => Record(command.Released)); return true;
            case CommandKind.SendReply: Post(Send); return true;
            case CommandKind.ReadChat: Post(ReadNow); return true;
            case CommandKind.SilenceChat: Post(Silence); return true;
            case CommandKind.Mark:
                // Not ours alone: the recorder marks the moment too.
                Post(() => Mark(""));
                return false;
            default: return false;
        }
    }

    public void Address(ChatTarget? target) => Post(() => (_target, _picked, _hurry) = (target ?? Newest(Now).Found, target is not null, true));

    public void Write(string draft) => Post(() =>
    {
        HoldTarget();
        if (draft != _draft) (_draft, _draftUntil, _changed) = (draft, double.PositiveInfinity, true);
    });

    private void Post(Action order) => _work.Writer.TryWrite(order);

    /// <summary>Completes when everything posted so far has been done. For tests.</summary>
    internal Task DoneAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(done.SetResult);
        return done.Task;
    }

    // ---- the worker ----

    private async Task WorkAsync()
    {
        await foreach (var order in _work.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            Try(order);
            Try(Settle);
        }

        static void Try(Action step)
        {
            try
            {
                step();
            }
            catch (Exception error)
            {
                Log.Error("chat", error);
            }
        }
    }

    /// <summary>Starts something that takes time. It hands its result back as an order.</summary>
    private Task Start(Func<Task> work)
    {
        var task = GuardedAsync();
        _tasks.RemoveWhere(done => done.IsCompleted);
        _tasks.Add(task);
        return task;

        async Task GuardedAsync()
        {
            await Task.Yield();
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                Log.Error("chat", error);
            }
        }
    }

    /// <summary>After every order: what follows from it, and when to look again.</summary>
    private void Settle()
    {
        var now = Now;
        var next = double.PositiveInfinity;
        if (_note.Length > 0 && now >= _noteUntil) (_note, _changed) = ("", true);
        if (now >= _draftUntil) DropDraft();
        if (_silentUntil > 0 && now >= _silentUntil) (_silentUntil, _changed) = (0, true);
        Wait(_note.Length > 0 ? _noteUntil : double.PositiveInfinity);
        Wait(_draftUntil);
        Wait(_silentUntil > 0 ? _silentUntil : double.PositiveInfinity);
        Wait(ChooseTarget(now));
        Wait(ReadByItself(now));
        Wait(LookForSignIns(now));
        if (_hurry || (_changed && now - _shownAt >= PictureEvery)) Show(now);
        else if (_changed) Wait(_shownAt + PictureEvery);
        _alarm.Change(double.IsPositiveInfinity(next) ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(Math.Max(0.02, next - now)), Timeout.InfiniteTimeSpan);

        void Wait(double until) => next = Math.Min(next, until);
    }

    private void Say(string note, double seconds = 20) => (_note, _noteUntil, _hurry) = (note, Now + seconds, true);

    /// <summary>A draft that somebody else than the chat page has made.</summary>
    private void Draft(string text, double until) => (_draft, _draftUntil, _draftNumber, _changed) = (text, until, _draftNumber + 1, true);

    private void DropDraft()
    {
        Draft("", double.PositiveInfinity);
        _picked = false;
    }

    // ---- who gets the answer ----

    /// <summary>Words for one person never go on to the next by themselves: the target stays while there is a draft or a recording.</summary>
    private bool TargetHeld => _picked || _draft.Length > 0 || _recording is not null;

    /// <returns>When to look again.</returns>
    private double ChooseTarget(double now)
    {
        if (TargetHeld) return double.PositiveInfinity;
        var (found, later) = Newest(now);
        if (found == _target) return later;
        // While he brakes or turns the panel keeps still, and so must the target: he answers the one he sees there.
        var still = Volatile.Read(ref _busyAt) + SeenAfter;
        if (now < still && IsThere(_target)) return still;
        (_targetBefore, _target, _targetSince, _changed) = (_target, found, now, true);
        return later;
    }

    /// <summary>The driver begins an answer. It goes to the one who was marked when he decided to: a new mark that is only a moment old he has not seen yet.</summary>
    private void HoldTarget()
    {
        if (TargetHeld) return;
        if (Now - _targetSince < Reaction && IsThere(_targetBefore)) _target = _targetBefore;
        _hurry = true;
    }

    private bool IsThere(ChatTarget? target) => target is not null && CanWrite(target.Platform) && (target.MessageId.Length == 0 || _feed.Has(target.Platform, target.MessageId));

    /// <summary>
    /// As long as the driver has not chosen, an answer goes to the message he heard last, or to the newest one he can have
    /// seen: one that arrives while his finger is on the way to the button does not count.
    /// </summary>
    /// <returns>Whom, and when the next one counts.</returns>
    private (ChatTarget? Found, double Later) Newest(double now)
    {
        var (found, later) = (_heard is { } heard && now - _heardAt < 60 && _feed.Has(heard.Platform, heard.Id) && CanWrite(heard.Platform) ? ChatTarget.For(heard) : null, double.PositiveInfinity);
        for (var i = _feed.Messages.Count - 1; found is null && i >= Math.Max(0, _feed.Messages.Count - PanelLines); i--)
        {
            var message = _feed.Messages[i];
            if (message.Mine || message.Kind == ChatKind.System || (message.Role & ChatRole.Bot) != 0 || !CanWrite(message.Platform)) continue;
            if (now - message.At < SeenAfter) later = message.At + SeenAfter;
            else found = ChatTarget.For(message);
        }
        return (found ?? (Everyone() is [var only] ? only : null), later);
    }

    /// <summary>Moderators delete something. If it was the message that gets the answer, or the one that is being read, let go of it.</summary>
    private void Delete(Action deletion)
    {
        // What a flood has pushed out of the feed before was not deleted.
        var held = _target is { MessageId.Length: > 0 } target && TargetHeld && _feed.Has(target.Platform, target.MessageId) ? target : null;
        var read = _reading?.Lines is [{ Message: { } message }, ..] && _feed.Has(message.Platform, message.Id) ? message : null;
        deletion();
        if (read is not null && !_feed.Has(read.Platform, read.Id)) StopReading();
        if (held is null || _feed.Has(held.Platform, held.MessageId)) return;
        (_target, _picked) = (null, false);
        if (TargetHeld) Say($"The message of {held.Author} was deleted. Choose who gets the answer.");
    }

    private string WhyNobody() => !_settings.Chat.Replies ? "Answers are switched off on the chat page." : Everyone().Count > 0 ? "Nobody is chosen. Pick a message on the chat page." : "You cannot write anywhere yet. See the chat page.";

    private List<ChatTarget> Everyone()
    {
        var all = new List<ChatTarget>();
        foreach (var (platform, link) in _links)
            if (CanWrite(platform)) all.AddRange(link.Rooms.Where(room => room.Read).Select(room => new ChatTarget(platform, room.Id, room.Name)));
        return all;
    }

    // ---- sending ----

    /// <summary>Most letters of an answer to the present target.</summary>
    private int LongestDraft => _target is { } to && _links.GetValueOrDefault(to.Platform)?.Source is { } source ? source.LongestFor(to) : 500;

    private void Send()
    {
        if (_answer is { OnItsWay: true }) Say("Sending.", double.PositiveInfinity);
        else if (_draft.Trim().Length == 0) Say("There is nothing to send yet. Record an answer first.");
        else if (_target is not { } target || !CanWrite(target.Platform)) Say(WhyNobody());
        else if (Now - _sentAt < AnswerEvery) Say("One moment: one answer every two seconds.");
        else
        {
            var text = ChatText.Outgoing(_draft, LongestDraft, out var cut);
            // A dictated one gets its time again: he may have to press once more.
            Draft(text, double.IsPositiveInfinity(_draftUntil) ? _draftUntil : Now + DraftLasts);
            if (cut)
            {
                Say($"Only this much fits on {target.Platform}. Press send again.");
                return;
            }
            var answer = _answer = new Answer(target, text);
            var source = _links[target.Platform].Source!;
            Say("Sending.", double.PositiveInfinity);
            Start(() => SendAsync(source, answer));
        }
    }

    private async Task SendAsync(IChatSource source, Answer answer)
    {
        var result = new SendResult(SendOutcome.Unknown);
        try
        {
            result = await source.SendAsync(answer.Target, answer.Text, _over.Token).ConfigureAwait(false);
        }
        catch (ChatException trouble)
        {
            result = new SendResult(SendOutcome.Refused, trouble.Message);
        }
        catch (WebFault fault) when (fault.Kind is WebFaultKind.NoConnection or WebFaultKind.Certificate)
        {
            // The line may also have broken after the text had left.
            result = new SendResult(SendOutcome.Unknown, "no connection");
        }
        catch (IOException)
        {
        }
        finally
        {
            // Whatever went wrong, the next answer must be possible.
            Post(() => Sent(answer, result));
        }
    }

    private void Sent(Answer answer, SendResult result)
    {
        // The chat has shown it in the meantime: it did arrive, whatever the line says.
        if (_answer != answer) return;
        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                Arrived(answer);
                if (result.Id.Length > 0) _feed.Add(new ChatMessage(answer.Target.Platform, result.Id, answer.Target.Channel) { Author = "You", Text = answer.Text, Mine = true, At = Now });
                break;
            case SendOutcome.Refused:
                _answer = null;
                Fail($"Not sent: {result.Why.TrimEnd('.')}.", certain: true);
                break;
            default:
                answer.OnItsWay = false;
                Fail(result.Why.Length > 0 ? $"Probably not sent: {result.Why}." : "Maybe sent. Look at the chat before you press again.", certain: false);
                break;
        }

        // Who dictates is driving and does not look.
        void Fail(string trouble, bool certain)
        {
            _sentAt = Now;
            Say(trouble, 60);
            if (!double.IsPositiveInfinity(_draftUntil)) Speak(_feed.Text.ForVoice(trouble, certain));
        }
    }

    private void Arrived(Answer answer)
    {
        (_answer, _sentAt) = (null, Now);
        // The driver may already have begun the next one.
        if (_draft == answer.Text) DropDraft();
        Say($"Sent to {answer.Target.InWords}.", 6);
    }

    /// <summary>The service shows us our own words: so they did arrive. Compared as they look in the feed, without emoji and with short links.</summary>
    private void NoticeEcho(ChatMessage message)
    {
        if (message.Mine && _answer is { } answer && answer.Target.Platform == message.Platform
            && message.Text.EndsWith(_feed.Text.Clean(new ChatMessage(message.Platform, "", "") { Text = answer.Text }).Text, StringComparison.Ordinal)) Arrived(answer);
    }

    // ---- pictures ----

    private void Show(double now)
    {
        (_shownAt, _changed, _hurry) = (now, false, false);
        var replies = _settings.Chat.Replies;
        var lines = new List<ChatLine>(PanelLines);
        for (var i = Math.Max(0, _feed.Messages.Count - PanelLines); i < _feed.Messages.Count; i++)
        {
            var message = _feed.Messages[i];
            lines.Add(new ChatLine(message.Kind == ChatKind.System ? "" : message.Platform.ToString(), message.Room, message.Mine ? "You" : message.Author,
                message.Paid.Length > 0 ? $"{message.Paid} {message.Text}" : message.Text, message.Mine, message.ToMe || message.Kind is ChatKind.Paid or ChatKind.Raid,
                replies && _target is { } target && target.Platform == message.Platform && target.MessageId == message.Id));
        }
        _world.ShowPanel(_links.Values.Any(link => link.Source is not null) ? new ChatPanel(lines, _draft, _recording is not null, replies ? _target?.InWords ?? "" : "", _note) : ChatPanel.Empty);
        _view = new ChatView
        {
            Messages = [.. _feed.Messages], Everyone = Everyone(), Target = _target, TargetHeld = TargetHeld, Draft = _draft, DraftNumber = _draftNumber, LongestDraft = LongestDraft, Note = _note,
            Recording = _recording is not null, Reading = _reading is not null, Silent = now < _silentUntil, Services = _links.ToDictionary(link => link.Key, link => link.Value.Status), SignIn = _signIn, Kept = _kept.ToHashSet(),
            DiscordRooms = _links.GetValueOrDefault(ChatPlatform.Discord)?.Rooms ?? [], DiscordInvitation = (_links.GetValueOrDefault(ChatPlatform.Discord)?.Source as DiscordChat)?.Invitation ?? "",
            TwitchWantsId = _world.TwitchClient.Length == 0, TwitchClosed = _twitch is null && TwitchClient.Length == 0, TwitchNeedsLogin = _twitch is not { Ended: false } || !_twitch.Allows(TwitchRights), YouTubeNeedsLogin = _google is { Ended: true },
            Search = _search, StrapName = _strap is null ? "" : _strap.Name.Length > 0 ? _strap.Name : Strap.Nameless,
            YouTubeUsed = _budget?.Used ?? 0, Obs = _obsNote,
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _over.CancelAsync().ConfigureAwait(false);
        Post(() =>
        {
            foreach (var link in _links.Values) link.Stop.Cancel();
            _signingIn?.Cancel();
            _searching?.Cancel();
            StopReading();
            _work.Writer.TryComplete();
        });
        await _worker.ConfigureAwait(false);
        await _alarm.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(_tasks).ConfigureAwait(false);
        _over.Dispose();
    }
}
