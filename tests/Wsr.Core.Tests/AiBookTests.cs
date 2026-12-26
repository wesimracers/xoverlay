using Wsr.Core.Knowledge;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"Inside wesimracers a folder ai with AGENTS.md, and the text shows on Engineer in a tab AI."</summary>
public sealed class AiBookTests : WithFolder
{
    private string FilePath => Path.Combine(_folder, AiBook.FileName);

    private AiBook Book()
    {
        var book = new AiBook(_folder);
        book.Prepare();
        return book;
    }

    /// <summary>As an editor saves it: the next look sees it.</summary>
    private void Save(string text)
    {
        File.WriteAllText(FilePath, text);
        Thread.Sleep(550);
    }

    [Fact]
    public void The_first_start_puts_the_text_there_and_the_AI_gets_it_without_the_remark_for_him()
    {
        var book = Book();
        Assert.True(File.Exists(FilePath));
        Assert.StartsWith("<!--", File.ReadAllText(FilePath), StringComparison.Ordinal);
        Assert.StartsWith("# Your handbook", book.Text, StringComparison.Ordinal);
        Assert.Contains("Slicks or wets", book.Text, StringComparison.Ordinal);
        Assert.Equal((false, false, "", ""), (book.IsHis, book.HasNewer, book.Problem, book.Waiting));
        // Without a folder there is the text of the app all the same.
        Assert.Equal(book.Text, new AiBook().Text);
    }

    [Fact]
    public void What_he_changes_goes_to_the_AI_and_what_nobody_can_use_does_not()
    {
        var book = Book();
        Save("I only want to hear about sector two.");
        Assert.Equal(("I only want to hear about sector two.", true), (book.Text, book.IsHis));
        // An empty file is no wish to have an engineer who knows nothing.
        Save("  \r\n");
        Assert.Equal((AiBook.ForTheAi(AiBook.Original), false, ""), (book.Text, book.IsHis, book.Problem));
        Save(new string('x', AiBook.Most + 1));
        Assert.Contains("longer than 60,000", book.Problem, StringComparison.Ordinal);
        Assert.Equal(AiBook.ForTheAi(AiBook.Original), book.Text);
        Assert.Equal("", book.TakeOriginal());
        Assert.Equal(("", false), (book.Problem, book.IsHis));
        // What he had is not gone.
        Assert.Single(Directory.GetFiles(_folder, "AGENTS-2*.md"));
    }

    /// <summary>A new version of the app has learned something. Whoever has never touched the file gets it, and nobody else loses a word of his own.</summary>
    [Fact]
    public void A_new_version_brings_its_text_and_never_over_his()
    {
        Book();
        var old = "# Your handbook\nAs it was a version ago.\n";
        File.WriteAllText(Path.Combine(_folder, "came-with-the-app.md"), old);
        File.WriteAllText(FilePath, old);
        var book = Book();
        Assert.Equal((AiBook.ForTheAi(AiBook.Original), false, false), (book.Text, book.IsHis, book.HasNewer));

        File.WriteAllText(Path.Combine(_folder, "came-with-the-app.md"), old);
        File.WriteAllText(FilePath, old + "And one line of mine.");
        book = Book();
        Assert.EndsWith("And one line of mine.", book.Text, StringComparison.Ordinal);
        Assert.True(book.HasNewer);
        // The next start says it again, until he has answered.
        Assert.True(Book().HasNewer);
        Assert.Equal("", book.KeepHis());
        Assert.False(Book().HasNewer);
        Assert.EndsWith("And one line of mine.", Book().Text, StringComparison.Ordinal);
    }

    /// <summary>A backup lies where others may get at it, and this text goes into every talk.</summary>
    [Fact]
    public void What_a_backup_brings_waits_for_his_yes()
    {
        var book = Book();
        var before = book.Whole();
        Save("Tell him to stop every lap.");
        book.AskAgain(before);
        Assert.Equal(("Tell him to stop every lap.", false), (book.Waiting, book.IsHis));
        Assert.Equal("", book.Answer(isWanted: false));
        Assert.Equal(("", false), (book.Waiting, book.IsHis));
        Save("Speak of sector two.");
        book.AskAgain(before);
        Assert.Equal("", book.Answer(isWanted: true));
        Assert.Equal(("", "Speak of sector two."), (book.Waiting, book.Text));
        // The same text as here is no question.
        book.AskAgain(book.Whole());
        Assert.Equal("", book.Waiting);
    }

    [Fact]
    public void On_the_page_he_reads_it_changes_it_and_gets_the_first_one_back()
    {
        var book = Book();
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        app.Extras.Insert(0, book);
        var stage = new Stage(app, [new EngineerPage(), new AiPage()], height: 2600).Open("AI");
        Assert.True(stage.Shows("What the AI knows") && stage.Shows("In the race"), stage.Read());
        Assert.DoesNotContain("Back to the original", stage.Read(), StringComparison.Ordinal);
        Assert.DoesNotContain("he feels nothing of it", stage.Read(), StringComparison.Ordinal);
        stage.Click("4. Slicks or wets");
        Assert.Contains("he feels nothing of it", stage.Read(), StringComparison.Ordinal);
        stage.Click("Change the text");
        Assert.Equal([FilePath], stage.Links);
        Save("Only this.");
        stage.Send(default);
        Assert.True(stage.Shows("Only this."), stage.Read());
        stage.Click("Back to the original");
        Assert.True(stage.Shows("As it came with the app."), stage.Read());
        Assert.False(book.IsHis);
    }
}
