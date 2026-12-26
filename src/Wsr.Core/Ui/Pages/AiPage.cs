using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the AI of his engineer looks for and knows, to read and to change, see <see cref="AiBook"/>.</summary>
public sealed class AiPage : Page
{
    private string _trouble = "";

    public override string Title => "AI";
    public override string Family => "Engineer";
    public override int Icon => Shapes.Microphone;
    /// <summary>He changes the file in his editor, and sees it here.</summary>
    public override double RefreshEvery => 2;
    public override IReadOnlyList<(string What, string Words)> Topics => [("What the AI knows", "agents handbook instructions knowledge prompt sectors slicks wets setup look for change text")];

    public override void Draw(Ui ui, IAppModel app)
    {
        ui.PageTitle(Title);
        if (ui.Filter.Length > 0) return;
        var book = app.Service<AiBook>();
        using (ui.Card("What the AI knows"))
        {
            ui.Paragraph("This text goes along with everything you ask your engineer: what he looks for in a race, how he reads sectors and tyres, what he knows of setups. Change what you like, in your own words and in any language.");
            ui.Paragraph($"{Words(book.Text):#,0} words. {(book.IsHis ? "You have changed it. It stays yours when the app is updated." : "As it came with the app.")}", UiTheme.Soft);
            ui.Space(6);
            if (_trouble.Length > 0 || book.Problem.Length > 0) ui.Notice(_trouble.Length > 0 ? _trouble : book.Problem, UiTheme.Warn, Shapes.Warning);
            Ask(ui, app, book);
            var pressed = book.IsHis ? ui.Buttons(("Change the text", ButtonLook.Primary), ("Back to the original", ButtonLook.Normal)) : ui.Buttons(("Change the text", ButtonLook.Primary));
            if (pressed == 0) Open(ui, book);
            else if (pressed == 1 && !ui.Doubled && Done(ui, app, book.TakeOriginal())) ui.Toast("The text of the app is back. Yours lies beside it, in the same folder.");
        }
        Show(ui, book.Text);
    }

    /// <summary>A text that waits for his word: from a backup, or from a newer version of the app.</summary>
    private void Ask(Ui ui, IAppModel app, AiBook book)
    {
        if (book.Waiting is { Length: > 0 } waiting)
        {
            ui.Notice("Your backup has brought another text. Somebody could have changed it there, so your engineer does not know it yet. Read it here. Shall he?", UiTheme.Warn, Shapes.Warning);
            if (ui.More("What the backup has brought")) ui.Paragraph(waiting, UiTheme.Soft, ui.Small);
            var answer = ui.Buttons(("Yes, take it", ButtonLook.Primary), ("Leave it out", ButtonLook.Normal));
            if (answer >= 0 && !ui.Doubled) Done(ui, app, book.Answer(answer == 0));
            ui.Space(6);
        }
        if (!book.HasNewer) return;
        ui.Notice("This version of the app has a newer text. Yours has stayed.", UiTheme.Accent, Shapes.Info);
        var chosen = ui.Buttons(("Take the new one", ButtonLook.Normal), ("Keep mine", ButtonLook.Normal));
        if (chosen >= 0 && !ui.Doubled) Done(ui, app, chosen == 0 ? book.TakeOriginal() : book.KeepHis());
        ui.Space(6);
    }

    private void Open(Ui ui, AiBook book)
    {
        try
        {
            ui.Host.OpenFile(book.ToChange());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _trouble = $"{AiBook.FileName} cannot be opened right now.";
        }
        ui.Changed();
    }

    private bool Done(Ui ui, IAppModel app, string trouble)
    {
        _trouble = trouble;
        // The engineer looks at it again.
        app.Save();
        ui.Changed();
        return trouble.Length == 0;
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Every chapter can be opened. The first signs of a line say what it is: a heading, a point of a list, a row of a table.</summary>
    private static void Show(Ui ui, string text)
    {
        using var card = ui.Card();
        var isOpen = true;
        foreach (var line in text.Split('\n').Select(static line => line.TrimEnd()))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) isOpen = ui.More(line[3..].Trim());
            else if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                isOpen = true;
                ui.Space(6);
                ui.Heading2(line[2..].Trim());
            }
            else if (!isOpen || line.Length == 0 || line.StartsWith("|---", StringComparison.Ordinal)) continue;
            else if (line.StartsWith('|')) ui.Paragraph(string.Join(":  ", line.Trim('|').Split('|', StringSplitOptions.TrimEntries)), UiTheme.Soft, ui.Small);
            else ui.Paragraph(line.StartsWith("- ", StringComparison.Ordinal) ? "\u2022 " + line[2..] : line, UiTheme.Text);
        }
    }
}
