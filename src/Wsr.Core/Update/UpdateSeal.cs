using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Wsr.Core.Update;

/// <summary>Checks a signature (ECDSA, curve P-256, SHA-256).</summary>
/// <param name="hash">SHA-256 of what was signed.</param>
/// <param name="signature">64 bytes.</param>
/// <param name="point">The public key: 64 bytes, X and then Y.</param>
public delegate bool SealCheck(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> point);

/// <summary>
/// Our own signature on the list of updates: the first line of the file, the list is the rest. The private half of the key
/// lives on the PC of the person who releases, never on GitHub: whoever takes over the account, the web page or the build
/// machine still cannot make an update.
/// </summary>
/// <param name="keys">Public halves as they stand in update-keys.txt.</param>
/// <param name="check">The app asks Windows itself, which saves a lot of code. Tools and tests use <see cref="DotNet"/>.</param>
public sealed class UpdateSeal(IReadOnlyList<string> keys, SealCheck check)
{
    private const int Bytes = 64;

    /// <summary>What every public key of this kind begins with, before its two numbers.</summary>
    private static ReadOnlySpan<byte> Kind => [0x30, 0x59, 0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x03, 0x01, 0x07, 0x03, 0x42, 0x00, 0x04];

    /// <summary>Signed together with the list, so that a signature made for something else is worth nothing here.</summary>
    private static ReadOnlySpan<byte> Purpose => "wsr-update-1\n"u8;

    /// <summary>The keys this app was built with: the usual one and a spare one. Empty in a build that nobody may update.</summary>
    public static IReadOnlyList<string> Known { get; } = ReadKeys();

    /// <summary>The list in this file, null when it was not made by us. The signature comes first: before it fits, not even reading the list is worth a risk.</summary>
    public UpdateNews? Open(ReadOnlySpan<byte> file)
    {
        Span<byte> signature = stackalloc byte[Bytes];
        var end = file.IndexOf((byte)'\n');
        if (end < 0 || Base64.DecodeFromUtf8(file[..end], signature, out _, out var length) != OperationStatus.Done || length != Bytes) return null;
        var list = file[(end + 1)..];
        var hash = SHA256.HashData([.. Purpose, .. list]);
        foreach (var line in keys)
        {
            var key = Convert.FromBase64String(line).AsSpan();
            if (key.Length == Kind.Length + Bytes && key.StartsWith(Kind) && check(hash, signature, key[Kind.Length..])) return UpdateNews.Read(list);
        }
        return null;
    }

    private static string[] ReadKeys()
    {
        using var file = new StreamReader(typeof(UpdateSeal).Assembly.GetManifestResourceStream("update-keys.txt")!);
        return [.. file.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(line => !line.StartsWith('#'))];
    }

    // ---- not in the app ----

    /// <summary>For the person who releases: the file for this list.</summary>
    public static byte[] Close(ECDsa key, ReadOnlySpan<byte> list) => [.. Encoding.ASCII.GetBytes(Convert.ToBase64String(key.SignData([.. Purpose, .. list], HashAlgorithmName.SHA256))), (byte)'\n', .. list];

    public static bool DotNet(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> point)
    {
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[..32].ToArray(), Y = point[32..].ToArray() } });
        return key.VerifyHash(hash, signature);
    }
}
