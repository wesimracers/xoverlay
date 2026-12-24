using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Doctor;

/// <summary>
/// An error with nothing private in it: what kind it was and where in the program. What the error itself says is left out,
/// because such texts name files, addresses and values.
/// </summary>
/// <param name="Where">Names from the program, the innermost first.</param>
/// <param name="Version">The version that had it.</param>
public sealed record Fault(string Kind, IReadOnlyList<string> Where, DateTimeOffset At, string Version)
{
    private const int MostPlaces = 12;

    public static Fault Of(Exception error, string version)
    {
        var inner = error;
        while (inner.InnerException is { } next) inner = next;
        var kind = inner == error ? error.GetType().Name : $"{inner.GetType().Name} in {error.GetType().Name}";
        var where = new List<string>();
        foreach (var line in (inner.StackTrace ?? "").AsSpan().EnumerateLines())
        {
            // "   at Wsr.App.Host.AppHost.Save(Boolean) + 0x5d in D:\folder\AppHost.cs:line 12"
            var text = line.TrimStart();
            if (text.IndexOf('(') is > 0 and var end && text.StartsWith("at ") && where.Count < MostPlaces) where.Add(text[3..end].ToString());
        }
        return new Fault($"{kind} 0x{inner.HResult:x8}", where, DateTimeOffset.Now, version);
    }

    /// <summary>What Windows wrote into its own log when it had to stop the program. Null when the entry looks different from what we know.</summary>
    /// <param name="xml">Entry 1000 of "Application Error".</param>
    public static Fault? OfWindows(string xml)
    {
        // Program, its version, its date, module, its version, its date, code, place in the module.
        string[] data = [.. xml.Split("<Data").Skip(1).Select(piece => piece[(piece.IndexOf('>') + 1)..].Split('<')[0])];
        var time = xml.Split("SystemTime=").ElementAtOrDefault(1)?.Trim('\'', '"').Split('\'', '"')[0];
        return data.Length >= 8 && uint.TryParse(Hex(data[6]), NumberStyles.HexNumber, null, out var code) && ulong.TryParse(Hex(data[7]), NumberStyles.HexNumber, null, out var place) && DateTimeOffset.TryParse(time, out var at)
            ? new Fault($"Windows stopped it 0x{code:x8}", [$"{LibraryOf(data[3])} + 0x{place:x}"], at, Numbers(data[1]))
            : null;

        // Newer versions of Windows write some numbers with "0x" in front.
        static string Hex(string number) => number.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? number[2..] : number;
    }

    /// <summary>The name of a program library, without a folder and without anything such names never have.</summary>
    private static string LibraryOf(string text) => string.Concat(text.Split('\\')[^1].Where(letter => char.IsAsciiLetterOrDigit(letter) || letter is '.' or '_' or '-').Take(40));

    /// <summary>A version, whatever else came with it.</summary>
    internal static string Numbers(string text) => string.Concat(text.TakeWhile(letter => char.IsAsciiDigit(letter) || letter == '.'));

    // ---- kept until the next start ----

    public void Keep(string file) => SafeFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(this, FaultJson.Default.Fault), keepOld: false);

    public static Fault? Load(string file) => SafeFile.Read(file, bytes => JsonSerializer.Deserialize(bytes, FaultJson.Default.Fault));
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(Fault))]
internal sealed partial class FaultJson : JsonSerializerContext;
