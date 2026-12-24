using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>
/// Logins and keys in one file that only this Windows user on this PC can open. Always in the user's own folder, also when
/// the settings are shared. When the disk refuses, <see cref="Write"/> throws, but the new value counts until the app ends
/// and goes along with the next one that can be saved.
/// </summary>
internal sealed class SecretStore : ISecretStore
{
    private readonly Lock _writing = new();
    private readonly string _path;
    private volatile Dictionary<string, string> _secrets = [];
    private bool _unreadable, _unsaved;

    public SecretStore(string folder)
    {
        // After a crash Windows may send a picture of our memory to Microsoft. The part with the keys stays out of it.
        const uint withoutHeap = 1;
        Kernel32.WerSetFlags(withoutHeap);
        _path = Path.Combine(folder, "secrets.dat");
        if (File.Exists(_path)) Open();
    }

    private static ReadOnlySpan<byte> Purpose => "wesimracers logins 1"u8;

    /// <summary>For the user. Empty when all is well.</summary>
    public string Problem { get; private set; } = "";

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
            _secrets = next;
            _unsaved = true;
            try
            {
                Save(next);
            }
            catch
            {
                Problem = "Your newest login or key could not be saved. It works until you close wesimracers. Is the disk full?";
                throw;
            }
            (_unsaved, _unreadable, Problem) = (false, false, "");
        }
    }

    private void Open()
    {
        try
        {
            byte[] locked = [];
            SafeFile.Patiently(() => locked = File.ReadAllBytes(_path));
            if (Crypt32.Unlock(locked, Purpose) is { } plain)
            {
                _secrets = JsonSerializer.Deserialize(plain, SecretsJson.Default.DictionaryStringString) ?? [];
                CryptographicOperations.ZeroMemory(plain);
                (_unreadable, Problem) = (false, "");
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error("reading logins", error);
        }
        _unreadable = true;
        Problem = "Your saved logins and keys cannot be opened. They belong to another PC or another Windows user, or the file is damaged. Please sign in again.";
        Log.Warn("secrets.dat cannot be opened by this user on this PC");
    }

    private void Save(Dictionary<string, string> secrets)
    {
        // The other user or PC it came from may still want it.
        if (_unreadable && File.Exists(_path)) File.Move(_path, _path + ".unreadable", overwrite: true);
        var plain = JsonSerializer.SerializeToUtf8Bytes(secrets, SecretsJson.Default.DictionaryStringString);
        try
        {
            SafeFile.Write(_path, Crypt32.Lock(plain, Purpose), keepOld: false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
        try
        {
            // Swapping a file in is only a note in Windows' journal until this: after a power cut the used login would be back.
            using var file = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            file.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Another program is reading it just now. It is saved all the same, and Windows writes its journal within seconds.
        }
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SecretsJson : JsonSerializerContext;
