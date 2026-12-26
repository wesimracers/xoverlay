using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>Windows' own protection: what this Windows user has locked on this PC only he can open, and only here.</summary>
public interface IPcLock
{
    byte[] Lock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> purpose);
    /// <summary>Null when somebody else has locked it, or on another PC.</summary>
    byte[]? Unlock(ReadOnlySpan<byte> locked, ReadOnlySpan<byte> purpose);
}

/// <summary>credentials.json for the page Backup: copied to a place of his choice, and brought back from there.</summary>
public interface ICredentialFile
{
    /// <summary>Keys and sign-ins of another PC lie here, and his code opens them.</summary>
    bool WantsCode { get; }
    /// <summary>He has typed in the code of the PC they come from. What this PC has already stays as it is.</summary>
    bool Enter(string code);
    /// <summary>He does not want them, or has lost the code. The file is kept under another name.</summary>
    void Forget();
    /// <summary>The whole file as it is now.</summary>
    /// <param name="more">What he uses and somebody else on this PC has typed in.</param>
    byte[] Copy(IReadOnlyDictionary<string, string> more);
    /// <summary>What such a file holds, without taking anything over.</summary>
    /// <param name="code">Null = as this PC opens it by itself.</param>
    /// <returns>Null when that does not open it.</returns>
    IReadOnlyDictionary<string, string>? Read(byte[] file, string? code);
}

/// <summary>
/// All keys and sign-ins of this Windows user in one file, credentials.json. He can copy it by hand like settings.json, and it is worth nothing to anybody else: what is in it is locked with a key made by chance. That key lies in it twice,
/// once locked by Windows, so that this PC opens it by itself, and once with his code, so that every other PC does when he types it in. Always in his own folder, also when the settings are shared.
/// When the disk refuses, <see cref="Write"/> throws, but the new value counts until the app ends and goes along with the next one that can be saved.
/// </summary>
public sealed class CredentialFile : ISecretStore, ICredentialFile
{
    public const string FileName = "credentials.json";
    /// <summary>The name under which his code lies among the rest. The backup locks with the same one: he has only one to look after.</summary>
    public const string CodeName = "backup-code";
    /// <summary>Names of what belongs to this PC alone, or is of no use to him: nobody needs to see them in the list.</summary>
    private static readonly string[] Hidden = [CodeName, "keys-before-restore", SharedLogins.CodeName];
    private const string Earlier = "secrets.dat", Elsewhere = "credentials-of-another-pc.json", Unreadable = ".unreadable";
    private const int KeyLength = 32, NonceLength = 12, TagLength = 16;
    private const string About = "Your keys and sign-ins for wesimracers, locked. This PC opens them by itself. Another PC asks once for your code: it stands in the app on the page Backup.";
    private readonly Lock _writing = new();
    private readonly string _path, _elsewhere;
    private readonly IPcLock _pc;
    private volatile Dictionary<string, string> _secrets = [];
    /// <summary>What locks the values, the same as Windows and as his code have locked it, and the code that this was.</summary>
    private byte[]? _key;
    private string _here = "", _withCode = "", _sealedFor = "";
    private bool _unreadable, _unsaved;
    private volatile bool _wantsCode;

    public CredentialFile(string folder, IPcLock pc)
    {
        (_path, _elsewhere, _pc) = (Path.Combine(folder, FileName), Path.Combine(folder, Elsewhere), pc);
        if (File.Exists(_path)) Open();
        else TakeOver(Path.Combine(folder, Earlier));
        LookElsewhere();
    }

    private static ReadOnlySpan<byte> Purpose => "wesimracers credentials 1"u8;
    private static ReadOnlySpan<byte> EarlierPurpose => "wesimracers logins 1"u8;

    /// <summary>For the user. Empty when all is well.</summary>
    public string Problem { get; private set; } = "";

    public bool WantsCode => _wantsCode;

    public bool Has(string name) => _secrets.ContainsKey(name);

    public string? Read(string name) => _secrets.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        lock (_writing)
        {
            // Perhaps another program only held the file when the app started.
            if (_unreadable && !_unsaved && File.Exists(_path)) Open();
            var next = new Dictionary<string, string>(_secrets);
            if (string.IsNullOrEmpty(value)) next.Remove(name);
            else next[name] = value;
            if (!_unsaved && next.Count == _secrets.Count && next.GetValueOrDefault(name) == _secrets.GetValueOrDefault(name)) return;
            Take(next);
        }
    }

    /// <summary>From now on these count, and they are on the disk when it returns.</summary>
    private void Take(Dictionary<string, string> next)
    {
        // Without a code the file would be worth nothing on another PC, and he would learn that on the day he needs it.
        if (next.Count > 0 && !next.ContainsKey(CodeName)) next[CodeName] = SpareCode.New();
        _secrets = next;
        _unsaved = true;
        try
        {
            // The other user or PC it came from may still want it.
            if (_unreadable && File.Exists(_path)) File.Move(_path, _path + Unreadable, overwrite: true);
            Save(Bytes(next));
        }
        catch
        {
            Problem = "Your newest login or key could not be saved. It works until you close wesimracers. Is the disk full?";
            throw;
        }
        (_unsaved, _unreadable, Problem) = (false, false, _wantsCode ? FromElsewhere : "");
    }

    // ---- reading ----

    private const string FromElsewhere = "Your keys and sign-ins come from another PC or from a Windows of before. Type in your code on the page Backup, or sign in again.";

    private void Open()
    {
        try
        {
            byte[] file = [];
            SafeFile.Patiently(() => file = File.ReadAllBytes(_path));
            var box = BoxIn(file);
            if (box is not null && _pc.Unlock(Convert.FromBase64String(box.Here), Purpose) is { } key && Content(box, key) is { } secrets)
            {
                (_secrets, _key, _here, _withCode, _sealedFor) = (secrets, key, box.Here, box.WithCode, secrets.GetValueOrDefault(CodeName) ?? "");
                (_unreadable, Problem) = (false, "");
                return;
            }
            _unreadable = true;
            // It is whole, only not from here. Whatever the app writes from now on must not push it aside: he may have the code.
            if (box is { WithCode.Length: > 0 })
            {
                File.Move(_path, _elsewhere, overwrite: true);
                _unreadable = false;
                Log.Info($"{FileName} comes from another PC or Windows user and waits for the code");
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
        {
            Log.Error("reading keys and sign-ins", error);
            _unreadable = true;
        }
        Problem = "Your saved logins and keys cannot be opened. They belong to another PC or another Windows user, or the file is damaged. Please sign in again.";
        Log.Warn($"{FileName} cannot be opened by this user on this PC");
    }

    /// <summary>Until version 0.2.0 it was a file that only this PC could open. It goes when everything of it is in the new one.</summary>
    private void TakeOver(string earlier)
    {
        if (!File.Exists(earlier)) return;
        try
        {
            byte[] locked = [];
            SafeFile.Patiently(() => locked = File.ReadAllBytes(earlier));
            if (_pc.Unlock(locked, EarlierPurpose) is not { } plain || Parse(plain) is not { } secrets)
            {
                Problem = "Your saved logins and keys cannot be opened. They belong to another PC or another Windows user, or the file is damaged. Please sign in again.";
                Log.Warn($"{Earlier} cannot be opened by this user on this PC");
                return;
            }
            CryptographicOperations.ZeroMemory(plain);
            if (secrets.Count == 0) return;
            Take(secrets);
            // Read once more from the disk, as the next start will.
            if (Read(File.ReadAllBytes(_path), code: null) is { } there && there.Count == _secrets.Count && _secrets.All(one => there.GetValueOrDefault(one.Key) == one.Value)) File.Delete(earlier);
            Log.Info($"keys and sign-ins are in {FileName} now");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error($"bringing keys and sign-ins into {FileName}", error);
        }
    }

    /// <summary>A file of another PC that waits for his code. Windows itself may open it after all.</summary>
    private void LookElsewhere()
    {
        if (!File.Exists(_elsewhere)) return;
        (_wantsCode, Problem) = (true, FromElsewhere);
        Join(code: null);
    }

    public bool Enter(string code) => SpareCode.From(code) is { } typed && Join(typed);

    private bool Join(string? code)
    {
        lock (_writing)
        {
            try
            {
                if (!File.Exists(_elsewhere) || Read(File.ReadAllBytes(_elsewhere), code) is not { } theirs) return false;
                var next = new Dictionary<string, string>(theirs);
                // What he has typed in here since is newer. Only the code is that of the other PC, because he has it.
                foreach (var (name, value) in _secrets)
                    if (name != CodeName || code is null) next[name] = value;
                Take(next);
                File.Delete(_elsewhere);
                (_wantsCode, Problem) = (false, "");
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("taking keys and sign-ins of another PC", error);
                return false;
            }
        }
    }

    public void Forget()
    {
        lock (_writing)
        {
            try
            {
                if (File.Exists(_elsewhere)) File.Move(_elsewhere, _elsewhere + Unreadable, overwrite: true);
                (_wantsCode, Problem) = (false, "");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("putting keys and sign-ins of another PC aside", error);
            }
        }
    }

    public IReadOnlyDictionary<string, string>? Read(byte[] file, string? code)
    {
        try
        {
            if (BoxIn(file) is not { } box) return null;
            byte[]? key;
            if (code is null) key = _pc.Unlock(Convert.FromBase64String(box.Here), Purpose);
            else
            {
                using var opened = LockedBox.Open(new MemoryStream(Convert.FromBase64String(box.WithCode)), code);
                if (opened is null) return null;
                key = new byte[KeyLength];
                opened.ReadExactly(key);
            }
            return key is null ? null : Content(box, key);
        }
        catch (Exception error) when (error is FormatException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Null when it is no such file.</summary>
    private static CredentialBox? BoxIn(byte[] file)
    {
        try
        {
            if (file is [0xEF, 0xBB, 0xBF, ..]) file = file[3..];
            return JsonSerializer.Deserialize(file, CredentialJson.Default.CredentialBox) is { Here: not null, WithCode: not null, Locked.Length: > 0 } box ? box : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string>? Content(CredentialBox box, byte[] key)
    {
        var locked = Convert.FromBase64String(box.Locked);
        if (key.Length != KeyLength || locked.Length < NonceLength + TagLength) return null;
        var plain = new byte[locked.Length - NonceLength - TagLength];
        try
        {
            using var seal = new AesGcm(key, TagLength);
            seal.Decrypt(locked.AsSpan(0, NonceLength), locked.AsSpan(NonceLength + TagLength), locked.AsSpan(NonceLength, TagLength), plain, Purpose);
            return Parse(plain);
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static Dictionary<string, string>? Parse(byte[] plain)
    {
        try
        {
            return JsonSerializer.Deserialize(plain, CredentialJson.Default.DictionaryStringString) ?? [];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- writing ----

    public byte[] Copy(IReadOnlyDictionary<string, string> more)
    {
        lock (_writing)
        {
            var all = new Dictionary<string, string>(_secrets);
            foreach (var (name, value) in more) all[name] = value;
            if (all.Count > 0 && !_secrets.ContainsKey(CodeName)) Take(new Dictionary<string, string>(_secrets));
            all[CodeName] = _secrets.GetValueOrDefault(CodeName) ?? SpareCode.New();
            return Bytes(all);
        }
    }

    private byte[] Bytes(Dictionary<string, string> secrets)
    {
        if (_key is null)
        {
            _key = RandomNumberGenerator.GetBytes(KeyLength);
            (_here, _sealedFor) = (Convert.ToBase64String(_pc.Lock(_key, Purpose)), "");
        }
        // His code is stirred for a moment on purpose, so only when it is another one.
        if (secrets.GetValueOrDefault(CodeName) is { } code && code != _sealedFor)
        {
            using var box = new MemoryStream();
            using (var into = LockedBox.Close(box, code)) into.Write(_key);
            (_withCode, _sealedFor) = (Convert.ToBase64String(box.ToArray()), code);
        }
        var plain = JsonSerializer.SerializeToUtf8Bytes(secrets, CredentialJson.Default.DictionaryStringString);
        var locked = new byte[NonceLength + TagLength + plain.Length];
        RandomNumberGenerator.Fill(locked.AsSpan(0, NonceLength));
        using (var seal = new AesGcm(_key, TagLength)) seal.Encrypt(locked.AsSpan(0, NonceLength), plain, locked.AsSpan(NonceLength + TagLength), locked.AsSpan(NonceLength, TagLength), Purpose);
        CryptographicOperations.ZeroMemory(plain);
        return JsonSerializer.SerializeToUtf8Bytes(new CredentialBox
        {
            About = About, Holds = [.. secrets.Keys.Except(Hidden).Order(StringComparer.Ordinal)], Here = _here, WithCode = _withCode, Locked = Convert.ToBase64String(locked),
        }, CredentialJson.Default.CredentialBox);
    }

    private void Save(byte[] file)
    {
        SafeFile.Write(_path, file, keepOld: false);
        try
        {
            // Swapping a file in is only a note in Windows' journal until this: after a power cut the used login would be back.
            using var there = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            there.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Another program is reading it just now. It is saved all the same, and Windows writes its journal within seconds.
        }
    }
}

/// <summary>The file as it lies on the disk. Only the names of what is in it can be read.</summary>
internal sealed class CredentialBox
{
    public string About { get; set; } = "";
    public string[] Holds { get; set; } = [];
    /// <summary>The key of <see cref="Locked"/>, as Windows has locked it on this PC.</summary>
    [JsonPropertyName("opensHere")] public string Here { get; set; } = "";
    /// <summary>The same key, locked with his code.</summary>
    [JsonPropertyName("opensWithYourCode")] public string WithCode { get; set; } = "";
    public string Locked { get; set; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(CredentialBox))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class CredentialJson : JsonSerializerContext;
