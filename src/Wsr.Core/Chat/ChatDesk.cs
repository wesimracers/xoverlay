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
    /// <summary>The driver has picked the target himself.</summary>
    private bool _picked;
    private string _draft = "", _note = "";
    /// <summary>An answer that may or may not have arrived.</summary>
    private (ChatTarget Target, string Text, string Draft)? _unsure;
    /// <summary>Infinity for a draft that was typed.</summary>
    private double _draftUntil = double.PositiveInfinity;
    private double _noteUntil, _sentAt = double.NegativeInfinity, _shownAt = double.NegativeInfinity;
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

    public void Address(ChatTarget? target) => Post(() => (_target, _picked, _hurry) = (target, target is not null, true));

    public void Write(string draft) => Post(() =>
    {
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
        Wait(_note.Length > 0 ? _noteUntil : double.PositiveInfinity);
        Wait(_draftUntil);
        Wait(ChooseTarget(now));
        Wait(ReadByItself(now));
        if (_hurry || (_changed && now - _shownAt >= PictureEvery)) Show(now);
        else if (_changed) Wait(_shownAt + PictureEvery);
        _alarm.Change(double.IsPositiveInfinity(next) ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(Math.Max(0.02, next - now)), Timeout.InfiniteTimeSpan);

        void Wait(double until) => next = Math.Min(next, until);
    }

    private void Say(string note, double seconds = 20) => (_note, _noteUntil, _hurry) = (note, Now + seconds, true);

    private void DropDraft() => (_draft, _draftUntil, _picked, _changed) = ("", double.PositiveInfinity, false, true);

    // ---- who gets the answer ----

    /// <summary>Words for one person never go on to the next by themselves: the target stays while there is a draft or a recording.</summary>
    private bool TargetHeld => _picked || _draft.Length > 0 || _recording is not null;

    /// <summary>
    /// As long as the driver has not chosen, an answer goes to the message he heard last, or to the newest one he can have
    /// seen: one that arrives while his finger is on the way to the button does not count.
    /// </summary>
    /// <returns>When to look again.</returns>
    private double ChooseTarget(double now)
    {
        if (TargetHeld) return double.PositiveInfinity;
        var (found, later) = (_heard is { } heard && now - _heardAt < 60 && _feed.Find(heard.Platform, heard.Id) >= 0 && CanWrite(heard.Platform) ? ChatTarget.For(heard) : null, double.PositiveInfinity);
        for (var i = _feed.Messages.Count - 1; found is null && i >= Math.Max(0, _feed.Messages.Count - PanelLines); i--)
        {
            var message = _feed.Messages[i];
            if (message.Mine || message.Kind == ChatKind.System || (message.Role & ChatRole.Bot) != 0 || !CanWrite(message.Platform)) continue;
            if (now - message.At < SeenAfter) later = message.At + SeenAfter;
            else found = ChatTarget.For(message);
        }
        found ??= Everyone() is [var only] ? only : null;
        if (found != _target) (_target, _changed) = (found, true);
        return later;
    }

    /// <summary>Moderators delete something. If it was the message that gets the answer, or the one that is being read, let go of it.</summary>
    private void Delete(Action deletion)
    {
        var held = _target is { MessageId.Length: > 0 } target && TargetHeld && IsHere(target.Platform, target.MessageId) ? target : null;
        var read = _reading?.Lines is [{ Message: { } message }, ..] && IsHere(message.Platform, message.Id) ? message : null;
        deletion();
        if (read is not null && !IsHere(read.Platform, read.Id)) StopReading();
        if (held is null || IsHere(held.Platform, held.MessageId)) return;
        (_target, _picked) = (null, false);
        if (TargetHeld) Say($"The message of {held.Author} was deleted. Choose who gets the answer.");

        bool IsHere(ChatPlatform platform, string id) => _feed.Find(platform, id) >= 0;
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

    private void Send()
    {
        if (_sending) return;
        if (_draft.Trim().Length == 0) Say("There is nothing to send yet. Record an answer first.");
        else if (_target is not { } target || !CanWrite(target.Platform)) Say(WhyNobody());
        else if (Now - _sentAt < AnswerEvery) Say("One moment: one answer every two seconds.");
        else
        {
            var (source, draft) = (_links[target.Platform].Source!, _draft);
            var text = ChatText.Outgoing(draft, source.LongestFor(target));
            _sending = true;
            Say("Sending.");
            Start(async () =>
            {
                var result = await SendAsync(source, target, text).ConfigureAwait(false);
                Post(() => Sent(target, text, draft, result));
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
            // The line may also have broken after the text had left.
            return new SendResult(SendOutcome.Unknown, fault.Kind is WebFaultKind.NoConnection or WebFaultKind.Certificate ? "no connection" : "");
        }
    }

    private void Sent(ChatTarget target, string text, string draft, SendResult result)
    {
        (_sending, _sentAt, _unsure) = (false, Now, null);
        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                Arrived(target, draft);
                if (result.Id.Length > 0) _feed.Add(new ChatMessage(target.Platform, result.Id, target.Channel) { Author = "You", Text = text, Mine = true, At = Now });
                break;
            case SendOutcome.Refused:
                Fail($"Not sent: {result.Why}.");
                break;
            default:
                _unsure = (target, text, draft);
                Fail(result.Why.Length > 0 ? $"Probably not sent: {result.Why}." : "Maybe sent. Look at the chat before you press again.");
                break;
        }

        // Who dictates is driving and does not look.
        void Fail(string trouble)
        {
            Say(trouble, 60);
            if (!double.IsPositiveInfinity(_draftUntil)) Speak(trouble);
        }
    }

    /// <param name="draft">What it was made from: the driver may already have begun the next one.</param>
    private void Arrived(ChatTarget target, string draft)
    {
        if (_draft == draft) DropDraft();
        Say($"Sent to {target.InWords}.", 6);
    }

    /// <summary>The service shows us our own words: so they did arrive.</summary>
    private void NoticeEcho(ChatMessage message)
    {
        if (!message.Mine || _unsure is not var (target, text, draft) || !message.Text.EndsWith(text, StringComparison.Ordinal)) return;
        _unsure = null;
        Arrived(target, draft);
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
        _world.ShowPanel(_links.Keys.All(platform => platform == ChatPlatform.Pulsoid) ? ChatPanel.Empty : new ChatPanel(lines, _draft, _recording is not null, replies ? _target?.InWords ?? "" : "", _note));
        _view = new ChatView
        {
            Messages = [.. _feed.Messages], Everyone = Everyone(), Target = _target, TargetHeld = TargetHeld, Draft = _draft, Note = _note, Recording = _recording is not null, Reading = _reading is not null, Silent = now < _silentUntil,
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
            _signingIn?.Cancel();
            StopReading();
            _work.Writer.TryComplete();
        });
        await _worker.ConfigureAwait(false);
        await _alarm.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(_tasks).ConfigureAwait(false);
        _over.Dispose();
    }
}
