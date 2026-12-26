using System.Text;
using Wsr.Core.Knowledge;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What his engineer shall know in every talk stands in a small text file, one thing on each line.</summary>
public sealed class DriverBookTests : WithFolder
{
    private const string Foot = "I brake with the left foot", Calm = "Gosto de uma traseira calma";
    private string FilePath => Path.Combine(_folder, DriverBook.FileName);

    private DriverBook Book(params string[] lines)
    {
        if (lines.Length > 0) File.WriteAllLines(FilePath, lines);
        return new DriverBook(FilePath);
    }

    [Fact]
    public void What_he_wants_him_to_know_stays_until_he_takes_it_out()
    {
        var book = Book();
        Assert.Empty(book.Lines);
        Assert.Equal("", book.Write($"  {Foot} ") + book.Write(Calm));
        // The same thing twice is one thing.
        Assert.Equal("", book.Write(Foot.ToUpperInvariant()));
        Assert.Equal([Foot, Calm], book.Lines);
        Assert.Equal([Foot, Calm], new DriverBook(FilePath).Lines);
        // "No, with the right one": in its place.
        Assert.Equal("", book.Write("I brake with the right foot", instead: Foot));
        Assert.Equal(["I brake with the right foot", Calm], book.Lines);
        Assert.Equal("", book.Write("", instead: Calm));
        Assert.Equal(["I brake with the right foot"], book.Lines);
        Assert.Contains("no such line", book.Write("", instead: Calm), StringComparison.Ordinal);
        // What he has taken out lives on nowhere.
        Assert.All(Directory.GetFiles(_folder), file => Assert.DoesNotContain(Calm, File.ReadAllText(file), StringComparison.Ordinal));
    }

    [Fact]
    public void The_file_explains_itself_and_what_he_writes_there_counts_at_once()
    {
        var book = Book();
        Assert.Equal(FilePath, book.Prepare());
        Assert.All(File.ReadAllLines(FilePath), line => Assert.StartsWith("# ", line, StringComparison.Ordinal));
        Assert.Empty(book.Lines);
        File.AppendAllText(FilePath, $"\r\n   {Foot}\r\n\r\n # only for me\r\n{Calm}");
        Assert.Equal([Foot, Calm], book.Lines);
        // His own remarks and what stands around it stay as they are.
        Assert.Equal("", book.Write("", instead: Foot));
        Assert.Contains("# only for me", File.ReadAllText(FilePath), StringComparison.Ordinal);
        Assert.Contains("One thing on each line", File.ReadAllText(FilePath), StringComparison.Ordinal);
        // The editor of an older Windows writes it in another way.
        File.WriteAllText(FilePath, Calm, Encoding.Unicode);
        Assert.Equal([Calm], book.Lines);
        File.Delete(FilePath);
        Assert.Empty(book.Lines);
    }

    /// <summary>Two lines at once, or one that hides as a remark, would be something that he does not see on the page.</summary>
    [Fact]
    public void One_thing_is_one_line()
    {
        var book = Book();
        Assert.Equal("", book.Write("# I like\r\nunder\tsteer"));
        Assert.Equal(["I like under steer"], book.Lines);
        Assert.Contains("nothing to write", book.Write(" \n # "), StringComparison.Ordinal);
        Assert.Contains("too long", book.Write(new string('a', DriverBook.LongestLine + 1)), StringComparison.Ordinal);
        Assert.Single(book.Lines);
        Assert.Contains("nothing to write", new DriverBook().Write(Foot), StringComparison.Ordinal);
        Assert.Empty(new DriverBook().Lines);
    }

    /// <summary>All of it is paid for with every question.</summary>
    [Fact]
    public void There_is_room_for_forty_things_and_he_hears_when_it_is_full()
    {
        var book = Book([.. Enumerable.Range(1, DriverBook.MostLines).Select(number => $"Thing {number}")]);
        Assert.Equal("", book.Problem);
        Assert.StartsWith("His notes are full", book.Write(Foot), StringComparison.Ordinal);
        Assert.Equal("", book.Write(Foot, instead: "Thing 7"));
        Assert.Equal((DriverBook.MostLines, Foot), (book.Lines.Count, book.Lines[6]));
        File.AppendAllText(FilePath, new string('b', 900) + "\none more");
        Assert.Equal((DriverBook.MostLines, "Only the first 40 lines of my-engineer.txt reach him."), (book.Lines.Count, book.Problem));
        File.WriteAllText(FilePath, new string('b', 900));
        Assert.Equal(DriverBook.LongestLine, Assert.Single(book.Lines).Length);
        File.WriteAllText(FilePath, string.Join('\n', Enumerable.Repeat("a whole book", 10_000)));
        Assert.Equal((0, true), (book.Lines.Count, book.Problem.Contains("larger than 100 KB", StringComparison.Ordinal)));
    }

    [Fact]
    public void While_his_editor_holds_the_file_what_was_known_still_counts()
    {
        var book = Book(Foot);
        Assert.Equal([Foot], book.Lines);
        var refused = new DriverBook(Path.Combine(RefusingDisk(), DriverBook.FileName));
        Assert.Contains("cannot be written", refused.Write(Foot), StringComparison.Ordinal);
        Assert.Empty(refused.Lines);
        using (var held = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            held.SetLength(3);
            held.Flush();
            Assert.InRange(book.Lines.Count, 0, 1);
        }
    }

    // ---- the page ----

    private Stage Page(DriverBook book, bool hasKey = true)
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        app.Settings.Engineer.WarningAccepted = EngineerPage.WarningVersion;
        if (hasKey) app.Secrets["anthropic"] = "x";
        app.Extras.Insert(0, book);
        return new Stage(app, [new EngineerPage()], height: 2600).Open("Engineer");
    }

    [Fact]
    public void On_the_page_he_reads_adds_and_removes_what_his_engineer_shall_know()
    {
        var book = Book(Foot);
        var stage = Page(book);
        Assert.True(stage.Shows(EngineerPage.NotesTitle) && stage.Shows(Foot), stage.Read());
        stage.Click("For example: I like a calm rear").Type(Calm).Click("Write it down");
        Assert.Equal([Foot, Calm], book.Lines);
        Assert.True(stage.Shows(Calm) && stage.Shows("For example: I like a calm rear"), stage.Read());
        // With Enter as well, and nothing of the last one is left in the box.
        stage.Click("For example: I like a calm rear").Type("No jokes").Key(UiKey.Enter);
        Assert.Equal([Foot, Calm, "No jokes"], book.Lines);
        stage.ClickBeside("No jokes", 878);
        Assert.Equal([Foot, Calm], book.Lines);
        stage.Click("Open the file");
        Assert.Equal([FilePath], stage.Links);
        // Without somebody who can think nobody would read it.
        Assert.False(Page(book, hasKey: false).Shows(EngineerPage.NotesTitle));
    }

    [Theory]
    [InlineData("Yes, he shall know it", 2)]
    [InlineData("Leave it out", 1)]
    public void What_came_with_a_backup_he_reads_first(string answer, int lines)
    {
        var book = Book(Foot, Calm);
        book.AskAgain([Foot]);
        Assert.Equal((1, 1), (book.Lines.Count, book.Waiting.Count));
        // His own words do not wait, and what he writes now does not either.
        var stage = Page(book);
        Assert.Contains($"so he does not know it yet. Shall he?\n{Calm}", stage.Read(), StringComparison.Ordinal);
        stage.Click(answer);
        Assert.Equal((lines, 0, false), (book.Lines.Count, book.Waiting.Count, stage.Shows("Leave it out")));
    }
}
