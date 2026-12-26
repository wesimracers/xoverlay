using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>
/// Windows' own web client. It is loaded with the first call to the internet. Buffers are plain addresses here, because
/// WinHTTP goes on using them after the call has returned.
/// </summary>
internal static unsafe partial class WinHttp
{
    public const uint AutomaticProxy = 4, Asynchronous = 0x10000000, Secure = 0x00800000, LeaveAddressAlone = 0x40, AddHeader = 0x20000000;
    // Options
    public const uint ReceiveResponseTimeout = 7, Proxy = 38, Context = 45, DisableFeature = 63, MaxDrain = 92, UpgradeToLive = 114, Decompression = 118, EnableProtocol = 133, Ipv6FastFallback = 140, ExpireConnection = 143;
    // What a header query asks for
    public const uint StatusCode = 19 | 0x20000000, AllHeaders = 22;
    /// <summary>What is wrong with a certificate: not valid yet or no more.</summary>
    public const uint DateInvalid = 0x20;
    // Reports to the callback
    public const uint HandleClosing = 0x800, SecureFailure = 0x10000, HeadersAvailable = 0x20000, DataAvailable = 0x40000, ReadComplete = 0x80000, WriteComplete = 0x100000, RequestError = 0x200000,
        SendComplete = 0x400000, CloseComplete = 0x2000000, Reports = HandleClosing | SecureFailure | HeadersAvailable | DataAvailable | ReadComplete | WriteComplete | RequestError | SendComplete | CloseComplete;

    [LibraryImport("winhttp", EntryPoint = "WinHttpOpen", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint Open(string agent, uint proxy, nint proxyName, nint proxyBypass, uint flags);

    [LibraryImport("winhttp", EntryPoint = "WinHttpConnect", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint Connect(nint session, string host, ushort port, uint reserved);

    [LibraryImport("winhttp", EntryPoint = "WinHttpOpenRequest", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint OpenRequest(nint connection, string method, string path, nint version, nint referrer, nint acceptTypes, uint flags);

    [LibraryImport("winhttp", EntryPoint = "WinHttpAddRequestHeaders", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AddHeaders(nint request, string headers, uint length, uint how);

    [LibraryImport("winhttp", EntryPoint = "WinHttpSetOption", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetOption(nint handle, uint option, void* value, uint size);

    [LibraryImport("winhttp", EntryPoint = "WinHttpSetTimeouts")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetTimeouts(nint handle, int resolve, int connect, int send, int receive);

    [LibraryImport("winhttp", EntryPoint = "WinHttpSetStatusCallback")]
    public static partial nint SetStatusCallback(nint handle, delegate* unmanaged<nint, nint, uint, void*, uint, void> callback, uint reports, nint reserved);

    [LibraryImport("winhttp", EntryPoint = "WinHttpSendRequest", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SendRequest(nint request, nint headers, uint headersLength, nint body, uint bodyLength, uint totalLength, nint context);

    [LibraryImport("winhttp", EntryPoint = "WinHttpReceiveResponse", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReceiveResponse(nint request, nint reserved);

    [LibraryImport("winhttp", EntryPoint = "WinHttpQueryHeaders", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryHeaders(nint request, uint what, nint name, void* value, ref uint size, nint index);

    [LibraryImport("winhttp", EntryPoint = "WinHttpQueryDataAvailable", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryDataAvailable(nint request, nint available);

    [LibraryImport("winhttp", EntryPoint = "WinHttpReadData", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadData(nint request, nint buffer, uint size, nint read);

    [LibraryImport("winhttp", EntryPoint = "WinHttpCloseHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("winhttp", EntryPoint = "WinHttpWebSocketCompleteUpgrade", SetLastError = true)]
    public static partial nint CompleteUpgrade(nint request, nint context);

    [LibraryImport("winhttp", EntryPoint = "WinHttpWebSocketSend")]
    public static partial uint LiveSend(nint socket, int kind, nint data, uint length);

    /// <summary>The last two are only for other programs that wait here; ours hears about them in the callback.</summary>
    [LibraryImport("winhttp", EntryPoint = "WinHttpWebSocketReceive")]
    public static partial uint LiveReceive(nint socket, nint buffer, uint size, out uint read, out int kind);

    [LibraryImport("winhttp", EntryPoint = "WinHttpWebSocketClose")]
    public static partial uint LiveClose(nint socket, ushort code, nint reason, uint length);

    [LibraryImport("winhttp", EntryPoint = "WinHttpWebSocketQueryCloseStatus")]
    public static partial uint LiveCloseStatus(nint socket, out ushort code, void* reason, uint size, out uint length);
}
