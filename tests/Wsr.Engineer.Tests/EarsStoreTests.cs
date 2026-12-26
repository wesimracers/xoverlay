using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using Wsr.Core.Net;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ears;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The download of the free ears against a pretend server: whatever happens on the way, nothing unproven is ever used.</summary>
public sealed class EarsStoreTests : WithFolder
{
    private const string Model = "https://models.example/model.onnx", Package = "https://packages.example/engine.nupkg";
    private readonly byte[] _model = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 / 3))], _engine = [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 13))];
    private readonly byte[] _package;
    private readonly FakeWeb _web = new();
    private readonly FakeTime _clock = new() { Hurry = true };
    private readonly IReadOnlyList<EarsDownload> _downloads;
    private long _free = long.MaxValue;

    public EarsStoreTests()
    {
        using var zip = new MemoryStream();
        using (var pack = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in new[] { ("runtimes/win-x64/native/engine.dll", _engine), ("../../evil.dll", _engine), ("README.md", _engine) })
                using (var entry = pack.CreateEntry(name).Open()) entry.Write(content);
        _package = zip.ToArray();
        _downloads = [new(Package, FileOf("engine.zip", _package), FileOf("engine.dll", _engine)), new(Model, FileOf("model.onnx", _model))];
    }

    private static EarsFile FileOf(string name, byte[] content) => new(name, content.Length, Convert.ToHexString(SHA256.HashData(content)));

    private string Place => Path.Combine(_folder, "ears");
    private IEnumerable<EarsFile> Kept => _downloads.SelectMany(download => download.Kept);

    private EarsStore Store() => new(_web, Place, _downloads, _clock, _ => _free);

    /// <summary>Gives out a file as a good server does, from the place that is asked for.</summary>
    /// <param name="until">The line breaks here.</param>
    private static WebAnswer Give(WebCall call, byte[] content, int until = int.MaxValue)
    {
        var from = call.Headers.FirstOrDefault(header => header.Name == "Range").Value is { } range ? int.Parse(range["bytes=".Length..^1]) : 0;
        var body = new SlowBody();
        body.Add(content[from..Math.Min(content.Length, until)]);
        body.End(until < content.Length ? new WebFault(WebFaultKind.Closed, "gone") : null);
        return from == 0 ? new WebAnswer(200, [], body) : new WebAnswer(206, [new("Content-Range", $"bytes {from}-{content.Length - 1}/{content.Length}")], body);
    }

    private string[] Files => Directory.Exists(Place) ? [.. Directory.GetFiles(Place).Select(file => Path.GetFileName(file)).Order()] : [];

    [Fact]
    public async Task They_arrive_are_proven_and_then_they_are_there()
    {
        _web.On(Package, call => Give(call, _package)).On(Model, 302, "", new WebHeader("Location", "https://cdn.example/x")).On("https://cdn.example/x", call => Give(call, _model));
        using var store = Store();
        Assert.Equal((false, EarsStep.Missing), (store.IsReady, store.State.Step));
        store.Get();
        await store.Work;
        Assert.Equal((true, EarsStep.Ready), (store.IsReady, store.State.Step));
        // Only what is needed, and nothing out of the zip lands anywhere else.
        Assert.Equal(["engine.dll", "model.onnx"], Files);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_folder)!, "evil.dll"));
        using var again = Store();
        Assert.True(again.IsReady);
        var held = EarsParts.Hold(Place, Kept, out var wrong);
        Assert.Equal((2, ""), (held.Count, wrong));
        foreach (var file in held) file.Dispose();
    }

    [Fact]
    public async Task After_a_broken_line_it_goes_on_where_it_was()
    {
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model, until: 100_000)).On(Model, call => Give(call, _model, until: 250_000)).On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        await store.Work;
        Assert.True(store.IsReady);
        Assert.Equal(["", "bytes=100000-", "bytes=250000-"], _web.Calls.Where(call => call.Address == Model).Select(call => string.Join(' ', call.Headers.Select(header => header.Value))));
        // It got on each time, so the waits do not grow.
        Assert.Equal([5, 5], _clock.Waits.Select(wait => wait.TotalSeconds));
    }

    [Fact]
    public async Task The_next_start_of_the_app_goes_on_with_what_the_last_one_has_left()
    {
        using var stop = new CancellationTokenSource();
        var body = new SlowBody(stop.Token);
        body.Add(_model[..200_000]);
        _web.On(Package, call => Give(call, _package)).On(Model, _ => new WebAnswer(200, [], body));
        var first = Store();
        first.Get();
        while (new FileInfo(Path.Combine(Place, "model.onnx.part")) is not { Exists: true, Length: > 190_000 }) await Task.Delay(5);
        first.Dispose();
        await first.Work;
        Assert.False(first.IsReady);
        _web.On(Model, call => Give(call, _model));
        using var second = Store();
        Assert.False(second.IsReady);
        second.Look(() => false);
        await second.Work;
        Assert.True(second.IsReady);
        Assert.Equal("bytes=200000-", _web.Calls.Last().Headers.Single().Value);
    }

    [Fact]
    public async Task A_server_that_only_knows_whole_files_gives_the_whole_one()
    {
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model, until: 100_000)).On(Model, _ => Give(WebCall.Get(Model), _model));
        using var store = Store();
        store.Get();
        await store.Work;
        Assert.True(store.IsReady);
    }

    /// <summary>Asked to go on after 100,000 bytes it gives something else, however often he tries.</summary>
    [Theory]
    [InlineData(206, "bytes 0-299999/300000")]
    [InlineData(416, "bytes */300000")]
    public async Task A_server_that_loses_its_place_is_asked_for_the_whole_file(int status, string range)
    {
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model, until: 100_000)).On(Model, status, "something else", new WebHeader("Content-Range", range)).On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        await store.Work;
        Assert.True(store.IsReady);
        Assert.Empty(_web.Calls.Last().Headers);
    }

    [Fact]
    public async Task Too_many_visitors_means_waiting_and_not_giving_up()
    {
        _web.On(Package, call => Give(call, _package)).On(Model, 429, "slow down").On(Model, 429, "slow down", new WebHeader("Retry-After", "70")).On(Model, 503, "").On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        await store.Work;
        Assert.True(store.IsReady);
        Assert.Equal([20, 140, 80], _clock.Waits.Select(wait => wait.TotalSeconds));
    }

    [Fact]
    public async Task What_arrives_damaged_is_fetched_once_more_and_then_it_says_so()
    {
        byte[] wrong = [.. _model[..^1], 99];
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, wrong)).On(Model, call => Give(call, _model));
        using (var store = Store())
        {
            store.Get();
            await store.Work;
            Assert.True(store.IsReady);
            store.Remove();
            await store.Work;
        }
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, wrong)).On(Model, call => Give(call, wrong));
        using var other = Store();
        other.Get();
        await other.Work;
        Assert.Equal((false, EarsStep.Stopped), (other.IsReady, other.State.Step));
        Assert.Contains("damaged", other.State.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("model.onnx", Files);
    }

    [Fact]
    public async Task A_file_that_is_not_there_any_more_ends_it_with_a_reason()
    {
        _web.On(Package, 404, "");
        using var store = Store();
        store.Get();
        await store.Work;
        Assert.Equal(EarsStep.Stopped, store.State.Step);
        Assert.Contains("404", store.State.Text, StringComparison.Ordinal);
        store.Look(() => false);
        Assert.Single(_web.Calls);
    }

    [Fact]
    public async Task Beside_a_game_it_waits_and_afterwards_it_goes_on()
    {
        using var stop = new CancellationTokenSource();
        var body = new SlowBody(stop.Token);
        body.Add(_model[..100_000]);
        _web.On(Package, call => Give(call, _package)).On(Model, _ => new WebAnswer(200, [], body)).On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        while (new FileInfo(Path.Combine(Place, "model.onnx.part")) is not { Exists: true, Length: 100_000 }) await Task.Delay(5);
        store.Look(() => true);
        await store.Work;
        store.Look(() => true);
        Assert.Equal((EarsStep.Waiting, "A game is running. It goes on when you have finished."), (store.State.Step, store.State.Text));
        Assert.InRange(store.State.Share, 0.2f, 0.5f);
        store.Look(() => false);
        await store.Work;
        Assert.True(store.IsReady);
    }

    [Fact]
    public async Task Whoever_cancels_or_removes_them_keeps_nothing()
    {
        using var stop = new CancellationTokenSource();
        var body = new SlowBody(stop.Token);
        body.Add(_model[..100_000]);
        _web.On(Package, call => Give(call, _package)).On(Model, _ => new WebAnswer(200, [], body));
        using var store = Store();
        store.Get();
        while (new FileInfo(Path.Combine(Place, "model.onnx.part")) is not { Exists: true, Length: > 0 }) await Task.Delay(5);
        store.Remove();
        await store.Work;
        Assert.Equal((EarsStep.Missing, false), (store.State.Step, Directory.Exists(Place)));
        store.Look(() => false);
        Assert.True(store.Work.IsCompleted);

        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model));
        store.Get();
        await store.Work;
        Assert.True(store.IsReady);
        store.Remove();
        Assert.False(store.IsReady);
        await store.Work;
        Assert.Equal((EarsStep.Missing, false), (store.State.Step, Directory.Exists(Place)));
    }

    [Fact]
    public void A_drive_that_is_too_small_is_told_before_anything_is_fetched()
    {
        const long spare = 200 << 20;
        using var store = Store();
        Assert.Equal(0, store.Lacks);
        _free = 100 << 20;
        Assert.Equal(spare + _package.Length + _model.Length + _engine.Length - _free, store.Lacks);
    }

    [Fact]
    public async Task A_drive_that_takes_nothing_is_told_in_words()
    {
        _web.On(Package, call => Give(call, _package));
        using var store = new EarsStore(_web, RefusingDisk(), _downloads, _clock, _ => _free);
        store.Get();
        await store.Work;
        Assert.Equal((EarsStep.Stopped, "Windows could not save the files. Please try again."), (store.State.Step, store.State.Text));
    }

    /// <summary>A virus scanner that takes the small library away again and again must not cost him 680 MB every time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_is_changed_or_gone_is_noticed_before_it_is_used_and_only_this_one_comes_again(bool isGone)
    {
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        await store.Work;
        var engine = Path.Combine(Place, "engine.dll");
        if (isGone) File.Delete(engine);
        else
        {
            // It has the right length, so only a look at every byte finds it.
            await File.WriteAllBytesAsync(engine, [.. _engine[..^1], 1]);
            Assert.True(Store().IsReady);
        }
        var held = EarsParts.Hold(Place, Kept, out var wrong);
        foreach (var file in held) file.Dispose();
        Assert.Equal("engine.dll", wrong);
        var diary = new ConcurrentBag<string>();
        Log.Written += diary.Add;
        store.Spoiled(wrong);
        Log.Written -= diary.Add;
        Assert.Contains(diary, line => line.EndsWith("free ears: engine.dll is damaged or gone", StringComparison.Ordinal));
        await store.Work;
        Assert.Equal((false, EarsStep.Stopped), (store.IsReady, store.State.Step));
        Assert.Equal(["model.onnx"], Files);

        _web.On(Package, call => Give(call, _package));
        store.Get();
        await store.Work;
        Assert.Equal((true, 1), (store.IsReady, _web.Calls.Count(call => call.Address == Model)));
    }

    [Fact]
    public async Task A_file_that_another_program_has_for_itself_just_now_is_not_called_damaged()
    {
        _web.On(Package, call => Give(call, _package)).On(Model, call => Give(call, _model));
        using var store = Store();
        store.Get();
        await store.Work;
        using (new FileStream(Path.Combine(Place, "engine.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => EarsParts.Hold(Place, Kept, out _));
    }

    [Fact]
    public void The_real_list_is_complete_and_every_address_is_a_fixed_one()
    {
        Assert.Equal((498_226_007, 680_658_249), (EarsParts.All.Sum(download => download.File.Size), EarsParts.Former.Sum(download => download.File.Size)));
        EarsDownload[] all = [.. EarsParts.All, .. EarsParts.Former];
        Assert.All(all.SelectMany(download => download.Kept.Append(download.File)), file => Assert.Matches("^[0-9a-f]{64}$", file.Sha256));
        Assert.All(all, download => Assert.Matches("^https://(huggingface.co/.+/resolve/[0-9a-f]{40}/|api.nuget.org/.+/2.0.4/)", download.Address));
        // By this file the helper sees which of them lie in its folder.
        Assert.Equal((0, 1), (Count(EarsParts.All), Count(EarsParts.Former)));

        static int Count(IReadOnlyList<EarsDownload> downloads) => downloads.SelectMany(download => download.Kept).Count(file => file.Name == EarsParts.Engine);
    }
}
