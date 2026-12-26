using Wsr.App.Native;
using Wsr.Core.Backup;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>Logins and keys of this Windows user, see <see cref="CredentialFile"/>. Windows itself opens them on this PC.</summary>
internal sealed class SecretStore(string folder) : ISecretStore, ICredentialFile
{
    private readonly CredentialFile _file = new(folder, new PcLock());

    /// <summary>For the user. Empty when all is well.</summary>
    public string Problem => _file.Problem;
    public bool WantsCode => _file.WantsCode;

    public bool Has(string name) => _file.Has(name);
    public string? Read(string name) => _file.Read(name);
    public void Write(string name, string? value) => _file.Write(name, value);
    public bool Enter(string code) => _file.Enter(code);
    public void Forget() => _file.Forget();
    public byte[] Copy(IReadOnlyDictionary<string, string> more) => _file.Copy(more);
    public IReadOnlyDictionary<string, string>? Read(byte[] file, string? code) => _file.Read(file, code);

    private sealed class PcLock : IPcLock
    {
        public byte[] Lock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> purpose) => Crypt32.Lock(plain, purpose);
        public byte[]? Unlock(ReadOnlySpan<byte> locked, ReadOnlySpan<byte> purpose) => Crypt32.Unlock(locked, purpose);
    }
}
