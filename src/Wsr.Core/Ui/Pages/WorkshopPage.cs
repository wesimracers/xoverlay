using System.Text.Json.Serialization;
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
    /// <summary>The source lies there for another AI on this PC. He says when that one has finished.</summary>
    Waits,
    Builds,
    /// <summary>The new program is there and checked, and starts when he is out of the car. Or it can do something that he has to allow before it is built.</summary>
    Ready,
}

/// <param name="Text">What is going on, or the question. For the driver.</param>
/// <param name="Share">Of what is fetched, 0..1.</param>
/// <param name="Cost">What this order has cost so far, "$0.84". Empty = nothing yet, or nothing at all.</param>
/// <param name="Powers">What the change could do beyond this program, "talks to the internet". Nothing of it runs before he has allowed that.</param>
/// <param name="IsUndo">It is the program without a change.</param>
public sealed record WorkshopState(WorkshopStep Step, string Text = "", float Share = 0, string Cost = "", string Powers = "", bool IsUndo = false);

/// <summary>Something that was changed for him.</summary>
/// <param name="Number">Of the first program that had it.</param>
/// <param name="Wish">His words, <paramref name="Words"/> those of the AI: what is different.</param>
/// <param name="Files">How many files of the source.</param>
public sealed record WorkshopChange(int Number, DateTime Day, string Wish, string Words, int Files, string Cost)
{
    /// <summary>The source that it was made in, a commit.</summary>
    public string Base { get; set; } = "";
    /// <summary>The first program without it, 0 = all later ones have it.</summary>
    public int Back { get; set; }
    /// <summary>It is not in the program that runs: he has taken it back, or that program did not start.</summary>
    [JsonIgnore] public bool IsBack { get; set; }
    /// <summary>It was made in another version of the app, and an update has come since. It is not in this one.</summary>
    [JsonIgnore] public bool IsGone { get; set; }

    /// <param name="program">One that was made out of the same version.</param>
    public bool IsIn(int program) => Number <= program && (Back == 0 || Back > program);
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
    /// <summary>The order that is at work, also when somebody else has written it down for him. Empty = none.</summary>
    string Wish { get; }
    /// <summary>The one that was at work when the app was closed. Empty = none.</summary>
    string Unfinished { get; }
    /// <summary>The newest first.</summary>
    IReadOnlyList<WorkshopChange> Changes { get; }
    /// <summary>The program has just started with this change in it, and he has not seen that yet.</summary>
    WorkshopChange? Fresh { get; }
    /// <param name="said">What he has said himself, when his engineer has written the wish down for him. Empty = the wish is in his own words.</param>
    void Order(string wish, bool withReport, string said = "");
    /// <summary>To its question.</summary>
    void Answer(string words);
    void GoOn();
    /// <summary>The order ends, and nothing of it gets into the program.</summary>
    void Stop();
    /// <summary>The other AI has finished, he allows what the change can do, or he starts the finished program at once.</summary>
    void Take();
    /// <summary>The newest change goes, and the program is built without it.</summary>
    void Undo();
    void Seen();
    /// <summary>Lays the source out for another AI on this PC that changes it with tools of its own. All that follows is as with every order.</summary>
    void Hand(string wish);
    /// <summary>The order as a text for that AI: where the source is, and what counts there.</summary>
    string ForAnotherAi { get; }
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
        if (desk.Said.Length > 0 && desk.State.Step == WorkshopStep.Idle)
        {
            ui.Notice(desk.Said, UiTheme.Accent, Shapes.Info);
            if (desk.Unfinished.Length > 0 && desk.Worker.Length > 0)
            {
                if (ui.Button("Do it again")) desk.Order(desk.Unfinished, _withReport);
                ui.Space();
            }
        }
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
        ui.Paragraph("Claude Code or Codex can do it with your subscription. Write your wish above and get the source ready. Then you copy the order for them, and when they have finished you choose Build it."
            + (desk.ToFetch > 0 ? $" Before the first time {desk.ToFetch} MB of Microsoft's free tools are fetched." : ""), UiTheme.Soft);
        ui.Space(6);
        if (!ui.Button("Get the source ready", enabled: _wish.Trim().Length > 5)) return;
        desk.Hand(_wish.Trim());
        _wish = "";
        ui.Changed();
    }

    private void DrawWork(Ui ui, IWorkshopDesk desk)
    {
        var state = desk.State;
        using var card = ui.Card(state.Step switch
        {
            WorkshopStep.Fetches => "Getting ready", WorkshopStep.Works => "At work", WorkshopStep.Asks => "A question for you", WorkshopStep.Rests => "Shall it go on?",
            WorkshopStep.Waits => "For your other AI", WorkshopStep.Builds => "Building", _ => state.Powers.Length > 0 ? "Do you allow this?" : "Ready",
        });
        if (desk.Wish.Length > 0) ui.Paragraph($"\"{desk.Wish}\"", UiTheme.Soft);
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
            case WorkshopStep.Waits:
                var waits = ui.Buttons(("Copy the order", ButtonLook.Primary), ("Build it", ButtonLook.Normal), ("Stop", ButtonLook.Normal));
                if (waits == 0)
                {
                    ui.Host.WriteClipboard(desk.ForAnotherAi);
                    ui.Toast("The order is copied");
                }
                else if (waits == 1) desk.Take();
                else if (waits == 2) desk.Stop();
                break;
            case WorkshopStep.Ready:
                if (state.Powers.Length > 0) ui.Notice($"Look at this first: the change {state.Powers}. Allow it only when your wish needs that. Then it is built and starts by itself.", UiTheme.Warn, Shapes.Warning);
                var ready = ui.Buttons((state.Powers.Length > 0 ? "Allow it" : "Start it now", state.Powers.Length > 0 ? ButtonLook.Normal : ButtonLook.Primary), (state.IsUndo ? "Keep the change" : "Take it back", ButtonLook.Normal));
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
                var title = $"{change.Day:d MMM}{(change.Cost.Length > 0 ? $", {change.Cost}" : "")}{(change.IsGone ? ", not in this version" : change.IsBack ? ", taken out again" : "")}";
                var help = $"{change.Words} You said: \"{change.Wish}\"";
                var idle = desk.State.Step == WorkshopStep.Idle;
                if (change == newest) { if (ui.RowButton(title, help, "Undo", enabled: idle)) desk.Undo(); }
                else if (change.IsGone && desk.Worker.Length > 0) { if (ui.RowButton(title, help, "Make it again", enabled: idle)) desk.Order(change.Wish, withReport: false); }
                else ui.Value(title, "", help: help);
            }
    }

    private static void DrawLimit(Ui ui, IAppModel app)
    {
        using var card = ui.Card("Who does it, and what it may cost");
        if (BrainPicker.Draw(ui, app, "Which AI", "", app.Settings.Engineer.WorkshopBrain, new BrainNow(), like: "The same as his brain")) app.Save(ui.SameStep);
        if (ui.Slider("Ask me after", ref app.Settings.Engineer.WorkshopLimit, 0, 20, 1, "$", "For every order. 0 = never. Your limits on the page Engineer count too.")) app.Save(ui.SameStep);
    }
}
