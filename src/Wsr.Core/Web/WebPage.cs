using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Drawing;
using Wsr.Core.Net;

namespace Wsr.Core.Web;

/// <summary>
/// A page as the browser gets it: one file with its script and the app's font inside, so that it also opens from the
/// browser's own store while the app is not running. The browser may run this one script and talk to us, nothing else.
/// </summary>
internal sealed class WebPage
{
    private readonly byte[] _body;
    private readonly string _policy;

    public WebPage(string file)
    {
        var text = Encoding.UTF8.GetString(Resource(file)).ReplaceLineEndings("\n");
        Version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
        text = text.Replace("{version}", Version, StringComparison.Ordinal);
        const string from = "<script>", to = "</script>";
        var script = text[(text.IndexOf(from, StringComparison.Ordinal) + from.Length)..text.IndexOf(to, StringComparison.Ordinal)];
        // Browsers from before 2016 do not know the hash and would run nothing at all. Those that know it pass over "unsafe-inline" beside it.
        _policy = $"default-src 'none'; script-src 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}' 'unsafe-inline'; style-src 'unsafe-inline'; font-src data:; "
            + "worker-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; connect-src 'self' ws://";
        _body = Encoding.UTF8.GetBytes(text.Replace("{medium}", Font("Medium"), StringComparison.Ordinal).Replace("{semibold}", Font("SemiBold"), StringComparison.Ordinal));
    }

    /// <summary>Another one after an update: open pages then load themselves again.</summary>
    public string Version { get; }

    /// <param name="host">Our own name in this request, already checked.</param>
    public LocalAnswer For(string host) => new(200, "text/html; charset=utf-8", _body)
    {
        Headers = [new("Content-Security-Policy", _policy + host), new("Referrer-Policy", "no-referrer"), new("Cross-Origin-Resource-Policy", "same-origin")],
    };

    private static string Font(string weight) => Convert.ToBase64String(Resource($"FiraSansCondensed-{weight}.ttf"));

    private static byte[] Resource(string name)
    {
        using var stream = typeof(BuiltInFonts).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing from the app.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}
