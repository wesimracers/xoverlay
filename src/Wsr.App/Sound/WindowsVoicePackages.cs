using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Wsr.App.Windows;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>
/// Windows' own Dism.exe fetches voices from Windows Update. It needs the rights of an administrator, so Windows asks the driver, by the name of its own program. This app
/// never has them itself.
/// </summary>
internal sealed class WindowsVoicePackages : IVoicePackages
{
    private const string Voices = @"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens";

    public bool WaitsForRestart
    {
        get
        {
            using var waits = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            return waits is not null;
        }
    }

    /// <summary>They are called "MSTTS_V110_ptBR_MariaM".</summary>
    public bool Has(string language)
    {
        using var voices = Registry.LocalMachine.OpenSubKey(Voices);
        return voices?.GetSubKeyNames().Any(name => name.Contains($"_{language.Replace("-", "", StringComparison.Ordinal)}_", StringComparison.OrdinalIgnoreCase)) == true;
    }

    /// <summary>Without /NoRestart it might start the PC again by itself.</summary>
    internal static string ParametersFor(IReadOnlyList<string> languages) =>
        $"/Online /Add-Capability {string.Join(' ', languages.Select(static language => $"/CapabilityName:Language.TextToSpeech~~~{language}~0.0.1.0"))} /NoRestart /Quiet";

    public async Task<int> AddAsync(IReadOnlyList<string> languages)
    {
        try
        {
            using var dism = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Dism.exe"), ParametersFor(languages)) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            // As long as it takes: a few minutes, on some PCs half an hour.
            await dism.WaitForExitAsync().ConfigureAwait(false);
            return dism.ExitCode;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == IVoicePackages.Refused)
        {
            return IVoicePackages.Refused;
        }
    }

    public void OpenSettings() => WindowsDesktop.OpenLink("ms-settings:speech");
}
