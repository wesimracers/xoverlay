using System.Globalization;
using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>
/// The backup for whoever wants no list and no Google: settings.json with everything that he has chosen, and credentials.json with his keys and sign-ins. He copies the two himself, or with a button, and brings them back in the same way.
/// They go the way of every other backup from there on: what was there before is kept, and what can start a program waits for his yes. Somebody may have given him that settings.json.
/// </summary>
public sealed partial class BackupDesk
{
    private const string TwoFolder = "wesimracers ";

    public string Home => _world.Own;

    public (string Folder, string Trouble) SaveTwo(string folder)
    {
        try
        {
            var now = _world.Time.GetLocalNow();
            var place = Path.Combine(folder, TwoFolder + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            // The one of this morning stays.
            if (Directory.Exists(place)) place += now.ToString(" HH.mm.ss", CultureInfo.InvariantCulture);
            Directory.CreateDirectory(place);
            File.WriteAllBytes(Path.Combine(place, WholeSettings.FileName), _world.Settings());
            // What somebody else on this PC has typed in for both is his too.
            if (_world.Credentials is { } file) File.WriteAllBytes(Path.Combine(place, CredentialFile.FileName), file.Copy(Keys.Where(_world.Secrets.Has).ToDictionary(static name => name, name => _world.Secrets.Read(name)!)));
            Show();
            return (place, "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("copying settings and keys", error);
            return ("", "They could not be written there. Please take another folder.");
        }
    }

    /// <summary>He may have chosen the stick and not the folder on it.</summary>
    private static string WhereTheyAre(string folder) =>
        File.Exists(Path.Combine(folder, WholeSettings.FileName)) || File.Exists(Path.Combine(folder, CredentialFile.FileName)) ? folder
            : Directory.GetDirectories(folder, TwoFolder + "*").Where(static one => File.Exists(Path.Combine(one, WholeSettings.FileName))).Order(StringComparer.Ordinal).LastOrDefault() ?? folder;

    public void BringTwo(string folder, string code = "", bool withKeys = true) => Begin(BackupWork.BringingBack, _ =>
    {
        Update(static view => view with { AsksCodeFor = "", After = [] });
        folder = WhereTheyAre(folder);
        var (settings, locked) = (Path.Combine(folder, WholeSettings.FileName), Path.Combine(folder, CredentialFile.FileName));
        var (hasSettings, hasKeys) = (File.Exists(settings), withKeys && _world.Credentials is not null && File.Exists(locked));
        if (!hasSettings && !hasKeys) throw new BackupException($"There is no {WholeSettings.FileName} and no {CredentialFile.FileName} in this folder.", needsHim: true);
        var file = hasSettings ? File.ReadAllBytes(settings) : [];
        var his = hasSettings ? SettingsIn(file) ?? throw new BackupException($"This {WholeSettings.FileName} is not one of wesimracers, or it is damaged.", needsHim: true) : null;
        IReadOnlyDictionary<string, string> keys = new Dictionary<string, string>();
        var typed = SpareCode.From(code);
        if (hasKeys)
        {
            var content = File.ReadAllBytes(locked);
            if ((typed is null ? null : _world.Credentials!.Read(content, typed)) is { } opened) keys = opened;
            else if (_world.Credentials!.Read(content, code: null) is { } ours) (keys, typed) = (ours, null);
            else
            {
                // Nothing has changed yet: first he says whether he has the code.
                Update(view => view with { AsksCodeFor = folder });
                return code.Length > 0 ? throw new BackupException(NoFit, needsHim: true) : Task.CompletedTask;
            }
        }
        var stamp = Now.ToString(Moment, CultureInfo.InvariantCulture);
        var keep = Path.Combine(_world.Own, Before, stamp);
        SafeFile.Write(Path.Combine(keep, NoteName), JsonSerializer.SerializeToUtf8Bytes(new BroughtBack(Now, hasSettings ? [OwnId] : [BackupPack.Keys]), BackupJson.Default.BroughtBack));
        // A sign-in that renews itself is taken only where there is none: the one of here is newer.
        var taken = TakeKeys(keys, name => name is not (CodeName or KeysName or SharedLogins.CodeName) && (IsLasting(name) || !_world.Secrets.Has(name)), typed, stamp);
        if (his is not null)
        {
            Lay(file, his, stamp);
            TakePlace(file);
        }
        _broughtBack = NewestBrought();
        Update(view => Shown(view) with { After = [$"{(his is null ? "" : "Your settings are ready. ")}{(!hasKeys ? "" : taken == 0 ? "All keys and sign-ins were here already." : $"{Format.Count(taken, "key")} and sign-ins are back.")}".Trim()] });
        return Task.CompletedTask;
    });

    private static AppSettings? SettingsIn(byte[] file)
    {
        // Any other file of that name reads as settings of which nothing is known.
        if (file is [0xEF, 0xBB, 0xBF, ..]) file = file[3..];
        try
        {
            using var json = JsonDocument.Parse(file, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("overlays", out _) && json.RootElement.TryGetProperty("general", out _) ? SettingsStore.From(file) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>As a package for the next start, like one out of the backup.</summary>
    private void Lay(byte[] file, AppSettings his, string stamp)
    {
        var temp = Directory.CreateDirectory(Path.Combine(_world.Own, Fetched, "two")).FullName;
        try
        {
            var (items, made) = (new List<BackupItem>(), Now);
            void Add(string at, string path, byte[] content)
            {
                var one = Path.Combine(temp, $"{items.Count}");
                File.WriteAllBytes(one, content);
                items.Add(new BackupItem(at, path, one, content.Length, made, IsLogin: false));
            }
            Add("{data}", WholeSettings.FileName, SettingsStore.Bytes(his));
            foreach (var (part, _, content) in new WholeSettings(_world.Own, _world.Places.Of("data")!).FilesIn(file)) Add(part.At, part.Path, content);
            var package = Path.Combine(_world.Own, Fetched, WaitingName);
            using (var target = new FileStream(package, FileMode.Create, FileAccess.Write, FileShare.None)) BackupPackage.Write(target, NoteFor(OwnId, OwnId, made), items, default);
            Wait(new OwnWish(TakesBack: false, stamp), package, WaitingName);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Where his backup went on the other PC, when he has none here. Not to a place in the network: he may have the file from somebody else, and that one would get his files.</summary>
    private void TakePlace(byte[] file)
    {
        if (_book.To != BackupTo.Nowhere || WholeSettings.BackupIn(file) is not { } theirs) return;
        if (theirs.To == BackupTo.GoogleDrive && _world.Secrets.Has(DriveShelf.Secret)) Choose(BackupTo.GoogleDrive);
        else if (theirs.To == BackupTo.Folder && theirs.Folder is [_, ':', ..] or ['/', not '/', ..] && Directory.Exists(theirs.Folder)) Choose(BackupTo.Folder, theirs.Folder);
        Change(book =>
        {
            (book.Without, book.Off, book.Also) = ([.. theirs.Without ?? []], [.. theirs.Off ?? []], [.. theirs.Also ?? []]);
            (book.AtTheEnd, book.WithoutKeys) = (theirs.AtTheEnd, theirs.WithoutKeys);
        });
        foreach (var one in theirs.Own ?? [])
            if (one is { Path.Length: > 0 } && (one.IsFile ? File.Exists(one.Path) : Directory.Exists(one.Path))) Add(one.Path, one.IsFile);
    }

    public bool EnterCode(string code)
    {
        if (_world.Credentials is not { } file) return false;
        if (code.Length == 0) file.Forget();
        else if (!file.Enter(code)) return false;
        else KeepsCode();
        Show();
        _world.Changed();
        return true;
    }

    /// <summary>For the start of the app, after <see cref="Finish"/>: he has put a settings.json there himself, with everything in it. Then what stands in it counts, and not what lies beside it.</summary>
    public static void TakeByHand(string own, string data)
    {
        var whole = new WholeSettings(own, data);
        try
        {
            if (whole.BroughtByHand() is not { } file || SettingsStore.From(file) is not { } his) return;
            var before = whole.IsCopy ? SettingsStore.Read(data) : File.Exists(whole.File + ".bak") ? SettingsStore.From(File.ReadAllBytes(whole.File + ".bak")) : null;
            var (words, forTheAi) = (new DriverBook(Path.Combine(own, DriverBook.FileName)), new AiBook(Path.Combine(own, AiBook.Folder)));
            var (known, text) = (words.Lines, forTheAi.Whole());
            if (whole.IsCopy) SafeFile.Write(Path.Combine(data, WholeSettings.FileName), SettingsStore.Bytes(his));
            var parts = 0;
            foreach (var (_, place, content) in whole.FilesIn(file).ToList())
            {
                if (File.Exists(place) && File.ReadAllBytes(place).AsSpan().SequenceEqual(content)) continue;
                SafeFile.Write(place, content);
                parts++;
            }
            AskAgain(data, before);
            new DriverBook(Path.Combine(own, DriverBook.FileName)).AskAgain(known);
            forTheAi.AskAgain(text);
            whole.Remember();
            Log.Info($"{WholeSettings.FileName} was put here by hand: taken over, with {parts} other files");
        }
        catch (Exception error)
        {
            // An app that does not start would be the worst of all.
            Log.Error($"taking over {WholeSettings.FileName}", error);
        }
    }
}
