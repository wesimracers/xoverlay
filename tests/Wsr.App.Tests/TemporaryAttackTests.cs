using System.Net;
using System.Net.Sockets;
using System.Text;
using Wsr.App.Net;
using Wsr.Core.Net;

namespace Wsr.App.Tests;

public sealed class TemporaryAttackTests
{
    private static readonly byte[] Challenge = MakeChallenge();

    private static byte[] MakeChallenge()
    {
        var name = Encoding.Unicode.GetBytes("SERVER");
        var info = new List<byte>();
        foreach (var id in new byte[] { 2, 1, 4, 3 })
        {
            info.AddRange([id, 0, (byte)name.Length, 0]);
            info.AddRange(name);
        }
        info.AddRange([0, 0, 0, 0]);
        var bytes = new List<byte>();
        bytes.AddRange("NTLMSSP\0"u8.ToArray());
        bytes.AddRange([2, 0, 0, 0]);
        bytes.AddRange([(byte)name.Length, 0, (byte)name.Length, 0, 56, 0, 0, 0]);
        bytes.AddRange(BitConverter.GetBytes(0xE28A8215u));
        bytes.AddRange([1, 2, 3, 4, 5, 6, 7, 8]);
        bytes.AddRange(new byte[8]);
        bytes.AddRange([(byte)info.Count, 0, (byte)info.Count, 0, (byte)(56 + name.Length), 0, 0, 0]);
        bytes.AddRange([10, 0, 0x63, 0x45, 0, 0, 0, 15]);
        bytes.AddRange(name);
        bytes.AddRange(info);
        return [.. bytes];
    }

    [Theory]
    [InlineData("127.0.0.1", "http", "NTLM")]
    [InlineData("localhost", "http", "NTLM")]
    [InlineData("NAME", "http", "NTLM")]
    [InlineData("LAN", "http", "NTLM")]
    [InlineData("127.0.0.1", "ws", "NTLM")]
    [InlineData("NAME", "ws", "NTLM")]
    [InlineData("LAN", "ws", "NTLM")]
    [InlineData("127.0.0.1", "http", "Negotiate")]
    [InlineData("localhost", "http", "Negotiate")]
    [InlineData("NAME", "http", "Negotiate")]
    [InlineData("NAME", "ws", "Negotiate")]
    [InlineData("LAN", "http", "Negotiate")]
    public async Task Who_signs_in(string host, string scheme, string method)
    {
        var said = new StringBuilder();
        var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var serving = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII, false, 1024, leaveOpen: true);
                for (var asked = 0; asked < 6; asked++)
                {
                    var auth = "(none)";
                    string? line;
                    var any = false;
                    while ((line = await reader.ReadLineAsync(stop.Token)) is { Length: > 0 })
                    {
                        any = true;
                        if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)) auth = line[14..].Trim();
                    }
                    if (!any) break;
                    var answer = $"WWW-Authenticate: {method}";
                    if (auth != "(none)")
                    {
                        var parts = auth.Split(' ');
                        var token = parts.Length > 1 ? Convert.FromBase64String(parts[1]) : [];
                        var at = token.AsSpan().IndexOf("NTLMSSP\0"u8);
                        var type = at >= 0 ? token[at + 8] : (byte)0;
                        var user = "";
                        if (type == 3)
                        {
                            var message = token.AsSpan(at);
                            var (length, offset) = (BitConverter.ToUInt16(message[36..]), BitConverter.ToInt32(message[40..]));
                            user = Encoding.Unicode.GetString(message.Slice(offset, length));
                            answer = "X-Done: 1";
                        }
                        else if (type == 1) answer = $"WWW-Authenticate: {method} {Convert.ToBase64String(Challenge)}";
                        said.Append($" [{parts[0]} ntlm-type {type}{(user.Length > 0 ? $", a user name of {user.Length} letters, same as here: {user == Environment.UserName}" : "")}, {token.Length} bytes]");
                    }
                    else said.Append(" [asked without a login]");
                    await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 401 Unauthorized\r\n{answer}\r\nContent-Length: 0\r\nConnection: keep-alive\r\n\r\n"), stop.Token);
                }
            }
        });
        var lan = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? "127.0.0.1";
        var name = host switch { "NAME" => Dns.GetHostName(), "LAN" => lan, _ => host };
        using var web = new WinHttpWeb();
        var result = "";
        try
        {
            if (scheme == "http")
            {
                using var answer = await web.SendAsync(WebCall.Get($"http://{name}:{port}/rest/sessions/weather"), stop.Token);
                result = $"status {answer.Status}";
            }
            else await using (await web.ConnectAsync($"ws://{name}:{port}/", [], stop.Token)) result = "connected";
        }
        catch (Exception error)
        {
            result = $"{error.GetType().Name} {(error as WebFault)?.Status}";
        }
        await stop.CancelAsync();
        listener.Stop();
        lock (Challenge) File.AppendAllText(Environment.GetEnvironmentVariable("REPORT")!, $"{scheme} {host} {method}:{said} -> {result}\n");
        try { await serving; } catch (Exception) { }
    }
}
