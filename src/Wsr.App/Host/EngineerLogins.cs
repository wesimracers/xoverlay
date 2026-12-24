using System.Collections.Concurrent;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;

namespace Wsr.App.Host;

/// <summary>
/// The keys of all services and the sign-in with ChatGPT, for the engineer and for the settings page. Keys go from here to the
/// services and nowhere else: no log, no message and no report ever gets one.
/// </summary>
internal sealed class EngineerLogins(ISecretStore secrets, ChatGptSignIn plan) : ICredentials, IPlanSignIn, IDisposable
{
    private const string Plan = "openai-plan";
    private readonly ConcurrentDictionary<string, string> _notes = [];
    private volatile string _planNote = "";
    private CancellationTokenSource? _signingIn;
    private volatile bool _wantsOther;

    /// <summary>What a service said about its key, or the result of the last try. Empty = nobody has asked.</summary>
    public string NoteOf(string service) => _notes.GetValueOrDefault(service, "");

    // ---- for the services ----

    public bool Has(string provider) => provider == Plan ? SignedIn : secrets.Has(provider);

    public ValueTask<string> GetAsync(string provider, CancellationToken stop) => provider == Plan ? plan.TokenAsync(stop) : new(secrets.Read(provider) ?? "");

    public void Refused(string provider, string secret)
    {
        if (provider == Plan) plan.Refused(secret);
        // He may have pasted another one meanwhile.
        else if (secret == secrets.Read(provider)) _notes[provider] = "This key is not accepted. Copy it again, or make a new one.";
    }

    /// <summary>Asks for the list of models: that needs a good key and costs nothing.</summary>
    public async Task TryAsync(string service, IBrain brain)
    {
        _notes[service] = "Trying the key ...";
        var note = "The key works.";
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await brain.ListModelsAsync(patience.Token).ConfigureAwait(false);
        }
        catch (AiException error)
        {
            note = error.Message;
        }
        catch (OperationCanceledException)
        {
            note = "No answer. Is this PC online?";
        }
        _notes[service] = note;
    }

    // ---- the ChatGPT plan ----

    public bool SignedIn => plan.Account is { PlanAllowed: true };

    public string Note => _planNote;

    public void Begin()
    {
        _signingIn?.Cancel();
        var signingIn = _signingIn = new CancellationTokenSource();
        _planNote = "Your browser is open now. Sign in there and come back.";
        _ = SignInAsync(signingIn, _wantsOther);
    }

    private async Task SignInAsync(CancellationTokenSource signingIn, bool other)
    {
        var note = "";
        var wantsOther = false;
        try
        {
            var account = await plan.SignInAsync(other, signingIn.Token);
            if (!account.PlanAllowed) note = "You are signed in, but this app may not use your plan yet. Sign in again and allow it.";
        }
        catch (AiException error)
        {
            wantsOther = error.Error.Code == "other_account";
            note = wantsOther ? "That was another ChatGPT account than last time. Press the button again to use that one." : error.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            Log.Error("sign-in with ChatGPT", error);
            note = "The sign-in did not work. Please try again.";
        }
        if (_signingIn == signingIn) (_planNote, _wantsOther) = (note, wantsOther);
    }

    public void SignOut()
    {
        _signingIn?.Cancel();
        _planNote = "Signing out ...";
        _ = SignOutAsync();
    }

    private async Task SignOutAsync()
    {
        var isKnown = false;
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            isKnown = await plan.SignOutAsync(patience.Token);
        }
        catch (Exception error)
        {
            if (error is not OperationCanceledException) Log.Error("signing out of ChatGPT", error);
        }
        _planNote = isKnown ? "" : plan.Account is not null ? "Signing out did not work. Please try again."
            : "Signed out here, but OpenAI could not be reached. Please also remove wesimracers in the settings of ChatGPT.";
    }

    public void Dispose()
    {
        _signingIn?.Cancel();
        plan.Dispose();
    }
}
