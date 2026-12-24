using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Update;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Updates: only what we signed gets in, whatever else happens means that the running version stays.</summary>
public sealed class UpdateTests : IDisposable
{
    private const string Download = UpdateNews.Downloads + "v1.4.0/wesimracers.exe", Elsewhere = "https://release-assets.example/";
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 18, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Fresh = Encoding.UTF8.GetBytes("the new program" + new string('x', 200_000));
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-update").FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256), _spare = ECDsa.Create(ECCurve.NamedCurves.nistP256), _stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly FakeWeb _web = new();
    private readonly Clock _clock = new();
    private readonly ProgramFile _program;
    private readonly UpdateMemory _memory;

    public UpdateTests()
    {
        _program = new ProgramFile(Path.Combine(_folder, "wesimracers.exe"));
        File.WriteAllText(_program.Path, "the old program");
        _memory = UpdateMemory.Load(_folder);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => Time;
    }

    private static string PublicOf(ECDsa key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    private Updater Make(string running = "1.3.4", string windows = "10.0.26100") =>
        new(_web, new UpdateSeal([PublicOf(_key), PublicOf(_spare)], UpdateSeal.DotNet), _program, _memory, new Version(running), new Version(windows), _clock);

    private static UpdateNews News(string version = "1.4.0") => new(new Version(version), Now.AddHours(-5), Now.AddDays(300), new Version("10.0.19041"), Download, Fresh.Length, Convert.ToHexString(SHA256.HashData(Fresh)), ["New: something."]);

    private void Serve(UpdateNews news, ECDsa? key = null, Func<byte[], byte[]>? change = null)
    {
        var list = JsonSerializer.SerializeToUtf8Bytes(news, UpdateJson.Default.UpdateNews);
        var seal = UpdateSeal.Sign(key ?? _key, list);
        Serve(change?.Invoke(list) ?? list, seal);
    }

    /// <summary>As GitHub does it: the address leads somewhere else first.</summary>
    private void Serve(byte[] list, string seal)
    {
        _web.On(UpdateNews.Address, 302, "", new WebHeader("Location", Elsewhere + "list")).On(Elsewhere + "list", _ => new WebAnswer(200, [], new MemoryStream(list)));
        _web.On(UpdateNews.Address + ".sig", 302, "", new WebHeader("Location", Elsewhere + "seal")).On(Elsewhere + "seal", 200, seal);
    }

    private void ServeProgram(byte[] program) =>
        _web.On(Download, 302, "", new WebHeader("Location", Elsewhere + "program")).On(Elsewhere + "program", _ => new WebAnswer(200, [], new MemoryStream(program)));

    private async Task<UpdateState> Look(Updater? updater = null)
    {
        updater ??= Make();
        await updater.LookAsync(default);
        Assert.NotEqual(UpdateStep.Looking, updater.State.Step);
        return updater.State;
    }

    [Fact]
    public async Task A_newer_version_is_offered_with_what_is_new_in_it()
    {
        Serve(News());
        var state = await Look();
        Assert.Equal((UpdateStep.Found, "Version 1.4.0 is out.", "New: something."), (state.Step, state.Text, state.News!.Notes[0]));
    }

    [Theory]
    [InlineData("1.3.4")]
    [InlineData("1.3.3")]
    [InlineData("1.3")]
    public async Task The_same_or_an_older_version_is_no_update(string version)
    {
        Serve(News(version));
        Assert.Equal((UpdateStep.Newest, null), (await Look() is var state ? state.Step : default, state.News));
    }

    [Fact]
    public async Task The_spare_key_works_when_the_usual_one_is_lost()
    {
        Serve(News(), _spare);
        Assert.Equal(UpdateStep.Found, (await Look()).Step);
    }

    [Fact]
    public async Task Whoever_takes_over_the_server_can_offer_nothing()
    {
        Serve(News(), _stranger);
        var state = await Look();
        Assert.Equal((UpdateStep.Unknown, null), (state.Step, state.News));
        Assert.Contains("was not made by us", state.Text);
    }

    [Fact]
    public async Task A_list_that_was_changed_after_signing_counts_for_nothing()
    {
        Serve(News(), change: list => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(list).Replace("1.4.0\"", "1.5.0\"", StringComparison.Ordinal)));
        Assert.Null((await Look()).News);
    }

    [Fact]
    public async Task A_signature_made_with_our_key_for_something_else_is_worth_nothing()
    {
        var list = JsonSerializer.SerializeToUtf8Bytes(News(), UpdateJson.Default.UpdateNews);
        Serve(list, Convert.ToBase64String(_key.SignData(list, HashAlgorithmName.SHA256)));
        Assert.Null((await Look()).News);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Sign in to the hotel network</html>")]
    [InlineData("AAAA")]
    public async Task A_page_that_is_no_signature_is_ignored(string seal)
    {
        Serve(JsonSerializer.SerializeToUtf8Bytes(News(), UpdateJson.Default.UpdateNews), seal);
        Assert.Null((await Look()).News);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"version":"1.4.0"}""")]
    [InlineData("[1,2]")]
    public async Task A_signed_list_that_makes_no_sense_is_ignored(string text)
    {
        var list = Encoding.UTF8.GetBytes(text);
        Serve(list, UpdateSeal.Sign(_key, list));
        Assert.Null((await Look()).News);
    }

    [Theory]
    [InlineData("https://github.com/somebody/else/releases/download/v1.4.0/wesimracers.exe")]
    [InlineData("http://github.com/wesimracers/xoverlay/releases/download/v1.4.0/wesimracers.exe")]
    public async Task A_program_from_another_place_is_not_fetched_even_when_we_signed_it(string url)
    {
        Serve(News() with { Url = url });
        Assert.Null((await Look()).News);
    }

    [Fact]
    public async Task Nobody_can_hide_a_newer_version_behind_an_older_list()
    {
        Serve(News("1.4.1"));
        await Look();
        Serve(News() with { Published = Now.AddDays(-30) });
        // Also after the app was started again.
        var state = await Look(new Updater(_web, new UpdateSeal([PublicOf(_key)], UpdateSeal.DotNet), _program, UpdateMemory.Load(_folder), new Version("1.3.4"), new Version("10.0.26100"), _clock));
        Assert.Equal((UpdateStep.Unknown, null), (state.Step, state.News));
        Assert.StartsWith("Could not find out", state.Text);
    }

    [Theory]
    [InlineData(301, UpdateStep.Unknown)]
    [InlineData(299, UpdateStep.Found)]
    [InlineData(-3, UpdateStep.Unknown)]
    public async Task A_list_from_the_wrong_time_proves_nothing(int days, UpdateStep expected)
    {
        Serve(News());
        _clock.Time = Now.AddDays(days);
        Assert.Equal(expected, (await Look()).Step);
        if (expected == UpdateStep.Found) return;
        // It must not count as the newest one seen either, or a wrong clock would lock the user out for ever.
        _clock.Time = Now;
        Serve(News());
        Assert.Equal(UpdateStep.Found, (await Look()).Step);
    }

    [Fact]
    public async Task An_old_Windows_keeps_the_last_version_that_runs_on_it()
    {
        Serve(News());
        var state = await Look(Make(windows: "10.0.17763"));
        Assert.Equal((UpdateStep.Newest, null), (state.Step, state.News));
        Assert.Contains("needs a newer Windows", state.Text);
    }

    [Fact]
    public async Task Without_internet_nothing_happens_and_the_day_is_not_used_up()
    {
        _web.On(UpdateNews.Address, _ => throw new WebFault(WebFaultKind.NoConnection, "offline"));
        var updater = Make();
        Assert.Equal(UpdateStep.Unknown, (await Look(updater)).Step);
        Assert.True(updater.Due);
        _web.On(UpdateNews.Address, 404, "Not Found");
        Assert.Equal(UpdateStep.Unknown, (await Look(updater)).Step);
        Assert.True(updater.Due);
    }

    [Fact]
    public async Task After_an_answer_nobody_asks_again_for_a_day()
    {
        Serve(News());
        var updater = Make();
        Assert.True(updater.Due);
        await Look(updater);
        Assert.False(updater.Due);
        _clock.Time = Now.AddHours(23);
        Assert.False(Make().Due);
        _clock.Time = Now.AddHours(25);
        Assert.True(Make().Due);
        _clock.Time = Now.AddDays(-2);
        Assert.True(Make().Due);
    }

    [Theory]
    [InlineData("https://release-assets.example/round")]
    [InlineData("http://github.com/plain")]
    [InlineData("file:///etc/passwd")]
    [InlineData("")]
    public async Task A_way_that_leads_in_circles_or_out_of_the_locked_line_is_not_followed(string next)
    {
        for (var i = 0; i < 20; i++) _web.On(i == 0 ? UpdateNews.Address : "https://release-assets.example/round", 302, "", new WebHeader("Location", next));
        Assert.Equal(UpdateStep.Unknown, (await Look()).Step);
        Assert.InRange(_web.Calls.Count, 1, 6);
    }

    [Fact]
    public async Task A_list_without_end_does_not_fill_the_memory()
    {
        Serve(new byte[70 << 10], "x");
        Assert.Equal(UpdateStep.Unknown, (await Look()).Step);
    }

    private async Task<Updater> Found()
    {
        Serve(News());
        var updater = Make();
        await Look(updater);
        return updater;
    }

    [Fact]
    public async Task The_new_program_is_checked_and_takes_the_place_of_the_old_one()
    {
        var updater = await Found();
        ServeProgram(Fresh);
        var shares = new List<float>();
        updater.Changed += () => shares.Add(updater.State.Share);
        using (var held = await updater.FetchAsync(default))
        {
            Assert.NotNull(held);
            Assert.Equal(1, shares[^1]);
            Assert.Equal(shares.Order(), shares);
            // Nobody can exchange it between the check and the change of places.
            Assert.ThrowsAny<IOException>(() => File.OpenWrite(_program.Next));
            Assert.Equal("the old program", File.ReadAllText(_program.Path));
            updater.TakeOver();
        }
        Assert.Equal(Fresh, File.ReadAllBytes(_program.Path));
        Assert.Equal("the old program", File.ReadAllText(_program.Previous));
        Assert.False(File.Exists(_program.Next));
        var after = UpdateMemory.Load(_folder);
        Assert.Equal(("1.4.0", "1.3.4"), (after.Trying, after.Previous));
    }

    public static TheoryData<string> BadDownloads() => ["cut off", "one letter", "too long", "empty", "server error", "line breaks"];

    [Theory]
    [MemberData(nameof(BadDownloads))]
    public async Task A_download_that_is_not_exactly_ours_changes_nothing(string what)
    {
        var updater = await Found();
        var wrong = Fresh.ToArray();
        wrong[1000] ^= 1;
        if (what == "server error") _web.On(Download, 503, "");
        else if (what == "line breaks") _web.On(Download, _ => throw new WebFault(WebFaultKind.Closed, "broken off"));
        else ServeProgram(what switch { "cut off" => Fresh[..^1], "one letter" => wrong, "too long" => [.. Fresh, 0], _ => [] });
        Assert.Null(await updater.FetchAsync(default));
        Assert.Equal(["versions.json", "wesimracers.exe"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
        Assert.Equal("the old program", File.ReadAllText(_program.Path));
        // The driver sees why, and can try again.
        Assert.Equal(UpdateStep.Found, updater.State.Step);
        ServeProgram(Fresh);
        using var held = await updater.FetchAsync(default);
        Assert.NotNull(held);
    }

    [Fact]
    public async Task When_the_files_cannot_change_places_the_old_version_goes_on_as_if_nothing_had_happened()
    {
        var updater = await Found();
        ServeProgram(Fresh);
        using (await updater.FetchAsync(default)) File.Delete(_program.Next);
        Assert.ThrowsAny<IOException>(updater.TakeOver);
        Assert.Equal("the old program", File.ReadAllText(_program.Path));
        var after = UpdateMemory.Load(_folder);
        Assert.Equal(("", ""), (after.Trying, after.Previous));
        Assert.False(after.FailsAgain("1.3.4"));
    }

    // ---- the new version has to prove itself ----

    [Fact]
    public void A_new_version_that_fails_twice_goes_and_is_not_offered_again()
    {
        _memory.Goes("1.3.4", "1.4.0");
        Assert.False(UpdateMemory.Load(_folder).FailsAgain("1.4.0"));
        Assert.False(UpdateMemory.Load(_folder).FailsAgain("1.4.0"));
        var third = UpdateMemory.Load(_folder);
        Assert.True(third.FailsAgain("1.4.0"));
        third.GoesBack("1.4.0", didNotStart: true);
        Assert.False(UpdateMemory.Load(_folder).FailsAgain("1.3.4"));
        Assert.Equal("", UpdateMemory.Load(_folder).Previous);
    }

    [Fact]
    public void A_version_that_has_worked_once_never_goes_by_itself()
    {
        _memory.Goes("1.3.4", "1.4.0");
        UpdateMemory.Load(_folder).FailsAgain("1.4.0");
        // The old version is still closing down and says that all is well: it does not mean the new one.
        UpdateMemory.Load(_folder).Proven("1.3.4");
        Assert.Equal("1.4.0", UpdateMemory.Load(_folder).Trying);
        UpdateMemory.Load(_folder).Proven("1.4.0");
        for (var start = 0; start < 10; start++) Assert.False(UpdateMemory.Load(_folder).FailsAgain("1.4.0"));
        Assert.Equal("1.3.4", UpdateMemory.Load(_folder).Previous);
    }

    [Fact]
    public async Task After_going_back_only_a_still_newer_version_is_offered()
    {
        _memory.GoesBack("1.4.0", didNotStart: true);
        Assert.StartsWith("1.4.0 did not start on this PC", Make().State.Text);
        Serve(News());
        var state = await Look();
        Assert.Equal((UpdateStep.Newest, null), (state.Step, state.News));
        Assert.StartsWith("1.4.0 did not start on this PC, so 1.3.4 is back.", state.Text);
        Serve(News("1.4.1"));
        Assert.Equal(UpdateStep.Found, (await Look()).Step);
    }

    [Fact]
    public void Two_versions_can_change_places_as_often_as_the_driver_likes()
    {
        File.WriteAllText(_program.Previous, "the one before");
        _program.TakePrevious();
        Assert.Equal(("the one before", "the old program"), (File.ReadAllText(_program.Path), File.ReadAllText(_program.Previous)));
        _program.TakePrevious();
        Assert.Equal(("the old program", "the one before"), (File.ReadAllText(_program.Path), File.ReadAllText(_program.Previous)));
        File.Delete(_program.Previous);
        Assert.ThrowsAny<IOException>(_program.TakePrevious);
        Assert.Equal("the old program", File.ReadAllText(_program.Path));
        Assert.Single(Directory.GetFiles(_folder, "*.exe"));
    }

    [Fact]
    public void When_a_virus_scanner_takes_the_new_version_away_the_old_one_still_comes_back()
    {
        File.WriteAllText(_program.Next, "the new program");
        _program.TakeNext();
        File.Delete(_program.Path);
        _program.TakePrevious();
        Assert.Equal("the old program", File.ReadAllText(_program.Path));
        Assert.Single(Directory.GetFiles(_folder, "*.exe"));
    }

    [Fact]
    public void What_an_interrupted_update_left_is_tidied_up()
    {
        File.WriteAllText(_program.Next, "half a prog");
        File.WriteAllText(_program.Previous, "the one before");
        _program.CleanUp(keepPrevious: true);
        Assert.Equal((false, true), (File.Exists(_program.Next), File.Exists(_program.Previous)));
        _program.CleanUp(keepPrevious: false);
        Assert.Single(Directory.GetFiles(_folder, "*.exe"));
    }

    [Fact]
    public void Every_key_in_the_list_of_this_build_can_be_used()
    {
        foreach (var key in UpdateSeal.Known)
        {
            var asked = false;
            new UpdateSeal([key], (_, _, _) => asked = true).Fits("x"u8, Convert.ToBase64String(new byte[64]));
            Assert.True(asked, "This line is no key of our kind.");
        }
    }

    public void Dispose()
    {
        foreach (var key in new[] { _key, _spare, _stranger }) key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
