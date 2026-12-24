using System.Threading.Channels;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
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
    private const double PictureEvery = 0.5, SeenAfter = 1.5, AnswerEvery = 2, DraftLasts = 120;
    private readonly ChatSurroundings _world;
    private readonly Channel<Action> _work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _over = new();
    private readonly HashSet<Task> _tasks = [];
    private readonly ITimer _alarm;
    private readonly Task _worker;
    private readonly ChatFeed _feed = new(new ChatText([], "en"));
    private AppSettings _settings = new();
    private volatile ChatView _view = ChatView.Empty;

    private ChatTarget? _target;
    /// <summary>The driver has chosen, is dictating or has a draft: the target follows the chat no longer.</summary>
    private bool _targetHeld;
    private string _draft = "", _note = "", _unsure = "";
    private double _draftUntil = double.PositiveInfinity, _noteUntil, _sentAt = double.NegativeInfinity, _shownAt = double.NegativeInfinity;
    private bool _sending, _changed, _hurry;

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
        _feed.Text = new ChatText(settings.Chat.HiddenWords, settings.Engineer.Language);
        FollowSettings();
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

    public void Address(ChatTarget? target) => Post(() =>
    {
        (_target, _targetHeld, _hurry) = (target, target is not null, true);
    });

    public void Write(string draft) => Post(() =>
    {
        if (draft == _draft) return;
        (_draft, _draftUntil, _changed) = (draft, double.PositiveInfinity, true);
        _targetHeld |= draft.Length > 0 && _target is not null;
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
        if (_draft.Length > 0 && now >= _draftUntil) (_draft, _targetHeld, _draftUntil, _changed) = ("", false, double.PositiveInfinity, true);
        Wait(_note.Length > 0 ? _noteUntil : double.PositiveInfinity);
        Wait(_draft.Length > 0 ? _draftUntil : double.PositiveInfinity);
        Wait(ChooseTarget(now));
        Wait(ReadByItself(now));
        if (_hurry || (_changed && now - _shownAt >= PictureEvery)) Show(now);
        else if (_changed) Wait(_shownAt + PictureEvery);
        _alarm.Change(double.IsPositiveInfinity(next) ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(Math.Max(0.02, next - now)), Timeout.InfiniteTimeSpan);

        void Wait(double until) => next = Math.Min(next, until);
    }

    private void Say(string note, double seconds = 20) => (_note, _noteUntil, _hurry) = (note, Now + seconds, true);

    // ---- who gets the answer ----

    /// <summary>
    /// As long as the driver has not chosen, an answer goes to the message he heard last, or to the newest one he can have
    /// seen: one that arrives while his finger is on the way to the button does not count.
    /// </summary>
    /// <returns>When to look again.</returns>
    private double ChooseTarget(double now)
    {
        if (_targetHeld)
        {
            if (_target is not { MessageId.Length: > 0 } held || _feed.Find(held.Platform, held.MessageId) >= 0) return double.PositiveInfinity;
            // Never on to the next person by itself while there are words for this one.
            _target = null;
            _targetHeld = _draft.Length > 0 || _recording is not null;
            Say($"{held.Author}'s message was deleted. Choose who gets the answer.");
            return double.PositiveInfinity;
        }
        var (found, later) = (_heard is { } heard && now - _heardAt < 60 && _feed.Find(heard.Platform, heard.Id) >= 0 && CanWrite(heard.Platform) ? AnswerTo(heard) : null, double.PositiveInfinity);
        for (var i = _feed.Messages.Count - 1; found is null && i >= Math.Max(0, _feed.Messages.Count - PanelLines); i--)
        {
            var message = _feed.Messages[i];
            if (message.Mine || message.Kind == ChatKind.System || (message.Role & ChatRole.Bot) != 0 || !CanWrite(message.Platform)) continue;
            if (now - message.At < SeenAfter) later = message.At + SeenAfter;
            else found = AnswerTo(message);
        }
        found ??= Everyone() is [var only] ? only : null;
        if (found != _target) (_target, _changed) = (found, true);
        return later;
    }

    private string WhyNobody() => !_settings.Chat.Replies ? "Answers are switched off on the chat page." : Everyone().Count > 0 ? "Nobody is chosen. Pick a message on the chat page." : "You cannot write anywhere yet. See the chat page.";

    private static ChatTarget AnswerTo(ChatMessage message) => new(message.Platform, message.Channel, message.Platform == ChatPlatform.Discord ? $"{message.Room} on Discord" : message.Platform.ToString(), message.Id, message.Author);

    private List<ChatTarget> Everyone()
    {
        var all = new List<ChatTarget>();
        foreach (var (platform, link) in _links)
            if (CanWrite(platform)) all.AddRange(link.Rooms.Where(room => room.Read).Select(room => new ChatTarget(platform, room.Id, platform == ChatPlatform.Discord ? $"{room.Name} on Discord" : room.Name)));
        return all;
    }

    // ---- sending ----

    private void Send()
    {
        if (_sending) return;
        if (_draft.Trim().Length == 0) Say("There is nothing to send yet. Record an answer first.");
        else if (_target is not { } target || !CanWrite(target.Platform)) Say(WhyNobody());
        else if (Now - _sentAt < AnswerEvery) Say("One moment: one answer every two seconds.");
        else
        {
            var source = _links[target.Platform].Source!;
            var text = ChatText.Outgoing(_draft, source.LongestFor(target));
            _sending = true;
            Say("Sending.");
            Start(async () =>
            {
                var result = await SendAsync(source, target, text).ConfigureAwait(false);
                Post(() => Sent(target, text, result));
            });
        }
    }

    private async Task<SendResult> SendAsync(IChatSource source, ChatTarget target, string text)
    {
        try
        {
            return await source.SendAsync(target, text, _over.Token).ConfigureAwait(false);
        }
        catch (ChatException trouble)
        {
            return new SendResult(SendOutcome.Refused, trouble.Message);
        }
        catch (WebFault fault)
        {
            return fault.Kind is WebFaultKind.NoConnection or WebFaultKind.Certificate ? new SendResult(SendOutcome.Refused, "no connection") : new SendResult(SendOutcome.Unknown);
        }
    }

    private void Sent(ChatTarget target, string text, SendResult result)
    {
        (_sending, _sentAt) = (false, Now);
        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                Arrived(target);
                if (result.Id.Length > 0) _feed.Add(new ChatMessage(target.Platform, result.Id, target.Channel) { Author = "You", Text = text, Mine = true, At = Now });
                break;
            case SendOutcome.Refused:
                Say($"Not sent: {result.Why}.");
                Speak($"Not sent: {result.Why}.");
                break;
            default:
                _unsure = text;
                Say("Maybe sent. Look at the chat before you press again.", 60);
                break;
        }
    }

    private void Arrived(ChatTarget target)
    {
        (_draft, _draftUntil, _targetHeld, _unsure) = ("", double.PositiveInfinity, false, "");
        Say($"Sent to {target.InWords}.", 6);
    }

    /// <summary>The service shows us our own words: so they did arrive.</summary>
    private void NoticeEcho(ChatMessage message)
    {
        if (message.Mine && _unsure.Length > 0 && message.Text.EndsWith(_unsure, StringComparison.Ordinal) && _target is { } target) Arrived(target);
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
        _world.ShowPanel(new ChatPanel(lines, _draft, _recording is not null, replies ? _target?.InWords ?? "" : "", _note));
        _view = new ChatView
        {
            Messages = [.. _feed.Messages], Everyone = Everyone(), Target = _target, Draft = _draft, Note = _note, Recording = _recording is not null, Reading = _reading is not null, Silent = now < _silentUntil,
            LongestDraft = _target is { } to && _links.GetValueOrDefault(to.Platform)?.Source is { } source ? source.LongestFor(to) : 500,
            CanRecord = _world.Ears is not null, CanRead = _world.Voice is not null, Services = _links.ToDictionary(link => link.Key, link => link.Value.Status), SignIn = _signIn, Kept = _kept.ToHashSet(),
            DiscordRooms = _links.GetValueOrDefault(ChatPlatform.Discord)?.Rooms ?? [], DiscordInvitation = (_links.GetValueOrDefault(ChatPlatform.Discord)?.Source as DiscordChat)?.Invitation ?? "",
            TwitchNeedsMore = _twitch is not null && !_twitch.Allows(TwitchRights), TwitchClosed = _world.TwitchClient.Length == 0, PulsoidClosed = _world.PulsoidClient.Length == 0,
            YouTubeUsed = _budget?.Used ?? 0, Obs = _obsNote,
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _over.CancelAsync().ConfigureAwait(false);
        Post(() =>
        {
            foreach (var link in _links.Values) link.Stop.Cancel();
            _work.Writer.TryComplete();
        });
        await _worker.ConfigureAwait(false);
        await _alarm.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(_tasks).ConfigureAwait(false);
        _over.Dispose();
    }
}
