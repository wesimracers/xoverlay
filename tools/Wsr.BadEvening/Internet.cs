using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// The internet of a bad evening. Every service the app knows is this machine, so nothing real is ever asked, and here somebody is silent, hangs up,
/// talks nonsense, talks as slowly as he can, or is not there at all. It changes every minute or so.
/// </summary>
internal sealed class BadInternet : IDisposable
{
    private enum Mood { Silent, HangsUp, Resets, Nonsense, Slow, Gone }

    private static readonly string[] Services =
    [
        "api.openai.com", "auth.openai.com", "chatgpt.com", "platform.openai.com", "api.anthropic.com", "platform.claude.com", "generativelanguage.googleapis.com", "www.googleapis.com", "youtube.googleapis.com", "oauth2.googleapis.com",
        "accounts.google.com", "aistudio.google.com", "api.grok.com", "api.x.ai", "console.x.ai", "id.twitch.tv", "api.twitch.tv", "eventsub.wss.twitch.tv", "discord.com", "gateway.discord.gg", "pulsoid.net", "dev.pulsoid.net", "www.youtube.com",
        "youtube.com", "www.iracing.com", "iracing.com", "s100.iracing.com", "ir-core-sites.iracing.com", "vrs.racing",
    ];
    private readonly Action<string> _say;
    private readonly Random _random;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<Mood, int> _calls = [];
    private readonly List<TcpListener> _doors = [];
    private volatile Mood _mood = Mood.Silent;
    private int _open;

    public BadInternet(string data, int seed, Action<string> say)
    {
        (_say, _random) = (say, new Random(seed));
        File.AppendAllText(Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts"), "\r\n" + string.Join("\r\n", Services.Select(name => $"127.0.0.1 {name}\r\n::1 {name}")) + "\r\n");
        foreach (var name in Services)
            if (Dns.GetHostAddresses(name).Any(address => !IPAddress.IsLoopback(address))) throw new InvalidOperationException($"{name} is not this machine");
        // Keys that are none: nobody real will ever see them.
        var secrets = "{" + string.Join(",", new[] { "openai", "anthropic", "google", "xai", "youtube-key", "discord", "pulsoid", "obs" }.Select(name => $"\"{name}\":\"nobody\"")) + "}";
        File.WriteAllBytes(Path.Combine(data, "secrets.dat"), Lock(Encoding.UTF8.GetBytes(secrets), "wesimracers logins 1"u8.ToArray()));
        _ = ChangeAsync();
    }

    public static string Settings(string settings) => settings
        .Replace("\"talkLevel\": \"Talkative\" }", "\"talkLevel\": \"Talkative\", \"voice\": { \"provider\": \"openai\" }, \"ears\": { \"provider\": \"google\" }, \"quickBrain\": { \"provider\": \"anthropic\" }, \"deepBrain\": { \"provider\": \"openai\" }, \"stayConnected\": true },\n  \"chat\": { \"youTube\": true, \"youTubeChannel\": \"https://www.youtube.com/@nobody\", \"discord\": true }")
        .Replace("\"hideStrategy\": false,", "\"hideStrategy\": false, \"obsAddress\": \"127.0.0.1:4455\",")
        .Replace("\"wind\": { \"on\": true }", "\"wind\": { \"on\": true }, \"heart\": { \"on\": true }, \"chat\": { \"on\": true }");

    public string Report => $"calls to the internet: {string.Join(", ", _calls.Select(one => $"{one.Value} while it {(one.Key == Mood.Gone ? "was gone" : one.Key.ToString().ToLowerInvariant())}"))}; open now {_open}";

    private void Open()
    {
        foreach (var (port, address) in new[] { (443, IPAddress.Loopback), (443, IPAddress.IPv6Loopback), (80, IPAddress.Loopback), (4455, IPAddress.Loopback) })
            try
            {
                var door = new TcpListener(address, port);
                door.Start();
                _doors.Add(door);
                _ = ListenAsync(door);
            }
            catch (SocketException error)
            {
                _say($"  the bad internet cannot listen at {port}: {error.Message}");
            }
    }

    private async Task ChangeAsync()
    {
        Open();
        while (!_stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(_random.Next(20, 110)), _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            var next = (Mood)_random.Next(6);
            if (next == Mood.Gone && _doors.Count > 0)
            {
                foreach (var door in _doors) door.Stop();
                _doors.Clear();
            }
            else if (next != Mood.Gone && _doors.Count == 0) Open();
            _mood = next;
            _say($"  the internet is now: {next}. {Report}");
        }
    }

    private async Task ListenAsync(TcpListener door)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient call;
            try
            {
                call = await door.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }
            lock (_calls) _calls[_mood] = _calls.GetValueOrDefault(_mood) + 1;
            _ = AnswerAsync(call, _mood);
        }
    }

    private async Task AnswerAsync(TcpClient call, Mood mood)
    {
        Interlocked.Increment(ref _open);
        try
        {
            using (call)
            {
                var line = call.GetStream();
                switch (mood)
                {
                    case Mood.HangsUp: return;
                    case Mood.Resets:
                        call.LingerState = new LingerOption(true, 0);
                        return;
                    case Mood.Nonsense:
                        var letters = new byte[700];
                        Random.Shared.NextBytes(letters);
                        await line.WriteAsync(letters, _stop.Token).ConfigureAwait(false);
                        await Task.Delay(2000, _stop.Token).ConfigureAwait(false);
                        return;
                    case Mood.Slow:
                        // The beginning of a greeting that says how long it will be, and then a letter a second.
                        await line.WriteAsync(new byte[] { 0x16, 0x03, 0x03, 0x10, 0x00, 0x02 }, _stop.Token).ConfigureAwait(false);
                        for (var i = 0; i < 180 && call.Connected; i++)
                        {
                            await Task.Delay(1000, _stop.Token).ConfigureAwait(false);
                            await line.WriteAsync(new byte[] { 0 }, _stop.Token).ConfigureAwait(false);
                        }
                        return;
                    default:
                        var ear = new byte[4096];
                        while (await line.ReadAsync(ear, _stop.Token).ConfigureAwait(false) > 0) { }
                        return;
                }
            }
        }
        catch (Exception)
        {
            // The app has hung up.
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var door in _doors) door.Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public nint Data; }

    [DllImport("crypt32", SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob plain, nint description, ref Blob purpose, nint reserved, nint prompt, uint flags, out Blob locked);

    private static byte[] Lock(byte[] plain, byte[] purpose)
    {
        var (data, extra) = (GCHandle.Alloc(plain, GCHandleType.Pinned), GCHandle.Alloc(purpose, GCHandleType.Pinned));
        var (one, two) = (new Blob { Size = plain.Length, Data = data.AddrOfPinnedObject() }, new Blob { Size = purpose.Length, Data = extra.AddrOfPinnedObject() });
        if (!CryptProtectData(ref one, 0, ref two, 0, 0, 1, out var locked)) throw new InvalidOperationException($"CryptProtectData {Marshal.GetLastWin32Error()}");
        var copy = new byte[locked.Size];
        Marshal.Copy(locked.Data, copy, 0, copy.Length);
        data.Free();
        extra.Free();
        return copy;
    }
}
