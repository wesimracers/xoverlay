// using System.Security.Cryptography;  // 261226-224151 CLA
// removed  261226-224151 CLA
// using System.Text.Json;  // 261226-224151 CLA
// removed  261226-224151 CLA
// using System.Text.Json.Serialization;  // 261226-224151 CLA
// removed  261226-224151 CLA
using Wsr.App.Native;
using Wsr.Core.Backup;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>Logins and keys of this Windows user, see <see cref="CredentialFile"/>. Windows itself opens them on this PC.</summary>
// internal sealed class SecretStore : ISecretStore  // 261226-224151 CLA
internal sealed class SecretStore(string folder) : ISecretStore, ICredentialFile  // 261226-224151 CLA
{
    // private readonly Lock _writing = new();  // 261226-224151 CLA
    private readonly CredentialFile _file = new(folder, new PcLock());  // 261226-224151 CLA
    // private readonly string _path;  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // private volatile Dictionary<string, string> _secrets = [];  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // private bool _unreadable, _unsaved;  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // public SecretStore(string folder)  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // {  // 261226-224151 CLA
    // removed  261226-224151 CLA
        // _path = Path.Combine(folder, "secrets.dat");  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // if (File.Exists(_path)) Open();  // 261226-224151 CLA
        // removed  261226-224151 CLA
    // }  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // private static ReadOnlySpan<byte> Purpose => "wesimracers logins 1"u8;  // 261226-224151 CLA
    // removed  261226-224151 CLA

    /// <summary>For the user. Empty when all is well.</summary>
    // public string Problem { get; private set; } = "";  // 261226-224151 CLA
    public string Problem => _file.Problem;  // 261226-224151 CLA
    public bool WantsCode => _file.WantsCode;

    // public bool Has(string name) => _secrets.ContainsKey(name);  // 261226-224151 CLA
    public bool Has(string name) => _file.Has(name);  // 261226-224151 CLA
    public string? Read(string name) => _file.Read(name);
    public void Write(string name, string? value) => _file.Write(name, value);
    public bool Enter(string code) => _file.Enter(code);
    public void Forget() => _file.Forget();
    public byte[] Copy(IReadOnlyDictionary<string, string> more) => _file.Copy(more);
    public IReadOnlyDictionary<string, string>? Read(byte[] file, string? code) => _file.Read(file, code);

    // public string? Read(string name) => _secrets.GetValueOrDefault(name);  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // public void Write(string name, string? value)  // 261226-224151 CLA
    // removed  261226-224151 CLA
    private sealed class PcLock : IPcLock
    {
        // lock (_writing)  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // if (_unreadable && !_unsaved && File.Exists(_path)) Open();  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // var next = new Dictionary<string, string>(_secrets);  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // if (string.IsNullOrEmpty(value)) next.Remove(name);  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // else next[name] = value;  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // if (!_unsaved && next.Count == _secrets.Count && next.GetValueOrDefault(name) == _secrets.GetValueOrDefault(name)) return;  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // _secrets = next;  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // _unsaved = true;  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // try  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // {  // 261226-224151 CLA
            // removed  261226-224151 CLA
                // Save(next);  // 261226-224151 CLA
                // removed  261226-224151 CLA
            // }  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // catch  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // {  // 261226-224151 CLA
            // removed  261226-224151 CLA
                // Problem = "Your newest login or key could not be saved. It works until you close wesimracers. Is the disk full?";  // 261226-224151 CLA
                // removed  261226-224151 CLA
                // throw;  // 261226-224151 CLA
                // removed  261226-224151 CLA
            // }  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // (_unsaved, _unreadable, Problem) = (false, false, "");  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
    // }  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // private void Open()  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // {  // 261226-224151 CLA
    // removed  261226-224151 CLA
        // try  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // byte[] locked = [];  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // SafeFile.Patiently(() => locked = File.ReadAllBytes(_path));  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // if (Crypt32.Unlock(locked, Purpose) is { } plain)  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // {  // 261226-224151 CLA
            // removed  261226-224151 CLA
                // _secrets = JsonSerializer.Deserialize(plain, SecretsJson.Default.DictionaryStringString) ?? [];  // 261226-224151 CLA
                // removed  261226-224151 CLA
                // CryptographicOperations.ZeroMemory(plain);  // 261226-224151 CLA
                // removed  261226-224151 CLA
                // (_unreadable, Problem) = (false, "");  // 261226-224151 CLA
                // removed  261226-224151 CLA
                // return;  // 261226-224151 CLA
                // removed  261226-224151 CLA
            // }  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // Log.Error("reading logins", error);  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // _unreadable = true;  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // Problem = "Your saved logins and keys cannot be opened. They belong to another PC or another Windows user, or the file is damaged. Please sign in again.";  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // Log.Warn("secrets.dat cannot be opened by this user on this PC");  // 261226-224151 CLA
        // removed  261226-224151 CLA
    // }  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // private void Save(Dictionary<string, string> secrets)  // 261226-224151 CLA
    // removed  261226-224151 CLA
    // {  // 261226-224151 CLA
    // removed  261226-224151 CLA
        // if (_unreadable && File.Exists(_path)) File.Move(_path, _path + ".unreadable", overwrite: true);  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // var plain = JsonSerializer.SerializeToUtf8Bytes(secrets, SecretsJson.Default.DictionaryStringString);  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // try  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // SafeFile.Write(_path, Crypt32.Lock(plain, Purpose), keepOld: false);  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // finally  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // CryptographicOperations.ZeroMemory(plain);  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // try  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
            // using var file = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);  // 261226-224151 CLA
            // removed  261226-224151 CLA
            // file.Flush(flushToDisk: true);  // 261226-224151 CLA
            // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // catch (Exception error) when (error is IOException or UnauthorizedAccessException)  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // {  // 261226-224151 CLA
        // removed  261226-224151 CLA
        // }  // 261226-224151 CLA
        // removed  261226-224151 CLA
        public byte[] Lock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> purpose) => Crypt32.Lock(plain, purpose);
        public byte[]? Unlock(ReadOnlySpan<byte> locked, ReadOnlySpan<byte> purpose) => Crypt32.Unlock(locked, purpose);
    }
}
// [JsonSerializable(typeof(Dictionary<string, string>))]  // 261226-224151 CLA
// removed  261226-224151 CLA
// internal sealed partial class SecretsJson : JsonSerializerContext;  // 261226-224151 CLA
// removed  261226-224151 CLA
