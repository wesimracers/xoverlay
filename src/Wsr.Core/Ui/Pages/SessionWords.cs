using Wsr.Core.Drawing;
using Wsr.Core.History;

namespace Wsr.Core.Ui.Pages;

/// <summary>Questions about a session that is over, typed on a page and answered by the engineer.</summary>
public interface IRaceQuestions
{
    /// <summary>What it takes before he can answer, one sentence. Empty when he can.</summary>
    string Missing { get; }

    /// <summary>What was asked about this session since the app was started, the newest last.</summary>
    IReadOnlyList<RaceAnswer> About(string session);

    void Ask(SessionRecord session, string question);
}

/// <param name="Answer">Empty while he still thinks.</param>
public sealed record RaceAnswer(string Question, string Answer);

/// <summary>What the engineer has written about a session, and a line to ask him more. The same on both pages that show one.</summary>
internal sealed class SessionWords
{
    private const int LastAnswers = 4;
    private string _question = "", _about = "";

    /// <summary>The text is being read, or he is thinking: the page looks again soon.</summary>
    public bool Waits { get; private set; }

    /// <summary>The page begins to draw. When it shows no session at all there is nothing to wait for.</summary>
    public void Begin() => Waits = false;

    /// <summary>There is a text about it, or somebody to ask.</summary>
    public bool Has(IAppModel app, SessionRecord session)
    {
        var written = app.Service<IPastRaces>().SummaryOf(session);
        Waits = written is null;
        return written is { Length: > 0 } || app.Service<IRaceQuestions>().Missing.Length == 0;
    }

    public void Draw(Ui ui, IAppModel app, SessionRecord session)
    {
        var (written, desk) = (app.Service<IPastRaces>().SummaryOf(session) ?? "", app.Service<IRaceQuestions>());
        var missing = desk.Missing;
        if (_about != session.Id) (_about, _question) = (session.Id, "");
        DrawText(ui, written);
        if (written.Length > 0) ui.Space(10);
        if (missing.Length > 0)
        {
            ui.Paragraph(missing, UiTheme.Soft, ui.Small);
            return;
        }
        var answers = desk.About(session.Id);
        var isThinking = answers is [.., { Answer: "" }];
        Waits |= isThinking;
        foreach (var (question, answer) in answers.TakeLast(LastAnswers))
        {
            ui.Paragraph(question, UiTheme.Soft);
            ui.Paragraph(answer.Length > 0 ? answer : "One moment.", answer.Length > 0 ? UiTheme.Strong : UiTheme.Soft);
            ui.Space(8);
        }
        var line = ui.Take(ui.Px(40));
        var ask = ui.ButtonWidth("Ask", -1);
        bool isEntered;
        // Every question gets a box of its own: the old one would write its text back when it is left.
        using (ui.Scope($"question {answers.Count}"))
        {
            // Only Enter and the button ask. Whoever just leaves the box may not have finished.
            isEntered = ui.Focused == ui.Id("Your question") && ui.Happened is { Kind: UiEventKind.Key, Key: UiKey.Enter };
            ui.TextBoxAt(new Box(line.X, line.Y + ui.Px(3), line.Width - ask - ui.Px(8), ui.Px(34)), "Your question", ref _question, "Where did I lose the most?", most: 300, live: true);
        }
        var canAsk = _question.Trim().Length > 0 && !isThinking;
        if (!ui.ButtonAt(new Box(line.Right - ask, line.Y + ui.Px(3), ask, ui.Px(34)), "Ask", ButtonLook.Primary, enabled: canAsk) && !(isEntered && canAsk)) return;
        desk.Ask(session, _question.Trim());
        _question = "";
        Waits = true;
        ui.Changed();
    }

    /// <summary>The file begins with where and when, which stands on the page already. Then there is a heading and a line of text for each part: here they stand beside each other.</summary>
    private static void DrawText(Ui ui, string written)
    {
        string[] lines = [.. written.Split('\n').Select(line => line.Trim()).SkipWhile(line => line.Length > 0).Where(line => line.Length > 0)];
        var left = Math.Min(ui.Px(170), ui.Width / 3);
        foreach (var part in lines.Chunk(2))
        {
            var columns = ui.Split(left, Math.Max(1, ui.Width - left - ui.Px(16)));
            using (columns.Next()) ui.Paragraph(part[0], UiTheme.Soft);
            using (columns.Next()) ui.Paragraph(part.Length > 1 ? part[1] : "");
            columns.Done();
            ui.Space(4);
        }
    }
}
