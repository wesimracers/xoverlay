using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Talk;

/// <summary>
/// One conversation with the service that hears the driver and speaks the answers. What it is told keeps its order and nobody
/// waits for it: a line may take seconds to open, or never answer at all.
/// </summary>
internal sealed class Link(ILiveVoice voice, LiveVoiceRequest request)
{
    private readonly TaskCompletionSource<ILiveVoiceSession> _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _last = Task.CompletedTask;

    public ILiveVoice Voice => voice;

    /// <summary>Whose sound arrives now. Null: whatever comes is of no use to anybody.</summary>
    public Speech? Speech { get; private set; }

    /// <summary>Who has the line. One at a time: what two of them say on it at once, nobody could tell apart.</summary>
    public Speech? Owner { get; private set; }

    public bool IsClosed { get; private set; }
    private CancellationTokenSource Stop { get; } = new();

    /// <summary>The service will end it soon: the next talk gets a new one.</summary>
    public bool EndsSoon { get; set; }

    /// <summary>When it was last given a sentence, and when something of one last arrived.</summary>
    public double Asked { get; set; }
    public double Fed { get; set; }

    /// <summary>Completes when it is over for good and the service knows: with the reason, or null when we have closed it.</summary>
    public Task<AiError?> Ended { get; private set; } = Task.FromResult<AiError?>(null);

    /// <param name="happened">Gets everything the service tells.</param>
    public Task<AiError?> Open(Action<LiveVoiceEvent> happened) => Ended = RunAsync(happened);

    private async Task<AiError?> RunAsync(Action<LiveVoiceEvent> happened)
    {
        ILiveVoiceSession? session = null;
        try
        {
            session = await voice.ConnectAsync(request, Stop.Token);
            _open.TrySetResult(session);
            await foreach (var news in session.EventsAsync(Stop.Token))
            {
                if (IsClosed) return null;
                happened(news);
            }
            return IsClosed ? null : AiFaults.New(AiErrorKind.Network, voice.Provider, "line_ended").Error;
        }
        catch (OperationCanceledException) when (IsClosed)
        {
            return null;
        }
        catch (AiException error)
        {
            return error.Error;
        }
        finally
        {
            Close();
            // It costs money until it is told.
            if (session is not null) await session.DisposeAsync();
        }
    }

    public void Close()
    {
        if (IsClosed) return;
        (IsClosed, Owner, Speech) = (true, null, null);
        _open.TrySetCanceled();
        Stop.CancelSoon();
    }

    public void Do(Func<ILiveVoiceSession, ValueTask> command) => _last = DoAsync(_last, command);

    /// <summary>From now on its sound belongs to this speech.</summary>
    public void Say(Speech speech, string text, string? question)
    {
        Owner = speech;
        Do(async session =>
        {
            // Something of the speech before may be on its last step to us. It goes first, and nobody takes it.
            if (Speech != speech) await Task.Yield();
            if (speech.IsOver || IsClosed) return;
            Speech = speech;
            await session.SayAsync(text, question, Stop.Token);
        });
    }

    /// <summary>It has said everything.</summary>
    public void Release(Speech speech)
    {
        if (Owner == speech) (Owner, Speech) = (null, null);
    }

    /// <summary>Nobody wants the rest of it.</summary>
    public void Hush(Speech speech, TimeSpan heard)
    {
        if (Owner != speech) return;
        Release(speech);
        Do(session => session.StopSpeakingAsync(heard, Stop.Token));
    }

    private async Task DoAsync(Task before, Func<ILiveVoiceSession, ValueTask> command)
    {
        await before;
        try
        {
            var session = await _open.Task;
            if (!IsClosed) await command(session);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Log.Error("line of the engineer", error);
        }
    }
}
