using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>The one press that brings a whole stream up, as the page needs it. Everything returns at once.</summary>
public interface IStreamDesk
{
    /// <summary>Where OBS lies. Empty = not found.</summary>
    string Obs { get; }

    /// <summary>Its profiles, as they were a moment ago.</summary>
    ObsSetup Setup { get; }

    /// <summary>Names of his programs that come first.</summary>
    IReadOnlyList<string> First { get; }

    bool Works { get; }

    /// <summary>What became of the last press. Empty = nobody has pressed yet.</summary>
    string Says { get; }

    void Start();
}

/// <summary>What the stream needs from the rest of the app.</summary>
public sealed class StreamSurroundings
{
    public required Func<StreamSettings> Settings { get; init; }
    /// <summary>Where OBS has been installed, null = nowhere.</summary>
    public required Func<string?> FindObs { get; init; }
    public required Func<bool> ObsRuns { get; init; }
    /// <summary>Reads the disk.</summary>
    public Func<ObsSetup> ReadSetup { get; init; } = static () => ObsSetup.Unknown;
    /// <summary>Starts it with these arguments. Returns why not, in words for the driver; empty = it starts.</summary>
    public required Func<string, string, string> StartObs { get; init; }
    public required Func<IReadOnlyList<string>> First { get; init; }
    /// <summary>His programs for this moment.</summary>
    public required Action StartFirst { get; init; }
    /// <summary>The garage cover is on from now on.</summary>
    public required Action Cover { get; init; }
    public required IWeb Web { get; init; }
    public required ISecretStore Secrets { get; init; }
    /// <summary>Tells the driver, wherever he looks.</summary>
    public Action<string> Tell { get; init; } = static _ => { };
    public Action Changed { get; init; } = static () => { };
    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>
/// First his programs for camera and picture, then OBS with the profile that streams and the scene it had the last time: so camera, places and overlays are those that he has set up there once. The garage cover is on in any case.
/// </summary>
public sealed class StreamDesk(StreamSurroundings with) : IStreamDesk
{
    /// <summary>OBS goes live by itself, and does not lie down over the game.</summary>
    internal const string Arguments = "--startstreaming --minimize-to-tray";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private readonly Lock _gate = new();
    private volatile bool _works;
    private volatile string _says = "";
    private volatile ObsSetup _setup = ObsSetup.Unknown;
    private long _readAt = long.MinValue;

    public string Obs => with.Settings().ObsPath is { Length: > 0 } chosen && File.Exists(chosen) ? chosen : with.FindObs() ?? "";
    public IReadOnlyList<string> First => with.First();

    public ObsSetup Setup
    {
        get
        {
            const int seconds = 5;
            var now = with.Time.GetTimestamp();
            if (_readAt != long.MinValue && with.Time.GetElapsedTime(_readAt, now).TotalSeconds < seconds) return _setup;
            (_readAt, _setup) = (now, with.ReadSetup());
            return _setup;
        }
    }

    public bool Works => _works;
    public string Says => _says;
    internal Task Done { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        lock (_gate)
        {
            // A second press while everything comes up must not start it twice.
            if (_works) return;
            (_works, _says) = (true, "");
        }
        Done = Task.Run(async () =>
        {
            try
            {
                _says = await RunAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Log.Error("starting the stream", error);
                _says = "It did not work. The log says why.";
            }
            _works = false;
            with.Tell(_says);
            with.Changed();
        });
        with.Changed();
    }

    private async Task<string> RunAsync()
    {
        with.Cover();
        var isFirst = with.First().Count > 0;
        with.StartFirst();
        // A camera that comes late is missing in the picture.
        if (isFirst) await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(with.Settings().ObsWait, 0, 60)), with.Time).ConfigureAwait(false);
        if (with.ObsRuns()) return await AskAsync().ConfigureAwait(false);
        if (Obs is not { Length: > 0 } obs) return "OBS was not found. Choose it on the page Stream and phone.";
        var (setup, profile) = (with.ReadSetup(), Profile());
        if (profile is null && setup.Profiles.Count > 0) return "OBS has no stream set up yet. In OBS: Settings, Stream.";
        var arguments = string.Join(' ', new[] { setup.Words, profile is null ? "" : $"--profile \"{profile.Name.Replace("\"", "", StringComparison.Ordinal)}\"", Arguments }.Where(static part => part.Length > 0));
        return with.StartObs(obs, arguments) is { Length: > 0 } trouble ? trouble : $"OBS starts and goes live{(profile is null ? "" : $" with the profile {profile.Name}")}, with the scene it had the last time.";
    }

    private ObsProfile? Profile() => with.ReadSetup().For(with.Settings().ObsProfile);

    /// <summary>It is open already. A second one would only ask questions.</summary>
    private async Task<string> AskAsync()
    {
        var (address, password) = (with.Settings().ObsAddress, with.Secrets.Read(Chat.Obs.Secret) ?? "");
        if (address.Length == 0) return "OBS is open already, so press Start Streaming there. Or close it, and press again.";
        using var end = new CancellationTokenSource(Patience, with.Time);
        try
        {
            await using var obs = await Chat.Obs.OpenAsync(with.Web, address, password, with.Time, end.Token).ConfigureAwait(false);
            if ((await obs.AskAsync("GetStreamStatus", end.Token).ConfigureAwait(false)).Answer.Flag("outputActive")) return "You are live already.";
            // With another profile it would stream to nowhere.
            if (Profile() is { } profile && (await obs.AskAsync("GetProfileList", end.Token).ConfigureAwait(false)).Answer.Text("currentProfileName") != profile.Name)
                await obs.AskAsync("SetCurrentProfile", end.Token, "profileName", profile.Name).ConfigureAwait(false);
            return (await obs.AskAsync("StartStream", end.Token).ConfigureAwait(false)).Done ? "OBS goes live." : "OBS did not start the stream. Its own window says why.";
        }
        catch (ChatException error)
        {
            return error.Message;
        }
        catch (OperationCanceledException)
        {
            return "OBS did not answer. Press Start Streaming there.";
        }
    }
}
