using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Wsr.Core.Backup;

/// <summary>
/// What nobody but the driver may read, although it lies on somebody else's server: keys, and files of other programs in which a login stands. It opens with his code alone, on every PC. Windows' own protection would
/// open it on this one only, and that is the one that is gone when a backup is needed.
/// </summary>
/// <remarks>The file: a name with a version, how often the code was stirred, salt, a number used once, the seal, the locked content.</remarks>
public static class LockedBox
{
    private const int Rounds = 600_000, FewestRounds = 100_000, MostRounds = 10_000_000, SaltLength = 16, NonceLength = 12, TagLength = 16, KeyLength = 32;

    private static ReadOnlySpan<byte> Mark => "WSRLOCK1"u8;

    private static int Head => Mark.Length + sizeof(int) + SaltLength + NonceLength + TagLength;

    public static byte[] Close(ReadOnlySpan<byte> content, string code)
    {
        var file = new byte[Head + content.Length];
        Mark.CopyTo(file);
        var rest = file.AsSpan(Mark.Length);
        BinaryPrimitives.WriteInt32LittleEndian(rest, Rounds);
        var salt = rest.Slice(sizeof(int), SaltLength);
        var nonce = rest.Slice(sizeof(int) + SaltLength, NonceLength);
        RandomNumberGenerator.Fill(salt);
        RandomNumberGenerator.Fill(nonce);
        var key = KeyFrom(code, salt, Rounds);
        using (var seal = new AesGcm(key, TagLength)) seal.Encrypt(nonce, content, file.AsSpan(Head), file.AsSpan(Head - TagLength, TagLength), file.AsSpan(0, Mark.Length + sizeof(int)));
        CryptographicOperations.ZeroMemory(key);
        return file;
    }

    /// <summary>Null when the code does not fit, or somebody has changed the file.</summary>
    public static byte[]? Open(ReadOnlySpan<byte> file, string code)
    {
        if (file.Length < Head || !file.StartsWith(Mark)) return null;
        var rest = file[Mark.Length..];
        var rounds = BinaryPrimitives.ReadInt32LittleEndian(rest);
        // A number that somebody else has written there must not let this PC reckon for an hour.
        if (rounds is < FewestRounds or > MostRounds) return null;
        var key = KeyFrom(code, rest.Slice(sizeof(int), SaltLength), rounds);
        var content = new byte[file.Length - Head];
        try
        {
            using var seal = new AesGcm(key, TagLength);
            seal.Decrypt(rest.Slice(sizeof(int) + SaltLength, NonceLength), file[Head..], file.Slice(Head - TagLength, TagLength), content, file[..(Mark.Length + sizeof(int))]);
            return content;
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] KeyFrom(string code, ReadOnlySpan<byte> salt, int rounds) => Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), salt, rounds, HashAlgorithmName.SHA256, KeyLength);
}
