using System.Threading.Channels;
using Wsr.App.Pulse;
using Wsr.App.Windows;
using Wsr.Core.Chat;
using Wsr.Core.Doctor;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>What the chat borrows to listen and to speak.</summary>
/// <param name="Ears">Asked for every recording: who writes down what the driver says, and with which model. Null = nobody can.</param>
/// <param name="Speaker">One of its own: the engineer must never wait behind a chat message.</param>
/// <param name="EngineerBusy">The engineer talks, listens or is about to: the chat is quiet. Any thread.</param>
internal sealed record ChatSound(IMicrophone Microphone, Func<EngineerSettings, (ISpeechToText Ears, string Model)?> Ears, ILocalVoice Voice, ISpeaker Speaker, Func<bool> EngineerBusy)
{
    /// <summary>For the switch "Debug": that something was heard or said here explains why the engineer waited. What it was is not kept.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;

    /// <param name="what">In our own words, never those of the chat.</param>
    public void Keep(string what, string why = "") => Book.Say("CHAT", what, why);

    /// <summary>Quieter than the engineer, so that the driver knows at once who it is.</summary>
    public void Prepare(EngineerSettings engineer) => Speaker.Configure(engineer.Speaker, engineer.Volume * 0.75f, radio: false);
}

/// <summary>Race chat, heart rate and stream marks as one part of the app. All the thinking is in <see cref="ChatDesk"/>; this lends it internet, screen and sound.</summary>
internal sealed class ChatService : IAppService
{
    private readonly ChatDesk _desk;
    private volatile AppSettings _settings = new();

    /// <param name="folder">The user's folder, for the count of YouTube's free units.</param>
    /// <param name="oldWidget">What Overlay Manager shows his pulse with.</param>
    public ChatService(AppHost app, RaceLoop loop, OverlayHost overlays, IWeb web, ISecretStore secrets, string folder, ChatSound sound, Func<string> oldWidget)
    {
        // The overlays compare with the clock of the race, which can be ahead of that of the PC.
        IRaceAccess race = loop;
        _desk = new ChatDesk(new ChatSurroundings
        {
            Web = web, Secrets = secrets, Folder = folder, OpenLink = link => app.Post(() => WindowsDesktop.OpenLink(link)),
            ShowPanel = panel => overlays.Context.Chat = panel, ShowHeart = rate => overlays.Context.Heart = rate.Beats > 0 ? rate with { Clock = race.Clock } : rate,
            ShowNotice = text => overlays.Context.Notice = new Notice(text, race.Clock), OldWidget = oldWidget,
            SawOldWidget = () => app.Post(() =>
            {
                app.Settings.Chat.OldWidgetSeen = true;
                app.Save(sameStep: true);
            }),
            Ears = new ChatEars(sound, () => _settings.Engineer), Voice = new ChatVoice(sound, () => _settings.Engineer), Straps = new WindowsStraps(),
        });
        app.Offer<IChatDesk>(_desk);
        loop.Watch(_desk.Watch);
    }

    public string Name => "Chat";

    /// <summary>The driver speaks an answer. Any thread.</summary>
    public bool Dictates => _desk.View.Recording;

    public ServiceState State
    {
        get
        {
            var services = _desk.View.Services.Values;
            foreach (var health in (ReadOnlySpan<Health>)[Health.Attention, Health.Waiting, Health.Off])
                foreach (var service in services)
                    if (service.Health == health) return new ServiceState(health, service.Text) { Who = service.Name };
            return services.Any() ? new ServiceState(Health.Good, $"{string.Join(", ", services.Select(service => service.Name))} connected") : ServiceState.Off;
        }
    }

    public bool NeedsEveryFrame => _desk.View.Services.Count > 0;

    public void Apply(AppSettings settings)
    {
        _settings = settings;
        _desk.Apply(settings);
    }

    public bool Handle(AppCommand command) => _desk.Do(command);

    public void Dispose() => _desk.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
}

/// <summary>A Windows voice and, where there is a choice, another one than the engineer's. It stops the moment he has something to say.</summary>
internal sealed class ChatVoice(ChatSound sound, Func<EngineerSettings> settings) : IChatVoice
{
    private const int LookEvery = 100;

    public async Task<bool> SayAsync(string text, Action begins, CancellationToken stop)
    {
        if (sound.EngineerBusy()) return false;
        var engineer = settings();
        sound.Prepare(engineer);
        using var talk = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var givingWay = GiveWayAsync(talk);
        var (began, done) = (false, false);
        try
        {
            var voice = await VoiceForAsync(engineer, talk.Token).ConfigureAwait(false);
            await foreach (var piece in sound.Voice.SpeakAsync(text, "", voice, engineer.Language, talk.Token).ConfigureAwait(false))
            {
                sound.Speaker.Play(piece.Span, sound.Voice.SampleRate);
                if (!began) begins();
                began = true;
            }
            await sound.Speaker.WhenSilentAsync(talk.Token).ConfigureAwait(false);
            done = !talk.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
        }
        catch (AiException error)
        {
            throw new ChatException(error.Message);
        }
        finally
        {
            if (!done) sound.Speaker.Stop();
            if (began) sound.Keep(done ? "(a message was read to him)" : "(a message was read to him, and cut off)");
            await talk.CancelAsync().ConfigureAwait(false);
            await givingWay.ConfigureAwait(false);
        }
        return done;
    }

    private async Task GiveWayAsync(CancellationTokenSource talk)
    {
        while (!talk.IsCancellationRequested)
        {
            if (sound.EngineerBusy()) await talk.CancelAsync().ConfigureAwait(false);
            else await Task.Delay(LookEvery, talk.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<string> VoiceForAsync(EngineerSettings engineer, CancellationToken stop)
    {
        // The first look only starts the search: Windows takes a moment to list its voices.
        for (var look = 0; look < 20 && sound.Voice.Voices.Count == 0; look++) await Task.Delay(LookEvery, stop).ConfigureAwait(false);
        return AiServices.OtherVoiceFor(sound.Voice.Voices, engineer);
    }
}

/// <summary>The ears of the engineer, for one answer. Only the driver's own voice goes to the service, never the chat.</summary>
internal sealed class ChatEars(ChatSound sound, Func<EngineerSettings> settings) : IChatEars
{
    public Task<IChatRecording> ListenAsync(CancellationToken stop)
    {
        var engineer = settings();
        if (sound.Ears(engineer) is not var (ears, model)) throw new ChatException("Nobody can write down what you say yet. The page Engineer shows how, also for free.");
        try
        {
            sound.Prepare(engineer);
            return Task.FromResult<IChatRecording>(new ChatRecording(sound, ears, model, engineer));
        }
        catch (Exception error)
        {
            Log.Error("microphone for the chat", error);
            throw new ChatException("The microphone does not work. Look at the engineer page.");
        }
    }
}

/// <summary>Keeps the sound from the first moment on, also while the line to the service is still being opened: people start to talk at once.</summary>
internal sealed class ChatRecording : IChatRecording
{
    private readonly Channel<byte[]> _sound = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly ChatSound _with;
    private readonly ISpeaker _speaker;
    private readonly IMicrophone _source;
    private readonly IDisposable _microphone;
    private readonly ISpeechToText _ears;
    private readonly Task<ISpeechToTextSession> _heard;

    /// <summary>The click tells a driver who cannot look that the microphone is open.</summary>
    public ChatRecording(ChatSound sound, ISpeechToText ears, string model, EngineerSettings engineer)
    {
        (_with, _speaker, _source, _ears) = (sound, sound.Speaker, sound.Microphone, ears);
        _microphone = _source.Record(engineer.Microphone, ears.SampleRate, pcm => _sound.Writer.TryWrite(pcm.ToArray()));
        _speaker.Click(down: true);
        _heard = HearAsync(ears, model, engineer.Language);
    }

    private async Task<ISpeechToTextSession> HearAsync(ISpeechToText ears, string model, string language)
    {
        var session = await ears.OpenAsync(model, language, [], _stop.Token).ConfigureAwait(false);
        await foreach (var piece in _sound.Reader.ReadAllAsync().ConfigureAwait(false)) session.Send(piece);
        return session;
    }

    public async Task<string> FinishAsync(CancellationToken stop)
    {
        _microphone.Dispose();
        _speaker.Click(down: false);
        _sound.Writer.TryComplete();
        var (text, trouble) = ("", "");
        try
        {
            var session = await _heard.WaitAsync(stop).ConfigureAwait(false);
            text = await session.FinishAsync(stop).ConfigureAwait(false);
        }
        catch (AiException error)
        {
            trouble = error.Error.Kind switch
            {
                // It is no service, and it knows itself what keeps it from listening.
                _ when _ears.Provider == LocalEars.Id => error.Error.Message,
                AiErrorKind.BadKey or AiErrorKind.SignInNeeded => "The service that listens does not accept your key. Look at the engineer page.",
                AiErrorKind.NoCredit or AiErrorKind.LimitReached => "The service that listens has no credit left, or your own limit is reached.",
                _ => "The service that listens did not answer. Please try again.",
            };
        }
        // A dead microphone explains all the rest.
        if (text.Length == 0 && _source.Problem.Length > 0) trouble = _source.Problem;
        _with.Keep(text.Length > 0 ? "(he has spoken an answer for his chat)" : "(he has spoken an answer for his chat, and nothing was understood)", trouble);
        if (text.Length > 0) return text;
        return trouble.Length == 0 ? "" : throw new ChatException(trouble);
    }

    public async ValueTask DisposeAsync()
    {
        _microphone.Dispose();
        _sound.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        await ((Task)_heard).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_heard.IsCompletedSuccessfully) await _heard.Result.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
