using System.Globalization;
using Wsr.App.Host;
using Wsr.App.Net;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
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
    private const string Most = "cents=", Thinks = "thinking=", Tries = "effort=", Part = "only=";

    /// <summary>
    /// Started with --talk, a folder, and perhaps "cents=50": the most that it may cost. One dollar when nothing is said. With "effort=low" or "thinking=little" he is asked like that and
    /// not as it is set: so the same questions show what is quick enough and still good. "only=setup" asks the questions of one scene.
    /// </summary>
    /// <param name="open">The way to the internet, closed when all is over.</param>
    /// <returns>0 when an AI has got all the questions.</returns>
    public static int Talk<T>(string folder, string ownFolder, string[] more, Func<T> open) where T : IWeb, IDisposable => Write(folder, async tell =>
    {
        // "--data" and its folder may stand behind it.
        var said = string.Join(' ', more.TakeWhile(static word => !word.StartsWith("--", StringComparison.Ordinal)));
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var settings = new SettingsStore(SetUpHere.DataOf(ownFolder)).Current;
        var only = words.LastOrDefault(static word => word.StartsWith(Part, StringComparison.OrdinalIgnoreCase))?[Part.Length..] ?? "";
        var isKnown = only.Length == 0 || TalkTrial.SceneNames.Contains(only, StringComparer.OrdinalIgnoreCase);
        if (!isKnown || LimitIn(string.Join(' ', words.Where(word => !word.StartsWith(Part, StringComparison.OrdinalIgnoreCase) && !Changes(settings.Engineer, word)))) is not { } limit)
        {
            tell(isKnown ? $"Nothing was asked: \"{said}\" does not say how much it may cost. With {Most}50 it ends at fifty cents, and without that at one dollar. {Tries}low, {Thinks}little and {Part}setup may stand beside it."
                : $"Nothing was asked: there is no scene \"{only}\". There are {string.Join(", ", TalkTrial.SceneNames)}.");
            return false;
        }
        // Both are needed until the last answer: they may only be closed when the trial is over.
        using var web = open();
        using var worker = new Worker();
        var trial = new TalkTrial(settings, (purse, mouth, book) => SetUpHere.Services(web, ownFolder, purse, mouth, book: book).Make(settings.Engineer), limit) { Only = only, Cars = new CarLibrary(Path.Combine(SetUpHere.DataOf(ownFolder), "my-cars.json")) };
        return await trial.RunAsync(folder, worker, tell, CancellationToken.None).ConfigureAwait(false);
    });

    /// <summary>Another way to think, for this trial alone: nothing of it is saved. False when the word says nothing about that.</summary>
    internal static bool Changes(EngineerSettings engineer, string word)
    {
        // Another AI may answer while he drives, and then most of the questions are for that one.
        BrainChoice[] brains = [engineer.DeepBrain, engineer.QuickBrain];
        if (word.StartsWith(Thinks, StringComparison.OrdinalIgnoreCase) && word[Thinks.Length..].ToLowerInvariant() is var how && how is "little" or "off" or "automatic")
        {
            foreach (var brain in brains) brain.Still = how != "automatic";
            return true;
        }
        if (!word.StartsWith(Tries, StringComparison.OrdinalIgnoreCase) || !Enum.TryParse<Effort>(word[Tries.Length..], ignoreCase: true, out var effort) || !Enum.IsDefined(effort) || char.IsAsciiDigit(word[^1])) return false;
        foreach (var brain in brains) brain.Effort = effort;
        return true;
    }

    /// <summary>In dollars. Null when somebody has said something that is no limit: it is about his money, so nobody guesses what he meant.</summary>
    private static decimal? LimitIn(string said) => said.Length == 0 ? 1
        : said.StartsWith(Most, StringComparison.OrdinalIgnoreCase) && decimal.TryParse(said[Most.Length..].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var cents) && cents > 0 ? cents / 100 : null;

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
        var isHeard = await HearTrial.RunAsync(folder, engineer, ears, tell, CancellationToken.None, who: ears.Part != here ? "" : store.IsReady ? "his free ears on this PC, the better ones" : "his free ears on this PC, the former ones");
        // Whoever has both can see which ones understand him better.
        if (!isHeard || ears.Part != here || !store.IsReady || !former.IsReady) return isHeard;
        here.Sleep();
        tell("And now the former ears.");
        using var before = new LocalEars(former, static files => new EarsProcess(files), static () => "", TimeProvider.System);
        return await HearTrial.RunAsync(folder, engineer, ears with { Part = before }, tell, CancellationToken.None, "heard-former", "his free ears on this PC, the former ones");
    });

    /// <summary>How far it is stands in progress.txt, and in the console that this was started from.</summary>
    private static int Write(string folder, Func<Action<string>, Task<bool>> trial)
    {
        TryShop.FindConsole();
        StreamWriter progress;
        try
        {
            Directory.CreateDirectory(folder);
            progress = new StreamWriter(Path.Combine(folder, "progress.txt")) { AutoFlush = true };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.WriteLine($"Nothing was tried, because wesimracers cannot write into {folder}. Choose another folder. {error.Message}");
            return 2;
        }
        var gate = new Lock();
        // What goes wrong inside the engineer only stands in the diary of the app, and here nobody keeps one.
        Log.Written += Repeat;
        try
        {
            return trial(Tell).GetAwaiter().GetResult() ? 0 : 1;
        }
        catch (Exception error)
        {
            Tell(error.ToString());
            return 2;
        }
        finally
        {
            Log.Written -= Repeat;
            lock (gate) progress.Dispose();
        }

        void Repeat(string line)
        {
            if (line.Contains(" error ", StringComparison.Ordinal) || line.Contains(" warn ", StringComparison.Ordinal)) Tell(line.Split('\n')[0]);
        }

        void Tell(string what)
        {
            var line = $"{DateTime.Now:HH:mm:ss} {what}";
            lock (gate) progress.WriteLine(line);
            Console.WriteLine(line);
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
