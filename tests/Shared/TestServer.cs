using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Wsr.Tests;

/// <summary>A web server on this PC that does exactly what one test wants: slow, broken, refusing. Every connection is served by the given script and then closed.</summary>
internal sealed class TestServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<TestVisitor, Task> _script;
    private readonly bool _secure;
    private volatile bool _over;

    public TestServer(Func<TestVisitor, Task> script, bool secure = false)
    {
        (_script, _secure) = (script, secure);
        _listener.Start();
        _ = AcceptAsync();
    }

    /// <summary>"http://127.0.0.1:5000", or "ws://" and so on.</summary>
    public string Address(string scheme) => $"{scheme}://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    private async Task AcceptAsync()
    {
        while (!_over)
        {
            try
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync());
            }
            catch (Exception error) when (error is SocketException or InvalidOperationException)
            {
                // The test is over. Or, on Windows only: a caller has left before he was let in, and the others still want to come in.
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                Stream stream = client.GetStream();
                if (_secure)
                {
                    var secure = new SslStream(stream);
                    await secure.AuthenticateAsServerAsync(UntrustedCertificate());
                    stream = secure;
                }
                var visitor = new TestVisitor(client, stream);
                if (await visitor.ReadHeadAsync()) await _script(visitor);
            }
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or System.Security.Authentication.AuthenticationException or WebSocketException)
        {
            // The caller has left, as many tests want it.
        }
    }

    private static X509Certificate2 UntrustedCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var made = new CertificateRequest("CN=nobody", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }

    public void Dispose()
    {
        _over = true;
        _listener.Dispose();
    }
}

/// <summary>One caller of a <see cref="TestServer"/>.</summary>
internal sealed class TestVisitor(TcpClient client, Stream stream)
{
    // Small at first: a caller may keep many connections open that he never uses.
    private byte[] _buffer = new byte[1024];
    private int _length, _bodyStart;

    /// <summary>First line and headers as they arrived.</summary>
    public string Head { get; private set; } = "";

    public string Path => Head.Split(' ')[1];

    /// <summary>Empty when missing.</summary>
    public string Header(string name) => Head.Split("\r\n").FirstOrDefault(line => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() ?? "";

    /// <summary>Waits for the first question, or for the next one after a question without a body. False when the caller hangs up.</summary>
    public async Task<bool> ReadHeadAsync()
    {
        _buffer.AsSpan(_bodyStart, _length - _bodyStart).CopyTo(_buffer);
        (_length, _bodyStart) = (_length - _bodyStart, 0);
        int end;
        while ((end = _buffer.AsSpan(0, _length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (_length == _buffer.Length) Array.Resize(ref _buffer, _length * 2);
            var read = await stream.ReadAsync(_buffer.AsMemory(_length));
            if (read == 0) return false;
            _length += read;
        }
        Head = Encoding.ASCII.GetString(_buffer, 0, end);
        _bodyStart = end + 4;
        return true;
    }

    public async Task<string> ReadBodyAsync()
    {
        var wanted = _bodyStart + int.Parse(Header("Content-Length"));
        if (wanted > _buffer.Length) Array.Resize(ref _buffer, wanted);
        while (_length < wanted) _length += await stream.ReadAsync(_buffer.AsMemory(_length));
        return Encoding.UTF8.GetString(_buffer, _bodyStart, wanted - _bodyStart);
    }

    public Task WriteAsync(string text) => WriteAsync(Encoding.UTF8.GetBytes(text));

    public async Task WriteAsync(byte[] bytes)
    {
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    /// <summary>Waits until the caller hangs up.</summary>
    public async Task UntilGoneAsync()
    {
        while (await stream.ReadAsync(_buffer) > 0) { }
    }

    /// <summary>Pulls the plug instead of closing properly.</summary>
    public void PullPlug() => client.Client.Close(0);

    public async Task<WebSocket> AcceptLiveAsync()
    {
#pragma warning disable CA5350 // The rules of WebSocket ask for SHA-1. It protects nothing here.
        var proof = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(Header("Sec-WebSocket-Key") + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        await WriteAsync($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {proof}\r\n\r\n");
        return WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: Timeout.InfiniteTimeSpan);
    }
}
