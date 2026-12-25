using Wsr.Core.Ui.Pages;

namespace Wsr.Tests;

/// <summary>The workshop in whatever state a test wants to see.</summary>
internal sealed class StandInWorkshop : IWorkshopDesk
{
    public WorkshopState State { get; set; } = new(WorkshopStep.Idle);
    public string Worker { get; set; } = "Claude";
    public string KeyWorker { get; set; } = "Claude";
    public CodeOnPc? Found { get; set; }
    public string Folder => "the source";
    public int ToFetch { get; set; } = 289;
    public string Said { get; set; } = "";
    public string Wish { get; set; } = "";
    public string Unfinished { get; set; } = "";
    public List<WorkshopChange> All { get; } = [];
    public IReadOnlyList<WorkshopChange> Changes => All;
    public WorkshopChange? Fresh { get; set; }
    /// <summary>What the page has asked for.</summary>
    public List<string> Asked { get; } = [];

    public void Order(string wish, bool withReport, string said = "") => Asked.Add($"order {withReport}: {wish}");
    public void Answer(string words) => Asked.Add($"answer: {words}");
    public void GoOn(bool withKey = false) => Asked.Add(withKey ? "go on with the key" : "go on");
    public void Again(WorkshopChange change) => Asked.Add($"again: {change.Wish}");
    public void Stop() => Asked.Add("stop");
    public void Take() => Asked.Add("take");
    public void Undo() => Asked.Add("undo");
    public void Seen() => Asked.Add("seen");
    public void Hand(string wish) => Asked.Add($"hand: {wish}");
    public string ForAnotherAi => $"Another AI, please: {Wish}";
}
