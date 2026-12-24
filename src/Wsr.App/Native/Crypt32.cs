using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Wsr.App.Native;

/// <summary>Windows' own lock for small secrets. Only the same Windows user on the same PC can open them again, and no question ever appears on the screen.</summary>
internal static unsafe partial class Crypt32
{
    private const uint NoWindows = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public uint Size; public byte* Data; }

    [LibraryImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(in Blob plain, nint description, in Blob purpose, nint reserved, nint prompt, uint flags, out Blob locked);

    [LibraryImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(in Blob locked, nint description, in Blob purpose, nint reserved, nint prompt, uint flags, out Blob plain);

    [LibraryImport("kernel32")]
    private static partial nint LocalFree(nint memory);

    /// <param name="purpose">Must be the same when opening, so that nothing else locked by this user is taken for ours.</param>
    public static byte[] Lock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> purpose)
    {
        fixed (byte* data = plain, extra = purpose)
            return CryptProtectData(new Blob { Size = (uint)plain.Length, Data = data }, 0, new Blob { Size = (uint)purpose.Length, Data = extra }, 0, 0, NoWindows, out var locked)
                ? Take(locked)
                : throw new CryptographicException($"Windows did not encrypt the logins (error {Marshal.GetLastPInvokeError()}).");
    }

    /// <summary>Null when another user or another PC locked it, or when it is damaged.</summary>
    public static byte[]? Unlock(ReadOnlySpan<byte> locked, ReadOnlySpan<byte> purpose)
    {
        fixed (byte* data = locked, extra = purpose)
            return CryptUnprotectData(new Blob { Size = (uint)locked.Length, Data = data }, 0, new Blob { Size = (uint)purpose.Length, Data = extra }, 0, 0, NoWindows, out var plain) ? Take(plain) : null;
    }

    private static byte[] Take(Blob blob)
    {
        var from = new Span<byte>(blob.Data, (int)blob.Size);
        var copy = from.ToArray();
        CryptographicOperations.ZeroMemory(from);
        LocalFree((nint)blob.Data);
        return copy;
    }
}
