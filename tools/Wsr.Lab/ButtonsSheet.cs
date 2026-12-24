using Wsr.Core.Buttons;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;
using Wsr.Tests.Shared;

namespace Wsr.Lab;

/// <summary>What would become of a config.json of InputForge.</summary>
internal static class ButtonsSheet
{
    public static int Run(string import, string output)
    {
        var (settings, notes) = InputForgeImport.Read(File.ReadAllBytes(import));
        foreach (var note in notes) Console.WriteLine(note);
        if (settings is null) return 1;
        var stage = new PageStage([new ButtonsPage()], new AppSettings { Buttons = settings }, height: 2400);
        stage.Offer<IButtonDesk>(new StandInWheel { Now = WholeApp.Plugged(settings) });
        stage.Draw();
        stage.SavePicture(output);
        return 0;
    }
}
