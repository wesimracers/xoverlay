using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

public enum WorkshopStep : byte
{
    Idle,
    /// <summary>The free tools of Microsoft or the source of this version are on their way.</summary>
    Fetches,
    /// <summary>The AI reads and changes the source.</summary>
    Works,
    /// <summary>It needs an answer from the driver.</summary>
    Asks,
    /// <summary>The amount after which it is to ask is reached.</summary>
    Rests,
    Builds,
    /// <summary>The new program is there and checked. It starts when he is out of the car, or when he says so.</summary>
    Ready,
}

/// <param name="Text">What is going on, or the question. For the driver.</param>
/// <param name="Share">Of what is fetched, 0..1.</param>
/// <param name="Cost">What this order has cost so far, "$0.84". Empty = nothing yet, or nothing at all.</param>
/// <param name="Powers">What the change could do beyond this program, "talks to the internet". Then it never starts by itself.</param>
public sealed record WorkshopState(WorkshopStep Step, string Text = "", float Share = 0, string Cost = "", string Powers = "");

/// <summary>Something that was changed for him.</summary>
/// <param name="Wish">His words, <paramref name="Words"/> those of the AI: what is different.</param>
/// <param name="Files">How many files of the source.</param>
public sealed record WorkshopChange(int Number, DateTime Day, string Wish, string Words, int Files, string Cost)
{
    /// <summary>He has taken it back.</summary>
    public bool IsBack { get; set; }
    /// <summary>It was made in another version of the app, and an update has come since. It is not in this one.</summary>
    public bool IsGone { get; set; }
}

/// <summary>The workshop as its page needs it. The app implements it; everything returns at once.</summary>
public interface IWorkshopDesk
{
    WorkshopState State { get; }
    /// <summary>Who does the work, "Claude". Empty = nobody can.</summary>
    string Worker { get; }
    /// <summary>MB that come first, once. 0 = all is there.</summary>
    int ToFetch { get; }
    /// <summary>What the last order has come to when it has changed nothing, or why it broke off. Empty = nothing to say.</summary>
    string Said { get; }
    /// <summary>The newest first.</summary>
    IReadOnlyList<WorkshopChange> Changes { get; }
    /// <summary>The program has just started with this change in it, and he has not seen that yet.</summary>
    WorkshopChange? Fresh { get; }
    void Order(string wish, bool withReport);
    /// <summary>To its question.</summary>
    void Answer(string words);
    void GoOn();
    /// <summary>Everything this order has changed is taken back.</summary>
    void Stop();
    void Take();
    /// <summary>The newest change goes, and the program is built without it.</summary>
    void Undo();
    void Seen();
    /// <summary>The order as a text for another AI that works on this PC, with the folder of the source and how to build it.</summary>
    string ForAnotherAi(string wish);
}

/// <summary>He says what is wrong or what he would like, an AI changes the program, and it starts again with the change in it.</summary>
public sealed class WorkshopPage : Page
{
    public const string Name = "Workshop";
    private const int LongestWish = 1000;
    private string _wish = "", _answer = "";
    private bool _withReport = true;

    public override string Title => Name;
    public override int Icon => Shapes.Wrench;
    public override double RefreshEvery => 0.5;
    public override IReadOnlyList<(string What, string Words)> Topics => [("Repair or change the app", "bug fault wish idea AI code program self repair fix improve undo change")];

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IWorkshopDesk>();
        ui.PageTitle(Name, "Something is wrong, or you would like it to be different? Say it here. An AI changes the program for you, and it starts again with your change in it.");
        if (desk.Fresh is { } fresh)
        {
            ui.Notice($"Your change is in: {fresh.Words}", UiTheme.Good, Shapes.Check);
            var pressed = ui.Buttons(("Good", ButtonLook.Primary), ("Undo it", ButtonLook.Normal));
            if (pressed == 0) desk.Seen();
            else if (pressed == 1) desk.Undo();
            ui.Space();
        }
        if (desk.Said.Length > 0 && desk.State.Step == WorkshopStep.Idle) ui.Notice(desk.Said, UiTheme.Accent, Shapes.Info);
        if (desk.State.Step == WorkshopStep.Idle) DrawOrder(ui, app, desk);
        else DrawWork(ui, desk);
        DrawChanges(ui, desk);
        DrawLimit(ui, app);
    }

    private void DrawOrder(Ui ui, IAppModel app, IWorkshopDesk desk)
    {
        using var card = ui.Card("What is wrong, or what would you like?");
        ui.TextBoxAt(ui.Take(ui.Px(36)), "Your wish", ref _wish, "For example: show two decimals in the column INT of Relative", most: LongestWish, live: true);
        ui.Space(6);
        ui.Toggle("Send what the overlays show now", ref _withReport, "It helps to find the fault: the numbers on the screen and what the app knew. Names of people are left out.");
        ui.Space(6);
        if (desk.Worker.Length == 0)
        {
            ui.Paragraph("For this an AI has to think. Put a key for Claude, ChatGPT, Gemini or Grok on the page Engineer.");
            ui.Space(6);
            if (ui.Button("Go to Engineer", ButtonLook.Primary)) ui.GoTo = "Engineer";
        }
        else
        {
            if (ui.Button("Do it", ButtonLook.Primary, enabled: _wish.Trim().Length > 5))
            {
                desk.Order(_wish.Trim(), _withReport);
                _wish = "";
                ui.Changed();
            }
            ui.Space(4);
            ui.Paragraph($"{desk.Worker} does it with your key: a small change costs about half a dollar, a large one a few. It takes some minutes, and the app starts again only when you are out of the car."
                + (desk.ToFetch > 0 ? $" Before the first time {desk.ToFetch} MB of Microsoft's free tools are fetched, and the source of this version." : ""), UiTheme.Soft, ui.Small);
        }
        if (!ui.More("With another AI on this PC")) return;
        ui.Paragraph("Claude Code or Codex can do it with your subscription. Write your wish above, copy the order, and give it to them. They fetch the source themselves, and what they build starts here in the same way.", UiTheme.Soft);
        ui.Space(6);
        if (!ui.Button("Copy the order", enabled: _wish.Trim().Length > 5)) return;
        ui.Host.WriteClipboard(desk.ForAnotherAi(_wish.Trim()));
        ui.Toast("The order is copied");
    }

    private void DrawWork(Ui ui, IWorkshopDesk desk)
    {
        var state = desk.State;
        using var card = ui.Card(state.Step switch
        {
            WorkshopStep.Fetches => "Getting ready", WorkshopStep.Works => "At work", WorkshopStep.Asks => "A question for you", WorkshopStep.Rests => "Shall it go on?",
            WorkshopStep.Builds => "Building", _ => "Ready",
        });
        ui.Paragraph(state.Text);
        if (state.Step == WorkshopStep.Fetches) ui.Meter("On its way", state.Share, $"{state.Share * 100:F0} %", UiTheme.Accent);
        if (state.Cost.Length > 0) ui.Value("Cost so far", state.Cost);
        ui.Space(6);
        switch (state.Step)
        {
            case WorkshopStep.Asks:
                ui.TextBoxAt(ui.Take(ui.Px(36)), "Your answer", ref _answer, "Your answer", most: LongestWish, live: true);
                ui.Space(6);
                var asked = ui.Buttons(("Answer", ButtonLook.Primary), ("Stop", ButtonLook.Normal));
                if (asked == 0 && _answer.Trim().Length > 0)
                {
                    desk.Answer(_answer.Trim());
                    _answer = "";
                }
                else if (asked == 1) desk.Stop();
                break;
            case WorkshopStep.Rests:
                var rests = ui.Buttons(("Go on", ButtonLook.Primary), ("Stop and take it back", ButtonLook.Normal));
                if (rests == 0) desk.GoOn();
                else if (rests == 1) desk.Stop();
                break;
            case WorkshopStep.Ready:
                if (state.Powers.Length > 0) ui.Notice($"Look at this first: the change {state.Powers}. Start it only when your wish needs that.", UiTheme.Warn, Shapes.Warning);
                var ready = ui.Buttons((state.Powers.Length > 0 ? "Start it anyway" : "Start it now", ButtonLook.Primary), ("Take it back", ButtonLook.Normal));
                if (ready == 0) desk.Take();
                else if (ready == 1) desk.Stop();
                break;
            default:
                if (ui.Button("Stop")) desk.Stop();
                break;
        }
    }

    private static void DrawChanges(Ui ui, IWorkshopDesk desk)
    {
        if (desk.Changes.Count == 0) return;
        using var card = ui.Card("Changed for you", "They stay on this PC. An update brings the program as everybody has it; what you still want then can be made again.");
        var newest = desk.Changes.FirstOrDefault(static change => !change.IsBack && !change.IsGone);
        foreach (var change in desk.Changes)
            using (ui.Scope($"{change.Number}"))
            {
                var title = $"{change.Day:d MMM}{(change.Cost.Length > 0 ? $", {change.Cost}" : "")}{(change.IsBack ? ", taken back" : change.IsGone ? ", not in this version" : "")}";
                var help = $"{change.Words} You said: \"{change.Wish}\"";
                var idle = desk.State.Step == WorkshopStep.Idle;
                if (change == newest) { if (ui.RowButton(title, help, "Undo", enabled: idle)) desk.Undo(); }
                else if (change.IsGone && desk.Worker.Length > 0) { if (ui.RowButton(title, help, "Make it again", enabled: idle)) desk.Order(change.Wish, withReport: false); }
                else ui.Value(title, "", help: help);
            }
    }

    private static void DrawLimit(Ui ui, IAppModel app)
    {
        using var card = ui.Card("Costs");
        if (ui.Slider("Ask me after", ref app.Settings.Engineer.WorkshopLimit, 0, 20, 1, "$", "For every order. 0 = never. Your limits on the page Engineer count too.")) app.Save(ui.SameStep);
    }
}
