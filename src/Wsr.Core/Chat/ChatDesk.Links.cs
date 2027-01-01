using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;

namespace Wsr.Core.Chat;

public sealed partial class ChatDesk
{
    private static readonly string[] Secrets = [TwitchAccount.Secret, YouTubeChat.Secret, YouTubeChat.KeySecret, DiscordChat.Secret, Strap.Secret, Pulsoid.Widget, Obs.Secret];
    private readonly Dictionary<ChatPlatform, Link> _links = [];
    /// <summary>Names of the stored secrets, and how often each has changed since the start: a link with an old one begins anew.</summary>
    private readonly HashSet<string> _kept = [];
    private readonly Dictionary<string, int> _changes = [];
    private TwitchAccount? _twitch;
    private Login? _google;
    private YouTubeBudget? _budget;
    private SignInStep? _signIn;
    private CancellationTokenSource? _signingIn;

    /// <summary>One service that is switched on. What a service still reports after it was replaced is not heard any more.</summary>
    private sealed class Link(ChatDesk desk, ChatPlatform platform, string key) : IChatSink
    {
        public string Key => key;
        public CancellationTokenSource Stop { get; } = new();
        /// <summary>Null = nothing can come: nobody is signed in, or it is no chat but the pulse.</summary>
        public IChatSource? Source { get; private set; }
        public IReadOnlyList<ChatRoom> Rooms { get; private set; } = [];
        public PartStatus Status { get; private set; } = new(NameOf(platform), Health.Waiting, "Starting.");

        public void Run(IChatSource source)
        {
            Source = source;
            desk.Start(() => source.RunAsync(Stop.Token));
        }

        /// <summary>The heart rate says the same every second: that is no news.</summary>
        public void Tell(Health health, string text) => desk.Post(() =>
        {
            var status = new PartStatus(NameOf(platform), health, text);
            if (IsInUse && status != Status) (Status, desk._changed) = (status, true);
        });

        void IChatSink.Add(ChatMessage raw) => Order(() =>
        {
            if (desk._feed.Add(raw with { At = desk.Now })) desk.NoticeEcho(desk._feed.Messages[^1]);
        });

        void IChatSink.Change(string id, string newText) => Order(() => desk._feed.Change(platform, id, newText));

        void IChatSink.Remove(string id) => Order(() => desk.Delete(() => desk._feed.Remove(platform, id)));

        void IChatSink.RemoveAuthor(string authorId) => Order(() => desk.Delete(() => desk._feed.RemoveAuthor(platform, authorId)));

        void IChatSink.Clear() => Order(() => desk.Delete(() => desk._feed.Clear(platform)));

        void IChatSink.Rooms(IReadOnlyList<ChatRoom> rooms) => Order(() => Rooms = rooms);

        /// <summary>A pulse. The last word of a link that has just been replaced must not take the number of the new one away.</summary>
        public void Show(HeartRate rate) => desk.Post(() =>
        {
            if (!IsInUse && desk._links.ContainsKey(platform)) return;
            desk._beats = rate.Beats;
            desk._world.ShowHeart(rate);
        });

        private static string NameOf(ChatPlatform platform) => platform == ChatPlatform.Heart ? "Heart rate" : platform.ToString();

        private bool IsInUse => ReferenceEquals(desk._links.GetValueOrDefault(platform), this);

        private void Order(Action what) => desk.Post(() =>
        {
            if (!IsInUse) return;
            what();
            desk._changed = true;
        });
    }

    private string TwitchRights => TwitchAccount.RightsFor(_settings.Chat.Replies, _settings.Chat.TwitchMarks);

    /// <summary>For a new sign-in: the id of this app, or one of the driver's own. Empty: nobody can sign in. A login that is there keeps the one it was made with.</summary>
    private string TwitchClient => _world.TwitchClient.Length > 0 ? _world.TwitchClient : _settings.Chat.TwitchClient;

    /// <summary>
    /// Takes over what is stored under one name. Never more than that: a second object for a login that is in use would renew
    /// it a second time, and Twitch ends a login whose key is used twice.
    /// </summary>
    private void Load(string secret)
    {
        if (_world.Secrets.Has(secret)) _kept.Add(secret);
        else _kept.Remove(secret);
        switch (secret)
        {
            case TwitchAccount.Secret:
                _twitch?.Retire();
                _twitch = TwitchAccount.Load(_world.Web, _world.Secrets, _world.Time);
                break;
            case YouTubeChat.Secret:
                _google?.Retire();
                _google = Login.Load(_world.Web, _world.Secrets, "YouTube", YouTubeChat.Secret, GoogleSignIn.TokenAt);
                break;
            case Strap.Secret:
                _strap = Strap.Parse(_world.Secrets.Read(secret) ?? "");
                break;
        }
    }

    /// <summary>Starts, stops and restarts what the settings and the stored keys ask for. Everything else keeps running.</summary>
    private void FollowSettings()
    {
        var chat = _settings.Chat;
        Follow(ChatPlatform.Twitch, chat.Twitch, $"{chat.TwitchChannel}/{TwitchClient}/{Changes(TwitchAccount.Secret)}", link =>
        {
            if (_twitch is null) link.Tell(Health.Attention, TwitchClient.Length == 0 ? "This version is not registered at Twitch. An id of your own makes it work: two steps, once and free." : "Sign in to Twitch first.");
            else link.Run(new TwitchChat(_world.Web, _twitch, chat.TwitchChannel, link, _world.Time));
        });
        Follow(ChatPlatform.YouTube, chat.YouTube, $"{chat.YouTubeChannel}/{Changes(YouTubeChat.Secret)}/{Changes(YouTubeChat.KeySecret)}", link =>
        {
            var key = _world.Secrets.Read(YouTubeChat.KeySecret) ?? "";
            if (_google is null && key.Length == 0)
            {
                link.Tell(Health.Attention, "YouTube needs a key of your own Google project first.");
                return;
            }
            // The page has him sign in through the project that his key belongs to.
            var project = key.Length > 0 ? key : _google!.Client;
            if (_budget?.IsFor(project) != true) _budget = new YouTubeBudget(Path.Combine(_world.Folder, "youtube-count.json"), project, _world.Time);
            link.Run(new YouTubeChat(_world.Web, _google, key, chat.YouTubeChannel.Trim(), _budget, () => Driving(Now) ? Volatile.Read(ref _raceLeft) : double.NaN, link, _world.Time));
        });
        Follow(ChatPlatform.Discord, chat.Discord, $"{Changes(DiscordChat.Secret)}", link =>
        {
            if (_world.Secrets.Read(DiscordChat.Secret) is { Length: > 0 } token) link.Run(new DiscordChat(_world.Web, token, chat.DiscordChannels, link, _world.Time));
            else link.Tell(Health.Attention, "Discord needs the token of your own bot first.");
        });
        (_links.GetValueOrDefault(ChatPlatform.Discord)?.Source as DiscordChat)?.Choose(chat.DiscordChannels);
        FollowPulse();
        _marksByItself = _settings.Recording.MarkObsReplay && _settings.Stream.ObsAddress.Length > 0;
        _active = _links.Count > 0 || _settings.Stream.ObsAddress.Length > 0 || chat.TwitchMarks;
    }

    private void Follow(ChatPlatform platform, bool on, string key, Action<Link> begin)
    {
        if (on && _links.GetValueOrDefault(platform)?.Key == key) return;
        if (_links.Remove(platform, out var old)) old.Stop.Cancel();
        // It may be another channel now: words for everybody there are not for everybody here.
        if (_target is { MessageId: "" } && _target.Platform == platform) (_target, _picked) = (null, false);
        if (on) begin(_links[platform] = new Link(this, platform, key));
        // Switched off or signed out: what was written there goes too.
        if (_links.GetValueOrDefault(platform)?.Source is null) Delete(() => _feed.Clear(platform));
    }

    private int Changes(string secret) => _changes.GetValueOrDefault(secret);

    private bool CanWrite(ChatPlatform platform) =>
        _settings.Chat.Replies && _links.GetValueOrDefault(platform) is { Rooms.Count: > 0, Source: not null } && (platform != ChatPlatform.Twitch || _twitch?.Allows(TwitchAccount.WriteRight) == true);

    // ---- keys and sign-in ----

    public void Keep(string secret, string value) => Post(() =>
    {
        var forget = value.Length == 0;
        // A key copied from a web page may bring spaces, line breaks and letters nobody can see. A password may hold any letter.
        if (secret != Obs.Secret) value = new string([.. value.Where(letter => letter is > ' ' and <= '~')]);
        if (secret == Pulsoid.Widget) value = Pulsoid.WidgetIn(value);
        if (value.Length == 0 && !forget)
        {
            Say(secret == Pulsoid.Widget ? "That is no address of a Pulsoid widget. Please copy it once more." : "That is no key. Please copy it once more.");
            return;
        }
        var old = _world.Secrets.Read(secret);
        try
        {
            _world.Secrets.Write(secret, forget ? null : value);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say("This could not be saved. Is the disk full?");
        }
        if (forget && old is not null) SignOut(secret, old);
        SecretChanged(secret);
    });

    /// <summary>Seconds between two looks.</summary>
    private const double LooksForSignIns = 20;
    private double _nextSignIns = double.NaN;

    /// <summary>
    /// Somebody with two Windows accounts signs in on one of them, or begins to share, and the other one finds it: without a new start. Not while he drives. Only what has come or gone counts: whoever renews a
    /// sign-in looks for a newer one himself.
    /// </summary>
    /// <returns>When to look again.</returns>
    private double LookForSignIns(double now)
    {
        // Only for a chat that is on and lacks something: otherwise there is nothing to wait for, and no timer runs.
        if (!_links.Values.Any(static link => link.Status.Health == Health.Attention))
        {
            _nextSignIns = double.NaN;
            return double.PositiveInfinity;
        }
        if (double.IsNaN(_nextSignIns)) _nextSignIns = now + LooksForSignIns;
        if (now < _nextSignIns) return _nextSignIns;
        _nextSignIns = now + LooksForSignIns;
        if (!Driving(now))
            foreach (var secret in Secrets)
                if (_world.Secrets.Has(secret) != _kept.Contains(secret)) SecretChanged(secret);
        return _nextSignIns;
    }

    private void SecretChanged(string secret)
    {
        _changes[secret] = Changes(secret) + 1;
        Load(secret);
        FollowSettings();
        (_changed, _hurry) = (true, true);
    }

    /// <summary>A login that is thrown away here should not stay valid there. When the service does not answer it ends by itself later.</summary>
    private void SignOut(string secret, string old)
    {
        var call = secret switch
        {
            TwitchAccount.Secret => Json.Form("https://id.twitch.tv/oauth2/revoke", "client_id", Login.ClientIn(old), "token", Login.KeyIn(old)),
            YouTubeChat.Secret => Json.Form("https://oauth2.googleapis.com/revoke", "token", Login.KeyIn(old)),
            _ => null,
        };
        if (call is not null) Start(() => _world.Web.JsonAsync(call, _over.Token));
    }

    public void SignIn(ChatPlatform platform, string clientFile = "") => Post(() =>
    {
        _signingIn?.Cancel();
        var stop = _signingIn = new CancellationTokenSource();
        (_signIn, _hurry) = (new SignInStep(platform, "", ""), true);
        var (rights, twitch) = (TwitchRights, TwitchClient);
        Start(async () =>
        {
            var trouble = "";
            try
            {
                await (platform switch
                {
                    ChatPlatform.Twitch => WithCodeAsync(CodeSignIn.Twitch, twitch, rights, TwitchAccount.Secret),
                    _ => AtGoogleAsync(),
                }).ConfigureAwait(false);
            }
            catch (ChatException error)
            {
                trouble = error.Message;
            }
            catch (WebFault)
            {
                trouble = $"No connection to {platform}. Please try again.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                trouble = "The login could not be saved. Is the disk full?";
            }
            Post(() =>
            {
                if (!ReferenceEquals(_signingIn, stop)) return;
                (_signingIn, _signIn, _hurry) = (null, trouble.Length > 0 ? new SignInStep(platform, "", "", trouble) : null, true);
            });
        });

        async Task WithCodeAsync(CodeSignIn service, string client, string wanted, string secret)
        {
            if (client.Length == 0) throw new ChatException($"This version is not registered at {service.Service} yet, so nobody can sign in there.");
            var answer = await service.RunAsync(_world.Web, client, wanted, Show, _world.Time, stop.Token).ConfigureAwait(false);
            Login.Store(_world.Secrets, secret, answer, client, "", wanted);
            Post(() => SecretChanged(secret));
        }

        async Task AtGoogleAsync()
        {
            // var known = clientFile.Length > 0 ? GoogleSignIn.ReadFile(await File.ReadAllBytesAsync(clientFile, stop.Token).ConfigureAwait(false)) : _google is { } old ? (old.Client, old.ClientSecret) : null;  // 261227-120102 CLA
            var known = clientFile.Length > 0 ? GoogleSignIn.ReadFile(await File.ReadAllBytesAsync(clientFile, stop.Token).ConfigureAwait(false)) : _google is { } old ? (old.Client, old.ClientSecret) : GoogleSignIn.Kept(_world.Secrets);  // 261227-120102 CLA
            if (known is not var (client, clientSecret)) throw new ChatException("This is not the file of a Google client of the type \"Desktop app\". Please choose the one you have just downloaded.");
            // var answer = await GoogleSignIn.RunAsync(_world.Web, client, clientSecret, Show, _world.Time, stop.Token).ConfigureAwait(false);  // 261226-110601 CLA
            var answer = await GoogleSignIn.RunAsync(_world.Web, client, clientSecret, GoogleSignIn.Rights, Show, _world.Time, stop.Token).ConfigureAwait(false);  // 261226-110601 CLA
            Login.Store(_world.Secrets, YouTubeChat.Secret, answer, client, clientSecret, GoogleSignIn.Rights);
            GoogleSignIn.Keep(_world.Secrets, client, clientSecret);
            Post(() => SecretChanged(YouTubeChat.Secret));
        }

        void Show(string link, string code) => Post(() =>
        {
            if (!ReferenceEquals(_signingIn, stop)) return;
            (_signIn, _hurry) = (new SignInStep(platform, link, code), true);
            _world.OpenLink(link);
        });
    });

    public void StopSignIn() => Post(() =>
    {
        _signingIn?.Cancel();
        (_signingIn, _signIn, _hurry) = (null, null, true);
    });
}
