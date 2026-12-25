using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Audio;

/// <summary>What Windows knows and does about packages with voices.</summary>
public interface IVoicePackages
{
    /// <summary>He has said no to the question of Windows.</summary>
    const int Refused = 1223;
    /// <summary>It is done, and counts after the next start of Windows.</summary>
    const int AfterRestart = 3010;

    /// <summary>An update of Windows waits for a restart. Until then nothing can be put in.</summary>
    bool WaitsForRestart { get; }

    /// <summary>A voice for this language, "pt-BR", lies on this PC, whether a program that runs already sees it or not.</summary>
    bool Has(string language);

    /// <summary>Lets Windows put them in, all in one go. Windows asks the driver first.</summary>
    /// <returns>How it ended, 0 = well.</returns>
    Task<int> AddAsync(IReadOnlyList<string> languages);

    void OpenSettings();
}

/// <summary>
/// Which of his languages the engineer has no voice for, and how Windows gets one. What a return code says is not enough: at the end the voices are looked for. They are looked
/// for at every start too, because Windows may clean up what it takes for unused.
/// </summary>
/// <param name="voices">Those that Windows offers now. Empty = it has not answered yet.</param>
/// <param name="lookAgain">The next look asks Windows once more.</param>
/// <param name="post">On the thread of the window, to which everything here belongs.</param>
public sealed class VoiceDesk(Func<IReadOnlyList<VoiceInfo>> voices, Action lookAgain, IVoicePackages packages, Func<bool> gameRuns, Action<Action> post, Action changed, TimeProvider clock) : IVoiceDesk
{
    /// <summary>Seconds until a new voice must have appeared.</summary>
    private const int Patience = 15;
    /// <summary>As the settings call the language, the package of Windows for it, and MB to download. That of the English one is not measured.</summary>
    private static readonly (string Language, string Package, string Name, int Megabytes)[] Languages =
        [("en", "en-US", "English", 50), ("pt-BR", "pt-BR", "Portuguese", 44), ("pt-PT", "pt-PT", "Portuguese", 20), ("es-ES", "es-ES", "Spanish", 54), ("es-419", "es-MX", "Spanish", 39)];
    private VoicesStep _step = VoicesStep.Missing;
    private string _text = "";

    /// <summary>What goes on in the background.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    public VoicesState State
    {
        get
        {
            var missing = Missing();
            if (missing.Length == 0) return new(VoicesStep.Complete, Text: _step == VoicesStep.Complete ? _text : "");
            return new(_step == VoicesStep.Complete ? VoicesStep.Missing : _step, string.Join(" and ", missing.Select(static one => one.Name).Distinct()), (missing.Sum(static one => one.Megabytes) + 5) / 10 * 10, _text);
        }
    }

    public void OpenSettings() => packages.OpenSettings();

    public void Install()
    {
        var missing = Missing();
        if (_step == VoicesStep.Working || missing.Length == 0) return;
        if (gameRuns()) Show(VoicesStep.Missing, "Not while a game runs.");
        else if (packages.WaitsForRestart) Show(VoicesStep.NeedsWindows, "An update of Windows waits for a restart. Restart the PC first, then install the voices.");
        else
        {
            Show(VoicesStep.Working, "");
            var (wanted, names) = (missing.Select(static one => one.Package).ToArray(), State.Languages);
            Work = Task.Run(() => InstallAsync(wanted, names));
        }
    }

    private async Task InstallAsync(string[] wanted, string names)
    {
        int code;
        try
        {
            code = await packages.AddAsync(wanted).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Log.Error("voices for Windows", error);
            code = error.HResult;
        }
        if (code == IVoicePackages.Refused)
        {
            post(() => Show(VoicesStep.Missing, "Nothing was changed."));
            return;
        }
        Log.Info($"voices for Windows: {string.Join(", ", wanted)} ended with 0x{code:X8}");
        lookAgain();
        for (var i = 0; i < Patience && Missing().Length > 0; i++) await Task.Delay(TimeSpan.FromSeconds(1), clock).ConfigureAwait(false);
        post(() =>
        {
            if (Missing().Length == 0) Show(VoicesStep.Complete, $"He has voices for {names} now.");
            else if (code == IVoicePackages.AfterRestart) Show(VoicesStep.NeedsWindows, "The voices are put in. Restart Windows once, then he can use them.");
            else if (wanted.All(packages.Has)) Show(VoicesStep.NeedsApp, "");
            else Show(VoicesStep.Failed, $"Windows could not put them in (0x{code:X8}). They come over the internet from Windows Update. If both work, restart the PC and try again.");
        });
    }

    private (string Language, string Package, string Name, int Megabytes)[] Missing() =>
        voices() is { Count: > 0 } there ? [.. Languages.Where(one => !there.Any(voice => AiServices.Speaks(voice, one.Language)))] : [];

    private void Show(VoicesStep step, string text)
    {
        (_step, _text) = (step, text);
        changed();
    }
}
