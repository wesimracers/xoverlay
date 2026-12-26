using System.Globalization;
using Wsr.App.Host;
using Wsr.App.Net;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Proof;

namespace Wsr.App.Tools;

/// <summary>
/// The engineer on trial from a command line, for whoever wants to know how good he is on this PC: the AI and the ears are those that the driver has set up, with his login
/// and at his costs. The app that runs stays as it is, nobody hears a word, and everything is written into one folder.
/// </summary>
internal static class EngineerTry
{
    /// <summary>Started with --talk, a folder, and perhaps "cents=50": the most that it may cost. One dollar when nothing is said.</summary>
    /// <returns>0 when an AI has got all the questions.</returns>
    public static int Talk(string folder, string ownFolder, string[] more)
    {
        const string most = "cents=";
        var limit = more.FirstOrDefault(word => word.StartsWith(most, StringComparison.Ordinal)) is { } said && decimal.TryParse(said[most.Length..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var cents) ? cents / 100 : 1;
        return Write(folder, tell =>
        {
            using var web = new WinHttpWeb();
            using var worker = new Worker();
            var settings = new SettingsStore(SetUpHere.DataOf(ownFolder)).Current;
            var trial = new TalkTrial(settings, (purse, mouth, book) => SetUpHere.Services(web, ownFolder, purse, mouth, book: book).Make(settings.Engineer), limit);
            return trial.RunAsync(folder, worker, tell, CancellationToken.None);
        });
    }

    /// <summary>Started with --hear and a folder with sound files, see <see cref="HearTrial"/>.</summary>
    /// <returns>0 when somebody has listened to all of them.</returns>
    public static int Hear(string folder, string ownFolder) => Write(folder, async tell =>
    {
        using var web = new WinHttpWeb();
        using var store = new EarsStore(web, Path.Combine(ownFolder, EarsService.Folder), EarsParts.All, TimeProvider.System);
        using var former = new EarsStore(web, Path.Combine(ownFolder, EarsService.Former), EarsParts.Former, TimeProvider.System);
        using var here = new LocalEars(store, static files => new EarsProcess(files), static () => "", TimeProvider.System) { Former = former };
        var engineer = new SettingsStore(SetUpHere.DataOf(ownFolder)).Current.Engineer;
        // Ears of a service cost a little.
        using var costs = new CostBook(folder, static () => new EngineerSettings { SessionLimit = 1 });
        var ears = SetUpHere.Services(web, ownFolder, costs, new Silence(), here).Make(engineer).Ears;
        var isHeard = await HearTrial.RunAsync(folder, engineer, ears, tell, CancellationToken.None);
        // Whoever has both can see which ones understand him better.
        if (!isHeard || ears.Part != here || !store.IsReady || !former.IsReady) return isHeard;
        here.Sleep();
        tell("And now the former ears.");
        using var before = new LocalEars(former, static files => new EarsProcess(files), static () => "", TimeProvider.System);
        return await HearTrial.RunAsync(folder, engineer, ears with { Part = before }, tell, CancellationToken.None, "heard-former");
    });

    /// <summary>How far it is stands in progress.txt.</summary>
    private static int Write(string folder, Func<Action<string>, Task<bool>> trial)
    {
        Directory.CreateDirectory(folder);
        using var progress = new StreamWriter(Path.Combine(folder, "progress.txt")) { AutoFlush = true };
        try
        {
            return trial(line => progress.WriteLine($"{DateTime.Now:HH:mm:ss} {line}")).GetAwaiter().GetResult() ? 0 : 1;
        }
        catch (Exception error)
        {
            progress.WriteLine(error);
            return 2;
        }
    }

    /// <summary>Where a voice is needed, but nobody speaks.</summary>
    private sealed class Silence : ITextToSpeech
    {
        public string Provider => "windows";
        public int SampleRate => 24_000;
        public IReadOnlyList<VoiceInfo> Voices => [];
        public bool Exact => true;
        public IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, CancellationToken stop) => AsyncEnumerable.Empty<ReadOnlyMemory<byte>>();
    }
}
