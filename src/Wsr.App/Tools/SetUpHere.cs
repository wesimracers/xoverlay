using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Doctor;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Ears;

namespace Wsr.App.Tools;

/// <summary>What the driver has set up on this PC, for a tool that works beside his app: it is read, and nothing of it is changed.</summary>
internal static class SetUpHere
{
    /// <summary>Where his settings lie. With others of this PC he may share them.</summary>
    public static string DataOf(string ownFolder) => !Program.StaysInItsFolder && DataPlace.Load(ownFolder).IsIn ? DataHome.Shared : ownFolder;

    /// <summary>The services with his logins. Nobody gets to see one, and none is written down.</summary>
    /// <param name="spending">Whose money it is, and how much of it.</param>
    /// <param name="windows">Speaks where he has chosen the voice of Windows.</param>
    /// <param name="here">The free ears, null when nobody has to listen.</param>
    public static AiServices Services(IWeb web, string ownFolder, ISpending spending, ITextToSpeech windows, LocalEars? here = null, DebugBook? book = null)
    {
        var secrets = DataHome.Logins(new SecretStore(ownFolder));
        return new AiServices(web, new EngineerLogins(secrets, new ChatGptSignIn(new Refusal(), secrets, static _ => { })), spending, windows, here) { Book = book ?? DebugBook.None };
    }

    /// <summary>
    /// A sign-in with ChatGPT renews itself, and only whoever has done that last can do it again: the app that runs would be signed out. So here it is used as long
    /// as it lasts, and never renewed.
    /// </summary>
    private sealed class Refusal : IWeb
    {
        // A fault of the internet would only be told as "no connection".
        private static readonly AiError Why = new(AiErrorKind.SignInNeeded, "renew_first", "The sign-in with ChatGPT has to be renewed first. Ask your engineer something in the app, then try again.", null, Retryable: false);
        public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop) => throw new AiException(Why);
        public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => throw new AiException(Why);
    }
}
