using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OtherAiCostTests : WithFolder
{
    /// <summary>Costs exactly 3 cents.</summary>
    private static readonly AiUsage ThreeCents = new("xai", "grok-tts", Characters: 2000);
    private readonly StandingClock _clock = new(new(2026, 12, 24, 20, 0, 0, TimeSpan.Zero));
    private readonly EngineerSettings _settings = new();

    private readonly List<CostBook> _open = [];

    private string File12 => Path.Combine(_folder, "costs", "2026-12.txt");

    public override void Dispose()
    {
        // One may still be writing in the background.
        foreach (var book in _open) book.Dispose();
        base.Dispose();
    }

    [Fact]
    public async Task After_a_crash_nothing_is_lost_and_the_race_goes_on_with_its_sum()
    {
        var crashed = Open("race 4711");
        crashed.Add(ThreeCents);
        crashed.Add(new AiUsage("anthropic", "claude-from-the-future", FreshTokens: 1000));
        await OtherAi.Until(() => Lines() == 2, "both are on the disk");
        // The very last line did not get to its end.
        await File.AppendAllTextAsync(File12, "\n2026-12-24 20:00:01;ABCDEF01;xai;grok-tts;0.03;exa");

        var again = Open("race 4711");
        Assert.Equal((0.04m, true), (again.Session.Usd, again.Session.About));
        again.Add(ThreeCents);
        again.Dispose();
        var next = Open("race 4712");

        Assert.Equal((0m, 0.07m), (next.Session.Usd, next.Month.Usd));
        Assert.DoesNotContain("4711", await File.ReadAllTextAsync(File12), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_at_once_write_into_one_file_and_each_knows_what_both_have_spent()
    {
        using var one = Open("one");
        using var two = Open("two");

        await Task.WhenAll(new[] { one, two }.Select(book => Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                book.Add(ThreeCents);
                if (i % 10 == 0) await Task.Delay(1);
            }
        })));
        one.Dispose();
        two.Dispose();
        one.Add(ThreeCents);
        one.Dispose();

        Assert.Equal((3.03m, 6.03m), (one.Session.Usd, one.Month.Usd));
        Assert.Equal(6.03m, Open("three").Month.Usd);
        Assert.Equal(201, Lines());
    }

    /// <summary>An order for the workshop lasts longer than a practice. "What has it cost so far" is one sum minus another, and must not begin at nothing again with the next race.</summary>
    [Fact]
    public void What_an_order_has_cost_goes_on_over_the_next_race()
    {
        var book = Open("practice");
        book.Add(ThreeCents);
        var before = book.All.Usd;
        book.Add(ThreeCents);
        book.StartSession("race");
        book.Add(ThreeCents);
        Assert.Equal((0.06m, 0.03m), (book.All.Usd - before, book.Session.Usd));
        // And over midnight at the end of the month.
        _clock.Now = new(2027, 1, 1, 0, 5, 0, TimeSpan.Zero);
        book.Add(ThreeCents);
        Assert.Equal(0.09m, book.All.Usd - before);
    }

    [Fact]
    public void A_race_over_New_Year_keeps_its_sum_and_the_month_begins_at_zero()
    {
        _settings.MonthlyLimit = 0.05f;
        var book = Open("race");
        _clock.Now = new(2026, 12, 31, 23, 59, 0, TimeSpan.Zero);
        book.Add(ThreeCents);
        book.Add(ThreeCents);
        Assert.False(book.MaySpend);

        _clock.Now = _clock.Now.AddMinutes(2);
        Assert.True(book.MaySpend);
        book.Add(ThreeCents);
        book.Dispose();

        foreach (var same in new[] { book, Open("race") }) Assert.Equal((0.09m, 0.03m), (same.Session.Usd, same.Month.Usd));
        Assert.Equal(["2026-12.txt", "2027-01.txt"], Directory.GetFiles(Path.Combine(_folder, "costs")).Select(Path.GetFileName).Order());
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0.05f, 0, true)]
    [InlineData(0.03f, 0, false)]
    [InlineData(0, 0.05f, false)]
    [InlineData(1, 1, true)]
    [InlineData(-1, float.NaN, true)]
    public void The_drivers_limits_hold_for_the_session_and_for_the_month(float session, float month, bool may)
    {
        var book = Open("yesterday");
        book.Add(ThreeCents);
        book.StartSession("today");
        book.Add(ThreeCents);
        // Changed on the settings page in the middle of the race.
        (_settings.SessionLimit, _settings.MonthlyLimit) = (session, month);

        Assert.Equal(may, book.MaySpend);
    }

    [Fact]
    public void When_nothing_can_be_written_the_sum_is_right_and_the_lines_wait()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "costs"), "a file where the folder should be");
        var book = Open("race");
        book.Add(ThreeCents);
        book.Add(ThreeCents);
        book.Dispose();
        Assert.Equal(0.06m, book.Month.Usd);

        File.Delete(Path.Combine(_folder, "costs"));
        book.Add(ThreeCents);
        book.Dispose();

        Assert.Equal((0.09m, 3), (Open("race").Session.Usd, Lines()));
    }

    [Fact]
    public async Task Somebody_who_looks_into_the_file_does_not_stop_the_book()
    {
        var book = Open("race");
        book.Add(ThreeCents);
        book.Dispose();
        await using (new FileStream(File12, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            book.Add(ThreeCents);
            await Task.Delay(100);
            Assert.Equal(0.06m, book.Month.Usd);
        }

        await OtherAi.Until(() => Lines() == 2, "the line is written as soon as the file is free");
        // Saved again by an editor that ends its lines the way Windows does.
        await File.WriteAllTextAsync(File12, (await File.ReadAllTextAsync(File12)).Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(0.06m, Open("race").Session.Usd);
    }

    [Fact]
    public void A_deleted_file_begins_again_and_the_running_sum_stays()
    {
        var book = Open("race");
        book.Add(ThreeCents);
        book.Dispose();
        File.Delete(File12);

        book.Add(ThreeCents);
        book.Dispose();

        Assert.Equal((0.06m, 1), (book.Session.Usd, Lines()));
    }

    [Theory]
    // Saved by a table program in Portuguese: not three dollars.
    [InlineData("0,03")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("-5")]
    [InlineData("many")]
    public void An_amount_that_makes_no_sense_is_left_out(string amount)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "costs"));
        File.WriteAllText(File12, $"time\n2026-12-24 20:00:01;ABCDEF01;xai;grok-tts;{amount};exact\n2026-12-24 20:00:02;ABCDEF01;xai;grok-tts;{amount};exact");
        var book = Open("race");

        book.Add(new AiUsage("anthropic", "claude-opus-5-6", FreshTokens: long.MaxValue));
        book.Add(ThreeCents);
        book.Dispose();

        Assert.Equal(0.03m, book.Month.Usd);
    }

    /// <summary>Worked out by hand from the price pages of the services.</summary>
    [Fact]
    public void Prices_are_those_of_the_services()
    {
        Costs(0.032m, false, new("anthropic", "claude-opus-5-6", FreshTokens: 1000, CachedTokens: 10_000, CacheWriteTokens: 2000, OutputTokens: 500));
        Costs(0.032m, false, new("anthropic", "claude-opus-5-6-20261221", FreshTokens: 1000, CachedTokens: 10_000, CacheWriteTokens: 2000, OutputTokens: 500));
        // Above 100,000 tokens Haiku costs five times as much.
        Costs(0.0106m, false, new("anthropic", "claude-haiku-5-5", FreshTokens: 90_000, CachedTokens: 10_000, OutputTokens: 3000));
        Costs(0.0530005m, false, new("anthropic", "claude-haiku-5-5", FreshTokens: 90_001, CachedTokens: 10_000, OutputTokens: 3000));
        Costs(0.01505m, false, new("google", "gemini-3.8-flash-lite-tts", FreshTokens: 100, AudioOutTokens: 2500));
        Costs(0.0064m, false, new("google", "gemini-transcribe-live-1", Seconds: 60));
        Costs(0.20m, false, new("xai", "grok-stt", Seconds: 3600));
        Costs(0.003m, false, new("xai", "grok-tts", Characters: 200));
        Costs(0.164m, false, new("openai", "gpt-realtime-2.1", AudioInTokens: 1000, CachedAudioTokens: 10_000, AudioOutTokens: 2000));
        Costs(0.0215m, false, new("openai", "gpt-realtime-2.1-mini", FreshTokens: 1000, CachedTokens: 15_000, AudioOutTokens: 1000));
        Costs(0.05m, false, new("openai", "gpt-live-1.2", Seconds: 60));
        // What the service itself says is always right.
        Costs(0.0042m, false, new("xai", "grok-4.7", FreshTokens: 1_000_000, CostUsd: 0.0042m));
        // An answer that was cut off: the service has not counted it.
        Costs(0.003m, true, new("xai", "grok-tts", Characters: 200, Guessed: true));
        Costs(0.0042m, true, new("openai", "gpt-6.2-sol", CostUsd: 0.0042m, Guessed: true));
    }

    [Fact]
    public void A_plan_and_Windows_cost_nothing()
    {
        Costs(0, false, new("openai-plan", "gpt-6.2-sol", FreshTokens: 1_000_000, OutputTokens: 1_000_000));
        Costs(0, false, new("windows", "", Characters: 1_000_000));
        Costs(0, false, new("openai", "gpt-6-luna"));
        Assert.False(File.Exists(File12));
    }

    [Theory]
    [InlineData("claude-opus-5-7")]
    [InlineData("claude-haiku-9")]
    [InlineData("")]
    public void An_unknown_model_counts_like_the_dearest_one_and_says_so(string model) => Costs(0.015m, true, new("anthropic", model, FreshTokens: 1000, OutputTokens: 100));

    [Fact]
    public void Prices_that_are_announced_begin_on_their_day()
    {
        AiUsage voice = new("google", "gemini-3.8-flash-lite-tts", FreshTokens: 100, AudioOutTokens: 2500), brain = new("google", "gemini-helium", FreshTokens: 1000, OutputTokens: 100);
        Costs(0.00225m, false, brain);

        _clock.Now = new(2027, 1, 1, 0, 0, 1, TimeSpan.Zero);
        Costs(0.0301m, false, voice);
        Costs(0.00225m, false, brain);
        _clock.Now = new(2027, 1, 12, 12, 0, 0, TimeSpan.Zero);
        Costs(0.002625m, true, brain);
    }

    private void Costs(decimal usd, bool about, AiUsage usage)
    {
        var book = Open(Guid.NewGuid().ToString());
        book.Add(usage);
        Assert.Equal((usage, new Money(usd, about)), (usage, book.Session));
        book.Dispose();
    }

    private CostBook Open(string session)
    {
        var book = new CostBook(_folder, () => _settings, _clock);
        _open.Add(book);
        book.StartSession(session);
        return book;
    }

    /// <summary>Whole lines in all files, without the headings.</summary>
    private int Lines()
    {
        try
        {
            return Directory.GetFiles(Path.Combine(_folder, "costs")).Sum(file => File.ReadAllLines(file).Count(line => line.EndsWith(";exact", StringComparison.Ordinal) || line.EndsWith(";about", StringComparison.Ordinal)));
        }
        catch (IOException)
        {
            return -1;
        }
    }
}
