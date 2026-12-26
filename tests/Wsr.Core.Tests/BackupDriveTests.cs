using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Wsr.Core.Backup;
using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Google Drive as its documents describe it: files with notes, sending in pieces, and everything that goes wrong on a home line.</summary>
public sealed class BackupDriveTests : WithFolder
{
    private readonly FakeDrive _drive = new();
    private readonly FakeTime _time = new() { Hurry = true };
    private readonly MemorySecrets _secrets = new();

    private DriveShelf Shelf()
    {
        _secrets.Write(DriveShelf.Secret, """{"access":"key-1","renew":"renew-1","client":"client","clientSecret":"secret","rights":"https://www.googleapis.com/auth/drive.file"}""");
        return new DriveShelf(Login.Load(_drive, _secrets, "Google", DriveShelf.Secret, GoogleSignIn.TokenAt)!, _time);
    }

    private (BackupPack Pack, string File) Package(string name, int size, int day = 26)
    {
        var file = Path.Combine(_folder, "package.zip");
        var bytes = new byte[size];
        new Random(size + day).NextBytes(bytes);
        File.WriteAllBytes(file, bytes);
        return (new BackupPack("RIG-1", name, new DateTime(2026, 12, day, 20, 15, 0, DateTimeKind.Utc), size, Convert.ToHexStringLower(SHA256.HashData(bytes)), ""), file);
    }

    [Fact]
    public async Task Packages_lie_in_folders_that_he_can_open_himself_and_are_found_again()
    {
        var shelf = Shelf();
        Assert.Empty(await shelf.ListAsync(default));
        foreach (var (name, size) in ((string, int)[])[("iRacing", 20_000_000), ("Le Mans Ultimate", 300), ("Le Mans Ultimate", 0)])
        {
            var (pack, file) = Package(name, size, size == 0 ? 27 : 26);
            var steps = new List<long>();
            var kept = await shelf.PutAsync(pack, file, steps.Add, default);
            Assert.Equal((size, true), (steps[^1], kept.Id.Length > 0));
            var back = Path.Combine(_folder, "back.zip");
            await shelf.GetAsync(kept, back, static _ => { }, default);
            Assert.Equal(pack.Sha, BackupPackage.ShaOf(back));
        }
        Assert.Equal(["wesimracers", "wesimracers/RIG-1", "wesimracers/RIG-1/Le Mans Ultimate", "wesimracers/RIG-1/Le Mans Ultimate/2026-12-26 20.15.zip", "wesimracers/RIG-1/Le Mans Ultimate/2026-12-27 20.15.zip", "wesimracers/RIG-1/iRacing", "wesimracers/RIG-1/iRacing/2026-12-26 20.15.zip"],
            _drive.Paths());

        // After the next start, and when he has renamed a folder: the same ones, and no second folder.
        _drive.Rename("RIG-1", "My old PC");
        shelf = Shelf();
        var all = await shelf.ListAsync(default);
        Assert.Equal([("RIG-1", "Le Mans Ultimate", 26), ("RIG-1", "Le Mans Ultimate", 27), ("RIG-1", "iRacing", 26)], all.Select(static one => (one.Pc, one.Name, one.Made.Day)).Order());
        var (more, next) = Package("iRacing", 10, 28);
        await shelf.PutAsync(more, next, static _ => { }, default);
        Assert.Contains("wesimracers/My old PC/iRacing/2026-12-28 20.15.zip", _drive.Paths());
        await shelf.DropAsync(all.First(static one => one.Name == "iRacing"), default);
        Assert.Equal(3, (await shelf.ListAsync(default)).Count);
        // In the bin, not gone.
        Assert.Contains(_drive.Files, static file => file.Trashed);
    }

    /// <summary>"Add a 30 days quarantine into a folder quarantine; rename wesimracers backup to wesimracers": the first backups lie in the folder with the old name.</summary>
    [Fact]
    public async Task What_he_deletes_lies_in_the_quarantine_for_thirty_days_and_the_folder_has_its_new_name()
    {
        var shelf = Shelf();
        foreach (var (name, day) in ((string, int)[])[("NoPing", 25), ("NoPing", 26), ("iRacing", 26)])
        {
            var (pack, file) = Package(name, 100, day);
            await shelf.PutAsync(pack, file, static _ => { }, default);
        }
        _drive.Rename("wesimracers", "wesimracers backup");
        await shelf.TidyAsync("RIG-1", default);
        Assert.Contains("wesimracers/RIG-1/iRacing/2026-12-26 20.15.zip", _drive.Paths());

        await shelf.DropAllAsync("RIG-1", "NoPing", default);
        Assert.Equal("iRacing", Assert.Single(await shelf.ListAsync(default)).Name);
        Assert.Equal(["wesimracers", "wesimracers/RIG-1", "wesimracers/RIG-1/iRacing", "wesimracers/RIG-1/iRacing/2026-12-26 20.15.zip", "wesimracers/quarantine", "wesimracers/quarantine/NoPing, RIG-1", "wesimracers/quarantine/NoPing, RIG-1/2026-12-25 20.15.zip",
            "wesimracers/quarantine/NoPing, RIG-1/2026-12-26 20.15.zip"], _drive.Paths());
        // He has changed his mind, and the next time not.
        await shelf.TakeOutAsync("RIG-1", "NoPing", default);
        Assert.Equal(3, (await shelf.ListAsync(default)).Count);
        Assert.Contains("wesimracers/RIG-1/NoPing/2026-12-25 20.15.zip", _drive.Paths());
        Assert.DoesNotContain("wesimracers/quarantine/NoPing, RIG-1", _drive.Paths());
        await shelf.DropAllAsync("RIG-1", "NoPing", default);
        _time.Advance(29 * 86400);
        await Shelf().TidyAsync("RIG-1", default);
        Assert.Equal(2, _drive.Paths().Count(static path => path.StartsWith("wesimracers/quarantine/NoPing, RIG-1/", StringComparison.Ordinal)));
        _time.Advance(2 * 86400);
        await Shelf().TidyAsync("RIG-1", default);
        Assert.Equal(["wesimracers", "wesimracers/RIG-1", "wesimracers/RIG-1/iRacing", "wesimracers/RIG-1/iRacing/2026-12-26 20.15.zip", "wesimracers/quarantine"], _drive.Paths());
        // A folder that he has called something else himself keeps that name.
        _drive.Rename("wesimracers", "My sim racing");
        await Shelf().TidyAsync("RIG-1", default);
        Assert.Contains("My sim racing/RIG-1", _drive.Paths());
    }

    /// <summary>Whatever happens on the way, in the end it is there once and whole.</summary>
    [Theory]
    [InlineData("break after 1")]
    [InlineData("break before 2")]
    [InlineData("half of 1")]
    [InlineData("503 at 2")]
    [InlineData("401 at 2")]
    [InlineData("break after 5")]
    public async Task A_line_that_breaks_off_costs_one_piece_and_nothing_else(string trouble)
    {
        var shelf = Shelf();
        _drive.Trouble.Enqueue(trouble);
        var (pack, file) = Package("iRacing", 20_000_000);
        var kept = await shelf.PutAsync(pack, file, static _ => { }, default);
        Assert.Equal(pack.Sha, Assert.Single(await shelf.ListAsync(default)).Sha);
        Assert.Equal(kept.Id, (await shelf.ListAsync(default))[0].Id);
        Assert.InRange(_drive.Received, 20_000_000, 20_000_000 + (4 << 20));
        if (trouble.StartsWith("401", StringComparison.Ordinal)) Assert.Contains("key-2", _secrets.Read(DriveShelf.Secret), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("403 storageQuotaExceeded", "Your Google Drive is full. Make room there, or take a folder for your backups.", true)]
    [InlineData("403 accessNotConfigured", "The Google Drive API is not switched on in your Google project.", true)]
    [InlineData("400 badRequest", "Google said no (400, badRequest).", false)]
    [InlineData("signed out", "The Google login has ended. Please sign in again.", true)]
    [InlineData("offline", "Google cannot be reached.", false)]
    public async Task What_he_has_to_do_himself_is_told_in_plain_words(string trouble, string words, bool needsHim)
    {
        var shelf = Shelf();
        for (var i = 0; i < 20; i++) _drive.Trouble.Enqueue($"always {trouble}");
        var error = await Assert.ThrowsAsync<BackupException>(() => shelf.ListAsync(default));
        Assert.Equal((words, needsHim), (error.Message, error.NeedsHim));
        var (pack, file) = Package("iRacing", 100);
        Assert.Equal((words, needsHim), (await Assert.ThrowsAsync<BackupException>(() => shelf.PutAsync(pack, file, static _ => { }, default))) is var other ? (other.Message, other.NeedsHim) : default);
        await Assert.ThrowsAsync<BackupException>(() => shelf.GetAsync(pack with { Id = "id1" }, file, static _ => { }, default));
    }

    [Fact]
    public async Task The_whole_backup_goes_to_the_drive_and_comes_back()
    {
        var pc = Path.Combine(_folder, "pc");
        foreach (var name in (string[])["app.ini", "setups/car/a.sto"])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(pc, "documents", "iRacing", name))!);
            await File.WriteAllTextAsync(Path.Combine(pc, "documents", "iRacing", name), name);
        }
        var pages = new List<string>();
        using var http = new HttpClient();
        using var desk = new BackupDesk(new BackupSurroundings
        {
            Own = Path.Combine(pc, "own"), Places = new Places(pc), Secrets = _secrets, Keys = [], GameRuns = static () => false, Running = static _ => [], Web = _drive, Pc = "RIG-1",
            // He clicks "Allow" in his browser.
            OpenLink = link =>
            {
                pages.Add(link);
                var query = new Uri(link).Query.TrimStart('?').Split('&').Select(static part => part.Split('=', 2)).ToDictionary(static part => part[0], static part => Uri.UnescapeDataString(part[1]));
                _ = http.GetAsync($"{query["redirect_uri"]}/?state={query["state"]}&code=yes");
            },
        });
        // Not signed in, and with a file that is something else.
        desk.Choose(BackupTo.GoogleDrive);
        desk.BackUp();
        await desk.Job;
        Assert.Equal("Sign in at Google first.", desk.View.Trouble);
        var file = Path.Combine(_folder, "client.json");
        await File.WriteAllTextAsync(file, "{}");
        desk.SignIn(file);
        await desk.Job;
        Assert.StartsWith("This is not the file of a Google client", desk.View.Trouble, StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, """{"installed":{"client_id":"client","client_secret":"secret"}}""");
        desk.SignIn(file);
        await desk.Job;
        Assert.Equal(("", true, BackupTo.GoogleDrive), (desk.View.Trouble, desk.View.SignedIn, desk.View.To));
        Assert.Contains("scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fdrive.file&", Assert.Single(pages), StringComparison.Ordinal);
        desk.BackUp();
        await desk.Job;
        Assert.Equal(("", true), (desk.View.Trouble, desk.View.LastGood is not null));
        // On the new PC the page from his drawer is enough.
        Assert.Equal("", desk.SaveSheet(_folder));
        desk.SignOut();
        Assert.False(desk.View.SignedIn);
        desk.SignIn(Path.Combine(_folder, BackupSheet.FileName));
        await desk.Job;
        Assert.Equal(("", true), (desk.View.Trouble, desk.View.SignedIn));
        await File.WriteAllTextAsync(Path.Combine(pc, "documents", "iRacing", "app.ini"), "changed");
        desk.FindBackups();
        await desk.Job;
        desk.Pick("iRacing", desk.View.Back[0].Versions[0]);
        desk.Compare();
        await desk.Job;
        desk.BringBack();
        await desk.Job;
        Assert.Equal("app.ini", await File.ReadAllTextAsync(Path.Combine(pc, "documents", "iRacing", "app.ini")));
    }

    private sealed class Places(string root) : IBackupPlaces
    {
        public string? Of(string name) => Path.Combine(root, name.Replace(':', '-'));
    }

    /// <summary>What our calls get from the real one, as its documents describe it.</summary>
    private sealed class FakeDrive : IWeb
    {
        public sealed class Entry
        {
            public required string Id, Name, Parent;
            public required JsonObject Notes;
            public byte[]? Content;
            public bool Trashed;
        }

        private readonly Dictionary<string, (JsonObject About, MemoryStream Content, long Size)> _sending = [];
        private int _count, _pieces, _renewed;
        public List<Entry> Files { get; } = [];
        /// <summary>"503 at 2" = the second piece, "break after 1" = it has arrived, but nobody hears of it.</summary>
        public Queue<string> Trouble { get; } = new();
        public long Received { get; private set; }

        public string[] Paths() => [.. Files.Where(static file => !file.Trashed).Select(PathOf).Order(StringComparer.Ordinal)];

        private string PathOf(Entry file) => Files.Find(other => other.Id == file.Parent) is { } parent ? $"{PathOf(parent)}/{file.Name}" : file.Name;

        public void Rename(string from, string to) => Files.First(file => file.Name == from).Name = to;

        public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => throw new NotSupportedException();

        public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
        {
            var target = new Uri(call.Address);
            var key = call.Headers.FirstOrDefault(static header => header.Name == "Authorization").Value ?? "";
            if (call.Address == GoogleSignIn.TokenAt)
            {
                var form = Encoding.UTF8.GetString(call.Body.Span);
                Assert.Contains("client_secret=secret", form, StringComparison.Ordinal);
                if (form.Contains("grant_type=authorization_code", StringComparison.Ordinal)) return Say(200, $$"""{"access_token":"key-{{_renewed + 1}}","refresh_token":"renew-1","expires_in":3599,"scope":"{{DriveShelf.Rights}}"}""");
                return Trouble.TryPeek(out var gone) && gone == "always signed out" ? Say(400, """{"error":"invalid_grant"}""") : Say(200, $$"""{"access_token":"key-{{++_renewed + 1}}","expires_in":3599}""");
            }
            if (Trouble.TryPeek(out var always) && always.StartsWith("always ", StringComparison.Ordinal))
            {
                if (always == "always offline") throw new WebFault(WebFaultKind.NoConnection, "offline");
                if (always == "always signed out") return Say(401, "{}");
                return Say(int.Parse(always.Split(' ')[1], CultureInfo.InvariantCulture), new JsonObject { ["error"] = new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["reason"] = always.Split(' ')[2] }) } }.ToJsonString());
            }
            Assert.Equal(_renewed == 0 ? "Bearer key-1" : $"Bearer key-{_renewed + 1}", key);
            var query = target.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(static part => part.Split('=', 2)).ToDictionary(static part => part[0], static part => Uri.UnescapeDataString(part.ElementAtOrDefault(1) ?? ""));
            var id = target.AbsolutePath.Split('/')[^1];
            if (target.AbsolutePath == "/upload/drive/v3/files" && call.Method == "POST")
            {
                Assert.Equal("resumable", query["uploadType"]);
                var place = $"https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&upload_id={++_count}";
                _sending[place] = ((JsonObject)JsonNode.Parse(call.Body.Span)!, new MemoryStream(), long.Parse(call.Headers.First(static header => header.Name == "X-Upload-Content-Length").Value, CultureInfo.InvariantCulture));
                return Task.FromResult(new WebAnswer(200, [new WebHeader("Location", place)], new MemoryStream()));
            }
            if (call.Method == "PUT") return Task.FromResult(Take(call));
            if (call.Method == "POST")
            {
                var made = Add((JsonObject)JsonNode.Parse(call.Body.Span)!, null);
                return Say(200, $$"""{"id":"{{made.Id}}"}""");
            }
            if (call.Method == "PATCH")
            {
                var (file, change) = (Files.First(file => file.Id == id), (JsonObject)JsonNode.Parse(call.Body.Span)!);
                if (change["trashed"] is { } trashed) file.Trashed = (bool)trashed!;
                if (change["name"] is { } name) file.Name = (string)name!;
                foreach (var (note, value) in change["appProperties"]?.AsObject() ?? [])
                    if (value is null) file.Notes.Remove(note);
                    else file.Notes[note] = value.DeepClone();
                if (query.TryGetValue("addParents", out var into))
                {
                    // It says no when somebody names another folder than the one in which it lies.
                    Assert.Equal(file.Parent, query["removeParents"]);
                    Assert.Contains(Files, folder => folder.Id == into && !folder.Trashed && folder.Content is null);
                    file.Parent = into;
                }
                return Say(200, "{}");
            }
            if (call.Method == "DELETE")
            {
                Assert.Equal(1, Files.RemoveAll(file => file.Id == id && file.Content is not null));
                return Say(204, "");
            }
            if (query.GetValueOrDefault("alt") == "media") return Task.FromResult(new WebAnswer(200, [], new MemoryStream(Files.First(file => file.Id == id).Content!)));
            Assert.Equal("trashed=false and appProperties has { key='wsr' and value='1' }", query["q"]);
            // Two on a page, so that nobody forgets the next one.
            var from = int.Parse(query.GetValueOrDefault("pageToken", "0"), CultureInfo.InvariantCulture);
            var there = Files.Where(static file => !file.Trashed).ToList();
            return Say(200, new JsonObject
            {
                ["files"] = new JsonArray([.. there.Skip(from).Take(2).Select(static file => new JsonObject { ["id"] = file.Id, ["name"] = file.Name, ["parents"] = file.Parent.Length > 0 ? new JsonArray(file.Parent) : null, ["appProperties"] = file.Notes.DeepClone(), ["size"] = file.Content?.Length.ToString(CultureInfo.InvariantCulture), ["sha256Checksum"] = file.Content is { } content ? Convert.ToHexStringLower(SHA256.HashData(content)) : null })]),
                ["nextPageToken"] = from + 2 < there.Count ? $"{from + 2}" : null,
            }.ToJsonString());
        }

        private Entry Add(JsonObject about, byte[]? content)
        {
            foreach (var (name, value) in about["appProperties"]!.AsObject()) Assert.True(Encoding.UTF8.GetByteCount(name + value) <= 124, name);
            var entry = new Entry { Id = $"id{++_count}", Name = (string)about["name"]!, Parent = (string?)about["parents"]?[0] ?? "", Notes = (JsonObject)about["appProperties"]!.DeepClone(), Content = content };
            Files.Add(entry);
            return entry;
        }

        private WebAnswer Take(WebCall call)
        {
            var (about, content, size) = _sending[call.Address];
            var range = call.Headers.First(static header => header.Name == "Content-Range").Value;
            if (!range.StartsWith("bytes */", StringComparison.Ordinal))
            {
                _pieces++;
                var next = Trouble.TryPeek(out var trouble) && trouble.EndsWith($" {_pieces}", StringComparison.Ordinal) ? Trouble.Dequeue() : "";
                if (next.StartsWith("503", StringComparison.Ordinal)) return new WebAnswer(503, [], new MemoryStream());
                if (next.StartsWith("401", StringComparison.Ordinal)) return new WebAnswer(401, [], new MemoryStream());
                if (next.StartsWith("break before", StringComparison.Ordinal)) throw new WebFault(WebFaultKind.Closed, "broken");
                Assert.Equal(content.Length, long.Parse(range.Split(' ', '-')[1], CultureInfo.InvariantCulture));
                var part = next.StartsWith("half", StringComparison.Ordinal) ? call.Body[..(3 << 20)] : call.Body;
                Received += call.Body.Length;
                content.Write(part.Span);
                if (next.Length > 0) throw new WebFault(WebFaultKind.Closed, "broken");
            }
            else if (size == 0) content.SetLength(0);
            if (content.Length < size) return new WebAnswer(308, content.Length == 0 ? [] : [new WebHeader("Range", $"bytes=0-{content.Length - 1}")], new MemoryStream());
            if (!_finished.TryGetValue(call.Address, out var id)) _finished[call.Address] = id = Add(about, content.ToArray()).Id;
            return new WebAnswer(200, [], new MemoryStream(Encoding.UTF8.GetBytes($$"""{"id":"{{id}}"}""")));
        }

        private readonly Dictionary<string, string> _finished = [];

        private static Task<WebAnswer> Say(int status, string json) => Task.FromResult(new WebAnswer(status, [], new MemoryStream(Encoding.UTF8.GetBytes(json))));
    }
}
