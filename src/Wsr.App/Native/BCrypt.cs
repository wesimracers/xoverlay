using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>Windows' own check of signatures.</summary>
internal static unsafe partial class BCrypt
{
    [LibraryImport("bcrypt", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int BCryptOpenAlgorithmProvider(out nint kind, string name, string? maker, uint flags);

    [LibraryImport("bcrypt", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int BCryptImportKeyPair(nint kind, nint other, string form, out nint key, byte* data, uint size, uint flags);

    [LibraryImport("bcrypt")]
    private static partial int BCryptVerifySignature(nint key, void* padding, byte* hash, uint hashSize, byte* signature, uint signatureSize, uint flags);

    [LibraryImport("bcrypt")]
    private static partial int BCryptDestroyKey(nint key);

    [LibraryImport("bcrypt")]
    private static partial int BCryptCloseAlgorithmProvider(nint kind, uint flags);

    /// <summary>See <see cref="Core.Update.SealCheck"/>. Whatever Windows answers besides "yes" is a no.</summary>
    public static bool Fits(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> point)
    {
        const uint publicKeyOfThisCurve = 0x31534345, bytesPerNumber = 32;
        Span<byte> form = stackalloc byte[8 + point.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(form, publicKeyOfThisCurve);
        BinaryPrimitives.WriteUInt32LittleEndian(form[4..], bytesPerNumber);
        point.CopyTo(form[8..]);
        if (BCryptOpenAlgorithmProvider(out var kind, "ECDSA_P256", null, 0) != 0) return false;
        nint key = 0;
        try
        {
            fixed (byte* data = form, what = hash, seal = signature)
                return BCryptImportKeyPair(kind, 0, "ECCPUBLICBLOB", out key, data, (uint)form.Length, 0) == 0 && BCryptVerifySignature(key, null, what, (uint)hash.Length, seal, (uint)signature.Length, 0) == 0;
        }
        finally
        {
            if (key != 0) BCryptDestroyKey(key);
            BCryptCloseAlgorithmProvider(kind, 0);
        }
    }
}
