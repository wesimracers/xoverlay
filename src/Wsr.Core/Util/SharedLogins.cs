using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wsr.Core.Util;

/// <summary>
/// Keys that several Windows users of one PC use together. They lie in a folder all of them can reach, locked with a code
/// that each keeps among his own logins and types in once. Without it the file is of no use: not to other people on this
/// PC, not in a backup, not on a stolen disk. A sign-in renews itself, and mostly only its newest key works: it goes along only
/// when the user wants that too, and whoever renews one looks here first. Everything else goes to the user's own store, as if this one were not there.
/// </summary>
/// <param name="own">The store of this Windows user.</param>
/// <param name="folder">Every one of the users must be allowed to write there.</param>
/// <param name="shareable">Names of the keys that may be shared.</param>
/// <param name="signIns">Names of the sign-ins that go along for whoever has switched that on, see <see cref="ShareSignIns"/>.</param>
// public sealed class SharedLogins(ISecretStore own, string folder, IReadOnlyCollection<string> shareable) : ISecretStore  // 261227-163736 CLA
public sealed class SharedLogins(ISecretStore own, string folder, IReadOnlyCollection<string> shareable, IReadOnlyCollection<string>? signIns = null) : ISecretStore  // 261227-163736 CLA
{
    // Without I, L, O and U, which are easily mistaken when a code is written down.
    public const string CodeName = "shared-code", SignInsName = "shared-sign-ins";
    // private const string CodeName = "shared-code", Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";  // 261226-224151 CLA
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";  // 261226-224151 CLA
    private const int CodeLength = 25, NonceLength = 12, TagLength = 16;
    private readonly Lock _gate = new();
    private readonly string _path = Path.Combine(folder, "shared-logins.dat");
    private (DateTime Written, string Code, Dictionary<string, string> Keys)? _open;

    /// <summary>What another user of this PC has to type in, "7KQF2-9M2XA-...". Null when nothing is shared (any more).</summary>
    public string? Code => Found && own.Read(CodeName) is { } code ? string.Join('-', code.Chunk(5).Select(part => new string(part))) : null;

    /// <summary>Somebody on this PC shares keys already: ask for his code instead of starting anew.</summary>
    public bool Found => File.Exists(_path);

    /// <summary>For the user. Empty when all is well.</summary>
    public string Problem => Code is null || Open() is not null ? "" : "The shared keys cannot be opened. Ask the other user of this PC for the present code.";

    /// <summary>Shares the keys of this user. When some are shared already, only the code is changed: whoever has the old one is out.</summary>
    public string Start()
    {
        lock (_gate)
        {
            var keys = Open();
            if (keys is null && Found) File.Move(_path, _path + ".unreadable", overwrite: true);
            keys ??= shareable.Where(own.Has).ToDictionary(name => name, name => own.Read(name)!);
            var code = RandomNumberGenerator.GetString(Letters, CodeLength);
            Save(keys, code);
            own.Write(CodeName, code);
            return Code!;
        }
    }

    /// <summary>False when the code does not open the shared keys. Small letters, spaces and mistaken letters do no harm.</summary>
    public bool Join(string code)
    {
        code = string.Concat(code.ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1').Where(letter => Letters.Contains(letter, StringComparison.Ordinal)));
        if (code.Length != CodeLength || Unlock(code) is null) return false;
        own.Write(CodeName, code);
        return true;
    }

    /// <summary>This user uses the same sign-ins as the others who have switched it on. Each decides that for himself.</summary>
    public bool SharesSignIns => own.Has(SignInsName) && Code is not null;

    /// <summary>What the others have not brought along yet comes from him, also a key that he had typed in before he joined them. Where they have one already, theirs counts.</summary>
    public void ShareSignIns(bool on)
    {
        lock (_gate)
        {
            if (Open() is not { } keys) return;
            if (on)
            {
                var his = Names.Concat(shareable).Where(name => !keys.ContainsKey(name) && own.Has(name)).ToDictionary(static name => name, name => own.Read(name)!);
                if (his.Count > 0) Save(keys.Concat(his).ToDictionary(), own.Read(CodeName)!);
            }
            else
            {
                var theirs = keys.Where(key => !Names.Contains(key.Key) || own.Read(key.Key) != key.Value).ToDictionary();
                if (theirs.Count < keys.Count) Save(theirs, own.Read(CodeName)!);
                DropOld(theirs);
            }
            own.Write(SignInsName, on ? "yes" : null);
        }
    }

    private IReadOnlyCollection<string> Names => signIns ?? [];

    /// <summary>A sign-in that somebody else has renewed since: the key that this user still has is dead.</summary>
    private void DropOld(Dictionary<string, string> theirs)
    {
        if (!own.Has(SignInsName)) return;
        foreach (var name in Names.Where(theirs.ContainsKey)) own.Write(name, null);
    }

    private bool IsShared(string name) => shareable.Contains(name) || (Names.Contains(name) && own.Has(SignInsName));

    /// <summary>Stops sharing for this user. He keeps the keys as they are now, and those that he has typed in himself are taken away from the others.</summary>
    public void Leave()
    {
        lock (_gate)
        {
            if (Open() is { } keys)
            {
                var theirs = keys.Where(key => own.Read(key.Key) != key.Value).ToDictionary();
                if (theirs.Count == 0) File.Delete(_path);
                else Save(theirs, own.Read(CodeName)!);
                // foreach (var (name, value) in keys) own.Write(name, value);  // 261227-163736 CLA
                foreach (var (name, value) in keys)  // 261227-163736 CLA
                    if (!Names.Contains(name)) own.Write(name, value);
                DropOld(theirs);
            }
            own.Write(CodeName, null);
            own.Write(SignInsName, null);
        }
    }

    public bool Has(string name) => Read(name) is not null;

    // public string? Read(string name) => (shareable.Contains(name) ? Open()?.GetValueOrDefault(name) : null) ?? own.Read(name);  // 261227-163736 CLA
    public string? Read(string name) => (IsShared(name) ? Open()?.GetValueOrDefault(name) : null) ?? own.Read(name);  // 261227-163736 CLA

    public void Write(string name, string? value)
    {
        lock (_gate)
        {
            // if (shareable.Contains(name) && Open() is { } keys)  // 261227-163736 CLA
            if (IsShared(name) && Open() is { } keys)  // 261227-163736 CLA
            {
                var next = new Dictionary<string, string>(keys);
                if (string.IsNullOrEmpty(value)) next.Remove(name);
                else next[name] = value;
                Save(next, own.Read(CodeName)!);
            }
            // Always here too: what somebody has typed in himself stays his when the sharing ends.
            own.Write(name, value);
        }
    }

    /// <summary>The shared keys, read again when another user has changed them. Null when nothing is shared, the code does not fit or the others have let him go.</summary>
    private Dictionary<string, string>? Open()
    {
        lock (_gate)
        {
            if (own.Read(CodeName) is not { } code || SafeFile.WrittenAt(_path) is not { } written) return null;
            if (_open is { } open && open.Written == written && open.Code == code) return open.Keys;
            if (Unlock(code) is not { } keys) return null;
            _open = (written, code, keys);
            return keys;
        }
    }

    // The file: a name with a version, a number used once, the seal, the locked keys.

    private static ReadOnlySpan<byte> Mark => "WSRKEYS1"u8;

    private void Save(Dictionary<string, string> keys, string code)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(keys, SharedLoginsJson.Default.DictionaryStringString);
        var file = new byte[Mark.Length + NonceLength + TagLength + plain.Length];
        Mark.CopyTo(file);
        var nonce = file.AsSpan(Mark.Length, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        using (var lockUp = new AesGcm(KeyFrom(code), TagLength)) lockUp.Encrypt(nonce, plain, file.AsSpan(Mark.Length + NonceLength + TagLength), file.AsSpan(Mark.Length + NonceLength, TagLength), Mark);
        CryptographicOperations.ZeroMemory(plain);
        SafeFile.Write(_path, file, keepOld: false);
        _open = null;
    }

    private Dictionary<string, string>? Unlock(string code)
    {
        try
        {
            // The other user may be swapping in a new file at this moment.
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var file = new byte[stream.Length];
            stream.ReadExactly(file);
            var body = Mark.Length + NonceLength + TagLength;
            if (file.Length < body || !file.AsSpan().StartsWith(Mark)) return null;
            var plain = new byte[file.Length - body];
            using (var unlock = new AesGcm(KeyFrom(code), TagLength)) unlock.Decrypt(file.AsSpan(Mark.Length, NonceLength), file.AsSpan(body), file.AsSpan(Mark.Length + NonceLength, TagLength), plain, Mark);
            var keys = JsonSerializer.Deserialize(plain, SharedLoginsJson.Default.DictionaryStringString);
            CryptographicOperations.ZeroMemory(plain);
            return keys;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The code is long and made by chance, so one round is enough.</summary>
    private static byte[] KeyFrom(string code) => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.ASCII.GetBytes(code), 32, info: Mark.ToArray());
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SharedLoginsJson : JsonSerializerContext;
