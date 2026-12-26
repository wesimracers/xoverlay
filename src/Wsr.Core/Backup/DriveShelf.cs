using System.Globalization;
using System.Text;
using System.Text.Json;
using Wsr.Core.Chat;
using Wsr.Core.Net;

namespace Wsr.Core.Backup;

/// <summary>
/// The Google Drive of the driver. The app may only see what it has made itself there: that is all it asks for. Everything lies in ordinary folders that he can open in his browser; what belongs to what stands in notes
/// at the files, so it is found again when he moves or renames a folder.
/// </summary>
internal sealed class DriveShelf(Login login, TimeProvider time) : IBackupShelf
{
    public const string Rights = "https://www.googleapis.com/auth/drive.file", Secret = "google-drive";
    private const string Files = "https://www.googleapis.com/drive/v3/files", Uploads = "https://www.googleapis.com/upload/drive/v3/files", FolderKind = "application/vnd.google-apps.folder";
    /// <summary>Of what is sent at once. Google wants multiples of 256 KB, and after a break only one of these is sent again.</summary>
    private const int Piece = 4 << 20, MostTries = 5;
    /// <summary>A slow line needs its time for one piece.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);
    /// <summary>Our notes at a file: when it came into the quarantine. And the names of its folders among the others: no PC can be called like that.</summary>
    private const string Gone = "gone", InQuarantine = "//" + BackupPack.Quarantine;
    private readonly Dictionary<string, string> _folders = [];
    /// <summary>In which folder a file lies: he may have moved it himself.</summary>
    private readonly Dictionary<string, string> _parents = [];
    private readonly List<(BackupPack Pack, DateTime Since)> _gone = [];
    /// <summary>The folder of all, while it still has its first name.</summary>
    private string _earlier = "";

    public async Task<IReadOnlyList<BackupPack>> ListAsync(CancellationToken stop)
    {
        List<BackupPack> all = [];
        _folders.Clear();
        _parents.Clear();
        _gone.Clear();
        _earlier = "";
        for (var page = ""; ;)
        {
            var answer = await AskAsync(WebCall.Get($"{Files}?q={Uri.EscapeDataString("trashed=false and appProperties has { key='wsr' and value='1' }")}&spaces=drive&pageSize=1000&fields={Uri.EscapeDataString("nextPageToken,files(id,name,parents,size,sha256Checksum,appProperties)")}{(page.Length > 0 ? $"&pageToken={Uri.EscapeDataString(page)}" : "")}"), stop).ConfigureAwait(false);
            foreach (var file in answer.Items("files"))
            {
                var notes = file.Get("appProperties");
                if (file.Items("parents").FirstOrDefault() is { ValueKind: JsonValueKind.String } parent) _parents[file.Text("id")] = parent.GetString()!;
                if (notes.Text("folder").Length > 0)
                {
                    _folders.TryAdd(notes.Text("folder"), file.Text("id"));
                    if (notes.Text("folder") == "/" && file.Text("name") == BackupPack.EarlierRoot) _earlier = file.Text("id");
                }
                else if (DateTime.TryParse(notes.Text("made"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var made) && long.TryParse(file.Text("size"), out var size))
                {
                    var pack = new BackupPack(notes.Text("pc"), notes.Text("program"), made, size, notes.Text("sha") is { Length: > 0 } sha ? sha : file.Text("sha256Checksum"), file.Text("id"));
                    if (DateTime.TryParse(notes.Text(Gone), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var since)) _gone.Add((pack, since));
                    else all.Add(pack);
                }
            }
            if ((page = answer.Text("nextPageToken")).Length == 0) return all;
        }
    }

    public async Task<BackupPack> PutAsync(BackupPack pack, string file, Action<long> sent, CancellationToken stop)
    {
        var folder = await RoomAsync(pack.Pc, pack.Name, stop).ConfigureAwait(false);
        var about = Json.Write(json =>
        {
            json.WriteString("name", pack.FileName);
            WriteParent(json, folder);
            json.WriteStartObject("appProperties");
            json.WriteString("wsr", "1");
            json.WriteString("pc", pack.Pc);
            json.WriteString("program", pack.Name);
            json.WriteString("made", pack.Made.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            json.WriteString("sha", pack.Sha);
            json.WriteEndObject();
        });
        var place = await PlaceForAsync(about, pack.Size, stop).ConfigureAwait(false);
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var room = new byte[Piece];
        for (var (at, tries) = (0L, 0); ;)
        {
            source.Position = at;
            var count = await source.ReadAtLeastAsync(room, room.Length, throwOnEndOfStream: false, stop).ConfigureAwait(false);
            try
            {
                using var answer = await SendAsync(new WebCall("PUT", place) { Body = room.AsMemory(0, count), ContentType = "application/octet-stream", Headers = [new WebHeader("Content-Range", RangeOf(at, count, source.Length))], Patience = Patience }, stop).ConfigureAwait(false);
                if (answer.Good)
                {
                    var made = await answer.JsonAsync(stop).ConfigureAwait(false);
                    sent(source.Length);
                    return pack with { Id = made.Text("id") };
                }
                // "Go on": it says up to where it has got everything.
                if (answer.Status == 308)
                {
                    (at, tries) = (Arrived(answer), 0);
                    sent(at);
                    continue;
                }
                await FailAsync(answer, ++tries, stop).ConfigureAwait(false);
            }
            catch (WebFault) when (++tries < MostTries)
            {
                await Task.Delay(Pause(tries), time, stop).ConfigureAwait(false);
            }
            catch (WebFault error)
            {
                throw new BackupException("The line to Google broke off. The next backup goes on from here.", inner: error);
            }
            // Before it goes on after a break it asks how much has arrived. That can be all of it: only the answer was lost.
            (at, var done) = await ArrivedAsync(place, source.Length, at, stop).ConfigureAwait(false);
            if (done.Length > 0) return pack with { Id = done };
        }
    }

    private static string RangeOf(long at, int count, long all) => all == 0 ? "bytes */0" : string.Create(CultureInfo.InvariantCulture, $"bytes {at}-{at + count - 1}/{all}");

    /// <summary>"bytes=0-8388607": the next one is missing. Without the line nothing has arrived.</summary>
    private static long Arrived(WebAnswer answer) => answer.Header("Range") is { Length: > 0 } range && long.TryParse(range.AsSpan(range.LastIndexOf('-') + 1), out var last) ? last + 1 : 0;

    /// <returns>The first byte that is missing, and the id of the file when nothing is.</returns>
    private async Task<(long At, string Id)> ArrivedAsync(string place, long all, long at, CancellationToken stop)
    {
        try
        {
            using var answer = await SendAsync(new WebCall("PUT", place) { Headers = [new WebHeader("Content-Range", string.Create(CultureInfo.InvariantCulture, $"bytes */{all}"))] }, stop).ConfigureAwait(false);
            return answer.Good ? (all, (await answer.JsonAsync(stop).ConfigureAwait(false)).Text("id")) : (answer.Status == 308 ? Arrived(answer) : at, "");
        }
        catch (WebFault)
        {
            return (at, "");
        }
    }

    /// <summary>The address to which one file is sent, piece by piece.</summary>
    private async Task<string> PlaceForAsync(ReadOnlyMemory<byte> about, long size, CancellationToken stop)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                using var answer = await SendAsync(new WebCall("POST", $"{Uploads}?uploadType=resumable&fields=id")
                {
                    Body = about, ContentType = "application/json; charset=UTF-8", Headers = [new WebHeader("X-Upload-Content-Type", "application/octet-stream"), new WebHeader("X-Upload-Content-Length", size.ToString(CultureInfo.InvariantCulture))],
                }, stop).ConfigureAwait(false);
                if (answer.Good && answer.Header("Location") is { Length: > 0 } place) return place;
                await FailAsync(answer, tries, stop).ConfigureAwait(false);
            }
            catch (WebFault error) when (tries >= MostTries)
            {
                throw new BackupException("Google cannot be reached.", inner: error);
            }
            catch (WebFault)
            {
                await Task.Delay(Pause(tries), time, stop).ConfigureAwait(false);
            }
        }
    }

    public async Task GetAsync(BackupPack pack, string file, Action<long> got, CancellationToken stop)
    {
        try
        {
            using var answer = await SendAsync(WebCall.Get($"{Files}/{Uri.EscapeDataString(pack.Id)}?alt=media") with { Patience = Patience }, stop).ConfigureAwait(false);
            if (!answer.Good) await FailAsync(answer, MostTries, stop).ConfigureAwait(false);
            using var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
            var (room, all) = (new byte[1 << 16], 0L);
            for (int count; (count = await answer.Body.ReadAsync(room, stop).ConfigureAwait(false)) > 0; got(all += count))
            {
                if (all + count > pack.Size) throw new BackupException($"The backup of {pack.Name} is larger than it should be.");
                await target.WriteAsync(room.AsMemory(0, count), stop).ConfigureAwait(false);
            }
        }
        catch (WebFault error)
        {
            throw new BackupException("The line to Google broke off. Please try again.", inner: error);
        }
    }

    /// <summary>Into the bin of the Drive, where it stays for thirty days.</summary>
    public Task DropAsync(BackupPack pack, CancellationToken stop) => ToTheBinAsync(pack.Id, stop);

    private async Task ToTheBinAsync(string id, CancellationToken stop) =>
        await AskAsync(new WebCall("PATCH", $"{Files}/{Uri.EscapeDataString(id)}?fields=id") { Body = Json.Write(static json => json.WriteBoolean("trashed", true)) }, stop).ConfigureAwait(false);

    public async Task DropAllAsync(string pc, string name, CancellationToken stop)
    {
        var packs = (await ListAsync(stop).ConfigureAwait(false)).Where(pack => pack.Pc == pc && pack.Name == name).ToList();
        if (packs.Count > 0)
        {
            var place = await RoomInQuarantineAsync(pc, name, stop).ConfigureAwait(false);
            foreach (var pack in packs) await MoveAsync(pack.Id, place, time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), stop).ConfigureAwait(false);
        }
        if (_folders.Remove(Short($"{pc}/{name}"), out var folder)) await ToTheBinAsync(folder, stop).ConfigureAwait(false);
    }

    public async Task TakeOutAsync(string pc, string name, CancellationToken stop)
    {
        await ListAsync(stop).ConfigureAwait(false);
        var packs = _gone.Where(one => one.Pack.Pc == pc && one.Pack.Name == name).ToList();
        if (packs.Count == 0) return;
        var place = await RoomAsync(pc, name, stop).ConfigureAwait(false);
        foreach (var (pack, _) in packs) await MoveAsync(pack.Id, place, null, stop).ConfigureAwait(false);
        if (_folders.Remove(KeyInQuarantine(pc, name), out var folder)) await ToTheBinAsync(folder, stop).ConfigureAwait(false);
    }

    /// <summary>What is cut off on its way here never becomes a file. Google forgets it after a week. What has been in the quarantine for long enough goes for good, and the folder of all gets its new name once.</summary>
    public async Task TidyAsync(string pc, CancellationToken stop)
    {
        await ListAsync(stop).ConfigureAwait(false);
        if (_earlier.Length > 0) await ChangeAsync(_earlier, "", static json => json.WriteString("name", BackupPack.Root), stop).ConfigureAwait(false);
        foreach (var program in _gone.GroupBy(static one => (one.Pack.Pc, one.Pack.Name)))
        {
            var old = program.Where(one => time.GetUtcNow().UtcDateTime - one.Since > BackupPack.InQuarantine).ToList();
            foreach (var (pack, _) in old) await AskAsync(new WebCall("DELETE", $"{Files}/{Uri.EscapeDataString(pack.Id)}"), stop).ConfigureAwait(false);
            if (old.Count == program.Count() && _folders.Remove(KeyInQuarantine(program.Key.Pc, program.Key.Name), out var folder)) await ToTheBinAsync(folder, stop).ConfigureAwait(false);
        }
    }

    private static string KeyInQuarantine(string pc, string name) => Short($"{InQuarantine}/{pc}/{name}");

    private async Task<string> RoomInQuarantineAsync(string pc, string name, CancellationToken stop)
    {
        var root = await FolderAsync("", BackupPack.Root, "", stop).ConfigureAwait(false);
        var all = await FolderAsync(InQuarantine, BackupPack.Quarantine, root, stop).ConfigureAwait(false);
        return await FolderAsync(KeyInQuarantine(pc, name), $"{name}, {pc}", all, stop).ConfigureAwait(false);
    }

    /// <summary>The folder of one program of one PC.</summary>
    private async Task<string> RoomAsync(string pc, string name, CancellationToken stop)
    {
        var root = await FolderAsync("", BackupPack.Root, "", stop).ConfigureAwait(false);
        return await FolderAsync(Short($"{pc}/{name}"), name, await FolderAsync(Short(pc), pc, root, stop).ConfigureAwait(false), stop).ConfigureAwait(false);
    }

    /// <param name="since">When it came into the quarantine, null = it comes out of it.</param>
    private Task MoveAsync(string id, string folder, string? since, CancellationToken stop) =>
        ChangeAsync(id, _parents.TryGetValue(id, out var before) && before != folder ? $"&addParents={Uri.EscapeDataString(folder)}&removeParents={Uri.EscapeDataString(before)}" : "", json =>
        {
            json.WriteStartObject("appProperties");
            json.WriteString(Gone, since);
            json.WriteEndObject();
        }, stop);

    private async Task ChangeAsync(string id, string more, Action<Utf8JsonWriter> change, CancellationToken stop) =>
        await AskAsync(new WebCall("PATCH", $"{Files}/{Uri.EscapeDataString(id)}?fields=id{more}") { Body = Json.Write(change), ContentType = "application/json; charset=UTF-8" }, stop).ConfigureAwait(false);

    /// <param name="key">How we find it again, also when he calls it something else.</param>
    private async Task<string> FolderAsync(string key, string name, string parent, CancellationToken stop)
    {
        key = key.Length == 0 ? "/" : key;
        if (_folders.TryGetValue(key, out var known)) return known;
        var made = await AskAsync(new WebCall("POST", $"{Files}?fields=id")
        {
            Body = Json.Write(json =>
            {
                json.WriteString("name", name);
                json.WriteString("mimeType", FolderKind);
                if (parent.Length > 0) WriteParent(json, parent);
                json.WriteStartObject("appProperties");
                json.WriteString("wsr", "1");
                json.WriteString("folder", key);
                json.WriteEndObject();
            }),
        }, stop).ConfigureAwait(false);
        return _folders[key] = made.Text("id");
    }

    private static void WriteParent(Utf8JsonWriter json, string parent)
    {
        json.WriteStartArray("parents");
        json.WriteStringValue(parent);
        json.WriteEndArray();
    }

    /// <summary>A note at a file holds 124 bytes together with its name.</summary>
    private static string Short(string key) => Encoding.UTF8.GetByteCount(key) <= 100 ? key : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        try
        {
            return await login.SendAsync(call, stop).ConfigureAwait(false);
        }
        catch (ChatException error)
        {
            // The login has ended, and does not come back by itself.
            throw new BackupException(error.Message, needsHim: true, error);
        }
    }

    private async Task<JsonElement> AskAsync(WebCall call, CancellationToken stop)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                using var answer = await SendAsync(call, stop).ConfigureAwait(false);
                if (answer.Good) return await answer.JsonAsync(stop).ConfigureAwait(false);
                await FailAsync(answer, tries, stop).ConfigureAwait(false);
            }
            catch (WebFault error) when (tries >= MostTries)
            {
                throw new BackupException("Google cannot be reached.", inner: error);
            }
            catch (WebFault)
            {
                await Task.Delay(Pause(tries), time, stop).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Waits when trying again makes sense, and gives up otherwise.</summary>
    private async Task FailAsync(WebAnswer answer, int tries, CancellationToken stop)
    {
        var error = (await answer.JsonAsync(stop).ConfigureAwait(false)).Get("error");
        var reason = error.Items("errors").Select(static one => one.Text("reason")).FirstOrDefault() ?? "";
        if (reason == "storageQuotaExceeded") throw new BackupException("Your Google Drive is full. Make room there, or take a folder for your backups.", needsHim: true);
        if (answer.Status == 401 || reason is "insufficientFilePermissions" or "appNotAuthorizedToFile" or "insufficientPermissions") throw new BackupException("Google does not let us in any more. Please sign in again.", needsHim: true);
        if (reason is "accessNotConfigured") throw new BackupException("The Google Drive API is not switched on in your Google project.", needsHim: true);
        if (answer.Status == 404) throw new BackupException("Google does not find it any more. Please look again.");
        var mayTryAgain = answer.Status is 408 or 429 or >= 500 || reason is "userRateLimitExceeded" or "rateLimitExceeded";
        if (!mayTryAgain || tries >= MostTries) throw new BackupException($"Google said no ({answer.Status}{(reason.Length > 0 ? $", {reason}" : "")}).");
        await Task.Delay(Pause(tries), time, stop).ConfigureAwait(false);
    }

    private static TimeSpan Pause(int tries) => TimeSpan.FromMilliseconds((1000 << Math.Min(tries, 5)) + Random.Shared.Next(500));
}
