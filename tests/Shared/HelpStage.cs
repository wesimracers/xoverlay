using Wsr.Core.Doctor;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Update;

namespace Wsr.Tests;

/// <summary>The program itself for the page "Help and updates": says what a test wants, and remembers what was asked of it.</summary>
internal sealed class StandInDesk : IHelpDesk
{
    public List<string> Asked { get; } = [];
    public string Version { get; set; } = "1.3.4";
    public bool CanUpdate { get; set; } = true;
    public UpdateState Update { get; set; } = new(UpdateStep.Newest, "You have the newest version.");
    public string Previous { get; set; } = "";
    public bool GameRuns { get; set; }
    public void Look() => Asked.Add("look");
    public void TakeUpdate() => Asked.Add("update");
    public void GoBack() => Asked.Add("back");

    public ProgramHome Home { get; set; } = ProgramHome.Installed;
    public string ProgramFolder { get; set; } = @"D:\Downloads";
    public string DataFolder => @"C:\data";
    public bool DataIsShared { get; set; }
    public string Note { get; set; } = "";
    public bool AsksWhereToLive { get; set; }
    public string InstalledVersion { get; set; } = "";
    // public void Install() => Asked.Add("install");  // 261226-110601 CLA
    public void Install(bool starts) => Asked.Add(starts ? "install" : "install, but no start with Windows");  // 261226-110601 CLA
    public bool TellsOfStart { get; set; }
    public void TakeStart(bool on) => (TellsOfStart, StartsWithWindows) = (false, on);
    public void StayHere() => Asked.Add("stay");
    public void Remove() => Asked.Add("remove");
    public bool? StartsWithWindows { get; set; } = false;
    public void StartWithWindows(bool on) => StartsWithWindows = on;

    public CheckUp? CheckUp { get; set; } = CheckUp.Fine;
    public string Report { get; set; } = "wesimracers 1.3.4+3f2a1bc, installed\nWindows 10.0.26100, 12 processor cores, 32 GB memory";
    public bool Crashed { get; set; }
    public void ForgetCrash() => Asked.Add("forget");
}

/// <summary>What "Debug" has saved, as much as a test wants.</summary>
internal sealed class StandInFiles : IDebugDesk
{
    public DebugState State { get; set; } = DebugState.Nothing;
    public string Folder => @"C:\data\debug";
    public int Deleted { get; private set; }

    public void Delete()
    {
        Deleted++;
        State = DebugState.Nothing;
    }
}
